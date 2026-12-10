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
