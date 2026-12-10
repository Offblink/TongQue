using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongQue.Core;
using TongQue.Dialogs;
using WinRT.Interop;

namespace TongQue.Pages;

public sealed partial class AppsPage : Page
{
    private string _query = "";
    private bool _revertingToggle;

    public AppsPage()
    {
        InitializeComponent();
        AppState.Instance.RulesChanged += OnRulesChanged;
        Unloaded += (_, _) => AppState.Instance.RulesChanged -= OnRulesChanged;
        Refresh();
    }

    private void OnRulesChanged() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        var rules = AppState.Instance.Settings.Rules;
        var rows = rules
            .Where(rule => _query.Length == 0 ||
                           rule.Name.Contains(_query, StringComparison.OrdinalIgnoreCase) ||
                           rule.Match.Contains(_query, StringComparison.OrdinalIgnoreCase))
            .Select(rule => new RuleRow
            {
                Id = rule.Id,
                Name = rule.Name,
                Match = rule.Match,
                Enabled = rule.Enabled,
                PinVisibility = rule.HasOwnPin ? Visibility.Visible : Visibility.Collapsed,
                StoreVisibility = rule.Kind == "package" ? Visibility.Visible : Visibility.Collapsed,
            })
            .ToList();

        RulesList.ItemsSource = rows;
        RulesList.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyHint.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Text = _query.Length > 0 ? "没有匹配的程序" : "还没有要锁的程序";
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        _query = SearchBox.Text.Trim();
        Refresh();
    }

    private void ShowMessage(string text, InfoBarSeverity severity)
    {
        MessageBar.Severity = severity;
        MessageBar.Message = text;
        MessageBar.IsOpen = true;
    }

    private async void AddProgram_Click(object sender, RoutedEventArgs e)
    {
        var window = App.Instance.MainWindow;
        if (window is null)
            return;

        string? path;
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder,
                ViewMode = Windows.Storage.Pickers.PickerViewMode.List,
            };
            picker.FileTypeFilter.Add(".exe");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
            var file = await picker.PickSingleFileAsync();
            path = file?.Path;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            ShowMessage("打开文件选择器失败。", InfoBarSeverity.Error);
            return;
        }

        if (path is null)
            return;

        AddRule(path);
    }

    private async void PickRunning_Click(object sender, RoutedEventArgs e)
    {
        var existing = AppState.Instance.Settings.Rules
            .Where(rule => rule.Kind == "exe")
            .Select(rule => rule.Match)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var apps = RunningApps.List()
            .Where(app => !existing.Contains(app.Path))
            .ToList();

        if (apps.Count == 0)
        {
            ShowMessage("没有可添加的运行中程序。", InfoBarSeverity.Informational);
            return;
        }

        var picked = await RunningAppsDialog.PickAsync(XamlRoot, apps);
        if (picked is null)
            return;

        AddRule(picked);
    }

    private void AddRule(string path)
    {
        string normalized;
        try
        {
            normalized = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            ShowMessage("这个路径无法识别。", InfoBarSeverity.Error);
            return;
        }

        AddRule(new RunningApp(RunningApps.DisplayNameFor(normalized), normalized, 0));
    }

    private void AddRule(RunningApp app)
    {
        var settings = AppState.Instance.Settings;
        if (settings.Rules.Any(rule =>
                rule.Kind == app.Kind &&
                string.Equals(rule.Match, app.Match, StringComparison.OrdinalIgnoreCase)))
        {
            ShowMessage("这个程序已经在列表里了。", InfoBarSeverity.Warning);
            return;
        }

        settings.Rules.Add(new Rule
        {
            Kind = app.Kind,
            Match = app.Match,
            Name = app.Name,
            Enabled = true,
        });

        AppState.Instance.SaveInBackground();
        Refresh();
        ShowMessage($"已添加 {app.Name}。", InfoBarSeverity.Success);
    }

    private async void Row_Toggled(object sender, RoutedEventArgs e)
    {
        if (_revertingToggle)
            return;

        if (sender is not ToggleSwitch toggle || toggle.Tag is not string id)
            return;

        var rule = AppState.Instance.Settings.Rules.FirstOrDefault(item => item.Id == id);
        if (rule is null || rule.Enabled == toggle.IsOn)
            return;

        // 开启锁定不需要 PIN；关闭等于松开限制，需要 PIN。
        if (!toggle.IsOn && !await App.Instance.VerifyPinAsync("global", "关闭这条锁定需要 PIN。"))
        {
            _revertingToggle = true;
            toggle.IsOn = true;
            _revertingToggle = false;
            return;
        }

        rule.Enabled = toggle.IsOn;
        AppState.Instance.SaveInBackground();
    }

    private async void RowDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id)
            return;

        var settings = AppState.Instance.Settings;
        var rule = settings.Rules.FirstOrDefault(item => item.Id == id);
        if (rule is null)
            return;

        if (!await App.Instance.VerifyPinAsync("global", "删除规则需要 PIN。"))
            return;

        var confirm = new ContentDialog
        {
            Title = "删除规则",
            Content = $"不再锁定「{rule.Name}」？如果这条规则设了独立 PIN，也会一并删除。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
            return;

        settings.Rules.Remove(rule);
        AppState.Instance.SaveInBackground();
        Refresh();
        ShowMessage($"已删除 {rule.Name}。", InfoBarSeverity.Success);
    }

    private async void RowPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id)
            return;

        var rule = AppState.Instance.Settings.Rules.FirstOrDefault(item => item.Id == id);
        if (rule is null)
            return;

        if (!await App.Instance.VerifyPinAsync("global", "修改独立 PIN 需要主 PIN。"))
            return;

        if (rule.HasOwnPin)
        {
            var choice = await ChoosePinActionAsync(rule);
            if (choice == 0)
                return;

            if (choice == 2)
            {
                rule.Pin = null;
                AppState.Instance.SaveInBackground();
                Refresh();
                ShowMessage($"{rule.Name} 已改用主 PIN。", InfoBarSeverity.Success);
                return;
            }
        }

        var dialog = PinDialog.ForSetup(
            XamlRoot,
            $"{rule.Name} 的独立 PIN",
            "这条规则将只认自己的 PIN，主 PIN 不能解锁它。");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            return;

        rule.Pin = PinHasher.Create(dialog.Value);
        AppState.Instance.SaveInBackground();
        Refresh();
        ShowMessage($"{rule.Name} 已设置独立 PIN。", InfoBarSeverity.Success);
    }

    private async Task<int> ChoosePinActionAsync(Rule rule)
    {
        var dialog = new ContentDialog
        {
            Title = rule.Name,
            Content = "这条规则已经有独立 PIN。要换一个新的，还是清除后改用主 PIN？",
            PrimaryButtonText = "设置新 PIN",
            SecondaryButtonText = "清除独立 PIN",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };

        var result = await dialog.ShowAsync();
        return result switch
        {
            ContentDialogResult.Primary => 1,
            ContentDialogResult.Secondary => 2,
            _ => 0,
        };
    }
}
