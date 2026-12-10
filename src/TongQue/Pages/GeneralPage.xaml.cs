using System.Diagnostics;
using System.Security.Principal;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using TongQue.Core;

namespace TongQue.Pages;

public sealed partial class GeneralPage : Page
{
    private readonly DispatcherQueueTimer _timer;
    private bool _loading;
    private bool _autostartLoading;

    public GeneralPage()
    {
        InitializeComponent();

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => UpdatePauseText();

        Loaded += (_, _) =>
        {
            _loading = true;
            GraceSlider.Value = AppState.Instance.Settings.GraceSeconds;
            GraceText.Text = $"{AppState.Instance.Settings.GraceSeconds} 秒";
            VersionText.Text = $"铜雀 {Version}";
            PathsText.Text = $"{SettingsStore.DataDir}";
            ElevationText.Text = IsElevated()
                ? "已以管理员身份运行，可以管理以管理员身份启动的程序。"
                : "受限模式：未以管理员身份运行，无法识别以管理员身份启动的程序。";
            _loading = false;

            SetAutostartSwitch(AutostartManager.IsInstalled());
            UpdateAutostartStatus();
            UpdatePauseText();
            _timer.Start();
        };

        Unloaded += (_, _) => _timer.Stop();
    }

    private static string Version =>
        typeof(GeneralPage).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private static bool IsElevated()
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

    private void UpdatePauseText()
    {
        var settings = AppState.Instance.Settings;
        if (AppState.Instance.PausedUntilRestart)
        {
            PauseText.Text = "已暂停：直到重启（本次登录内不再锁定）。";
            return;
        }

        if (settings.PausedUntil is { } until && until > DateTimeOffset.Now)
        {
            var remaining = until - DateTimeOffset.Now;
            PauseText.Text = $"已暂停：还剩 {FormatRemaining(remaining)}。";
            return;
        }

        PauseText.Text = "当前未暂停。";
    }

    private static string FormatRemaining(TimeSpan span) => span.TotalMinutes >= 1
        ? $"{Math.Ceiling(span.TotalMinutes)} 分钟"
        : $"{Math.Ceiling(span.TotalSeconds)} 秒";

    private void UpdateAutostartStatus() =>
        AutostartStatus.Text = AutostartManager.IsInstalled()
            ? "计划任务 TongQue 已存在。"
            : "计划任务不存在。";

    private void SetAutostartSwitch(bool value)
    {
        _autostartLoading = true;
        AutostartSwitch.IsOn = value;
        _autostartLoading = false;
    }

    private async void Autostart_Toggled(object sender, RoutedEventArgs e)
    {
        if (_autostartLoading)
            return;

        var want = AutostartSwitch.IsOn;
        var installed = AutostartManager.IsInstalled();
        if (want == installed)
        {
            UpdateAutostartStatus();
            return;
        }

        AutostartSwitch.IsEnabled = false;
        string error;
        var started = AutostartManager.IsElevated()
            ? want ? AutostartManager.TryInstall(out error) : AutostartManager.TryRemove(out error)
            : AutostartManager.RequestElevated(want, out error);

        if (!started)
        {
            AutostartStatus.Text = $"未成功：{error}";
            SetAutostartSwitch(installed);
            AutostartSwitch.IsEnabled = true;
            return;
        }

        AutostartStatus.Text = "等待管理员确认…";
        var ok = false;
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(500);
            if (AutostartManager.IsInstalled() == want)
            {
                ok = true;
                break;
            }
        }

        SetAutostartSwitch(ok ? want : installed);
        AutostartStatus.Text = ok
            ? want ? "已开启。" : "已关闭。"
            : "任务未更新（可能取消了管理员确认）。";
        AutostartSwitch.IsEnabled = true;
    }

    private void GraceSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading)
            return;

        var seconds = (int)Math.Round(e.NewValue);
        AppState.Instance.Settings.GraceSeconds = seconds;
        GraceText.Text = $"{seconds} 秒";
        AppState.Instance.SaveInBackground();
    }

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        AppState.Instance.Resume();
        UpdatePauseText();
    }

    private void OpenData_Click(object sender, RoutedEventArgs e) => OpenFolder(SettingsStore.DataDir);

    private void OpenLogs_Click(object sender, RoutedEventArgs e) => OpenFolder(Log.LogDir);

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}
