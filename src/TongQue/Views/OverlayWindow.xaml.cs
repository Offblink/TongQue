using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace TongQue.Views;

public sealed partial class OverlayWindow : Window
{
    private const int PinLength = 6;
    private bool _errorColored;

    public event Action<string>? PinSubmitted;
    public event Action? ForgotRequested;
    public event Action<string>? ResetAnswerSubmitted;
    public event Action<string, string>? ResetPinSubmitted;
    public event Action? ResetCancelled;
    public event Action? RecoveryRequested;
    public event Action<string>? RecoverySubmitted;
    public event Action? ExitRequested;

    public bool AllowClose { get; set; }

    public OverlayWindow()
    {
        InitializeComponent();

        AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        AppWindow.IsShownInSwitchers = false;
        AppWindow.Closing += (_, args) =>
        {
            if (!AllowClose)
                args.Cancel = true;
        };

        Activated += (_, _) =>
        {
            if (ResetScroll.Visibility == Visibility.Collapsed)
                FocusPin();
        };

        var clock = DispatcherQueue.CreateTimer();
        clock.Interval = TimeSpan.FromSeconds(1);
        clock.Tick += (_, _) => UpdateClock();
        clock.Start();
        UpdateClock();

        Closed += (_, _) => clock.Stop();
    }

    public void Configure(string appName, bool hasRecovery)
    {
        RecoveryLink.Visibility = hasRecovery ? Visibility.Visible : Visibility.Collapsed;
        TitleText.Text = $"{appName} 已被锁定";
        ClearInput();
        BackToPin();
    }

    public void FocusPin()
    {
        // 重置面板显示时不能抢焦点：AnswerBox / RecoveryBox / NewPinBox 正在接收输入。
        if (ResetScroll.Visibility != Visibility.Collapsed)
            return;

        PinBox.Focus(FocusState.Programmatic);

        // 窗口刚显示时 XAML 焦点可能还没准备好；分批重试。
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(120);
        var tries = 0;
        timer.Tick += (_, _) =>
        {
            if (ResetScroll.Visibility == Visibility.Collapsed)
                PinBox.Focus(FocusState.Programmatic);

            if (++tries >= 4)
                timer.Stop();
        };
        timer.Start();
    }

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        PlayErrorEffect();

