using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace TongQue.Core;

public static class WindowSizing
{
    /// <summary>AppWindow.Resize 收物理像素，这里按 DPI 把逻辑尺寸换算过去。</summary>
    public static void ResizeLogical(Window window, int width, int height)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        var scale = Win32.GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0 || double.IsNaN(scale))
            scale = 1.0;

        window.AppWindow.Resize(new SizeInt32((int)(width * scale), (int)(height * scale)));
    }
}
