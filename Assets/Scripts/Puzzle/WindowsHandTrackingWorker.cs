using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal sealed class WindowsHandTrackingWorker : IDisposable
{
    private const uint UseStandardHandles = 0x100;
    private const uint CreateNoWindow = 0x08000000;
    private const uint CreateSuspended = 0x00000004;
    private const uint InheritHandle = 1;
    private const uint KillOnJobClose = 0x00002000;
    private const int ExtendedLimitInformation = 9;

    public readonly ConcurrentQueue<string> Output = new();
    public readonly ConcurrentQueue<string> Errors = new();
    private SafeFileHandle process;
    private SafeFileHandle job;
    private SafeFileHandle input;
    private SafeFileHandle output;
    private SafeFileHandle errors;

    public bool HasExited => WaitForExit(0);

    public WindowsHandTrackingWorker(string executable, string arguments)
    {
        SafeFileHandle childInput = null, childOutput = null, childErrors = null;
        try
        {
            job = CreateWorkerJob();
            OpenPipe(out childInput, out input, parentReads: false);
            OpenPipe(out output, out childOutput, parentReads: true);
            OpenPipe(out errors, out childErrors, parentReads: true);

            var startup = new StartupInfo
            {
                size = Marshal.SizeOf<StartupInfo>(),
                flags = UseStandardHandles,
                input = childInput.DangerousGetHandle(),
                output = childOutput.DangerousGetHandle(),
                errors = childErrors.DangerousGetHandle()
            };
            var command = new StringBuilder("\"" + executable + "\" " + arguments);
            if (!CreateProcess(executable, command, IntPtr.Zero, IntPtr.Zero, true, CreateNoWindow | CreateSuspended,
                    IntPtr.Zero, Path.GetDirectoryName(executable), ref startup, out var info))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            process = new SafeFileHandle(info.process, true);
            using var thread = new SafeFileHandle(info.thread, true);
            if (!AssignProcessToJobObject(job, process) || ResumeThread(thread) == uint.MaxValue)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            new Thread(() => ReadLines(output, Output)) { IsBackground = true }.Start();
            new Thread(() => ReadLines(errors, Errors)) { IsBackground = true }.Start();
        }
        catch
        {
            Terminate();
            Dispose();
            throw;
        }
        finally
        {
            childInput?.Dispose();
            childOutput?.Dispose();
            childErrors?.Dispose();
        }
    }

    private static SafeFileHandle CreateWorkerJob()
    {
        var handle = CreateJobObject(IntPtr.Zero, IntPtr.Zero);
        if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        var job = new SafeFileHandle(handle, true);
        var limits = new JobLimits { basic = new BasicJobLimits { flags = KillOnJobClose } };
        if (SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<JobLimits>()))
            return job;
        var error = Marshal.GetLastWin32Error();
        job.Dispose();
        throw new Win32Exception(error);
    }

    private static void OpenPipe(out SafeFileHandle read, out SafeFileHandle write, bool parentReads)
    {
        var security = new SecurityAttributes { size = Marshal.SizeOf<SecurityAttributes>(), inherit = true };
        if (!CreatePipe(out var readHandle, out var writeHandle, ref security, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        read = new SafeFileHandle(readHandle, true);
        write = new SafeFileHandle(writeHandle, true);
        if (!SetHandleInformation(parentReads ? read : write, InheritHandle, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static void ReadLines(SafeFileHandle handle, ConcurrentQueue<string> lines)
    {
        var buffer = new byte[4096];
        var characters = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];
        var decoder = Encoding.UTF8.GetDecoder();
        var line = new StringBuilder();
        try
        {
            while (ReadFile(handle, buffer, buffer.Length, out var bytes, IntPtr.Zero) && bytes > 0)
            {
                var count = decoder.GetChars(buffer, 0, bytes, characters, 0);
                for (var i = 0; i < count; i++)
                {
                    var character = characters[i];
                    if (character == '\n')
                    {
                        lines.Enqueue(line.ToString());
                        line.Clear();
                    }
                    else if (character != '\r') line.Append(character);
                }
            }
        }
        catch (ObjectDisposedException) { }
        if (line.Length > 0) lines.Enqueue(line.ToString());
    }

    public void Send(string command)
    {
        if (HasExited) return;
        var bytes = Encoding.UTF8.GetBytes(command + "\n");
        WriteFile(input, bytes, bytes.Length, out _, IntPtr.Zero);
    }

    public bool WaitForExit(uint milliseconds) => process == null || WaitForSingleObject(process, milliseconds) == 0;

    public void Terminate()
    {
        if (!HasExited) TerminateProcess(process, 1);
    }

    public void Dispose()
    {
        job?.Dispose();
        input?.Dispose();
        output?.Dispose();
        errors?.Dispose();
        process?.Dispose();
        process = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicJobLimits
    {
        public long processTime, jobTime;
        public uint flags;
        public UIntPtr minWorkingSet, maxWorkingSet;
        public uint activeProcessLimit;
        public UIntPtr affinity;
        public uint priorityClass, schedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public BasicJobLimits basic;
        public ulong readOperations, writeOperations, otherOperations, readBytes, writeBytes, otherBytes;
        public UIntPtr processMemoryLimit, jobMemoryLimit, peakProcessMemory, peakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int size;
        public IntPtr descriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool inherit;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int size;
        public IntPtr reserved, desktop, title;
        public uint x, y, xSize, ySize, xCountChars, yCountChars, fillAttribute, flags;
        public ushort showWindow, reservedSize;
        public IntPtr reservedData, input, output, errors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr process, thread;
        public uint processId, threadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateProcessW")]
    private static extern bool CreateProcess(string executable, StringBuilder commandLine, IntPtr processAttributes,
        IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string directory,
        ref StartupInfo startup, out ProcessInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out IntPtr readPipe, out IntPtr writePipe,
        ref SecurityAttributes attributes, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, IntPtr name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobLimits limits, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeFileHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(SafeFileHandle thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle handle, [Out] byte[] buffer, int length, out int count, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(SafeFileHandle handle, byte[] buffer, int length, out int count, IntPtr overlapped);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeFileHandle handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(SafeFileHandle handle, uint exitCode);

}
