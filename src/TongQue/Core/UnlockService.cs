namespace TongQue.Core;

/// <summary>按规则校验 PIN / 密保答案，并套用冷却。规则有独立 PIN 时只认它。</summary>
public static class UnlockService
{
    public static bool VerifyForRule(Rule rule, string pin, out string error)
    {
        var guard = PinGuard.For("rule:" + rule.Id);
        if (CooldownMessage(guard) is { } cooldown)
        {
            error = cooldown;
            return false;
        }

        var target = rule.Pin ?? AppState.Instance.Settings.Pin;
        if (target is not null && PinHasher.Verify(target, pin))
        {
            guard.Reset();
            error = "";
            return true;
        }

        guard.Fail();
        error = FailureMessage(guard, "PIN 不正确");
        return false;
    }

    public static bool VerifyGlobal(string pin, out string error)
    {
        var guard = PinGuard.For("global");
        if (CooldownMessage(guard) is { } cooldown)
        {
            error = cooldown;
            return false;
        }

        var target = AppState.Instance.Settings.Pin;
        if (target is not null && PinHasher.Verify(target, pin))
        {
            guard.Reset();
            error = "";
            return true;
        }

        guard.Fail();
        error = FailureMessage(guard, "PIN 不正确");
        return false;
    }

    public static bool VerifyAnswer(string answer, out string error)
    {
        var guard = PinGuard.For("answer");
        if (CooldownMessage(guard) is { } cooldown)
        {
            error = cooldown;
            return false;
        }

        var question = AppState.Instance.Settings.SecurityQuestion;
        if (question is null)
        {
            error = "没有设置密保问题，无法通过答案重置。";
            return false;
        }

        var presetIndex = question.Question == SecurityQuestions.MatrixQuestion ? 0 : -1;
        var candidate = SecurityQuestions.Canonicalize(presetIndex, answer);
        var record = new PinRecord
        {
            Iterations = question.Iterations,
            Salt = question.Salt,
            Hash = question.Hash,
        };

        if (PinHasher.Verify(record, candidate))
        {
            guard.Reset();
            error = "";
            return true;
        }

        guard.FailAnswer();
        error = FailureMessage(guard, "答案不正确");
        return false;
    }

    public static bool VerifyRecovery(string code, out string error)
    {
        var guard = PinGuard.For("recovery");
        if (CooldownMessage(guard) is { } cooldown)
        {
            error = cooldown;
            return false;
        }

        var record = AppState.Instance.Settings.Recovery;
        if (record is null)
        {
            error = "没有可用的恢复码。";
            return false;
        }

        if (PinHasher.Verify(record, RecoveryCode.Normalize(code)))
        {
            guard.Reset();
            error = "";
            return true;
        }

        guard.FailAnswer();
        error = FailureMessage(guard, "恢复码不正确");
        return false;
    }

    /// <summary>FR-13：规则有自己的 PIN 时只重置它；否则重置全局 PIN。</summary>
    public static void ResetPin(Rule? rule, string newPin)
    {
        if (rule is { Pin: not null })
        {
            rule.Pin = PinHasher.Create(newPin);
        }
        else
        {
            var settings = AppState.Instance.Settings;
            settings.Pin = PinHasher.Create(newPin);
            settings.PinLength = newPin.Length;
        }

        AppState.Instance.SaveInBackground();
    }

    public static string? CooldownMessage(PinGuard guard)
    {
        var remaining = guard.CooldownRemaining;
        return remaining > TimeSpan.Zero
            ? $"尝试次数过多，请 {Math.Ceiling(remaining.TotalSeconds)} 秒后再试。"
            : null;
    }

    private static string FailureMessage(PinGuard guard, string prefix)
    {
        var remaining = guard.CooldownRemaining;
        return remaining > TimeSpan.Zero
            ? $"{prefix}，已锁定 {Math.Ceiling(remaining.TotalSeconds)} 秒。"
            : $"{prefix}，还可尝试 {guard.RemainingTries} 次。";
    }
}
