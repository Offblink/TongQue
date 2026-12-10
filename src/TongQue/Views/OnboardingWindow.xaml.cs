using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongQue.Core;

namespace TongQue.Views;

public sealed partial class OnboardingWindow : Window
{
    private const int CustomIndex = 5;
    private const int StepCount = 5;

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
        StepApps.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;
        StepAutostart.Visibility = _step == 4 ? Visibility.Visible : Visibility.Collapsed;

        if (_step == 3)
            BuildAppsChecklist();

        if (_step == 4)
        {
            AutostartHint.Text = AutostartManager.IsInstalled()
                ? "计划任务 TongQue 已存在。"
                : "选择后会尝试创建计划任务；如果取消 UAC，之后可以在设置页重试。";
        }

        StepText.Text = $"第 {_step + 1} 步，共 {StepCount} 步";
        BackButton.Visibility = _step > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = _step == StepCount - 1 ? "完成" : "下一步";
        ErrorText.Text = "";
    }

    private void BuildAppsChecklist()
    {
        AppsChecklist.Children.Clear();
        var apps = RunningApps.List();
        if (apps.Count == 0)
        {
            AppsChecklist.Children.Add(new TextBlock
            {
                Text = "没有检测到可添加的程序，稍后可在应用页添加。",
                Opacity = 0.6,
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var app in apps)
        {
            AppsChecklist.Children.Add(new CheckBox
            {
                Content = $"{app.Name}（{app.Detail}）",
                Tag = app,
            });
        }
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

        foreach (var check in AppsChecklist.Children.OfType<CheckBox>())
        {
            if (check.IsChecked != true || check.Tag is not RunningApp app)
                continue;

            if (settings.Rules.Any(rule =>
                    rule.Kind == app.Kind &&
                    string.Equals(rule.Match, app.Match, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            settings.Rules.Add(new Rule
            {
                Kind = app.Kind,
                Match = app.Match,
                Name = app.Name,
                Enabled = true,
            });
        }

        AppState.Instance.Save();
        Log.Info("首次设置完成");

        if (AutostartCheck.IsChecked == true && !AutostartManager.IsInstalled())
        {
            if (AutostartManager.IsElevated())
                AutostartManager.TryInstall(out _);
            else
                AutostartManager.RequestElevated(true, out _);
        }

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
