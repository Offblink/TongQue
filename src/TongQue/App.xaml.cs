using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using TongQue.Core;

namespace TongQue;

public partial class App : Application
{
    private AppInstance? _appInstance;
    private Microsoft.UI.Dispatching.DispatcherQueue? _uiQueue;

    public static App Instance => (App)Current;

    /// <summary>测试用：--smoke 启动时窗口挪到屏幕外且不抢焦点，避免打扰正在使用电脑的人。</summary>
    public static bool SmokeMode { get; } =
        Environment.GetCommandLineArgs().Any(arg => arg.Equals("--smoke", StringComparison.OrdinalIgnoreCase));

    /// <summary>测试用：离屏窗口也走真实的前台抢占与聚焦路径。</summary>
    public static bool SmokeActivate { get; } =
        Environment.GetCommandLineArgs().Any(arg => arg.Equals("--smoke-activate", StringComparison.OrdinalIgnoreCase));

    public MainWindow? MainWindow { get; private set; }
    public Views.OnboardingWindow? OnboardingWindow { get; private set; }
    public TrayIcon? Tray { get; private set; }
    public LockController? Lock { get; private set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Error(e.Exception);
            e.Handled = true;
        };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // UAC 拉起的高权限实例：只创建/删除计划任务，不开窗口。
        var argv = Environment.GetCommandLineArgs();
        if (argv.Any(a => a.Equals("--install-autostart", StringComparison.OrdinalIgnoreCase)))
        {
            var ok = AutostartManager.TryInstall(out var installError);
            Log.Info(ok ? "自启任务已创建" : "自启任务创建失败：" + installError);
            Exit();
            return;
        }

        if (argv.Any(a => a.Equals("--remove-autostart", StringComparison.OrdinalIgnoreCase)))
        {
            var ok = AutostartManager.TryRemove(out var removeError);
            Log.Info(ok ? "自启任务已删除" : "自启任务删除失败：" + removeError);
            Exit();
            return;
        }

        AppState.Load();
        _uiQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

        _appInstance = AppInstance.FindOrRegisterForKey("TongQue.Main");
        if (!_appInstance.IsCurrent)
        {
            await _appInstance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            Exit();
            return;
        }

        // Activated 在非 UI 线程触发，必须用启动时捕获的 UI 队列。
        _appInstance.Activated += (_, _) => _uiQueue?.TryEnqueue(ShowMainForUser);
        AppState.Instance.PauseChanged += UpdateTray;

        Tray = new TrayIcon();
        Tray.Command += OnTrayCommand;
        UpdateTray();

        Lock = new LockController(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
        Lock.Start();
        AppState.Instance.PauseChanged += () => Lock?.Refresh();

        var silent = argv.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));

        var lockTest = GetArgValue("--lock-test");
        Log.Info($"--lock-test 参数：{lockTest ?? "<null>"}");
        if (lockTest is not null)
        {
            var pidText = GetArgValue("--lock-test-pid");
            var pid = int.TryParse(pidText, out var parsed) ? parsed : 0;
            Lock.SimulatePath(lockTest, pid);
        }

        if (AppState.Instance.Settings.Pin is null)
        {
            ShowOnboarding();
        }
        else if (!silent)
        {
            EnsureMainWindow();
        }
        // 开机自启：只驻留托盘，不建主窗；用户点托盘/再次启动时才创建。
    }

    public void ShowOnboarding()
    {
        if (OnboardingWindow is not null)
        {
            PresentWindow(OnboardingWindow);
            return;
        }

        OnboardingWindow = new Views.OnboardingWindow();
        OnboardingWindow.Closed += (_, _) =>
        {
            OnboardingWindow = null;
            if (MainWindow is null && AppState.Instance.Settings.Pin is null)
                Exit();
        };
        PresentWindow(OnboardingWindow);
    }

    private static void PresentWindow(Window window)
    {
        if (!SmokeMode)
        {
            window.Activate();
            return;
        }

        // 不激活：挪到屏幕外再以 SW_SHOWNOACTIVATE 显示，渲染照常但不抢焦点。
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        Win32.MoveWindow(hwnd, -20000, -20000, 1200, 900, false);
        Win32.ShowWindow(hwnd, 4);
    }

    public void CompleteOnboarding()
    {
        // 先建主窗口再关引导：WinUI 关掉最后一个窗口会直接结束进程。
        var onboarding = OnboardingWindow;
        OnboardingWindow = null;
        EnsureMainWindow();
        onboarding?.Close();
    }

    public void EnsureMainWindow()
    {
        try
        {
            if (MainWindow is null)
            {
                MainWindow = new MainWindow();
            }
            else
            {
                MainWindow.AppWindow.Show();
                var existing = WinRT.Interop.WindowNative.GetWindowHandle(MainWindow);
                if (Win32.IsIconic(existing))
                    Win32.RestoreNoActivate(existing);
            }

            PresentWindow(MainWindow);

            // 从托盘/后台唤起时 WinUI 的 Activate 可能被前台锁拒绝：窗口可见但键盘还留在原程序。
            // 不显式抢一次，后面的 PIN 对话框就会「看得见、打不进」。
            if (!SmokeMode)
                Win32.ForceForeground(WinRT.Interop.WindowNative.GetWindowHandle(MainWindow));
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            throw;
        }
    }

    private void ShowMainForUser() => EnsureMainWindow();

    public async Task<bool> VerifyPinAsync(string guardKey, string prompt)
    {
        EnsureMainWindow();
        var window = MainWindow!;

        // 静默启动的实例第一次需要 PIN 时，窗口刚创建，XamlRoot 还未就绪。
        // 以前这里直接 return false，导致「托盘退出/暂停」静默无反应（连对话框都不弹）。
        var root = window.RootElement.XamlRoot;
        for (var i = 0; i < 30 && root is null; i++)
        {
            await Task.Delay(100);
            root = window.RootElement.XamlRoot;
        }

        if (root is null)
        {
            Log.Error("PIN 对话框：窗口 XamlRoot 未就绪，已取消。");
            return false;
        }

        var dialog = Dialogs.PinDialog.ForVerify(
            root, AppState.Instance.Settings.Pin, "验证 PIN", prompt, guardKey);
        var result = await dialog.ShowAsync();
        return result == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary;
    }

    private async void OnTrayCommand(int command)
    {
        try
        {
            switch (command)
            {
                case 1:
                    ShowMainForUser();
                    break;
                case 2:
                    await PauseAsync(TimeSpan.FromMinutes(15));
                    break;
                case 3:
                    await PauseAsync(TimeSpan.FromHours(1));
                    break;
                case 4:
                    await PauseAsync(null);
                    break;
                case 5:
                    AppState.Instance.Resume();
                    break;
                case 6:
                    await ExitAsync();
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private async Task PauseAsync(TimeSpan? duration)
    {
        if (!await VerifyPinAsync("global", "暂停锁定需要 PIN。"))
            return;

        AppState.Instance.Pause(duration);
    }

    private async Task ExitAsync()
    {
        if (!await VerifyPinAsync("global", "退出铜雀需要 PIN。"))
            return;

        Lock?.Dispose();
        Lock = null;
        Tray?.Dispose();
        Tray = null;
        Exit();
    }

    private static string? GetArgValue(string name)
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }

        return null;
    }

    private void UpdateTray()
    {
        if (Tray is null)
            return;

        Tray.IsPaused = AppState.Instance.IsPaused;
        Tray.SetTooltip(AppState.Instance.IsPaused ? "铜雀 · 已暂停" : "铜雀 · 待命");
    }
}
