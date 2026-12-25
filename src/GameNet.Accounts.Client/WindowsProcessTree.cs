using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GameNet.Accounts.Client;

internal sealed class WindowsProcessTree : IDisposable
{
    private const uint CreateSuspended = 0x00000004;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint JobObjectBasicAccountingInformation = 1;
    private const uint JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const uint Infinite = 0xFFFFFFFF;
    private readonly object _sync = new();
    private IntPtr _jobHandle;

    private WindowsProcessTree(Process rootProcess, IntPtr jobHandle)
    {
        RootProcess = rootProcess;
        _jobHandle = jobHandle;
    }

    public Process RootProcess { get; }

    public int ActiveProcessCount
    {
        get
        {
            lock (_sync)
            {
                if (_jobHandle == IntPtr.Zero) return 0;

                var size = Marshal.SizeOf<JobObjectBasicAccountingInformation>();
                var memory = Marshal.AllocHGlobal(size);
                try
                {
                    if (!QueryInformationJobObject(
                        _jobHandle,
                        JobObjectBasicAccountingInformation,
                        memory,
                        checked((uint)size),
                        out _))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(),
                            "Windows could not read the managed process count.");
                    }

                    var information = Marshal.PtrToStructure<JobObjectBasicAccountingInformation>(memory);
                    return checked((int)information.ActiveProcesses);
                }
                finally
                {
                    Marshal.FreeHGlobal(memory);
                }
            }
        }
    }

    public static WindowsProcessTree Start(string executablePath, string? arguments = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Managed process trees are available only on Windows.");

        if (string.IsNullOrWhiteSpace(executablePath)
            || !Path.IsPathFullyQualified(executablePath)
            || executablePath.StartsWith(@"\\", StringComparison.Ordinal)
            || !File.Exists(executablePath))
            throw new ArgumentException("A fully-qualified local executable path is required.", nameof(executablePath));

        var jobHandle = CreateJobObjectW(IntPtr.Zero, null);
        if (jobHandle == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the launcher process job.");

        IntPtr processHandle = IntPtr.Zero;
        IntPtr threadHandle = IntPtr.Zero;
        var processCreated = false;
        try
        {
            ConfigureKillOnClose(jobHandle);
            var startupInfo = new StartupInfo { Size = (uint)Marshal.SizeOf<StartupInfo>() };
            var commandLine = new StringBuilder(Quote(executablePath)
                + (string.IsNullOrWhiteSpace(arguments) ? string.Empty : " " + arguments));

            if (!CreateProcessW(executablePath, commandLine, IntPtr.Zero, IntPtr.Zero, false,
                    CreateSuspended | CreateUnicodeEnvironment, IntPtr.Zero,
                    Path.GetDirectoryName(executablePath), ref startupInfo, out var info))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not create the launcher process.");

            processCreated = true;
            processHandle = info.Process;
            threadHandle = info.Thread;

            if (!AssignProcessToJobObject(jobHandle, processHandle))
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "Windows refused to place the launcher inside its managed process job.");

            if (ResumeThread(threadHandle) == Infinite)
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "Windows could not resume the managed launcher process.");

            var process = Process.GetProcessById(checked((int)info.ProcessId));
            var tree = new WindowsProcessTree(process, jobHandle);
            jobHandle = IntPtr.Zero;
            return tree;
        }
        catch
        {
            if (processCreated && processHandle != IntPtr.Zero)
            {
                _ = TerminateProcess(processHandle, 1);
                _ = WaitForSingleObject(processHandle, 5000);
            }
            throw;
        }
        finally
        {
            if (threadHandle != IntPtr.Zero) _ = CloseHandle(threadHandle);
            if (processHandle != IntPtr.Zero) _ = CloseHandle(processHandle);
            if (jobHandle != IntPtr.Zero) _ = CloseHandle(jobHandle);
        }
    }

    public void Dispose()
    {
        IntPtr handle;
        lock (_sync)
        {
            handle = _jobHandle;
            _jobHandle = IntPtr.Zero;
        }

        if (handle != IntPtr.Zero) _ = CloseHandle(handle);
        RootProcess.Dispose();
    }

    private static void ConfigureKillOnClose(IntPtr jobHandle)
    {
        var info = new JobObjectExtendedLimitInformation
        {
            BasicLimitInformation = new JobObjectBasicLimitInformation
            {
                LimitFlags = JobObjectLimitKillOnJobClose
            }
        };
        var size = Marshal.SizeOf<JobObjectExtendedLimitInformation>();
        var memory = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, memory, false);
            if (!SetInformationJobObject(jobHandle, JobObjectExtendedLimitInformation, memory, (uint)size))
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "Windows could not configure automatic process-tree termination.");
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public uint Size;
        public IntPtr Reserved;
        public IntPtr Desktop;
        public IntPtr Title;
        public uint X;
        public uint Y;
        public uint XSize;
        public uint YSize;
        public uint XCountChars;
        public uint YCountChars;
        public uint FillAttribute;
        public uint Flags;
        public ushort ShowWindow;
        public ushort Reserved2Size;
        public IntPtr Reserved2;
        public IntPtr StandardInput;
        public IntPtr StandardOutput;
        public IntPtr StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public uint ProcessId;
        public uint ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicAccountingInformation
    {
        public long TotalUserTime;
        public long TotalKernelTime;
        public long ThisPeriodTotalUserTime;
        public long ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount;
        public uint TotalProcesses;
        public uint ActiveProcesses;
        public uint TotalTerminatedProcesses;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr jobAttributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(
        IntPtr job,
        uint informationClass,
        IntPtr information,
        uint informationLength,
        out uint returnLength);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, uint informationClass, IntPtr information, uint length);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string applicationName, StringBuilder commandLine,
        IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint creationFlags,
        IntPtr environment, string? currentDirectory, ref StartupInfo startupInfo, out ProcessInformation processInformation);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
