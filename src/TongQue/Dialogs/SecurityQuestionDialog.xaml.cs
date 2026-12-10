using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongQue.Core;

namespace TongQue.Dialogs;

public sealed record SecurityQuestionDraft(string Question, string Answer, bool Custom, int PresetIndex);

public sealed partial class SecurityQuestionDialog : ContentDialog
{
    private const string CustomItem = "自定义问题…";
    private const int CustomIndex = 5;

    public SecurityQuestionDraft? Result { get; private set; }

    public SecurityQuestionDialog()
    {
        InitializeComponent();

        foreach (var preset in SecurityQuestions.Presets)
            PresetCombo.Items.Add(preset);
        PresetCombo.Items.Add(CustomItem);
        PresetCombo.SelectedIndex = 0;

        PrimaryButtonClick += OnPrimaryButtonClick;
    }

    public static SecurityQuestionDialog ForEdit(XamlRoot root, SecurityQuestion? current)
    {
        var dialog = new SecurityQuestionDialog
        {
            Title = "密保问题",
            XamlRoot = root,
        };

        dialog.Prefill(current);
        return dialog;
    }

    private void Prefill(SecurityQuestion? current)
    {
        if (current is null)
            return;

        if (current.Custom)
        {
            PresetCombo.SelectedIndex = CustomIndex;
            CustomQuestionBox.Text = current.Question;
            return;
        }

        var index = Array.IndexOf(SecurityQuestions.Presets, current.Question);
        if (index >= 0)
            PresetCombo.SelectedIndex = index;
        else
            PresetCombo.SelectedIndex = CustomIndex;
    }

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CustomQuestionBox is null || AnswerBox is null)
            return;

        var index = PresetCombo.SelectedIndex;
        var custom = index == CustomIndex;
        CustomQuestionBox.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;

        if (SecurityQuestions.IsFixedAnswer(index))
        {
            AnswerBox.Text = SecurityQuestions.MatrixAnswer;
            AnswerBox.IsReadOnly = true;
            AnswerHint.Text = "此题答案固定为 9/4（也接受 2.25）。";
            AnswerHint.Visibility = Visibility.Visible;
        }
        else
        {
            if (AnswerBox.IsReadOnly)
                AnswerBox.Text = "";
            AnswerBox.IsReadOnly = false;
            AnswerHint.Visibility = Visibility.Collapsed;
        }
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        var index = PresetCombo.SelectedIndex;
        var custom = index == CustomIndex;

        string question;
        if (custom)
        {
            question = CustomQuestionBox.Text.Trim();
            if (question.Length is < 2 or > 50)
            {
                args.Cancel = true;
                ShowError("自定义问题需为 2–50 字。");
                return;
            }
        }
        else
        {
            if (index < 0 || index >= SecurityQuestions.Presets.Length)
            {
                args.Cancel = true;
                ShowError("请选择一个密保问题。");
                return;
            }

            question = SecurityQuestions.Presets[index];
        }

        var answer = AnswerBox.Text;
        if (string.IsNullOrWhiteSpace(answer))
        {
            args.Cancel = true;
            ShowError("答案不能为空。");
            return;
        }

        if (AnswerNormalizer.Normalize(answer).Length > 64)
        {
            args.Cancel = true;
            ShowError("答案不能超过 64 个字符。");
            return;
        }

        Result = new SecurityQuestionDraft(question, answer, custom, custom ? -1 : index);
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
