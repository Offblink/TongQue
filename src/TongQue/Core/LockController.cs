using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace TongQue.Core;

/// <summary>前台 → 规则 → 遮罩 → 解锁/暂停 的编排。</summary>
/// <remarks>
/// 语义：锁只在「被锁程序的窗口出现在前台」时触发一次。解锁后，只要这个程序（同一进程、
/// 仍有可见窗口）还开着就不再遮罩；窗口关掉或进程退出，解锁会话作废，下次打开重新上锁。
/// 不按时间重锁：遮罩是否收起只由用户动作（解锁/暂停/退出程序）或目标进程结束决定，
/// 锁定期间前台被通知、输入法、外壳或本程序自己的窗口抢走都不会让遮罩闪一下。
/// </remarks>
public sealed class LockController : IDisposable
{
    private readonly ForegroundWatcher _watcher;
    private readonly OverlayManager _overlays = new();
    private readonly RuleEngine _engine = new();
    private readonly DispatcherQueueTimer _tick;

    /// <summary>ruleId → 已解锁的进程。进程退出或不再有可见顶层窗口时作废。</summary>
    private readonly Dictionary<string, int> _unlockedPids = new(StringComparer.Ordinal);

    private ForegroundInfo? _current;
    private bool _forcedTarget;
    private string? _closingRuleId;
    private DateTimeOffset _closingUntil;
    private int _closingPid;
    private Rule? _lockedRule;
    private int _lockedPid;
    private bool _disposed;

    public LockController(DispatcherQueue queue)
    {
        _watcher = new ForegroundWatcher(queue);
        _watcher.ForegroundChanged += OnForeground;

        _tick = queue.CreateTimer();
        _tick.Interval = TimeSpan.FromSeconds(1);
        _tick.Tick += (_, _) => OnTick();

        _overlays.PinSubmitted += OnPinSubmitted;
        _overlays.ForgotRequested += OnForgotRequested;
        _overlays.ResetAnswerSubmitted += OnResetAnswerSubmitted;
        _overlays.ResetPinSubmitted += OnResetPinSubmitted;
        _overlays.ResetCancelled += () => _overlays.BackToPin();
        _overlays.RecoveryRequested += OnRecoveryRequested;
        _overlays.RecoverySubmitted += OnRecoverySubmitted;
        _overlays.ExitRequested += OnExitRequested;
    }

    public bool IsOverlayVisible => _overlays.IsVisible;
    public Rule? LockedRule => _lockedRule;

    public void Start()
    {
        _overlays.Prepare();
        _watcher.Start();
        _tick.Start();
    }

    public void Refresh()
    {
        if (AppState.Instance.IsPaused)
        {
            _closingRuleId = null;
            _unlockedPids.Clear();
            HideOverlay();
            return;
        }

        if (ClosingActive())
            return;

        if (_overlays.IsVisible)
        {
            // 锁定态：前台怎么变都不收起遮罩（否则通知/输入法/外壳一抢前台就闪一下重锁）。
            // 只有目标进程真的没了才撤。
            if (_lockedPid > 0 && ProcessGone(_lockedPid))
            {
                _current = null;
                HideOverlay();
            }

            return;
        }

        if (_current is null)
            return;

        var rule = _engine.Match(_current, AppState.Instance.Settings.Rules);
        if (rule is null)
            return;

        if (IsUnlocked(rule, _current))
            return;

        ShowOverlay(rule);
    }

    /// <summary>测试用：跳过前台事件，直接把某个 exe 当作前台目标。</summary>
    public void SimulatePath(string target, int pid = 0)
    {
        // 测试模式：固定目标，忽略真实前台变化，否则遮罩会被下一次前台切换关掉。
        // package:<AUMID> 用来模拟商店应用。
        _forcedTarget = true;
        Log.Info($"模拟前台目标：{target}");
        _current = target.StartsWith("package:", StringComparison.OrdinalIgnoreCase)
            ? new ForegroundInfo(IntPtr.Zero, pid, null, "商店应用", target["package:".Length..])
            : new ForegroundInfo(IntPtr.Zero, pid, target, Path.GetFileNameWithoutExtension(target), null);
        Refresh();
        Log.Info($"模拟结果：overlay={_overlays.IsVisible}");
    }

