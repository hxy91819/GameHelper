using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using GameHelper.Core.Abstractions;
using GameHelper.Core.Models;
using GameHelper.Core.Utilities;
using Microsoft.Extensions.Logging;

namespace GameHelper.Infrastructure.Controllers;

/// <summary>
/// Applies speed settings by generating a short-lived Cheat Engine table and opening it with the
/// user's Cheat Engine installation. No per-game .CT file is required.
/// </summary>
public sealed class CheatEngineSpeedController : IGameSpeedController
{
    private static readonly Lazy<string> s_speedScript = new(() =>
    {
        using var stream = typeof(CheatEngineSpeedController).Assembly.GetManifestResourceStream(
            "GameHelper.Infrastructure.Controllers.CheatEngineSpeed.lua") ??
            throw new InvalidOperationException("The embedded Cheat Engine speed script is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    });

    private readonly IGameConfiguration _configuration;
    private readonly ILogger<CheatEngineSpeedController> _logger;
    private readonly string _tableDirectory;
    private readonly Func<ProcessStartInfo, CheatEngineLaunchRegistry.ProcessIdentity> _launch;
    private readonly Func<int, long?> _readStartTime;
    private readonly CheatEngineLaunchRegistry _launches;

    public CheatEngineSpeedController(
        IGameConfiguration configuration,
        ILogger<CheatEngineSpeedController> logger)
        : this(configuration, logger, AppDataPath.GetCheatEngineTableDirectory(), LaunchProcess)
    {
    }

    internal CheatEngineSpeedController(
        IGameConfiguration configuration,
        ILogger<CheatEngineSpeedController> logger,
        string tableDirectory,
        Func<ProcessStartInfo, CheatEngineLaunchRegistry.ProcessIdentity> launch,
        Func<int, long?>? readStartTime = null)
    {
        _configuration = configuration;
        _logger = logger;
        _tableDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(tableDirectory));
        _launch = launch;
        _readStartTime = readStartTime ?? ReadStartTime;
        _launches = new(_tableDirectory, _readStartTime);
    }

    public bool ApplySpeed(int processId, double speedMultiplier)
        => ApplySpeed(processId, speedMultiplier, []);

    public bool ApplySpeed(int processId, double speedMultiplier, IReadOnlyList<SpeedHotkey> hotkeys)
    {
        if (processId <= 0)
        {
            _logger.LogWarning("Cannot apply game speed: invalid process ID {ProcessId}", processId);
            return false;
        }

        if (!double.IsFinite(speedMultiplier) || speedMultiplier <= 0)
        {
            _logger.LogWarning("Cannot apply game speed: invalid multiplier {Speed}", speedMultiplier);
            return false;
        }

        try
        {
            SpeedHotkey.Validate(hotkeys);
            var cheatEnginePath = _configuration.Read().CheatEngine?.Executable?.Trim();
            if (string.IsNullOrWhiteSpace(cheatEnginePath))
            {
                _logger.LogWarning(
                    "Game speed {Speed} is configured, but cheatEngine.executable is missing",
                    speedMultiplier);
                return false;
            }

            if (!Path.IsPathFullyQualified(cheatEnginePath) || !File.Exists(cheatEnginePath))
            {
                _logger.LogWarning("Cheat Engine executable was not found: {Path}", cheatEnginePath);
                return false;
            }

            using var gate = _launches.CreateGate(processId);
            // The other caller already owns this request. Don't block monitoring on a launch.
            try { if (!gate.WaitOne(0)) return false; }
            catch (AbandonedMutexException) { /* Owner exited mid-launch. The receipt is recoverable. */ }

            try { return TryLaunch(processId, speedMultiplier, hotkeys, cheatEnginePath); }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to request game speed {Speed} for PID {ProcessId} through Cheat Engine",
                speedMultiplier,
                processId);
            return false;
        }
    }

    private bool TryLaunch(int processId, double speed, IReadOnlyList<SpeedHotkey> hotkeys, string executable)
    {
        if (_readStartTime(processId) is not long targetStartTime)
            return false;
        if (_launches.HasOwner(processId, targetStartTime))
        {
            _logger.LogInformation("Reusing Cheat Engine for PID {ProcessId}; no new attach requested", processId);
            return false;
        }

        Directory.CreateDirectory(_tableDirectory);
        DeleteExpiredArtifacts("speed-*.ct", _ => true);
        DeleteExpiredArtifacts("speed-*.launch", _launches.CanRemoveReceipt);
        var tableId = Guid.NewGuid();
        var tablePath = _launches.TablePath(processId, tableId);
        WriteTableAtomically(tablePath, processId, targetStartTime, tableId, speed, hotkeys);
        if (_readStartTime(processId) != targetStartTime)
        {
            File.Delete(tablePath);
            return false;
        }

        _launches.Start(processId, targetStartTime, tableId, new ProcessStartInfo
        {
            FileName = executable,
            Arguments = $"\"{tablePath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? string.Empty
        }, _launch);
        _logger.LogInformation("Requested game speed {Speed} for PID {ProcessId} through Cheat Engine", speed, processId);
        return true;
    }

    private static long? ReadStartTime(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            var start = process.StartTime.ToFileTimeUtc();
            return process.HasExited ? null : start;
        }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static CheatEngineLaunchRegistry.ProcessIdentity LaunchProcess(ProcessStartInfo startInfo)
    {
        using var process = Process.Start(startInfo) ??
            throw new InvalidOperationException("Cheat Engine did not start.");
        return new(process.Id, process.StartTime.ToFileTimeUtc());
    }

    private static void WriteTableAtomically(string path, int processId, long targetStartTime, Guid tableId,
        double speedMultiplier, IReadOnlyList<SpeedHotkey> hotkeys)
    {
        var speed = speedMultiplier.ToString("R", CultureInfo.InvariantCulture);
        var bindings = string.Join(",\n", hotkeys.Select(binding =>
            "  {keys = {" + string.Join(",", binding.GetVirtualKeys()) + "}, speed = " +
            (binding.Speed?.ToString("R", CultureInfo.InvariantCulture) ?? "nil") + "}"));
        var lua = FormattableString.Invariant($"local targetPid = {processId}\nlocal targetStartLow = {(uint)targetStartTime}\nlocal targetStartHigh = {(uint)(targetStartTime >> 32)}\n") +
            $"local releaseEventName = '{CheatEngineLaunchRegistry.ReleasedEventName(tableId)}'\n" +
            $"local targetSpeed = {speed}\nlocal speedHotkeys = {{\n{bindings}\n}}\n" + s_speedScript.Value;
        var document = new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement("CheatTable", new XAttribute("CheatEngineTableVersion", 45),
                new XElement("CheatEntries"),
                new XElement("UserdefinedSymbols"),
                new XElement("LuaScript", new XCData(lua))));

        AtomicFile.Write(path, tempPath =>
        {
            using (var writer = new StreamWriter(tempPath, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                document.Save(writer);
            }
        }, temporaryPath: path + ".tmp");
    }

    private void DeleteExpiredArtifacts(string pattern, Func<string, bool> canRemove)
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        foreach (var path in Directory.EnumerateFiles(_tableDirectory, pattern, SearchOption.TopDirectoryOnly))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(path) < cutoff && canRemove(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not remove expired Cheat Engine artifact {Path}", path);
            }
        }
    }
}
