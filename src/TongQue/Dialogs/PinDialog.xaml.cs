using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongQue.Core;

namespace TongQue.Dialogs;

public sealed partial class PinDialog : ContentDialog
{
    private enum Mode
    {
        Verify,
        Setup,
    }

    private Mode _mode;
    private PinRecord? _target;
    private string _guardKey = "global";

    public string Value { get; private set; } = "";

    public PinDialog()
    {
        InitializeComponent();
        PrimaryButtonClick += OnPrimaryButtonClick;
        Opened += (_, _) => FirstBox.Focus(FocusState.Programmatic);
    }

    public static PinDialog ForVerify(
        XamlRoot root, PinRecord? target, string title, string prompt, string guardKey)
    {
        var dialog = new PinDialog
        {
            _mode = Mode.Verify,
            _target = target,
            _guardKey = guardKey,
            Title = title,
            XamlRoot = root,
            PrimaryButtonText = "解锁",
        };

        dialog.PromptText.Text = prompt;
        return dialog;
    }

    public static PinDialog ForSetup(XamlRoot root, string title, string prompt)
    {
        var dialog = new PinDialog
        {
            _mode = Mode.Setup,
            Title = title,
            XamlRoot = root,
            PrimaryButtonText = "保存",
        };

        dialog.PromptText.Text = prompt;
        dialog.SecondBox.Visibility = Visibility.Visible;
        dialog.HintText.Text = "4–8 位数字。";
        dialog.HintText.Visibility = Visibility.Visible;
        return dialog;
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        var pin = FirstBox.Password;

        if (_mode == Mode.Verify)
        {
            var guard = PinGuard.For(_guardKey);
            var cooldown = guard.CooldownRemaining;
            if (cooldown > TimeSpan.Zero)
            {
                args.Cancel = true;
                ShowError($"尝试次数过多，请 {Math.Ceiling(cooldown.TotalSeconds)} 秒后再试。");
                return;
            }

            if (_target is not null && PinHasher.Verify(_target, pin))
            {
                guard.Reset();
                Value = pin;
                return;
            }

            guard.Fail();
            args.Cancel = true;
            var wait = guard.CooldownRemaining;
            FirstBox.Password = "";
            ShowError(wait > TimeSpan.Zero
                ? $"PIN 不正确，已锁定 {Math.Ceiling(wait.TotalSeconds)} 秒。"
                : $"PIN 不正确，还可尝试 {guard.RemainingTries} 次。");
            return;
        }

        if (!IsValidPin(pin))
        {
            args.Cancel = true;
            ShowError("PIN 需为 4–8 位数字。");
            return;
        }

        if (pin != SecondBox.Password)
        {
            args.Cancel = true;
            ShowError("两次输入不一致。");
            return;
        }

        Value = pin;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private static bool IsValidPin(string pin) =>
        pin.Length is >= 4 and <= 8 && pin.All(char.IsAsciiDigit);
}
