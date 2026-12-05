namespace GameHelper.Desktop.Input;

/// <summary>A library-owned lifetime signal. It never participates in single-instance election.</summary>
internal sealed class DesktopControllerOwnership : IDisposable
{
    private Mutex? _signal;

    private DesktopControllerOwnership(Mutex signal) => _signal = signal;

    internal static string SignalName(string libraryName) => libraryName + ".ControllerOwnership";

    // Only the UI creates the signal, so a normal desktop can claim it even when the tray runs elevated.
    // Claim and release both run on the UI dispatcher, as required for a Windows mutex.
    internal static DesktopControllerOwnership Claim(string libraryName)
    {
        var signal = new Mutex(false, SignalName(libraryName));
        try
        {
            try { signal.WaitOne(); }
            catch (AbandonedMutexException) { /* Windows transferred ownership from the crashed UI. */ }
            return new(signal);
        }
        catch { signal.Dispose(); throw; }
    }

    /// <returns>False if no ownership signal exists. Otherwise waits for release and returns true.</returns>
    internal static Task<bool> WaitForReleaseAsync(string libraryName, CancellationToken cancellationToken)
    {
        if (!Mutex.TryOpenExisting(SignalName(libraryName), out var signal)) return Task.FromResult(false);
        // A mutex must be released by the thread that acquires it. Wait on a dedicated worker
        // rather than block the dispatcher or occupy the thread pool for the lifetime of the UI.
        return Task.Factory.StartNew(() =>
        {
            using (signal)
            {
                try
                {
                    if (WaitHandle.WaitAny([cancellationToken.WaitHandle, signal]) == 0)
                        cancellationToken.ThrowIfCancellationRequested();
                }
                catch (AbandonedMutexException) { /* Crash is a valid handoff. We now own the signal. */ }
                signal.ReleaseMutex();
                return true;
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public void Dispose()
    {
        var signal = _signal;
        _signal = null;
        if (signal is null) return;
        try { signal.ReleaseMutex(); }
        finally { signal.Dispose(); }
    }
}
