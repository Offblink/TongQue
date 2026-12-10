namespace TongQue.Core;

/// <summary>进程内的单例状态：配置、本次会话的解锁标记、暂停状态。</summary>
public sealed class AppState
{
    public static AppState Instance { get; } = new();

    public AppSettings Settings { get; private set; } = new();

    /// <summary>本次会话内设置窗口是否已解锁（首次运行/刚完成引导时为 true）。</summary>
    public bool SettingsUnlocked { get; set; }

    /// <summary>“暂停直到重启”只存在于本次登录，不落盘。</summary>
    public bool PausedUntilRestart { get; set; }

    public bool IsPaused =>
        PausedUntilRestart || (Settings.PausedUntil is { } until && until > DateTimeOffset.Now);

    public event Action? PauseChanged;
    public event Action? RulesChanged;

    public static void Load()
    {
        Instance.Settings = SettingsStore.Load();
        Instance.SettingsUnlocked = Instance.Settings.Pin is null;
    }

    public void Save() => SettingsStore.Save(Settings);

    public void SaveInBackground()
    {
        var snapshot = Settings;
        _ = Task.Run(() => SettingsStore.Save(snapshot));
    }

    public void Pause(TimeSpan? duration)
    {
        if (duration is { } span)
        {
            Settings.PausedUntil = DateTimeOffset.Now + span;
            PausedUntilRestart = false;
        }
        else
        {
            Settings.PausedUntil = null;
            PausedUntilRestart = true;
        }

        SaveInBackground();
        PauseChanged?.Invoke();
    }

    public void Resume()
    {
        Settings.PausedUntil = null;
        PausedUntilRestart = false;
        SaveInBackground();
        PauseChanged?.Invoke();
    }

    public void NotifyRulesChanged() => RulesChanged?.Invoke();
}
