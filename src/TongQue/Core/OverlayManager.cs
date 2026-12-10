using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Windows.Graphics;

namespace TongQue.Core;

/// <summary>每个显示器一层遮罩；主屏可输入，副屏只显示。显示期间每秒重申置顶。</summary>
public sealed class OverlayManager : IDisposable
{
    private sealed class Entry
    {
        public IntPtr MonitorHandle;
        public Win32.RECT Rect;
        public bool IsPrimaryMonitor;
        public Views.OverlayWindow Window = null!;
    }

    private readonly List<Entry> _entries = new();
    private readonly DispatcherQueueTimer _topmost;
    private bool _disposed;

    public bool IsVisible { get; private set; }
    public Views.OverlayWindow? Primary { get; private set; }

    /// <summary>该前台窗口是不是某块遮罩（用来区分「遮罩自己」与铜雀的设置/对话框）。</summary>
    public bool IsOverlayWindow(IntPtr hwnd)
    {
        foreach (var entry in _entries)
        {
            if (WinRT.Interop.WindowNative.GetWindowHandle(entry.Window) == hwnd)
                return true;
        }

        return false;
    }

    public event Action<string>? PinSubmitted;
    public event Action? ForgotRequested;
    public event Action<string>? ResetAnswerSubmitted;
    public event Action<string, string>? ResetPinSubmitted;
    public event Action? ResetCancelled;
    public event Action? RecoveryRequested;
    public event Action<string>? RecoverySubmitted;
    public event Action? ExitRequested;

    public OverlayManager()
    {
        _topmost = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _topmost.Interval = TimeSpan.FromSeconds(1);
        _topmost.Tick += (_, _) => ReassertTopmost();
    }

    public void Prepare()
    {
        EnsureWindows(EnumerateMonitors());
    }

    public void RefreshDisplays()
    {
        if (IsVisible)
            EnsureWindows(EnumerateMonitors());
    }

    public void Show(Rule rule, bool hasRecovery, IntPtr targetHwnd)
    {
        var monitors = EnumerateMonitors();
        if (monitors.Count == 0)
            return;

        EnsureWindows(monitors);
        var targetMonitor = targetHwnd != IntPtr.Zero
            ? Win32.MonitorFromWindow(targetHwnd, Win32.MONITOR_DEFAULTTONEAREST)
            : IntPtr.Zero;

        Primary = null;

        var index = 0;
        foreach (var entry in _entries)
        {
            entry.Window.Configure(rule.Name, hasRecovery);
            var isPrimary = targetMonitor != IntPtr.Zero
                ? entry.MonitorHandle == targetMonitor
                : entry.IsPrimaryMonitor;

            ShowWindow(entry, isPrimary, index++);
            if (isPrimary)
                Primary = entry.Window;
        }

        if (Primary is null && _entries.Count > 0)
            Primary = _entries[0].Window;

        IsVisible = true;
        _topmost.Start();
    }

    public void Hide()
    {
        foreach (var entry in _entries)
            entry.Window.AppWindow.Hide();

        IsVisible = false;
        Primary = null;
        _topmost.Stop();
    }

    /// <summary>
    /// 让路给铜雀自己的窗口：先隐藏再销毁全部遮罩窗口。
    /// 只隐藏不够——WinUI 会在约 100ms 后把隐藏的遮罩重新激活、把前台从设置窗抢走。
    /// 下一次 Show() 会按显示器重新创建。
    /// </summary>
    public void Destroy()
    {
        Hide();
        CloseWindows();
    }

    public void ShowError(string message)
    {
        foreach (var entry in _entries)
            entry.Window.ShowError(message);
    }

    public void ShowRecoveryInput()
    {
        foreach (var entry in _entries)
            entry.Window.ShowRecoveryInput();
    }

    public void ShowRecoveryError(string message)
    {
        foreach (var entry in _entries)
            entry.Window.ShowRecoveryError(message);
    }

    public void ShowResetQuestion(string question)
    {
        foreach (var entry in _entries)
            entry.Window.ShowResetQuestion(question);
    }

    public void ShowResetNewPin()
    {
        foreach (var entry in _entries)
            entry.Window.ShowResetNewPin();
    }

    public void ShowResetError(string message)
    {
        foreach (var entry in _entries)
            entry.Window.ShowResetError(message);
    }

    public void BackToPin()
    {
        foreach (var entry in _entries)
            entry.Window.BackToPin();
    }

