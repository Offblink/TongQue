using System.Runtime.InteropServices;

namespace TongQue.Core;

/// <summary>
/// 托盘右键菜单：自绘的置顶弹层。
///
/// 系统 <c>TrackPopupMenuEx</c> 要求菜单宿主窗口“占着前台”，任何前台变化都会把它取消：
/// 本机实测隐藏的 WinUI 遮罩会被重新激活、shell「隐藏的图标」浮出层关闭也会抢一次前台，
/// 菜单只活 110–160ms（日志 ret=0）。自绘弹层不依赖前台所有权，激活怎么变都不会关，
/// 只有点选、点外面或 Esc 才关闭。
/// </summary>
public sealed class TrayMenu : IDisposable
{
    public readonly record struct Item(int Id, string Text, bool Separator = false, bool Enabled = true)
    {
        public static Item Sep() => new(0, "", Separator: true);
    }

    private const int PollTimer = 1;
    private const int PollIntervalMs = 60;
    // 打开菜单那一下的鼠标/键盘残留要忽略掉（右键抬起后 GetAsyncKeyState 可能还是按下）。
    private const int PollGraceMs = 150;

    private readonly Win32.WndProcDelegate _wndProc;
    private readonly Win32.LowLevelMouseProc _mouseHookProc;
    private IntPtr _mouseHook;
    private IntPtr _hwnd;
    private IntPtr _font;
    private Win32.LOGFONT _menuFont;
    private Item[] _items = Array.Empty<Item>();
    private int[] _top = Array.Empty<int>();
    private int[] _bottom = Array.Empty<int>();
    private int _width;
    private int _height;
    private int _padX = 16;
    private int _padY = 6;
    private int _itemPadY = 6;
    private int _separatorHeight = 9;
    private int _fontHeight = 16;
    private int _hover = -1;
    private long _shownAt;
    private bool _disposed;

    public event Action<int>? Command;

    public bool IsOpen { get; private set; }

    public TrayMenu()
    {
        _wndProc = WndProc;
        _mouseHookProc = OnLowLevelMouse;

        var instance = Win32.GetModuleHandle(null);
        var wc = new Win32.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<Win32.WNDCLASSEX>(),
            style = Win32.CS_DROPSHADOW,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            hCursor = Win32.LoadCursor(IntPtr.Zero, new IntPtr(Win32.IDC_ARROW)),
            lpszClassName = "TongQueMenuWindow",
        };
        Win32.RegisterClassEx(ref wc);

        _hwnd = Win32.CreateWindowEx(
            Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TOPMOST,
            wc.lpszClassName, "铜雀菜单", Win32.WS_POPUP,
            0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
            Log.Error($"菜单窗口创建失败：{Marshal.GetLastWin32Error()}");

        var ncm = new Win32.NONCLIENTMETRICS { cbSize = Marshal.SizeOf<Win32.NONCLIENTMETRICS>() };
        _menuFont = new Win32.LOGFONT { lfHeight = -16, lfFaceName = "Segoe UI" };
        if (Win32.SystemParametersInfoW(Win32.SPI_GETNONCLIENTMETRICS, (uint)ncm.cbSize, ref ncm, 0) != 0 &&
            !string.IsNullOrEmpty(ncm.lfMenuFont.lfFaceName))
        {
            _menuFont = ncm.lfMenuFont;
        }
    }

    public void Show(IReadOnlyList<Item> items)
    {
        if (_hwnd == IntPtr.Zero || _disposed || items.Count == 0)
            return;

        _items = items.ToArray();
        _hover = -1;

        Win32.GetCursorPos(out var cursor);

        // 先挪到光标所在显示器（不可见），才能拿到那块屏的 DPI。
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, cursor.X, cursor.Y, 10, 10,
            Win32.SWP_NOACTIVATE | Win32.SWP_NOREDRAW);
        var dpi = (int)Win32.GetDpiForWindow(_hwnd);
        if (dpi <= 0)
            dpi = 96;

