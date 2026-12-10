using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace TongQue.Core;

/// <summary>前台 → 规则 → 遮罩 → 解锁/宽限/暂停 的编排。</summary>
public sealed class LockController : IDisposable
{
    private readonly ForegroundWatcher _watcher;
    private readonly OverlayManager _overlays = new();
    private readonly RuleEngine _engine = new();
    private readonly DispatcherQueueTimer _tick;

    private ForegroundInfo? _current;
    private bool _forcedTarget;
    private string? _closingRuleId;
    private DateTimeOffset _closingUntil;
    private int _closingPid;
    private Rule? _lockedRule;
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
            HideOverlay();
            return;
        }

        if (ClosingActive())
            return;

        if (_current is null)
        {
            HideOverlay();
            return;
        }

        var rule = _engine.Match(_current, AppState.Instance.Settings.Rules);
        if (rule is null)
        {
            HideOverlay();
            return;
        }

        if (_engine.InGrace(rule.Id, DateTimeOffset.Now))
        {
            // 宽限计的是「离开被锁程序」的时长，不是「解锁后」的时长。
            // 它仍在（或持续回到）前台就顺延，否则一直待在微信这类长会话程序里，
            // 会在解锁 N 秒后被重新盖住。
            if (!_overlays.IsVisible)
                _engine.GrantGrace(rule.Id, AppState.Instance.Settings.GraceSeconds);

            HideOverlay();
            return;
        }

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

        var info = ProcessResolver.Resolve(hwnd);
        if (info is null)
        {
            _current = null;
            HideOverlay();
            return;
        }

        _current = info;
        Refresh();
    }

    private void ShowOverlay(Rule rule)
    {
        if (_lockedRule?.Id == rule.Id && _overlays.IsVisible)
            return;

        _lockedRule = rule;
        _overlays.Show(rule, AppState.Instance.Settings.Recovery is not null, _current?.Hwnd ?? IntPtr.Zero);
        Log.Info($"锁定：{rule.Name}（{rule.Kind}）");
    }

    private void HideOverlay()
    {
        if (_overlays.IsVisible)
            _overlays.Hide();

        _lockedRule = null;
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

        _engine.GrantGrace(rule.Id, AppState.Instance.Settings.GraceSeconds);
        HideOverlay();
        Log.Info($"解锁：{rule.Name}");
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
        var info = _current;
        if (rule is null || info is null)
            return;

        // 给目标进程的所有顶层窗口发 WM_CLOSE（不是强杀，允许应用弹保存框）。
        if (info.Pid > 0)
            CloseProcessWindows(info.Pid);

        _closingRuleId = rule.Id;
        _closingPid = info.Pid;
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
            _engine.GrantGrace(rule.Id, AppState.Instance.Settings.GraceSeconds);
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
