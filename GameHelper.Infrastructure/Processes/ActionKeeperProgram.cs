// Built separately against the Windows inbox .NET Framework, without dependencies on the runtime's publish directory.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

internal static class ActionKeeperProgram
{
    private const string JobPrefix = "Local\\GameHelper.Action.";
    private const string PipePrefix = "GameHelper.ActionKeeper.v1.";

    private static int Main(string[] args)
    {
        Guid unused;
        if (args.Length != 1 || !Guid.TryParseExact(args[0], "N", out unused)) return 2;
        var name = PipePrefix + args[0];
        var mutexAcl = new MutexSecurity();
        using (var identity = WindowsIdentity.GetCurrent())
            mutexAcl.AddAccessRule(new MutexAccessRule(identity.User, MutexRights.FullControl, AccessControlType.Allow));
        bool created;
        using (var singleton = new Mutex(true, "Local\\" + name, out created, mutexAcl))
        {
            if (!created) return 0;
            try { ServeAsync(name).GetAwaiter().GetResult(); return 0; }
            finally { singleton.ReleaseMutex(); }
        }
    }

    private static async Task ServeAsync(string name)
    {
        var acl = new PipeSecurity();
        using (var identity = WindowsIdentity.GetCurrent())
            acl.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));
        var jobs = new Dictionary<Guid, Job>();
        var idle = Stopwatch.StartNew();
        try
        {
            while (true)
            {
                using (var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 256, 256, acl))
                {
                    try
                    {
                        var connect = pipe.WaitForConnectionAsync();
                        while (await Task.WhenAny(connect, Task.Delay(500)) != connect)
                        {
                            Sweep(jobs);
                            if (jobs.Count != 0) idle.Restart();
                            else if (idle.ElapsedMilliseconds >= 2000 && !connect.IsCompleted) return;
                        }
                        await connect;
                        idle.Restart();
                        await AcceptAsync(pipe, jobs);
                    }
                    catch (IOException) { /* Client exited or canceled. Keep other jobs. */ }
                    catch (UnauthorizedAccessException) { /* An inaccessible job cannot affect other jobs. */ }
                }
                Sweep(jobs);
            }
        }
        finally { foreach (var job in jobs.Values) job.Dispose(); }
    }

    private static async Task AcceptAsync(NamedPipeServerStream pipe, Dictionary<Guid, Job> jobs)
    {
        using (var stop = new CancellationTokenSource())
        {
            var bytes = new byte[32];
            var request = ReadRequestAsync(pipe, bytes);
            // .NET Framework pipe reads do not guarantee mid-read cancellation. Dispose
            // the pipe in the caller on timeout and observe any late failure independently.
            if (await Task.WhenAny(request, Task.Delay(2000, stop.Token)) != request)
            {
                _ = request.ContinueWith(failed => { _ = failed.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return;
            }
            stop.Cancel();
            if (!await request) return;
            Guid id;
            if (!Guid.TryParseExact(Encoding.ASCII.GetString(bytes), "N", out id)) return;
            if (!jobs.ContainsKey(id))
            {
                var job = Job.Open(JobPrefix + id.ToString("N", CultureInfo.InvariantCulture));
                if (job == null) { pipe.WriteByte(0); return; }
                jobs.Add(id, job);
            }
            pipe.WriteByte(1);
        }
    }

    private static async Task<bool> ReadRequestAsync(Stream pipe, byte[] bytes)
    {
        for (var count = 0; count < bytes.Length;)
        {
            var read = await pipe.ReadAsync(bytes, count, bytes.Length - count);
            if (read == 0) return false;
            count += read;
        }
        return true;
    }

    private static void Sweep(Dictionary<Guid, Job> jobs)
    {
        List<Guid> gone = null;
        foreach (var pair in jobs)
        {
            if (!pair.Value.Finished) continue;
            pair.Value.Dispose();
            if (gone == null) gone = new List<Guid>();
            gone.Add(pair.Key);
        }
        if (gone != null) foreach (var id in gone) jobs.Remove(id);
    }

    private sealed class Job : IDisposable
    {
        private readonly SafeFileHandle handle;
        private readonly EventWaitHandle go;
        private readonly Stopwatch registering = Stopwatch.StartNew();

        private Job(SafeFileHandle handle, EventWaitHandle go) { this.handle = handle; this.go = go; }

        internal static Job Open(string name)
        {
            var handle = OpenJobObject(4, false, name); // JOB_OBJECT_QUERY
            if (handle.IsInvalid) { handle.Dispose(); return null; }
            try { return new Job(handle, EventWaitHandle.OpenExisting(name + ".go", EventWaitHandleRights.Synchronize)); }
            catch (WaitHandleCannotBeOpenedException) { handle.Dispose(); return null; }
            catch { handle.Dispose(); throw; }
        }

        internal bool Finished
        {
            get
            {
                // Even if the runtime dies between assigning the child and sending go,
                // preserve any active process tree once the registration lease expires.
                if (!go.WaitOne(0) && registering.ElapsedMilliseconds < 30000) return false;
                Accounting result;
                return QueryInformationJobObject(handle, 1, out result, Marshal.SizeOf(typeof(Accounting)), IntPtr.Zero)
                    && result.ActiveProcesses == 0;
            }
        }

        public void Dispose() { go.Dispose(); handle.Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        public long UserTime, KernelTime, PeriodUserTime, PeriodKernelTime;
        public uint PageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle OpenJobObject(uint access, bool inherit, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int type, out Accounting info, int size, IntPtr returned);
}
