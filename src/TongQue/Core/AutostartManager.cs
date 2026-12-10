using System.Diagnostics;
using System.Security.Principal;
using System.Text;

namespace TongQue.Core;

/// <summary>计划任务自启：登录后延迟 10 秒、最高权限。创建/删除任务需要管理员。</summary>
public static class AutostartManager
{
    public const string TaskName = "TongQue";

    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsInstalled() => RunSchtasks($"/Query /TN {TaskName}", out _) == 0;

    public static bool TryInstall(out string error)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            error = "无法确定当前 exe 路径。";
            return false;
        }

        var xmlPath = Path.Combine(Path.GetTempPath(), $"TongQue-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(xmlPath, BuildXml(exe), Encoding.Unicode);
            var code = RunSchtasks($"/Create /TN {TaskName} /XML \"{xmlPath}\" /F", out var output);
            error = code == 0 ? "" : string.IsNullOrWhiteSpace(output) ? $"schtasks 退出码 {code}" : output.Trim();
            return code == 0;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            try
            {
                File.Delete(xmlPath);
            }
            catch
            {
                // 忽略临时文件清理失败。
            }
        }
    }

    public static bool TryRemove(out string error)
    {
        var code = RunSchtasks($"/Delete /TN {TaskName} /F", out var output);
        error = code == 0 ? "" : string.IsNullOrWhiteSpace(output) ? $"schtasks 退出码 {code}" : output.Trim();
        return code == 0;
    }

    /// <summary>用 UAC 拉起自身执行 --install-autostart / --remove-autostart。</summary>
    public static bool RequestElevated(bool install, out string error)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
            {
                error = "无法确定当前 exe 路径。";
                return false;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = install ? "--install-autostart" : "--remove-autostart",
                UseShellExecute = true,
                Verb = "runas",
            });

            error = "";
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "已取消管理员确认。";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static string BuildXml(string exePath)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.Name;
        var escapedExe = System.Security.SecurityElement.Escape(exePath) ?? exePath;
        var escapedUser = System.Security.SecurityElement.Escape(user) ?? user;

        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>铜雀：登录后启动应用锁</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{escapedUser}</UserId>
      <Delay>PT10S</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>{escapedUser}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{escapedExe}</Command>
      <Arguments>--silent</Arguments>
    </Exec>
  </Actions>
</Task>
""";
    }

    private static Encoding ConsoleEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch
        {
            return Encoding.UTF8;
        }
    }

    private static int RunSchtasks(string arguments, out string output)
    {
        try
        {
            var encoding = ConsoleEncoding();
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = encoding,
                    StandardErrorEncoding = encoding,
                },
            };

            process.Start();
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(15000);
            output = (stdout + Environment.NewLine + stderr).Trim();
            return process.HasExited ? process.ExitCode : -1;
        }
        catch (Exception ex)
        {
            output = ex.Message;
            return -1;
        }
    }
}
