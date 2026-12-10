using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongQue.Core;
using TongQue.Pages;

namespace TongQue;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        // 关闭设置窗口只是收进托盘，退出走托盘菜单（需 PIN）。
        AppWindow.Closing += (_, args) =>
        {
            args.Cancel = true;
            AppWindow.Hide();
        };

        NavFrame.Navigate(typeof(AppsPage));
        RefreshLockState();
        DispatcherQueue.TryEnqueue(() => WindowSizing.ResizeLogical(this, 960, 680));
    }

    public FrameworkElement RootElement => RootGrid;

    public void RefreshLockState()
    {
        LockOverlay.Visibility = AppState.Instance.SettingsUnlocked
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async void UnlockButton_Click(object sender, RoutedEventArgs e)
    {
        if (!await App.Instance.VerifyPinAsync("global", "输入 PIN 解锁设置。"))
            return;

        AppState.Instance.SettingsUnlocked = true;
        RefreshLockState();
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }

    private void TitleBar_BackRequested(TitleBar sender, object args)
    {
        if (NavFrame.CanGoBack)
            NavFrame.GoBack();
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            NavFrame.Navigate(typeof(GeneralPage));
            return;
        }

        if (args.SelectedItem is not NavigationViewItem item)
            return;

        switch (item.Tag)
        {
            case "apps":
                NavFrame.Navigate(typeof(AppsPage));
                break;
            case "security":
                NavFrame.Navigate(typeof(SecurityPage));
                break;
            case "general":
                NavFrame.Navigate(typeof(GeneralPage));
                break;
        }
    }
}