        EnsureFont(dpi);
        Measure();

        var work = WorkArea(cursor);
        var x = cursor.X;
        var y = cursor.Y;
        if (x + _width > work.Right)
            x = work.Right - _width;
        if (y + _height > work.Bottom)
            y -= _height; // 放不下就向上弹
        if (x < work.Left)
            x = work.Left;
        if (y < work.Top)
            y = work.Top;

        IsOpen = true;
        _shownAt = Environment.TickCount64;
        // 清掉打开菜单那次点击留下的“按过”标记，否则第一条轮询会立刻把菜单关掉。
        Win32.GetAsyncKeyState(Win32.VK_LBUTTON);
        Win32.GetAsyncKeyState(Win32.VK_RBUTTON);
        Win32.GetAsyncKeyState(Win32.VK_ESCAPE);

        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, x, y, _width, _height,
            Win32.SWP_SHOWWINDOW | Win32.SWP_NOACTIVATE);
        Win32.InvalidateRect(_hwnd, IntPtr.Zero, true);

        // 抢得到前台就能用键盘；抢不到也只是没有键盘，菜单照样鼠标可点、不会消失。
        Win32.ForceForeground(_hwnd, raiseAndFocus: false);
        Win32.SetFocus(_hwnd);
        Win32.SetTimer(_hwnd, new IntPtr(PollTimer), PollIntervalMs, IntPtr.Zero);

        // 点外面关闭：靠低级鼠标钩子拿“按下”事件。轮询 GetAsyncKeyState 不可靠——
        // WinUI 进程里其它代码也在查鼠标状态，会把“自上次查询以来按过”的低位吃掉。
        if (_mouseHook == IntPtr.Zero)
            _mouseHook = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, _mouseHookProc, Win32.GetModuleHandle(null), 0);

        Log.Info($"托盘菜单：打开 at={x},{y} size={_width}x{_height}");
    }

    public void Hide(string reason = "")
    {
        if (_hwnd == IntPtr.Zero || !IsOpen)
            return;

        IsOpen = false;
        _hover = -1;
        Win32.KillTimer(_hwnd, new IntPtr(PollTimer));
        if (_mouseHook != IntPtr.Zero)
        {
            Win32.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        Win32.ShowWindow(_hwnd, 0 /*SW_HIDE*/);
        Log.Info($"托盘菜单：关闭{(string.IsNullOrEmpty(reason) ? "" : "（" + reason + "）")}");
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        IsOpen = false;
        if (_mouseHook != IntPtr.Zero)
        {
            Win32.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        if (_hwnd != IntPtr.Zero)
        {
            Win32.KillTimer(_hwnd, new IntPtr(PollTimer));
            Win32.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        if (_font != IntPtr.Zero)
        {
            Win32.DeleteObject(_font);
            _font = IntPtr.Zero;
        }
    }

    private void EnsureFont(int dpi)
    {
        if (_font != IntPtr.Zero)
        {
            Win32.DeleteObject(_font);
            _font = IntPtr.Zero;
        }

        var scale = dpi / 96.0;
        var lf = _menuFont;
        lf.lfHeight = (int)Math.Round(lf.lfHeight * scale);
        if (lf.lfHeight == 0)
            lf.lfHeight = -(int)Math.Round(16 * scale);
        _font = Win32.CreateFontIndirectW(ref lf);
        _fontHeight = Math.Abs(lf.lfHeight);
        if (_fontHeight <= 0)
            _fontHeight = (int)Math.Round(16 * scale);

        _padX = (int)Math.Round(18 * scale);
        _padY = (int)Math.Round(6 * scale);
        _itemPadY = (int)Math.Round(6 * scale);
        _separatorHeight = (int)Math.Round(9 * scale);
    }

    private void Measure()
    {
        var widest = 0;
        var hdc = Win32.GetDC(_hwnd);
        var old = Win32.SelectObject(hdc, _font);
        foreach (var item in _items)
        {
            if (item.Separator)
                continue;

            Win32.GetTextExtentPoint32W(hdc, item.Text, item.Text.Length, out var size);
            if (size.cx > widest)
                widest = size.cx;
        }

        Win32.SelectObject(hdc, old);
        Win32.ReleaseDC(_hwnd, hdc);

        var rowHeight = _fontHeight + _itemPadY * 2;
        _top = new int[_items.Length];
        _bottom = new int[_items.Length];

        var y = _padY;
        for (var i = 0; i < _items.Length; i++)
        {
            _top[i] = y;
            y += _items[i].Separator ? _separatorHeight : rowHeight;
            _bottom[i] = y;
        }

        _width = widest + _padX * 2;
        _height = y + _padY;
    }

    private Win32.RECT WorkArea(Win32.POINT cursor)
    {
        var info = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        var monitor = Win32.MonitorFromPoint(cursor, Win32.MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero && Win32.GetMonitorInfo(monitor, ref info))
            return info.Work;

        return new Win32.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case Win32.WM_PAINT:
                Paint(hwnd);
                return IntPtr.Zero;
            case Win32.WM_ERASEBKGND:
                return new IntPtr(1);
            // 点菜单不激活窗口：少一次前台切换，菜单更不容易被别的东西打断。
            case Win32.WM_MOUSEACTIVATE:
                return new IntPtr(3 /*MA_NOACTIVATE*/);
            case Win32.WM_MOUSEMOVE:
                OnMouseMove(lParam);
                return IntPtr.Zero;
            case Win32.WM_LBUTTONUP:
                OnClick(lParam);
                return IntPtr.Zero;
            case Win32.WM_KEYDOWN:
                OnKey((int)wParam.ToInt64());
                return IntPtr.Zero;
            case Win32.WM_TIMER when wParam == new IntPtr(PollTimer):
                Poll();
                return IntPtr.Zero;
            case Win32.WM_MENU_CLOSE:
                Hide("点击外部");
                return IntPtr.Zero;
            case Win32.WM_CLOSE:
                Hide("窗口关闭");
                return IntPtr.Zero;
        }

        return Win32.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void Paint(IntPtr hwnd)
    {
        var ps = new Win32.PAINTSTRUCT { rgbReserved = new byte[32] };
        var hdc = Win32.BeginPaint(hwnd, ref ps);
        try
        {
            Win32.GetClientRect(hwnd, out var client);
            var background = Win32.CreateSolidBrush(Win32.GetSysColor(Win32.COLOR_MENU));
            Win32.FillRect(hdc, ref client, background);
            Win32.DeleteObject(background);

            var oldFont = Win32.SelectObject(hdc, _font);
            Win32.SetBkMode(hdc, Win32.TRANSPARENT);
            var highlight = Win32.CreateSolidBrush(Win32.GetSysColor(Win32.COLOR_HIGHLIGHT));

            for (var i = 0; i < _items.Length; i++)
            {
                var item = _items[i];
                if (item.Separator)
                {
                    var middle = (_top[i] + _bottom[i]) / 2;
                    var line = new Win32.RECT
                    {
                        Left = _padX / 2,
                        Top = middle,
                        Right = _width - _padX / 2,
                        Bottom = middle + 1,
                    };
                    var brush = Win32.CreateSolidBrush(Win32.GetSysColor(Win32.COLOR_WINDOWFRAME));
                    Win32.FillRect(hdc, ref line, brush);
                    Win32.DeleteObject(brush);
                    continue;
                }

                var row = new Win32.RECT { Left = 0, Top = _top[i], Right = _width, Bottom = _bottom[i] };
                var hot = i == _hover && item.Enabled;
                if (hot)
                {
                    Win32.FillRect(hdc, ref row, highlight);
                    Win32.SetTextColor(hdc, Win32.GetSysColor(Win32.COLOR_HIGHLIGHTTEXT));
                }
                else
                {
                    Win32.SetTextColor(hdc, Win32.GetSysColor(
                        item.Enabled ? Win32.COLOR_MENUTEXT : Win32.COLOR_GRAYTEXT));
                }

                var text = new Win32.RECT
                {
                    Left = _padX,
                    Top = row.Top,
                    Right = _width - _padX,
                    Bottom = row.Bottom,
                };
                Win32.DrawTextW(hdc, item.Text, item.Text.Length, ref text,
                    Win32.DT_LEFT | Win32.DT_SINGLELINE | Win32.DT_VCENTER | Win32.DT_NOPREFIX);
            }

            Win32.DeleteObject(highlight);
            Win32.SelectObject(hdc, oldFont);

            var frame = Win32.CreateSolidBrush(Win32.GetSysColor(Win32.COLOR_WINDOWFRAME));
            Win32.FrameRect(hdc, ref client, frame);
            Win32.DeleteObject(frame);
        }
        finally
        {
            Win32.EndPaint(hwnd, ref ps);
        }
    }

    private void OnMouseMove(IntPtr lParam)
    {
        var index = HitTest(lParam);
        if (index == _hover)
            return;

        _hover = index;
        Win32.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private void OnClick(IntPtr lParam)
    {
        var index = HitTest(lParam);
        if (index < 0)
            return;

        var item = _items[index];
        if (item.Separator || !item.Enabled)
            return;

        Hide("选中");
        Command?.Invoke(item.Id);
    }

    private int HitTest(IntPtr lParam)
    {
        var value = lParam.ToInt64();
        var x = (short)(value & 0xFFFF);
        var y = (short)((value >> 16) & 0xFFFF);

        if (x < 0 || x >= _width || y < 0 || y >= _height)
            return -1;

        for (var i = 0; i < _items.Length; i++)
        {
            if (_items[i].Separator)
                continue;
            if (y >= _top[i] && y < _bottom[i])
                return i;
        }

        return -1;
    }

    private void OnKey(int key)
    {
        switch (key)
        {
            case Win32.VK_ESCAPE:
                Hide("Esc");
                return;
            case Win32.VK_UP:
                MoveHover(-1);
                return;
            case Win32.VK_DOWN:
                MoveHover(+1);
                return;
            case Win32.VK_RETURN:
                if (_hover >= 0 && _items[_hover].Enabled)
                {
                    var id = _items[_hover].Id;
                    Hide("回车");
                    Command?.Invoke(id);
                }

                return;
        }
    }

    private void MoveHover(int step)
    {
        if (_items.Length == 0)
            return;

        var index = _hover;
        for (var guard = 0; guard < _items.Length; guard++)
        {
            index += step;
            if (index < 0)
                index = _items.Length - 1;
            if (index >= _items.Length)
                index = 0;
            if (!_items[index].Separator && _items[index].Enabled)
                break;
        }

        _hover = index;
        Win32.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private IntPtr OnLowLevelMouse(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 &&
            (wParam == new IntPtr(Win32.WM_LBUTTONDOWN) || wParam == new IntPtr(Win32.WM_RBUTTONDOWN)))
        {
            var info = Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam);
            Win32.GetWindowRect(_hwnd, out var rect);
            var inside = info.pt.X >= rect.Left && info.pt.X < rect.Right &&
                         info.pt.Y >= rect.Top && info.pt.Y < rect.Bottom;
            // 钩子里不能直接 Hide（还在回调栈上），投递回窗口消息队列。
            if (!inside)
                Win32.PostMessage(_hwnd, Win32.WM_MENU_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        return Win32.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void Poll()
    {
        if (!IsOpen)
            return;

        if (Environment.TickCount64 - _shownAt < PollGraceMs)
            return;

        // 低位 = “自上次查询以来按过”。只看 0x8000（当前按住）会漏掉快速点按。
        if ((Win32.GetAsyncKeyState(Win32.VK_ESCAPE) & 0x0001) != 0)
            Hide("Esc");
    }

}
