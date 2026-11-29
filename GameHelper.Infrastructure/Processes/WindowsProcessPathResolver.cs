using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GameHelper.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace GameHelper.Infrastructure.Processes;

/// <summary>
/// Resolves live Windows process executable paths on demand.
/// </summary>
public sealed class WindowsProcessPathResolver : IProcessPathResolver
{
    private readonly ILogger<WindowsProcessPathResolver>? _logger;

    public WindowsProcessPathResolver(ILogger<WindowsProcessPathResolver>? logger = null)
    {
        _logger = logger;
    }

    internal static string? QueryExecutablePathWithLimitedAccess(int processId)
    {
        const uint processQueryLimitedInformation = 0x1000;
        const int errorInvalidParameter = 87;
        using var handle = NativeMethods.OpenProcess(processQueryLimitedInformation, false, processId);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            if (error == errorInvalidParameter) return null; // The process exited before OpenProcess.
            throw new Win32Exception(error);
        }

        return QueryFullProcessImageName(handle) ?? throw new Win32Exception();
    }

    public string? TryResolveExecutablePath(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return QueryFullProcessImageName(process.SafeHandle);
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Unable to resolve executable path for process {ProcessId}", processId);
            return null;
        }
    }

    /// <summary>
    /// Queries the full image path for a process handle. Shared with
    /// <see cref="WindowsProcessIdentityProbe"/> so the P/Invoke signature lives in one place.
    /// </summary>
    internal static string? QueryFullProcessImageName(SafeProcessHandle processHandle)
    {
        const int errorInsufficientBuffer = 122;
        const uint maxPath = 32768; // Includes the terminating null for an extended-length path.
        uint size = 1024;
        var sb = new StringBuilder((int)size);

        if (NativeMethods.QueryFullProcessImageNameNative(processHandle, 0, sb, ref size))
            return sb.ToString();
        if (Marshal.GetLastWin32Error() != errorInsufficientBuffer)
            return null;

        size = maxPath;
        sb.EnsureCapacity((int)size);
        return NativeMethods.QueryFullProcessImageNameNative(processHandle, 0, sb, ref size)
            ? sb.ToString()
            : null;
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int processId);

        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryFullProcessImageNameNative(
            SafeProcessHandle hProcess,
            uint dwFlags,
            StringBuilder lpExeName,
            ref uint lpdwSize);
    }
}
