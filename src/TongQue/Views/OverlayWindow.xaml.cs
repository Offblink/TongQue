using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace TongQue.Views;

public sealed partial class OverlayWindow : Window
{
    private int _expectedLength = 6;

    public event Action<string>? PinSubmitted;
    public event Action<string>? PausePinSubmitted;
    public event Action? ForgotRequested;
    public event Action<string>? ResetAnswerSubmitted;
    public event Action<string, string>? ResetPinSubmitted;
    public event Action? ResetCancelled;
    public event Action? RecoveryRequested;
    public event Action<string>? RecoverySubmitted;
    public event Action<string>? ExitRequested;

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

        var clock = DispatcherQueue.CreateTimer();
        clock.Interval = TimeSpan.FromSeconds(1);
        clock.Tick += (_, _) => UpdateClock();
        clock.Start();
        UpdateClock();
    }

    public void Configure(string appName, int expectedLength, bool hasRecovery)
    {
        _expectedLength = Math.Clamp(expectedLength, 4, 8);
        RecoveryLink.Visibility = hasRecovery ? Visibility.Visible : Visibility.Collapsed;
        TitleText.Text = $"{appName} 已被锁定";
        ClearInput();
        BackToPin();
    }

    public void FocusPin() => PinBox.Focus(FocusState.Programmatic);

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        PinBox.Password = "";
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
        var filled = Math.Min(PinBox.Password.Length, _expectedLength);
        var empty = Math.Max(0, _expectedLength - filled);
        DotsText.Text = string.Join(
            ' ',
            Enumerable.Repeat("●", filled).Concat(Enumerable.Repeat("○", empty)));
    }

    private void PinBox_PasswordChanged(object sender, RoutedEventArgs e) => UpdateDots();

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
        if (string.IsNullOrEmpty(pin))
        {
            ErrorText.Text = "请输入 PIN。";
            return;
        }

        PinSubmitted?.Invoke(pin);
    }

    private void Unlock_Click(object sender, RoutedEventArgs e) => SubmitPin();

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        var pin = PinBox.Password;
        if (string.IsNullOrEmpty(pin))
        {
            ErrorText.Text = "先在输入框里输入 PIN，再点暂停。";
            return;
        }

        PausePinSubmitted?.Invoke(pin);
    }

    private void Forgot_Click(object sender, RoutedEventArgs e) => ForgotRequested?.Invoke();

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        var pin = PinBox.Password;
        if (string.IsNullOrEmpty(pin))
        {
            ErrorText.Text = "先在键盘上输入 PIN，再点退出。";
            FocusPin();
            return;
        }

        ExitRequested?.Invoke(pin);
    }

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
        if (pin.Length is < 4 or > 8 || !pin.All(char.IsAsciiDigit))
        {
            NewPinError.Text = "PIN 需为 4–8 位数字。";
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
