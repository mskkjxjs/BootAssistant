using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BootAssistant.Core.Models;
using BootAssistant.Core.Services;
using Microsoft.Win32.SafeHandles;

namespace BootAssistant.Runner;

public sealed record ProcessExecutionResult(
    int ExitCode,
    RunStatus FinalStatus,
    long DurationMs,
    string OutputSummary,
    string ErrorSummary);

/// <summary>
/// Launches child processes using Win32 <c>CreateProcessW</c> with:
/// 1) <c>CREATE_NO_WINDOW</c> + <c>STARTF_USESHOWWINDOW (SW_HIDE)</c> so both console and GUI processes stay hidden,
/// 2) Win32 Job Object (<c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c>) assigned while suspended so timeouts/cancellations kill the entire process tree,
/// 3) Real-time async stdout/stderr pipe readers with UTF-8 / OEM fallback decoding.
/// </summary>
public static partial class Win32ProcessRunner
{
    private const uint CreateNoWindow = 0x08000000;
    private const uint CreateSuspended = 0x00000004;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint StartfUseShowWindow = 0x00000001;
    private const uint StartfUseStdHandles = 0x00000100;
    private const short SwHide = 0;
    private const short SwShowNormal = 1;
    private const short SwShowMinimized = 2;
    private const short SwShowMaximized = 3;
    private const short SwShowMinNoActive = 7;
    private const uint HandleFlagInherit = 0x00000001;
    private const int JobObjectExtendedLimitInformationClass = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public int bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoW
    {
        public int cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public uint dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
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

    private sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(IntPtr processHandle)
        {
            SafeWaitHandle = new SafeWaitHandle(processHandle, ownsHandle: false);
        }
    }

