namespace TongQue.Core;

/// <summary>PIN / 密保答案的错误计数与冷却。5 次 → 30 秒；累计 10 次 → 5 分钟。</summary>
public sealed class PinGuard
{
    private static readonly Dictionary<string, PinGuard> Guards = new(StringComparer.Ordinal);
    private static readonly object Gate = new();

    private int _fails;
    private DateTimeOffset _cooldownUntil = DateTimeOffset.MinValue;

    public static PinGuard For(string key)
    {
        lock (Gate)
        {
            if (!Guards.TryGetValue(key, out var guard))
            {
                guard = new PinGuard();
                Guards[key] = guard;
            }

            return guard;
        }
    }

    public TimeSpan CooldownRemaining =>
        _cooldownUntil > DateTimeOffset.Now ? _cooldownUntil - DateTimeOffset.Now : TimeSpan.Zero;

    public int RemainingTries => Math.Max(0, 5 - (_fails % 5));

    public void Fail()
    {
        _fails++;
        if (_fails == 5)
            _cooldownUntil = DateTimeOffset.Now.AddSeconds(30);
        else if (_fails >= 10)
            _cooldownUntil = DateTimeOffset.Now.AddMinutes(5);
    }

    /// <summary>密保答案：5 次错误直接 5 分钟。</summary>
    public void FailAnswer()
    {
        _fails++;
        if (_fails >= 5)
            _cooldownUntil = DateTimeOffset.Now.AddMinutes(5);
    }

    public void Reset()
    {
        _fails = 0;
        _cooldownUntil = DateTimeOffset.MinValue;
    }
}