        // 错误可能发生在 PasswordChanged 内部，同一次事件里清空会被 PasswordBox 忽略。
        DispatcherQueue.TryEnqueue(() =>
        {
            PinBox.Password = "";
            UpdateDots();
            FocusPin();
        });
    }

    private void PlayErrorEffect()
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(DotsText);
            var compositor = visual.Compositor;
            var animation = compositor.CreateVector3KeyFrameAnimation();
            animation.Duration = TimeSpan.FromMilliseconds(380);
            animation.InsertKeyFrame(0f, Vector3.Zero);
            animation.InsertKeyFrame(0.2f, new Vector3(12, 0, 0));
            animation.InsertKeyFrame(0.4f, new Vector3(-12, 0, 0));
            animation.InsertKeyFrame(0.6f, new Vector3(9, 0, 0));
            animation.InsertKeyFrame(0.8f, new Vector3(-9, 0, 0));
            animation.InsertKeyFrame(1f, Vector3.Zero);
            visual.StartAnimation("Offset", animation);
        }
        catch
        {
            // 动画失败不影响解锁流程。
        }

        DotsText.Foreground = new SolidColorBrush(Colors.OrangeRed);
        _errorColored = true;
        _ = RestoreColorsAsync();
    }

    private async Task RestoreColorsAsync()
    {
        await Task.Delay(700);
        if (!_errorColored)
            return;

        _errorColored = false;
        DotsText.Foreground = new SolidColorBrush(Colors.White);
    }

    public void ShowResetQuestion(string question)
    {
        PinPanel.Visibility = Visibility.Collapsed;
        ResetScroll.Visibility = Visibility.Visible;
        QuestionPanel.Visibility = Visibility.Visible;
        NewPinPanel.Visibility = Visibility.Collapsed;
        RecoveryPanel.Visibility = Visibility.Collapsed;
        ResetTitle.Text = "重置 PIN";
        QuestionText.Text = question;
        AnswerBox.Text = "";
        AnswerError.Text = "";
        NewPinError.Text = "";
        AnswerBox.Focus(FocusState.Programmatic);
    }

    public void ShowRecoveryInput()
    {
        PinPanel.Visibility = Visibility.Collapsed;
        ResetScroll.Visibility = Visibility.Visible;
        QuestionPanel.Visibility = Visibility.Collapsed;
        NewPinPanel.Visibility = Visibility.Collapsed;
        RecoveryPanel.Visibility = Visibility.Visible;
        ResetTitle.Text = "使用恢复码";
        RecoveryBox.Text = "";
        RecoveryError.Text = "";
        RecoveryBox.Focus(FocusState.Programmatic);
    }

    public void ShowRecoveryError(string message) => RecoveryError.Text = message;

    public void ShowResetNewPin()
    {
        ResetScroll.Visibility = Visibility.Visible;
        QuestionPanel.Visibility = Visibility.Collapsed;
        NewPinPanel.Visibility = Visibility.Visible;
        ResetTitle.Text = "设置新 PIN";
        NewPinBox.Password = "";
        NewPinConfirmBox.Password = "";
        NewPinError.Text = "";
        NewPinBox.Focus(FocusState.Programmatic);
    }

    public void ShowResetError(string message)
    {
        if (NewPinPanel.Visibility == Visibility.Visible)
        {
            NewPinError.Text = message;
            return;
        }

        AnswerError.Text = message;
    }

    public void BackToPin()
    {
        PinPanel.Visibility = Visibility.Visible;
        ResetScroll.Visibility = Visibility.Collapsed;
        QuestionPanel.Visibility = Visibility.Visible;
        NewPinPanel.Visibility = Visibility.Collapsed;
        RecoveryPanel.Visibility = Visibility.Collapsed;
        ErrorText.Text = "";
        PinBox.Password = "";
    }

    public void ClearInput()
    {
        PinBox.Password = "";
        ErrorText.Text = "";
        UpdateDots();
    }

    private void UpdateClock() => ClockText.Text = DateTime.Now.ToString("HH:mm");

    private void UpdateDots()
    {
        var filled = Math.Min(PinBox.Password.Length, PinLength);
        var empty = Math.Max(0, PinLength - filled);
        DotsText.Text = string.Join(
            ' ',
            Enumerable.Repeat("●", filled).Concat(Enumerable.Repeat("○", empty)));
    }

    private void PinBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        UpdateDots();
        if (PinBox.Password.Length == PinLength)
            SubmitPin();
    }

    private void PinBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            SubmitPin();
            e.Handled = true;
        }
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
            e.Handled = true;
    }

    private void SubmitPin()
    {
        var pin = PinBox.Password;
        if (pin.Length != PinLength)
        {
            ErrorText.Text = $"请输入完整 {PinLength} 位 PIN。";
            FocusPin();
            return;
        }

        PinSubmitted?.Invoke(pin);
    }

    private void Forgot_Click(object sender, RoutedEventArgs e) => ForgotRequested?.Invoke();

    private void Exit_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    private void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (ResetScroll.Visibility == Visibility.Collapsed)
            FocusPin();
    }

    private void AnswerNext_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AnswerBox.Text))
        {
            AnswerError.Text = "答案不能为空。";
            return;
        }

        ResetAnswerSubmitted?.Invoke(AnswerBox.Text);
    }

    private void SaveNewPin_Click(object sender, RoutedEventArgs e)
    {
        var pin = NewPinBox.Password;
        if (pin.Length != 6 || !pin.All(char.IsAsciiLetterOrDigit))
        {
            NewPinError.Text = "PIN 需为 6 位数字或英文字母。";
            return;
        }

        if (pin != NewPinConfirmBox.Password)
        {
            NewPinError.Text = "两次输入不一致。";
            return;
        }

        ResetPinSubmitted?.Invoke(pin, NewPinConfirmBox.Password);
    }

    private void ResetCancel_Click(object sender, RoutedEventArgs e) => ResetCancelled?.Invoke();

    private void Recovery_Click(object sender, RoutedEventArgs e) => RecoveryRequested?.Invoke();

    private void RecoverySubmit_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(RecoveryBox.Text))
        {
            RecoveryError.Text = "恢复码不能为空。";
            return;
        }

        RecoverySubmitted?.Invoke(RecoveryBox.Text);
    }
}
