using System.Diagnostics;
using System.Globalization;

namespace GameHelper.Infrastructure.Notifications;

/// <summary>One transient presentation, with monotonic expiry to prevent stale reminders after slow startup.</summary>
public readonly record struct BreakOverlayRequest(nint GameWindow, int GameProcessId, long PlayMinutes,
    int BreakMinutes, bool Sound, long RequestedAt)
{
    public const string Command = "--break-overlay";
    public const int DisplayMilliseconds = 8000;
    public bool IsFresh(long now) => RequestedAt >= 0 && now >= RequestedAt && now - RequestedAt < DisplayMilliseconds;

    public ProcessStartInfo CreateStartInfo(string desktop)
    {
        var start = new ProcessStartInfo(desktop) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { Command, ((long)GameWindow).ToString(CultureInfo.InvariantCulture),
            GameProcessId.ToString(CultureInfo.InvariantCulture), PlayMinutes.ToString(CultureInfo.InvariantCulture),
            BreakMinutes.ToString(CultureInfo.InvariantCulture), Sound ? "1" : "0", RequestedAt.ToString(CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(arg);
        return start;
    }

    public static bool TryParse(string[] args, out BreakOverlayRequest request)
    {
        request = default;
        if (args is not [Command, var window, var pid, var play, var rest, "0" or "1", var timestamp] ||
            !nint.TryParse(window, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hwnd) || hwnd == 0 ||
            !int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out var processId) || processId == 0 ||
            !long.TryParse(play, NumberStyles.None, CultureInfo.InvariantCulture, out var playMinutes) || playMinutes == 0 ||
            !int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var breakMinutes) || breakMinutes == 0 ||
            !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var started)) return false;
        request = new(hwnd, processId, playMinutes, breakMinutes, args[5] == "1", started);
        return true;
    }
}
