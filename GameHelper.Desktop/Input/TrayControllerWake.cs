namespace GameHelper.Desktop.Input;

/// <summary>Listens only while the library is absent; never forwards ordinary input.</summary>
internal sealed class TrayControllerWake(Func<IControllerSource> createSource, Action wake) : IDisposable
{
    private static readonly TimeSpan ConnectedInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan DiscoveryInterval = TimeSpan.FromMilliseconds(250);
    private IControllerSource? source;
    private GlobalControllerChord? chord;

    /// <returns>Time until the next sample, or null when the library owns input.</returns>
    internal TimeSpan? Poll(bool libraryOpen)
    {
        if (libraryOpen) { Dispose(); return null; }
        if (source is null)
        {
            source = createSource();
            chord = new();
        }
        var devices = source.Read();
        if (chord!.Read(devices)) wake();
        return devices.Count == 0 ? DiscoveryInterval : ConnectedInterval;
    }

    public void Dispose()
    {
        var old = source;
        source = null; chord = null;
        old?.Dispose();
    }
}
