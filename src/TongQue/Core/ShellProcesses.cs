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
