using GameHelper.Infrastructure.Notifications;

namespace GameHelper.Tests;

public sealed class BreakOverlayRequestTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RequestRoundTripsTheTargetAndSoundSwitch(bool sound)
    {
        var reminder = new BreakOverlayRequest((nint)4567, 321, 40, 5, sound, 123456);
        var start = reminder.CreateStartInfo("GameHelper.Desktop.exe");
        Assert.True(start.CreateNoWindow);
        Assert.False(start.UseShellExecute);
        Assert.True(BreakOverlayRequest.TryParse(start.ArgumentList.ToArray(), out var parsed));
        Assert.Equal(reminder, parsed);
    }

    [Fact]
    public void StaleOrFutureRequestsNeverShow()
    {
        var request = new BreakOverlayRequest((nint)4567, 321, 40, 5, false, 123456);
        Assert.False(request.IsFresh(123455));
        Assert.True(request.IsFresh(123456));
        Assert.True(request.IsFresh(131455));
        Assert.False(request.IsFresh(131456));
        Assert.False(BreakOverlayRequest.TryParse([BreakOverlayRequest.Command, "0", "321", "40", "5", "1", "123456"], out _));
    }
}
