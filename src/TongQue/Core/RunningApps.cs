using System.Diagnostics;
using System.Text;

namespace TongQue.Core;

/// <summary>有可见窗口的程序；商店应用带 AUMID（Kind=package）。</summary>
public sealed record RunningApp(string Name, string Path, int Pid, string? Aumid = null)
{
    public string Kind => Aumid is null ? "exe" : "package";
    public string Match => Aumid ?? Path;
    public string Detail => string.IsNullOrEmpty(Path) ? Aumid ?? "" : Path;
}

public static class RunningApps
{
    /// <summary>
    /// 枚举“用户看得见的程序”：既有可见顶层窗口的，也有只剩隐藏窗口的（最小化到托盘的）。
    /// 含 ApplicationFrameHost 托管的商店应用，按匹配键去重。
    /// </summary>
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
                if (string.Equals(fileName, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                {
                    var hosted = ResolveHostedApp(hwnd, pid);
                    if (hosted is not null)
                        Add(found, hosted);
                    return true;
                }

                if (ShellProcesses.IsIgnored(path))
                    return true;

                Add(found, new RunningApp(DisplayNameFor(path), path, (int)pid, ProcessResolver.GetAumid(pid)));
                return true;
            },
            IntPtr.Zero);

        // 托盘/后台程序：窗口被隐藏（最小化到托盘）时也要能选到。
        // 只收“像应用主窗口”的隐藏顶层窗口：有标题、不是工具窗、类名不是输入法/Hook/消息窗，
        // 否则会把输入法组件、console host、crashpad 这类后台窗口全塞进来。
        Win32.EnumWindows(
            (hwnd, _) =>
            {
                if (Win32.IsWindowVisible(hwnd))
                    return true;

                var exStyle = (uint)Win32.GetWindowLong(hwnd, -20 /*GWL_EXSTYLE*/);
                if ((exStyle & 0x00000080) != 0) // WS_EX_TOOLWINDOW
                    return true;

                if (Win32.GetWindowTextLength(hwnd) == 0)
                    return true;

                var className = new StringBuilder(128);
                if (Win32.GetClassName(hwnd, className, className.Capacity) == 0 ||
                    IsHelperWindowClass(className.ToString()))
                    return true;

                Win32.GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == 0)
                    return true;

                var path = GetProcessPath(pid);
                if (string.IsNullOrEmpty(path))
                    return true;

                if (selfPath is not null && string.Equals(path, selfPath, StringComparison.OrdinalIgnoreCase))
                    return true;

                if (ShellProcesses.IsIgnored(path))
                    return true;

                var fileName = System.IO.Path.GetFileName(path);
                if (string.Equals(fileName, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                {
                    var hosted = ResolveHostedApp(hwnd, pid);
                    if (hosted is not null)
                        Add(found, hosted);
                    return true;
                }

                Add(found, new RunningApp(DisplayNameFor(path), path, (int)pid, ProcessResolver.GetAumid(pid)));
                return true;
            },
            IntPtr.Zero);

        return found.Values
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>输入法、Hook、消息窗等“不是应用主窗口”的类名。</summary>
    private static bool IsHelperWindowClass(string name)
    {
        if (name.Length == 0)
            return true;

        if (name.Contains("IME", StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var prefix in HelperClassPrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return HelperClasses.Contains(name);
    }

    private static readonly string[] HelperClassPrefixes =
    {
        "GDI+ Hook", "RealtekAudio", "crashpad", "SynTPEnh", "sg_ichat", "ATL:", ".NET-BroadcastEventWindow",
    };

    private static readonly HashSet<string> HelperClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "MSCTFIME UI", "OleDdeWndClass", "COMTASKSWINDOWCLASS", "RECORDER_NOTIFY_WND",
        "PseudoConsoleWindow", "ConsoleWindowClass", "WorkerW", "DWM", "SoPY_Hint", "Sogou_TSF_UI",
        "Chrome_WidgetWin_0", "Base_PowerMessageWindow", "tooltips_class32", "CicLoaderWndClass",
        "PushNotificationsPowerManagerWindow", "Windows.UI.Core.CoreWindow", "TopLevelWindowForOverflowXamlIsland",
    };

    private static RunningApp? ResolveHostedApp(IntPtr hostWindow, uint hostPid)
    {
        RunningApp? result = null;
        Win32.EnumChildWindows(
            hostWindow,
            (child, _) =>
            {
                Win32.GetWindowThreadProcessId(child, out var pid);
                if (pid == 0 || pid == hostPid || pid == Environment.ProcessId)
                    return true;

                var aumid = ProcessResolver.GetAumid(pid);
                if (aumid is null)
                    return true;

                var path = GetProcessPath(pid) ?? "";
                result = new RunningApp(DisplayNameFor(path), path, (int)pid, aumid);
                return false;
            },
            IntPtr.Zero);

        return result;
    }

    private static void Add(Dictionary<string, RunningApp> found, RunningApp app)
    {
        if (!string.IsNullOrEmpty(app.Match) && !found.ContainsKey(app.Match))
            found[app.Match] = app;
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
        if (string.IsNullOrEmpty(path))
            return "商店应用";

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
