using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongQue.Core;
using TongQue.Dialogs;

namespace TongQue.Pages;

public sealed partial class SecurityPage : Page
{
    public SecurityPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    private void Refresh()
    {
        var settings = AppState.Instance.Settings;
        PinStatusText.Text = settings.Pin is null
            ? "尚未设置 PIN。"
            : $"{settings.PinLength} 位数字，以 PBKDF2-SHA256（200,000 次）哈希保存。";

        QuestionText.Text = settings.SecurityQuestion is null
            ? "尚未设置密保问题。"
            : settings.SecurityQuestion.Question +
              (settings.SecurityQuestion.Custom ? "（自定义）" : "");

        RecoveryStatusText.Text = settings.Recovery is null
            ? "未生成。生成后可用它代替密保问题重置 PIN。"
            : "已生成。重新生成会让旧码立即失效。";
        RecoveryButton.Content = settings.Recovery is null ? "生成恢复码" : "重新生成";
    }

    private void ShowMessage(string text, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        MessageBar.Severity = severity;
        MessageBar.Message = text;
        MessageBar.IsOpen = true;
    }

    private async void ChangePin_Click(object sender, RoutedEventArgs e)
    {
        if (!await App.Instance.VerifyPinAsync("global", "修改 PIN 前，先验证当前 PIN。"))
            return;

        var dialog = PinDialog.ForSetup(XamlRoot, "新的 PIN", "输入两次新的 4–8 位数字 PIN。");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            return;

        var settings = AppState.Instance.Settings;
        settings.Pin = PinHasher.Create(dialog.Value);
        settings.PinLength = dialog.Value.Length;
        AppState.Instance.SaveInBackground();
        Refresh();
        ShowMessage("PIN 已更新。");
    }

    private async void Recovery_Click(object sender, RoutedEventArgs e)
    {
        if (!await App.Instance.VerifyPinAsync("global", "生成恢复码需要 PIN。"))
            return;

        var code = RecoveryCode.Generate();
        AppState.Instance.Settings.Recovery = PinHasher.Create(RecoveryCode.Normalize(code));
        AppState.Instance.SaveInBackground();
        Refresh();

        var box = new TextBox
        {
            Text = code,
            IsReadOnly = true,
            FontSize = 22,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            TextAlignment = TextAlignment.Center,
        };

        var panel = new StackPanel { Spacing = 12, MinWidth = 320 };
        panel.Children.Add(new TextBlock
        {
            Text = "只展示这一次。请抄下来放在安全的地方；重新生成会让旧码失效。",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(box);

        var dialog = new ContentDialog
        {
            Title = "备用恢复码",
            Content = panel,
            PrimaryButtonText = "我已记下",
            XamlRoot = XamlRoot,
            DefaultButton = ContentDialogButton.Primary,
        };

        await dialog.ShowAsync();
        ShowMessage("恢复码已生成。");
    }

    private async void ClearRules_Click(object sender, RoutedEventArgs e)
    {
        if (!await App.Instance.VerifyPinAsync("global", "清空规则需要 PIN。"))
            return;

        var confirm = new ContentDialog
        {
            Title = "清空所有规则",
            Content = "所有规则与它们的独立 PIN 都会被删除，无法恢复。",
            PrimaryButtonText = "清空",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
            return;

        AppState.Instance.Settings.Rules.Clear();
        AppState.Instance.SaveInBackground();
        AppState.Instance.NotifyRulesChanged();
        ShowMessage("所有规则已清空。");
    }

    private async void ChangeQuestion_Click(object sender, RoutedEventArgs e)
    {
        if (!await App.Instance.VerifyPinAsync("global", "修改密保问题需要 PIN。"))
            return;

        var dialog = SecurityQuestionDialog.ForEdit(XamlRoot, AppState.Instance.Settings.SecurityQuestion);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || dialog.Result is null)
            return;

        var result = dialog.Result;
        var canonical = SecurityQuestions.Canonicalize(result.PresetIndex, result.Answer);
        var hash = PinHasher.Create(canonical);

        AppState.Instance.Settings.SecurityQuestion = new SecurityQuestion
        {
            Question = result.Question,
            Custom = result.Custom,
            Iterations = hash.Iterations,
            Salt = hash.Salt,
            Hash = hash.Hash,
        };

        AppState.Instance.SaveInBackground();
        Refresh();
        ShowMessage("密保问题已更新。");
    }
}