    private void OnForeground(IntPtr hwnd)
    {
        if (_forcedTarget)
            return;

        PruneUnlocked();

        Win32.GetWindowThreadProcessId(hwnd, out var foregroundPid);
        if (foregroundPid == (uint)Environment.ProcessId)
        {
            // 铜雀自己的窗口：
            // - 遮罩自己被激活 → 忽略；
            // - 设置/对话框/托盘菜单拿到前台 → 收起遮罩让路，否则 ReassertFocus 会把键盘
            //   立刻抢回遮罩，用户在设置页里根本打不进字（搜索框、PIN 对话框都受影响）。
            if (_overlays.IsVisible && !_overlays.IsOverlayWindow(hwnd))
            {
                _current = null;
                HideOverlay(destroy: true);

                // 隐藏后 Windows 仍把已隐藏的遮罩当前台（GetForegroundWindow 不变），
                // 必须显式把前台交给触发让路的那个窗口，否则设置页照样收不到键盘。
                Win32.ForceForeground(hwnd);
                Log.Info($"前台让路：0x{hwnd:X}");
            }

            return;
        }

        // null = 外壳/无法解析。只记录，不据此收起遮罩。
        _current = ProcessResolver.Resolve(hwnd);
        Refresh();

        // 遮罩开着却被别的窗口抢走前台时，立刻抢回来，免得按键落到被锁程序里。
        if (_overlays.IsVisible)
            _overlays.ReassertFocus();
    }

    private void ShowOverlay(Rule rule)
    {
        if (_lockedRule?.Id == rule.Id && _overlays.IsVisible)
            return;

        _lockedRule = rule;
        _lockedPid = _current?.Pid ?? 0;
        _overlays.Show(rule, AppState.Instance.Settings.Recovery is not null, _current?.Hwnd ?? IntPtr.Zero);
        Log.Info($"锁定：{rule.Name}（{rule.Kind}）");
    }

    private void HideOverlay(bool destroy = false)
    {
        if (_overlays.IsVisible)
        {
            if (destroy)
                _overlays.Destroy();
            else
                _overlays.Hide();
        }

        _lockedRule = null;
        _lockedPid = 0;
    }

    private bool IsUnlocked(Rule rule, ForegroundInfo info)
    {
        if (!_unlockedPids.TryGetValue(rule.Id, out var pid))
            return false;

        // --lock-test 模拟目标（无真实 pid）：本次进程内一直算已解锁。
        if (pid <= 0)
            return true;

        // 换了个进程 = 程序被重新打开，重新上锁。
        if (info.Pid > 0 && info.Pid != pid)
            return false;

        if (ProcessGone(pid) || !HasVisibleTopLevelWindow(pid))
        {
            _unlockedPids.Remove(rule.Id);
            return false;
        }

        return true;
    }

    /// <summary>解锁会话在「进程退出」或「窗口全关」时作废（切走再切回不算关）。</summary>
    private void PruneUnlocked()
    {
        if (_unlockedPids.Count == 0)
            return;

        List<string>? drop = null;
        foreach (var (ruleId, pid) in _unlockedPids)
        {
            if (pid <= 0)
                continue;

            if (ProcessGone(pid) || !HasVisibleTopLevelWindow(pid))
                (drop ??= new List<string>()).Add(ruleId);
        }

        if (drop is null)
            return;

        foreach (var ruleId in drop)
            _unlockedPids.Remove(ruleId);
    }

    private static bool HasVisibleTopLevelWindow(int pid)
    {
        var found = false;
        Win32.EnumWindows(
            (hwnd, _) =>
            {
                Win32.GetWindowThreadProcessId(hwnd, out var windowPid);
                if (windowPid != (uint)pid || !Win32.IsWindowVisible(hwnd))
                    return true;

                found = true;
                return false;
            },
            IntPtr.Zero);

        return found;
    }

