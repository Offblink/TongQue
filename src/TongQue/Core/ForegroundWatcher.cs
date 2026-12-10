using Microsoft.UI.Dispatching;

namespace TongQue.Core;

/// <summary>前台变化监听：EVENT_SYSTEM_FOREGROUND + 500ms 轮询兜底。回调只投递。</summary>
public sealed class ForegroundWatcher : IDisposable
{
    private readonly DispatcherQueue _queue;
    private readonly DispatcherQueueTimer _poll;
    private readonly Win32.WinEventDelegate _callback;
    private IntPtr _hook;
    private IntPtr _last;
    private bool _disposed;

    public event Action<IntPtr>? ForegroundChanged;

    public ForegroundWatcher(DispatcherQueue queue)
    {
        _queue = queue;
        _callback = OnWinEvent;
        _poll = queue.CreateTimer();
        _poll.Interval = TimeSpan.FromMilliseconds(500);
        _poll.Tick += (_, _) => Poll();
    }

    public void Start()
    {
        _hook = Win32.SetWinEventHook(
            Win32.EVENT_SYSTEM_FOREGROUND,
            Win32.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _callback,
            0,
            0,
            // 不加 SKIPOWNPROCESS：铜雀自己的设置窗口/对话框也必须能看到，
            // 否则遮罩开着时打开设置，键盘永远抢不回来。自己的遮罩由 LockController 识别并忽略。
            Win32.WINEVENT_OUTOFCONTEXT);

        if (_hook == IntPtr.Zero)
            Log.Error("SetWinEventHook 失败，仅使用轮询。");

        _poll.Start();
        Poll();
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (eventType != Win32.EVENT_SYSTEM_FOREGROUND || hwnd == IntPtr.Zero)
            return;

        var captured = hwnd;
        _queue.TryEnqueue(() => Raise(captured));
    }

    private void Poll()
    {
        var hwnd = Win32.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return;

        // 本进程的窗口也要上报（设置窗/遮罩切换），由 LockController 决定是忽略遮罩还是让路。
        Raise(hwnd);
    }

    private void Raise(IntPtr hwnd)
    {
        if (hwnd == _last)
            return;

        _last = hwnd;
        ForegroundChanged?.Invoke(hwnd);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _poll.Stop();
        if (_hook != IntPtr.Zero)
        {
            Win32.UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
