using System.Collections.Concurrent;
using System.Text;

namespace TongQue.Core;

/// <summary>前台窗口的持有者：exe 路径或商店应用 AUMID。</summary>
public sealed record ForegroundInfo(IntPtr Hwnd, int Pid, string? Path, string? Name, string? Aumid);

/// <summary>hwnd → pid → 路径 / AUMID；ApplicationFrameHost 会解析到托管的真实应用。</summary>
public static class ProcessResolver
{
    private const string ApplicationFrameHost = "ApplicationFrameHost.exe";
    private static readonly ConcurrentDictionary<IntPtr, (DateTimeOffset At, ForegroundInfo? Info)> Cache = new();
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(2);

    public static ForegroundInfo? Resolve(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return null;

        if (Cache.TryGetValue(hwnd, out var cached) && DateTimeOffset.Now - cached.At < CacheTtl)
            return cached.Info;

        var info = ResolveCore(hwnd);
        if (Cache.Count > 256)
            Cache.Clear();

        Cache[hwnd] = (DateTimeOffset.Now, info);
        return info;
    }

    private static ForegroundInfo? ResolveCore(IntPtr hwnd)
    {
        Win32.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == Environment.ProcessId)
            return null;

        var path = RunningApps.GetProcessPath(pid);
        var name = path is null ? null : Path.GetFileName(path);

        if (string.Equals(name, ApplicationFrameHost, StringComparison.OrdinalIgnoreCase))
        {
            ForegroundInfo? hosted = null;
            Win32.EnumChildWindows(
                hwnd,
                (child, _) =>
                {
                    Win32.GetWindowThreadProcessId(child, out var childPid);
                    if (childPid == 0 || childPid == pid || childPid == Environment.ProcessId)
                        return true;

                    var childPath = RunningApps.GetProcessPath(childPid);
                    var aumid = GetAumid(childPid);
                    if (aumid is null && childPath is null)
                        return true;

                    hosted = new ForegroundInfo(
                        child,
                        (int)childPid,
                        childPath,
                        childPath is null ? null : Path.GetFileName(childPath),
                        aumid);
                    return false;
                },
                IntPtr.Zero);

            if (hosted is not null)
                return IsIgnored(hosted) ? null : hosted;
        }

        var info = new ForegroundInfo(hwnd, (int)pid, path, name, path is null ? null : GetAumid(pid));
        return IsIgnored(info) ? null : info;
    }

    private static bool IsIgnored(ForegroundInfo info) =>
        ShellProcesses.IsIgnored(info.Path) && info.Aumid is null;

    public static string? GetAumid(uint pid)
    {
        var handle = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
            return null;

        try
        {
            var buffer = new StringBuilder(256);
            var length = (uint)buffer.Capacity;
            var hr = Win32.GetApplicationUserModelId(handle, ref length, buffer);
            return hr == 0 && length > 0 ? buffer.ToString() : null;
        }
        finally
        {
            Win32.CloseHandle(handle);
        }
    }

    public static string? GetProcessPath(uint pid) => RunningApps.GetProcessPath(pid);

    internal static void ClearCache() => Cache.Clear();
}