    private void OnTick()
    {
        if (_overlays.IsVisible)
        {
            _overlays.RefreshDisplays();
            _overlays.ReassertTopmost();
            _overlays.ReassertFocus();
        }

        if (AppState.Instance.IsPaused)
        {
            HideOverlay();
            return;
        }

        if (_current is not null)
            Refresh();
    }

    private void OnPinSubmitted(string pin)
    {
        var rule = _lockedRule;
        if (rule is null)
            return;

        if (!UnlockService.VerifyForRule(rule, pin, out var error))
        {
            _overlays.ShowError(error);
            return;
        }

        BeginUnlocked(rule);
        HideOverlay();
        Log.Info($"解锁：{rule.Name}");
    }

    private void BeginUnlocked(Rule rule)
    {
        var pid = _lockedPid > 0 ? _lockedPid : _current?.Pid ?? 0;
        _unlockedPids[rule.Id] = pid;
    }

    private void OnForgotRequested()
    {
        var question = AppState.Instance.Settings.SecurityQuestion;
        if (question is null)
        {
            _overlays.ShowError("没有设置密保问题，无法在遮罩内重置。");
            return;
        }

        var guard = PinGuard.For("answer");
        if (UnlockService.CooldownMessage(guard) is { } cooldown)
        {
            _overlays.ShowError(cooldown);
            return;
        }

        _overlays.ShowResetQuestion(question.Question);
    }

    private void OnExitRequested()
    {
        var rule = _lockedRule;
        if (rule is null)
            return;

        var pid = _lockedPid;

        // 给目标进程的所有顶层窗口发 WM_CLOSE（不是强杀，允许应用弹保存框）。
        if (pid > 0)
            CloseProcessWindows(pid);

        // 退出后重新打开必须重新上锁。
        _unlockedPids.Remove(rule.Id);

        _closingRuleId = rule.Id;
        _closingPid = pid;
        _closingUntil = DateTimeOffset.Now.AddSeconds(10);
        Log.Info($"请求退出被锁程序：{rule.Name}");
        HideOverlay();
    }

    private bool ClosingActive()
    {
        if (_closingRuleId is null)
            return false;

        if (ProcessGone(_closingPid))
        {
            // 目标已经退出：清掉目标，避免在测试/无前台事件时又被重新锁上。
            if (_current?.Pid == _closingPid)
                _current = null;

            _closingRuleId = null;
            HideOverlay();
            return false;
        }

        if (DateTimeOffset.Now >= _closingUntil)
        {
            _closingRuleId = null;
            return false;
        }

        HideOverlay();
        return true;
    }

    private static bool ProcessGone(int pid)
    {
        if (pid <= 0)
            return false;

        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static void CloseProcessWindows(int pid)
    {
        Win32.EnumWindows(
            (hwnd, _) =>
            {
                Win32.GetWindowThreadProcessId(hwnd, out var windowPid);
                if (windowPid != pid)
                    return true;

                Win32.PostMessage(hwnd, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
                return true;
            },
            IntPtr.Zero);
    }

    private void OnRecoveryRequested()
    {
        if (AppState.Instance.Settings.Recovery is null)
        {
            _overlays.ShowError("没有可用的恢复码。");
            return;
        }

        _overlays.ShowRecoveryInput();
    }

    private void OnRecoverySubmitted(string code)
    {
        if (UnlockService.VerifyRecovery(code, out var error))
            _overlays.ShowResetNewPin();
        else
            _overlays.ShowRecoveryError(error);
    }

    private void OnResetAnswerSubmitted(string answer)
    {
        if (UnlockService.VerifyAnswer(answer, out var error))
            _overlays.ShowResetNewPin();
        else
            _overlays.ShowResetError(error);
    }

    private void OnResetPinSubmitted(string first, string second)
    {
        if (first != second)
        {
            _overlays.ShowResetError("两次输入不一致。");
            return;
        }

        var rule = _lockedRule;
        UnlockService.ResetPin(rule, first);

        if (rule is not null)
        {
            PinGuard.For("rule:" + rule.Id).Reset();
            BeginUnlocked(rule);
        }

        Log.Info("PIN 已重置");
        HideOverlay();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _watcher.Dispose();
        _tick.Stop();
        _overlays.Dispose();
    }
}
