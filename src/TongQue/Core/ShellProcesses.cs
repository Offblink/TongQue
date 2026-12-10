using System.Diagnostics;

namespace TongQue.Core;

/// <summary>系统外壳进程：命中这些进程时按“无前台目标”处理，永不锁定。</summary>
public static class ShellProcesses
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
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
        // 系统/后台宿主：没有“用户可见的窗口”，也不该被锁。
        "conhost.exe",
        "taskhostw.exe",
        "svchost.exe",
        "RuntimeBroker.exe",
        "dllhost.exe",
        "ctfmon.exe",
    };

    public static bool IsIgnored(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName))
            return true;

        var name = pathOrName.Contains('\\') || pathOrName.Contains('/')
            ? Path.GetFileName(pathOrName)
            : pathOrName;

        return Names.Contains(name);
    }
}
