using System.Diagnostics;
using System.Text;

namespace TongQue.Core;

public sealed record RunningApp(string Name, string Path, int Pid);

public static class RunningApps
{
    private static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe",
        "ShellExperienceHost.exe",
        "StartMenuExperienceHost.exe",
        "SearchHost.exe",
        "LockApp.exe",
        "LogonUI.exe",
        "TextInputHost.exe",
        "dwm.exe",
        "ApplicationFrameHost.exe",
    };

    /// <summary>枚举有可见顶层窗口的进程，按 exe 路径去重。</summary>
    public static List<RunningApp> List()
    {
        var found = new Dictionary<string, RunningApp>(StringComparer.OrdinalIgnoreCase);
        var selfPath = Environment.ProcessPath;

        Win32.EnumWindows(
            (hwnd, _) =>
            {
                if (!Win32.IsWindowVisible(hwnd) || Win32.GetWindowTextLength(hwnd) == 0)
                    return true;

                Win32.GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == 0)
                    return true;

                var path = GetProcessPath(pid);
                if (string.IsNullOrEmpty(path))
                    return true;

                if (selfPath is not null && string.Equals(path, selfPath, StringComparison.OrdinalIgnoreCase))
                    return true;

                var fileName = System.IO.Path.GetFileName(path);
                if (ShellProcesses.Contains(fileName))
                    return true;

                if (found.ContainsKey(path))
                    return true;

                found[path] = new RunningApp(DisplayNameFor(path), path, (int)pid);
                return true;
            },
            IntPtr.Zero);

        return found.Values
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static string? GetProcessPath(uint pid)
    {
        var handle = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
            return null;

        try
        {
            var buffer = new StringBuilder(1024);
            var size = (uint)buffer.Capacity;
            return Win32.QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString() : null;
        }
        finally
        {
            Win32.CloseHandle(handle);
        }
    }

    public static string DisplayNameFor(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (!string.IsNullOrWhiteSpace(info.FileDescription))
                return info.FileDescription!;
        }
        catch
        {
            // 忽略版本信息读取失败。
        }

        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        return string.IsNullOrWhiteSpace(name) ? path : name;
    }
}
