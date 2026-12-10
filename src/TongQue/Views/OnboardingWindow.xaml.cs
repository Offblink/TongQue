using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongQue.Core;

namespace TongQue.Views;

public sealed partial class OnboardingWindow : Window
{
    private const int CustomIndex = 5;
    private const int StepCount = 3;

    private int _step;
    private string _pin = "";

    public OnboardingWindow()
    {
        InitializeComponent();

        foreach (var preset in SecurityQuestions.Presets)
            PresetCombo.Items.Add(preset);
        PresetCombo.Items.Add("自定义问题…");
        PresetCombo.SelectedIndex = 0;

        DispatcherQueue.TryEnqueue(() => WindowSizing.ResizeLogical(this, 720, 560));
        UpdateStep();
    }

    private void UpdateStep()
    {
        StepIntro.Visibility = _step == 0 ? Visibility.Visible : Visibility.Collapsed;
        StepPin.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        StepQuestion.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;

        StepText.Text = $"第 {_step + 1} 步，共 {StepCount} 步";
        BackButton.Visibility = _step > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = _step == StepCount - 1 ? "完成" : "下一步";
        ErrorText.Text = "";
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_step == 0)
            return;

        _step--;
        UpdateStep();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        var error = ValidateCurrentStep();
        if (error is not null)
        {
            ErrorText.Text = error;
            return;
        }

        if (_step == StepCount - 1)
        {
            Finish();
            return;
        }

        _step++;
        UpdateStep();
    }

    private string? ValidateCurrentStep()
    {
        switch (_step)
        {
            case 0:
                return UnderstandCheck.IsChecked == true ? null : "请先确认你理解了这三条边界。";

            case 1:
            {
                var pin = PinBox.Password;
                if (!IsValidPin(pin))
                    return "PIN 需为 4–8 位数字。";

                if (pin != PinConfirmBox.Password)
                    return "两次输入的 PIN 不一致。";

                _pin = pin;
                return null;
            }

            case 2:
            {
                if (PresetCombo.SelectedIndex == CustomIndex)
                {
                    var length = CustomQuestionBox.Text.Trim().Length;
                    if (length is < 2 or > 50)
                        return "自定义问题需为 2–50 字。";
                }

                if (string.IsNullOrWhiteSpace(AnswerBox.Text))
                    return "答案不能为空。";

                if (AnswerNormalizer.Normalize(AnswerBox.Text).Length > 64)
                    return "答案不能超过 64 个字符。";

                return null;
            }

            default:
                return null;
        }
    }

    private void Finish()
    {
        var settings = AppState.Instance.Settings;
        settings.Pin = PinHasher.Create(_pin);
        settings.PinLength = _pin.Length;

        var presetIndex = PresetCombo.SelectedIndex;
        var custom = presetIndex == CustomIndex;
        var question = custom
            ? CustomQuestionBox.Text.Trim()
            : SecurityQuestions.Presets[presetIndex];

        var canonical = SecurityQuestions.Canonicalize(custom ? -1 : presetIndex, AnswerBox.Text);
        var hash = PinHasher.Create(canonical);

        settings.SecurityQuestion = new SecurityQuestion
        {
            Question = question,
            Custom = custom,
            Iterations = hash.Iterations,
            Salt = hash.Salt,
            Hash = hash.Hash,
        };

        AppState.Instance.Save();
        Log.Info("首次设置完成");
        App.Instance.CompleteOnboarding();
    }

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CustomQuestionBox is null || AnswerBox is null)
            return;

        var index = PresetCombo.SelectedIndex;
        CustomQuestionBox.Visibility = index == CustomIndex ? Visibility.Visible : Visibility.Collapsed;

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

    private static bool IsValidPin(string pin) =>
        pin.Length is >= 4 and <= 8 && pin.All(char.IsAsciiDigit);
}
