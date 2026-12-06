using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using GameHelper.Core.Utilities;
using Microsoft.Win32.SafeHandles;

namespace GameHelper.Infrastructure.Processes;

/// <summary>Hands off the named job before resuming its first process.</summary>
internal static class ActionKeeperClient
{
    private const string Resource = "GameHelper.ActionKeeper.exe";
    private const string PipePrefix = "GameHelper.ActionKeeper.v1.";
    private static readonly Lazy<(byte[] Bytes, string Hash)> Image = new(ReadImage);

    internal static void Hold(string directory, Guid job)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var self = Process.GetCurrentProcess();
        // Mandatory integrity prevents a medium client from writing to an elevated keeper's
        // pipe. Existing jobs are still looked up by their recorded name, not by keeper scope.
        var key = FormattableString.Invariant($"{identity.User?.Value}|{self.SessionId}|{IntegritySid(identity.AccessToken)}|{Path.GetFullPath(directory).ToUpperInvariant()}");
        var scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];
        var name = PipePrefix + scope;
        if (TryHold(name, job, 0)) return;

        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(15))
        {
            using var process = Launch(directory, scope);
            // In a competing startup the elected worker owns the mutex. The losing worker
            // exits without changing jobs, and this caller still retries the shared pipe.
            for (var attempt = 0; attempt < 10; attempt++)
                if (TryHold(name, job, 100)) return;
        }
        throw new TimeoutException("配套进程托管启动超时。");
    }

    private static bool TryHold(string name, Guid job, int timeoutMs)
    {
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try { pipe.Connect(timeoutMs); }
        catch (TimeoutException) { return false; }

        try
        {
            // Never send ownership material to an unverified peer. A keeper exiting at its
            // idle deadline can disappear between Connect and PID lookup; elect a new one.
            if (!Ipc.GameLibraryPipe.TryEnsurePipeOwnedByCurrentUser(pipe)) return false;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var id = Encoding.ASCII.GetBytes(job.ToString("N"));
            pipe.WriteAsync(id, deadline.Token).AsTask().GetAwaiter().GetResult();
            var reply = new byte[1];
            pipe.ReadExactlyAsync(reply, deadline.Token).AsTask().GetAwaiter().GetResult();
            if (reply[0] != 1) throw new InvalidOperationException("无法接管配套进程树。");
            return true;
        }
        catch (IOException) { return false; } // The empty keeper may be shutting down.
    }

    private static Process Launch(string directory, string scope)
    {
        var image = Image.Value;
        var path = Path.Combine(directory, $"GameHelper.ActionKeeper.{image.Hash[..16]}.exe");
        if (!File.Exists(path))
        {
            try { AtomicFile.Write(path, temp => File.WriteAllBytes(temp, image.Bytes)); }
            catch (IOException) when (File.Exists(path)) { /* Competing startup installed it. */ }
        }
        // Verify the shipped bytes and deny replacement while Windows opens the image.
        using var lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!Convert.ToHexString(SHA256.HashData(lease)).Equals(image.Hash, StringComparison.Ordinal))
            throw new InvalidDataException("配套进程托管程序校验失败。");
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = directory // Do not keep the runtime's publish directory open across an update.
        };
        start.ArgumentList.Add(scope);
        return Process.Start(start) ?? throw new InvalidOperationException("无法启动配套进程托管。");
    }

    private static (byte[] Bytes, string Hash) ReadImage()
    {
        using var source = typeof(ActionKeeperClient).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException("缺少配套进程托管程序。");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var image = bytes.ToArray();
        return (image, Convert.ToHexString(SHA256.HashData(image)));
    }

    private static string IntegritySid(SafeAccessTokenHandle token)
    {
        const int tokenIntegrityLevel = 25;
        const int size = 512; // TOKEN_MANDATORY_LABEL and a bounded Windows SID.
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!GetTokenInformation(token, tokenIntegrityLevel, buffer, size, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass,
        IntPtr buffer, int length, out int returned);
}
