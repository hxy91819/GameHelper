namespace GameHelper.Core.Abstractions;

public readonly record struct BreakReminderNotice(TimeSpan Playtime, int BreakMinutes, bool Sound,
    bool UseSystemNotification = false, nint GameWindow = default, int GameProcessId = 0);

/// <summary>Sends an informational break notification and clears pending notifications on reset.</summary>
public interface IBreakReminderNotifier : IDisposable
{
    void Show(BreakReminderNotice notice);
    void Clear();
}
