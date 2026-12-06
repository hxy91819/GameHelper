using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameHelper.Core.Utilities;

namespace GameHelper.Infrastructure.Controllers;

/// <summary>Remembers only GameHelper launches across host restarts, not arbitrary CE windows.</summary>
internal sealed class CheatEngineLaunchRegistry(string directory, Func<int, long?> readStartTime)
{
    internal sealed record ProcessIdentity(int Pid, long StartTime);
    private sealed record Launch(long TargetStartTime, Guid TableId, string Executable, ProcessIdentity? Owner);

    internal Mutex CreateGate(int pid)
    {
        var key = directory.ToUpperInvariant() + "|" + pid.ToString(CultureInfo.InvariantCulture);
        return new Mutex(false, "GameHelper.Speed.Launch." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))));
    }

    internal bool HasOwner(int pid, long targetStartTime)
    {
        var path = ReceiptPath(pid, targetStartTime);
        Launch? launch;
        try { launch = JsonSerializer.Deserialize<Launch>(File.ReadAllText(path)); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (JsonException) { return false; }
        if (launch is null || launch.TargetStartTime != targetStartTime || launch.TableId == Guid.Empty)
            return false;

        // Only needed if the host was stopped between Process.Start and writing its result.
        var owner = launch.Owner ?? FindInterruptedLaunch(launch.Executable, TablePath(pid, launch.TableId));
        if (owner is null || readStartTime(owner.Pid) != owner.StartTime || HasReleased(launch.TableId))
            return false;

        if (launch.Owner is null) Remember(pid, launch with { Owner = owner });
        return true;
    }

    internal void Start(int pid, long targetStartTime, Guid tableId, ProcessStartInfo info,
        Func<ProcessStartInfo, ProcessIdentity> start)
    {
        var launch = new Launch(targetStartTime, tableId, info.FileName, null);
        Remember(pid, launch);
        // If anything interrupts Start, retain the reservation so the next host can
        // reconcile the exact table argument instead of starting another CE blindly.
        var owner = start(info);
        Remember(pid, launch with { Owner = owner });
    }

    internal string TablePath(int pid, Guid tableId) => Path.Combine(directory, $"speed-{pid}-{tableId:N}.ct");
    internal static string ReleasedEventName(Guid tableId) => $"GameHelper.Speed.Release.{tableId:N}";
    private string ReceiptPath(int pid, long startTime) =>
        Path.Combine(directory, FormattableString.Invariant($"speed-{pid}-{startTime}.launch"));

    private void Remember(int pid, Launch launch) =>
        AtomicFile.Write(ReceiptPath(pid, launch.TargetStartTime),
            temporary => File.WriteAllText(temporary, JsonSerializer.Serialize(launch)));

    internal bool CanRemoveReceipt(string path)
    {
        var parts = Path.GetFileNameWithoutExtension(path).Split('-');
        return parts.Length != 3
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
            || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var start)
            || readStartTime(pid) != start;
    }

    private static bool HasReleased(Guid tableId)
    {
        if (!EventWaitHandle.TryOpenExisting(ReleasedEventName(tableId), out var signal))
            return false; // CE may still be opening the table or waiting for Lua approval.
        using (signal) return signal.WaitOne(0);
    }

    private ProcessIdentity? FindInterruptedLaunch(string executable, string table)
    {
        var arguments = $" \"{table}\"";
        using var search = new ManagementObjectSearcher("SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process");
        using var processes = search.Get();
        foreach (ManagementObject process in processes)
        {
            using (process)
            {
                // Process.Start generated this exact executable and one quoted table argument.
                if (!string.Equals(process["ExecutablePath"] as string, executable, StringComparison.OrdinalIgnoreCase)
                    || process["CommandLine"] is not string command
                    || !string.Equals(command, $"\"{executable}\"{arguments}", StringComparison.OrdinalIgnoreCase)
                    || process["ProcessId"] is not uint pid || pid > int.MaxValue)
                    continue;
                if (readStartTime((int)pid) is long startTime) return new((int)pid, startTime);
            }
        }
        return null;
    }
}
