using System.Runtime.InteropServices;

namespace TongQue.Core;

/// <summary>Win32 Shell_NotifyIcon 托盘，不引第三方包。</summary>
public sealed class TrayIcon : IDisposable
{
    private const int Uid = 1;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;
    private const int NIN_SELECT = 0x0400;
    private const int NIN_KEYSELECT = 0x0401;

    private readonly Win32.WndProcDelegate _wndProc;
    private readonly uint _taskbarCreated;
    private IntPtr _hwnd;
    private IntPtr _icon;
    private bool _added;
    private bool _disposed;

    public event Action<int>? Command;

    public bool IsPaused { get; set; }

    public TrayIcon()
    {
        _wndProc = WndProc;

        var instance = Win32.GetModuleHandle(null);
        var wndClass = new Win32.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<Win32.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            lpszClassName = "TongQueTrayWindow",
        };

        Win32.RegisterClassEx(ref wndClass);
        // message-only 窗口无法成为前台，TrackPopupMenuEx 会立刻取消；
        // 用一个“屏幕外 1×1、可见但不抢焦点”的工具窗口做宿主（经典 NotifyIcon 做法）。
        const uint WS_EX_TOOLWINDOW = 0x80;
        _hwnd = Win32.CreateWindowEx(
            WS_EX_TOOLWINDOW, wndClass.lpszClassName, "铜雀", 0,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);

        if (_hwnd != IntPtr.Zero)
        {
            Win32.MoveWindow(_hwnd, -32000, -32000, 1, 1, false);
            Win32.ShowWindow(_hwnd, 4); // SW_SHOWNOACTIVATE
        }

        if (_hwnd == IntPtr.Zero)
        {
            Log.Error($"托盘窗口创建失败：{Marshal.GetLastWin32Error()}");
            return;
        }

        _taskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");
        _icon = LoadAppIcon();
        AddIcon();
    }

    private void AddIcon()
    {
        var data = CreateData();
        _added = Win32.Shell_NotifyIcon(Win32.NIM_ADD, ref data);
        Log.Info($"托盘图标已添加 hwnd=0x{_hwnd.ToInt64():X} added={_added}");
    }

    public void SetTooltip(string text)
    {
        if (!_added)
            return;

        var data = CreateData();
        data.uFlags = Win32.NIF_TIP;
        data.szTip = Truncate(text, 127);
        Win32.Shell_NotifyIcon(Win32.NIM_MODIFY, ref data);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_added)
        {
            var data = CreateData();
            Win32.Shell_NotifyIcon(Win32.NIM_DELETE, ref data);
            _added = false;
        }

        if (_hwnd != IntPtr.Zero)
        {
            Win32.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        if (_icon != IntPtr.Zero)
        {
            Win32.DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }
    }

    private Win32.NOTIFYICONDATA CreateData() => new()
    {
        cbSize = Marshal.SizeOf<Win32.NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = Uid,
        uFlags = Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP,
        uCallbackMessage = Win32.WM_TRAY,
        hIcon = _icon,
        szTip = Truncate(IsPaused ? "铜雀 · 已暂停" : "铜雀 · 待命", 127),
    };

    private static IntPtr LoadAppIcon()
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(path))
        {
            var icon = Win32.LoadImage(IntPtr.Zero, path, 1 /*IMAGE_ICON*/, 16, 16, 0x10 /*LR_LOADFROMFILE*/);
            if (icon != IntPtr.Zero)
                return icon;
        }

        return Win32.LoadIcon(IntPtr.Zero, Win32.IDI_APPLICATION);
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_taskbarCreated != 0 && msg == _taskbarCreated)
        {
            // Explorer 重启后图标会丢，需要重新挂上。
            AddIcon();
            return IntPtr.Zero;
        }

        if (msg == Win32.WM_TRAY)
        {
            var mouseMessage = (int)(lParam.ToInt64() & 0xFFFF);
            Log.Info($"托盘消息 code=0x{mouseMessage:X}");

            if (mouseMessage is WM_RBUTTONUP or WM_CONTEXTMENU)
                ShowMenu();
            else if (mouseMessage is WM_LBUTTONUP or NIN_SELECT or NIN_KEYSELECT)
                Command?.Invoke(1);
            return IntPtr.Zero;
        }

        return Win32.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = Win32.CreatePopupMenu();
        try
        {
            Win32.AppendMenu(menu, Win32.MF_STRING, new IntPtr(1), "打开设置");
            Win32.AppendMenu(menu, Win32.MF_SEPARATOR, IntPtr.Zero, "");
            Win32.AppendMenu(menu, Win32.MF_STRING, new IntPtr(2), "暂停 15 分钟");
            Win32.AppendMenu(menu, Win32.MF_STRING, new IntPtr(3), "暂停 1 小时");
            Win32.AppendMenu(menu, Win32.MF_STRING, new IntPtr(4), "暂停直到重启");
            Win32.AppendMenu(menu, IsPaused ? Win32.MF_STRING : Win32.MF_STRING | Win32.MF_GRAYED, new IntPtr(5), "立即恢复");
            Win32.AppendMenu(menu, Win32.MF_SEPARATOR, IntPtr.Zero, "");
            Win32.AppendMenu(menu, Win32.MF_STRING, new IntPtr(6), "退出");

            Win32.GetCursorPos(out var point);
            Win32.ForceForeground(_hwnd);
            // 经典先例：抢前台后先投一个 WM_NULL，再弹菜单，否则菜单会被立刻取消。
            Win32.PostMessage(_hwnd, Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero);
            var command = Win32.TrackPopupMenuEx(
                menu,
                Win32.TPM_RETURNCMD | Win32.TPM_RIGHTBUTTON,
                point.X, point.Y, _hwnd, IntPtr.Zero);

            if (command > 0)
            {
                Log.Info($"托盘命令：{command}");
                Command?.Invoke(command);
            }
        }
        finally
        {
            Win32.DestroyMenu(menu);
        }
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max];
}