    /// <summary>遮罩可见时保持前台与输入焦点（系统可能拒绝一次前台抢占）。</summary>
    public void ReassertFocus()
    {
        if (!IsVisible || Primary is null)
            return;

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(Primary);
        if (Win32.GetForegroundWindow() == hwnd)
            return;

        // 只有真的被抢走时才重抢；每秒无条件 FocusPin 会把重置页输入框的焦点也抢走。
        Win32.ForceForeground(hwnd);
        Primary.FocusPin();
    }

    public void ReassertTopmost()
    {
        foreach (var entry in _entries)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(entry.Window);
            Win32.SetWindowPos(
                hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }
    }

    private void ShowWindow(Entry entry, bool isPrimary, int index)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(entry.Window);
        if (App.SmokeMode)
        {
            // 离屏 + 不激活：测试时不覆盖用户桌面。
            Win32.MoveWindow(hwnd, -20000 - index * 40, -20000, 800, 600, false);
            Win32.ShowWindow(hwnd, 4);

            if (isPrimary && App.SmokeActivate)
            {
                Win32.ForceForeground(hwnd);
                entry.Window.FocusPin();
            }

            return;
        }

        if (isPrimary)
        {
            entry.Window.AppWindow.MoveAndResize(ToRect(entry.Rect));
            entry.Window.AppWindow.Show();
            entry.Window.Activate();
            Win32.ForceForeground(hwnd);
            entry.Window.FocusPin();

            // 前台锁可能让第一次抢占失败；短暂内重试几次。
            var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(180);
            var tries = 0;
            timer.Tick += (_, _) =>
            {
                if (!IsVisible || Primary is null)
                {
                    timer.Stop();
                    return;
                }

                if (Win32.GetForegroundWindow() != hwnd)
                    Win32.ForceForeground(hwnd);

                Primary.FocusPin();
                if (++tries >= 4)
                    timer.Stop();
            };
            timer.Start();
            return;
        }

        entry.Window.AppWindow.MoveAndResize(ToRect(entry.Rect));
        Win32.ShowWindow(hwnd, 4);
    }

    private void EnsureWindows(List<MonitorData> monitors)
    {
        var same = _entries.Count == monitors.Count;
        if (same)
        {
            for (var i = 0; i < monitors.Count; i++)
            {
                if (_entries[i].MonitorHandle != monitors[i].Handle ||
                    !SameRect(_entries[i].Rect, monitors[i].Rect))
                {
                    same = false;
                    break;
                }
            }
        }

        if (same)
            return;

        CloseWindows();
        foreach (var monitor in monitors)
        {
            var window = new Views.OverlayWindow();
            window.PinSubmitted += pin => PinSubmitted?.Invoke(pin);
            window.ForgotRequested += () => ForgotRequested?.Invoke();
            window.ResetAnswerSubmitted += answer => ResetAnswerSubmitted?.Invoke(answer);
            window.ResetPinSubmitted += (first, second) => ResetPinSubmitted?.Invoke(first, second);
            window.ResetCancelled += () => ResetCancelled?.Invoke();
            window.RecoveryRequested += () => RecoveryRequested?.Invoke();
            window.RecoverySubmitted += code => RecoverySubmitted?.Invoke(code);
            window.ExitRequested += () => ExitRequested?.Invoke();

            _entries.Add(new Entry
            {
                MonitorHandle = monitor.Handle,
                Rect = monitor.Rect,
                IsPrimaryMonitor = monitor.IsPrimary,
                Window = window,
            });
        }
    }

    private void CloseWindows()
    {
        foreach (var entry in _entries)
        {
            entry.Window.AllowClose = true;
            entry.Window.Close();
        }

        _entries.Clear();
        Primary = null;
    }

    private static RectInt32 ToRect(Win32.RECT rect) =>
        new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);

    private static bool SameRect(Win32.RECT a, Win32.RECT b) =>
        a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    private sealed record MonitorData(IntPtr Handle, Win32.RECT Rect, bool IsPrimary);

    private static List<MonitorData> EnumerateMonitors()
    {
        var result = new List<MonitorData>();
        Win32.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (monitor, _, _, _) =>
            {
                var info = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
                if (Win32.GetMonitorInfo(monitor, ref info))
                {
                    result.Add(new MonitorData(
                        monitor,
                        info.Monitor,
                        (info.Flags & Win32.MONITORINFOF_PRIMARY) != 0));
                }

                return true;
            },
            IntPtr.Zero);

        return result;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _topmost.Stop();
        CloseWindows();
    }
}
