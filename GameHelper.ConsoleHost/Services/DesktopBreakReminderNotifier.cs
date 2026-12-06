using System.Diagnostics;
using GameHelper.Core.Abstractions;
using GameHelper.Infrastructure.Notifications;
using Microsoft.Extensions.Logging;

namespace GameHelper.ConsoleHost.Services;

/// <summary>Owns the transient Desktop presenter without making monitoring depend on WPF or on the library window.</summary>
internal sealed class DesktopBreakReminderNotifier(ILogger<DesktopBreakReminderNotifier> logger,
    ILogger<WindowsBreakReminderNotifier> systemLogger) : IBreakReminderNotifier
{
    private readonly object _gate = new();
    private readonly WindowsBreakReminderNotifier _system = new(systemLogger);
    private Process? _overlay;
    private bool _disposed;

    public void Show(BreakReminderNotice notice)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Clear();
            if (!notice.UseSystemNotification && notice.GameWindow != 0 && notice.GameProcessId > 0 && TryShowOverlay(notice)) return;
            _system.Show(notice.Playtime, notice.BreakMinutes, notice.Sound);
        }
    }

    private bool TryShowOverlay(BreakReminderNotice notice)
    {
        var desktop = Path.Combine(AppContext.BaseDirectory, "desktop", "GameHelper.Desktop.exe");
        if (!File.Exists(desktop)) desktop = Path.Combine(AppContext.BaseDirectory, "GameHelper.Desktop.exe");
        if (!File.Exists(desktop)) return false;
        var request = new BreakOverlayRequest(notice.GameWindow, notice.GameProcessId, (long)notice.Playtime.TotalMinutes,
            notice.BreakMinutes, notice.Sound, Environment.TickCount64);
        try
        {
            _overlay = Process.Start(request.CreateStartInfo(desktop));
            return _overlay is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            logger.LogWarning(ex, "Could not start the break overlay; using the system notification instead");
            return false;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            StopOverlay();
            if (!_disposed) _system.Clear();
        }
    }

    private void StopOverlay()
    {
        if (_overlay is not { } overlay) return;
        try { if (!overlay.HasExited) overlay.Kill(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            logger.LogDebug(ex, "Break overlay has exited or will close at its own deadline");
        }
        finally { overlay.Dispose(); _overlay = null; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            StopOverlay();
            _system.Dispose();
        }
    }
}