    private readonly record struct LaunchedHandles(
        IntPtr ProcessHandle,
        IntPtr JobHandle,
        IntPtr StdOutRead,
        IntPtr StdErrRead);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreatePipe(
        out IntPtr hReadPipe,
        out IntPtr hWritePipe,
        ref SecurityAttributes lpPipeAttributes,
        uint nSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CreateProcessW(
        string? lpApplicationName,
        char* lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags,
        void* lpEnvironment,
        string? lpCurrentDirectory,
        ref StartupInfoW lpStartupInfo,
        out ProcessInformation lpProcessInformation);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateJobObjectW(IntPtr lpJobAttributes, IntPtr lpName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(
        IntPtr hJob,
        int jobObjectInfoClass,
        void* lpJobObjectInfo,
        uint cbJobObjectInfoLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(IntPtr hJob, uint uExitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint ResumeThread(IntPtr hThread);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr hObject);

    public static async Task<ProcessExecutionResult> ExecuteAsync(
        ResolvedInvocation invocation,
        TaskExecutionOptions options,
        StreamWriter? logWriter,
        CancellationToken externalKillToken)
    {
        Lock logLock = new();
        StringBuilder outSummary = new(512);
        StringBuilder errSummary = new(512);
        Stopwatch sw = Stopwatch.StartNew();

        LaunchedHandles handles = StartProcessWithJobAndPipes(invocation, options);
        IntPtr procHandle = handles.ProcessHandle;
        IntPtr jobHandle = handles.JobHandle;
        IntPtr stdOutRead = handles.StdOutRead;
        IntPtr stdErrRead = handles.StdErrRead;

        try
        {
            Task pumpOut = options.CaptureOutput && stdOutRead != IntPtr.Zero
                ? PumpPipeAsync(stdOutRead, isError: false, logWriter, logLock, outSummary)
                : Task.CompletedTask;

            Task pumpErr = options.CaptureOutput && stdErrRead != IntPtr.Zero
                ? PumpPipeAsync(stdErrRead, isError: true, logWriter, logLock, errSummary)
                : Task.CompletedTask;

            // SafeFileHandle inside PumpPipeAsync now owns stdOutRead / stdErrRead
            stdOutRead = IntPtr.Zero;
            stdErrRead = IntPtr.Zero;

            RunStatus finalStatus;
            int exitCode;

            try
            {
                using CancellationTokenSource timeoutCts = options.TimeoutSeconds > 0
                    ? new CancellationTokenSource(TimeSpan.FromSeconds(options.TimeoutSeconds))
                    : new CancellationTokenSource();

                using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                    timeoutCts.Token,
                    externalKillToken);

                bool exitedNormally = await WaitForProcessHandleAsync(procHandle, linkedCts.Token).ConfigureAwait(false);
                if (!exitedNormally)
                {
                    if (jobHandle != IntPtr.Zero)
                    {
                        _ = TerminateJobObject(jobHandle, 0xFFFFFFFF);
                    }

                    _ = WaitForSingleObject(procHandle, 3000);
                    finalStatus = externalKillToken.IsCancellationRequested ? RunStatus.Killed : RunStatus.TimedOut;
                    exitCode = -1;
                }
                else
                {
                    // Script exited normally: clear KILL_ON_JOB_CLOSE before closing the job handle
                    // so any detached desktop apps intentionally started by the script (e.g. Start-Process App.exe) keep running!
                    if (jobHandle != IntPtr.Zero)
                    {
                        ClearKillOnCloseFlag(jobHandle);
                    }

                    GetExitCodeProcess(procHandle, out uint rawCode);
                    exitCode = unchecked((int)rawCode);
                    finalStatus = exitCode == 0 ? RunStatus.Succeeded : RunStatus.Failed;
                }
            }
            finally
            {
                CloseIfValid(ref procHandle);
            }

            await Task.WhenAny(Task.WhenAll(pumpOut, pumpErr), Task.Delay(2000)).ConfigureAwait(false);
            sw.Stop();

            return new ProcessExecutionResult(
                exitCode,
                finalStatus,
                sw.ElapsedMilliseconds,
                outSummary.ToString().Trim(),
                errSummary.ToString().Trim());
        }
        finally
        {
            CloseIfValid(ref stdOutRead);
            CloseIfValid(ref stdErrRead);
            CloseIfValid(ref procHandle);
            CloseIfValid(ref jobHandle);
        }
    }

    private static unsafe LaunchedHandles StartProcessWithJobAndPipes(
        ResolvedInvocation invocation,
        TaskExecutionOptions options)
    {
        IntPtr stdOutRead = IntPtr.Zero;
        IntPtr stdOutWrite = IntPtr.Zero;
        IntPtr stdErrRead = IntPtr.Zero;
        IntPtr stdErrWrite = IntPtr.Zero;
        IntPtr stdInRead = IntPtr.Zero;
        IntPtr stdInWrite = IntPtr.Zero;
        IntPtr jobHandle = IntPtr.Zero;

        try
        {
            SecurityAttributes sa = new()
            {
                nLength = sizeof(SecurityAttributes),
                lpSecurityDescriptor = IntPtr.Zero,
                bInheritHandle = 1,
            };

            // Console script interpreters (powershell.exe / cmd.exe / python.exe / node.exe / cscript.exe) always run hidden
            // when launching scripts so no console black box flashes, while direct .exe targets follow options.WindowStyle directly
            // (and scripts read BOOTASSISTANT_WINDOW_STYLE for any GUI apps they spawn).
            bool isDirectExe = invocation.EffectiveType == ScriptType.Executable;
            short showWindowFlag = isDirectExe
                ? options.WindowStyle switch
                {
                    TaskWindowStyle.Hidden => SwHide,
                    TaskWindowStyle.Minimized => SwShowMinNoActive,
                    TaskWindowStyle.Maximized => SwShowMaximized,
                    _ => SwShowNormal,
                }
                : (options.WindowStyle == TaskWindowStyle.Hidden ? SwHide : SwHide);

            StartupInfoW si = new()
            {
                cb = sizeof(StartupInfoW),
                dwFlags = StartfUseShowWindow,
                wShowWindow = showWindowFlag,
            };

            bool inheritHandles = false;
            if (options.CaptureOutput)
            {
                if (!CreatePipe(out stdOutRead, out stdOutWrite, ref sa, 0) ||
                    !CreatePipe(out stdErrRead, out stdErrWrite, ref sa, 0) ||
                    !CreatePipe(out stdInRead, out stdInWrite, ref sa, 0))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create stdout/stderr pipes.");
                }

                SetHandleInformation(stdOutRead, HandleFlagInherit, 0);
                SetHandleInformation(stdErrRead, HandleFlagInherit, 0);
                SetHandleInformation(stdInWrite, HandleFlagInherit, 0);
                CloseIfValid(ref stdInWrite);

                si.dwFlags |= StartfUseStdHandles;
                si.hStdOutput = stdOutWrite;
                si.hStdError = stdErrWrite;
                si.hStdInput = stdInRead;
                inheritHandles = true;
            }

            jobHandle = CreateKillOnCloseJob();

            string commandLine = BuildCommandLine(invocation.ExecutablePath, invocation.RawArguments);
            char[] mutableCmd = (commandLine + '\0').ToCharArray();
            byte[] envBlock = BuildUnicodeEnvironmentBlock(invocation.InjectedEnvironment);

            uint creationFlags = CreateSuspended | CreateUnicodeEnvironment;
            if (!isDirectExe || options.WindowStyle == TaskWindowStyle.Hidden)
            {
                creationFlags |= CreateNoWindow;
            }

            string? workDir = Directory.Exists(invocation.WorkingDirectory) ? invocation.WorkingDirectory : null;

            ProcessInformation pi;
            fixed (char* pCmd = mutableCmd)
            fixed (byte* pEnv = envBlock)
            {
                bool started = CreateProcessW(
                    null,
                    pCmd,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    inheritHandles,
                    creationFlags,
                    pEnv,
                    workDir,
                    ref si,
                    out pi);

                if (!started)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to launch '{invocation.ExecutablePath}'.");
                }
            }

            // Close child-side pipe ends in parent immediately so EOF triggers when child terminates
            CloseIfValid(ref stdOutWrite);
            CloseIfValid(ref stdErrWrite);
            CloseIfValid(ref stdInRead);

            try
            {
                if (jobHandle != IntPtr.Zero)
                {
                    _ = AssignProcessToJobObject(jobHandle, pi.hProcess);
                }

                _ = ResumeThread(pi.hThread);
            }
            finally
            {
                CloseIfValid(ref pi.hThread);
            }

            LaunchedHandles result = new(pi.hProcess, jobHandle, stdOutRead, stdErrRead);
            // Ownership transferred to caller
            jobHandle = IntPtr.Zero;
            stdOutRead = IntPtr.Zero;
            stdErrRead = IntPtr.Zero;
            return result;
        }
        catch
        {
            CloseIfValid(ref stdOutRead);
            CloseIfValid(ref stdOutWrite);
            CloseIfValid(ref stdErrRead);
            CloseIfValid(ref stdErrWrite);
            CloseIfValid(ref stdInRead);
            CloseIfValid(ref stdInWrite);
            CloseIfValid(ref jobHandle);
            throw;
        }
    }

