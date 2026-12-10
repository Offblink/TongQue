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
    private readonly TrayMenu _menu = new();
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
        _menu.Command += id =>
        {
            Log.Info($"托盘命令：{id}");
            Command?.Invoke(id);
        };

        var instance = Win32.GetModuleHandle(null);
        var wndClass = new Win32.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<Win32.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            lpszClassName = "TongQueTrayWindow",
        };

        Win32.RegisterClassEx(ref wndClass);
        // 用一个“屏幕外 1×1、可见但不抢焦点”的工具窗口做托盘宿主（经典 NotifyIcon 做法）。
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
        _menu.Dispose();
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
            if (mouseMessage is not 0x0200 /*WM_MOUSEMOVE*/)
                Log.Info($"托盘消息 code=0x{mouseMessage:X}");

            if (mouseMessage is WM_RBUTTONUP or WM_CONTEXTMENU)
                ToggleMenu();
            else if (mouseMessage is WM_LBUTTONUP or NIN_SELECT or NIN_KEYSELECT)
            {
                // 左键：菜单开着就收起，否则打开设置。
                if (_menu.IsOpen)
                    _menu.Hide("左键托盘");
                else
                    Command?.Invoke(1);
            }
            return IntPtr.Zero;
        }

        return Win32.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ToggleMenu()
    {
        if (_disposed)
            return;

        if (_menu.IsOpen)
        {
            _menu.Hide("再次右键");
            return;
        }

        _menu.Show(new[]
        {
            new TrayMenu.Item(1, "打开设置"),
            TrayMenu.Item.Sep(),
            new TrayMenu.Item(2, "暂停 15 分钟"),
            new TrayMenu.Item(3, "暂停 1 小时"),
            new TrayMenu.Item(4, "暂停直到重启"),
            new TrayMenu.Item(5, "立即恢复", Enabled: IsPaused),
            TrayMenu.Item.Sep(),
            new TrayMenu.Item(6, "退出"),
        });
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max];
}
