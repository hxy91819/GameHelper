using GameHelper.Desktop.Input;

namespace GameHelper.Tests;

public sealed class TrayControllerWakeTests
{
    private const ControllerAction Chord = ControllerAction.ModeModifier | ControllerAction.Menu;

    [Fact]
    public void TrayAcceptsOnlyChordAndRequiresReleaseBeforeRepeat()
    {
        var source = new Source();
        var wakes = 0;
        using var listener = new TrayControllerWake(() => source, () => wakes++);
        listener.Poll(false);
        source.Buttons = ControllerAction.Confirm;
        listener.Poll(false);
        Assert.Equal(0, wakes);
        source.Buttons = Chord;
        listener.Poll(false); listener.Poll(false);
        Assert.Equal(1, wakes);
        source.Buttons = ControllerAction.Menu;
        listener.Poll(false);
        source.Buttons = Chord;
        listener.Poll(false);
        Assert.Equal(1, wakes);
        source.Buttons = 0; listener.Poll(false);
        source.Buttons = Chord; listener.Poll(false);
        Assert.Equal(2, wakes);
    }

    [Fact]
    public void ClosedLibraryDiscoversNewDevicesAtIdleRateAndKeepsConnectedChordResponsive()
    {
        var source = new Source { Connected = false };
        var wakes = 0;
        using var listener = new TrayControllerWake(() => source, () => wakes++);

        Assert.Equal(TimeSpan.FromMilliseconds(250), listener.Poll(false));
        source.Connected = true;
        source.Buttons = Chord;
        Assert.Equal(TimeSpan.FromMilliseconds(50), listener.Poll(false));
        Assert.Equal(0, wakes); // A newly connected controller must release a held chord first.
        source.Buttons = 0;
        listener.Poll(false);
        source.Buttons = Chord;
        listener.Poll(false);
        Assert.Equal(1, wakes);
        source.Connected = false;
        Assert.Equal(TimeSpan.FromMilliseconds(250), listener.Poll(false));
    }

    [Fact]
    public void LibraryPresenceReleasesDevicesAndReopeningDoesNotReplayHeldChord()
    {
        var sources = new List<Source>();
        var wakes = 0;
        using var listener = new TrayControllerWake(() =>
        {
            var source = new Source { Buttons = Chord };
            sources.Add(source); return source;
        }, () => wakes++);
        Assert.Null(listener.Poll(true));
        Assert.Empty(sources);
        listener.Poll(false);
        Assert.Equal(0, wakes);
        var reads = sources[0].Reads;
        Assert.Null(listener.Poll(true));
        Assert.True(sources[0].Disposed);
        Assert.Equal(reads, sources[0].Reads);
        listener.Poll(false);
        Assert.Equal(2, sources.Count);
        Assert.Equal(0, wakes);
        sources[1].Buttons = 0; listener.Poll(false);
        sources[1].Buttons = Chord; listener.Poll(false);
        Assert.Equal(1, wakes);
        listener.Dispose();
        Assert.All(sources, source => Assert.True(source.Disposed));
    }

    private sealed class Source : IControllerSource
    {
        internal ControllerAction Buttons;
        internal bool Connected = true;
        internal bool Disposed;
        internal int Reads;
        public IReadOnlyList<ControllerState> Read()
        {
            Reads++;
            return Connected ? [new(1, ControllerKind.Xbox, Buttons)] : [];
        }
        public void Dispose() => Disposed = true;
    }
}