    private static unsafe IntPtr CreateKillOnCloseJob()
    {
        IntPtr hJob = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
        if (hJob == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        JobObjectExtendedLimitInformation info = default;
        info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
        if (!SetInformationJobObject(hJob, JobObjectExtendedLimitInformationClass, &info, (uint)sizeof(JobObjectExtendedLimitInformation)))
        {
            CloseHandle(hJob);
            return IntPtr.Zero;
        }

        return hJob;
    }

    private static unsafe void ClearKillOnCloseFlag(IntPtr hJob)
    {
        JobObjectExtendedLimitInformation info = default;
        info.BasicLimitInformation.LimitFlags = 0;
        _ = SetInformationJobObject(hJob, JobObjectExtendedLimitInformationClass, &info, (uint)sizeof(JobObjectExtendedLimitInformation));
    }

    private static async Task<bool> WaitForProcessHandleAsync(IntPtr processHandle, CancellationToken cancellationToken)
    {
        using ProcessWaitHandle waitHandle = new(processHandle);
        TaskCompletionSource<bool> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        RegisteredWaitHandle reg = ThreadPool.RegisterWaitForSingleObject(
            waitHandle,
            static (state, _) => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
            tcs,
            Timeout.Infinite,
            executeOnlyOnce: true);

        try
        {
            await using CancellationTokenRegistration ctr = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(false),
                tcs);

            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            reg.Unregister(null);
        }
    }

    private static async Task PumpPipeAsync(
        IntPtr pipeReadHandle,
        bool isError,
        StreamWriter? logWriter,
        Lock logLock,
        StringBuilder summaryBuilder)
    {
        using SafeFileHandle safeHandle = new(pipeReadHandle, ownsHandle: true);
        using FileStream stream = new(safeHandle, FileAccess.Read, bufferSize: 4096, isAsync: false);

        byte[] readBuf = new byte[4096];
        MemoryStream lineBuffer = new(512);
        string tag = isError ? "ERR" : "OUT";

        while (true)
        {
            int bytesRead;
            try
            {
                bytesRead = await Task.Run(() => stream.Read(readBuf, 0, readBuf.Length)).ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            if (bytesRead <= 0)
            {
                break;
            }

            for (int i = 0; i < bytesRead; i++)
            {
                byte b = readBuf[i];
                if (b == (byte)'\n')
                {
                    FlushDecodedLine(lineBuffer, tag, logWriter, logLock, summaryBuilder);
                }
                else if (b != (byte)'\r')
                {
                    lineBuffer.WriteByte(b);
                }
            }
        }

        if (lineBuffer.Length > 0)
        {
            FlushDecodedLine(lineBuffer, tag, logWriter, logLock, summaryBuilder);
        }
    }

    private static void FlushDecodedLine(
        MemoryStream lineBuffer,
        string tag,
        StreamWriter? logWriter,
        Lock logLock,
        StringBuilder summaryBuilder)
    {
        ReadOnlySpan<byte> span = lineBuffer.GetBuffer().AsSpan(0, (int)lineBuffer.Length);
        string decoded = TextEncodings.DecodeProcessOutput(span);
        lineBuffer.SetLength(0);

        if (summaryBuilder.Length < 400 && !string.IsNullOrWhiteSpace(decoded))
        {
            if (summaryBuilder.Length > 0)
            {
                summaryBuilder.Append(' ');
            }

            int remaining = 400 - summaryBuilder.Length;
            summaryBuilder.Append(decoded.Length <= remaining ? decoded : decoded[..remaining]);
        }

        if (logWriter is not null)
        {
            lock (logLock)
            {
                logWriter.Write('[');
                logWriter.Write(DateTime.Now.ToString("HH:mm:ss.fff"));
                logWriter.Write("] [");
                logWriter.Write(tag);
                logWriter.Write("] ");
                logWriter.WriteLine(decoded);
                logWriter.Flush();
            }
        }
    }

    private static string BuildCommandLine(string executablePath, string rawArguments)
    {
        string quotedExe = InterpreterResolver.QuoteArgument(executablePath);
        return string.IsNullOrWhiteSpace(rawArguments)
            ? quotedExe
            : $"{quotedExe} {rawArguments}";
    }

    private static byte[] BuildUnicodeEnvironmentBlock(Dictionary<string, string> overrides)
    {
        SortedDictionary<string, string> merged = new(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string k && entry.Value is string v && !string.IsNullOrEmpty(k))
            {
                merged[k] = v;
            }
        }

        foreach ((string k, string v) in overrides)
        {
            if (!string.IsNullOrWhiteSpace(k))
            {
                merged[k] = v;
            }
        }

        StringBuilder sb = new(4096);
        foreach ((string k, string v) in merged)
        {
            sb.Append(k).Append('=').Append(v).Append('\0');
        }
        sb.Append('\0');

        return Encoding.Unicode.GetBytes(sb.ToString());
    }

    private static void CloseIfValid(ref IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            CloseHandle(handle);
            handle = IntPtr.Zero;
        }
    }
}
