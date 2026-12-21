// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Buffers.Binary;
using System.Collections;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RegisterAI;

/// <summary>
/// A client this process started, with its three standard streams. This is the one place
/// a client is started: directly and never through a shell, without a window, and in a
/// job of its own.
/// </summary>
/// <remarks>
/// <para>
/// The job is what ends the client when RegisterAI ends before it. This process holds the
/// only handle to it, and Windows ends whatever is in a job with
/// <c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c> when its last handle closes, whatever ended
/// the holder. The client is put in it by the creation itself, through
/// <c>PROC_THREAD_ATTRIBUTE_JOB_LIST</c>: a client created suspended and assigned
/// afterwards stays suspended for good when this process is ended between the two. An app
/// execution alias, which Windows will not start with a job list, joins a job right after
/// its start instead, a new one: the job of the refused start will not take it.
/// </para>
/// <para>
/// The job holds the client alone. <c>JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK</c> leaves out
/// whatever the client starts, so that lives on when RegisterAI ends, and also when
/// RegisterAI is done: closing the job ends nothing then, because the client has gone.
/// <c>ProcessStartInfo.KillOnParentExit</c> of .NET 11 sets
/// <c>JOB_OBJECT_LIMIT_BREAKAWAY_OK</c> in its place, under which everything the client
/// starts stays in the job and dies with it.
/// </para>
/// <para>
/// The client gets three handles, its standard input, output and error, and no other that
/// this process could pass on: a client that held this process's own output, or a process
/// it left behind, would keep that open for whoever reads it to its end.
/// </para>
/// </remarks>
internal sealed partial class ClientProcess : IDisposable
{
    // Windows' own names and numbers, from winbase.h, winnt.h and winerror.h.
    private const uint KillOnJobClose = 0x2000;
    private const uint SilentBreakaway = 0x1000;
    private const int ExtendedLimitInformation = 9;
    private const nuint HandleList = 0x00020002;
    private const nuint JobList = 0x0002000D;
    private const uint UseStandardHandles = 0x100;
    private const uint UnicodeEnvironment = 0x400;
    private const uint ExtendedStartupInfo = 0x00080000;
    private const uint NoWindow = 0x08000000;
    private const uint FileReadData = 0x1;
    private const uint FileExecute = 0x20;
    private const uint Synchronize = 0x00100000;
    private const int FileNotFound = 2;
    private const int AccessDenied = 5;
    private const int BadExeFormat = 193;
    private const int MachineTypeMismatch = 216;

    /// <summary>
    /// UTF-8 for the client's standard error, with U+FFFD for each byte that is not. Its
    /// mark makes the reader skip a UTF-8 mark at the very start. Nothing on that stream
    /// is read for an answer, so nothing on it fails a command, and it is said as it is.
    /// </summary>
    private static readonly UTF8Encoding LenientUtf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: false);

    private readonly JobHandle _job;
    private readonly ProcessEnd _process;
    private readonly AnonymousPipeServerStream _input;
    private readonly AnonymousPipeServerStream _output;
    private readonly AnonymousPipeServerStream _error;
    private readonly Utf8Check _outputCheck = new();

    private ClientProcess(JobHandle job, ProcessEnd process, AnonymousPipeServerStream input, AnonymousPipeServerStream output, AnonymousPipeServerStream error)
    {
        _job = job;
        _process = process;
        _input = input;
        _output = output;
        _error = error;

        // The client has its own ends of the pipes by now. While this process held them
        // too, the client's output would never come to an end.
        input.DisposeLocalCopyOfClientHandle();
        output.DisposeLocalCopyOfClientHandle();
        error.DisposeLocalCopyOfClientHandle();

        // No byte order mark goes out: in front of the first line of a conversation it
        // would make that line unreadable. What comes in is UTF-8 whatever the console
        // code page is, or a non-ASCII path in an answer reads as somebody else's path.
        // A mark coming in turns neither reader to another encoding, which would read
        // output that is not UTF-8 as if it were: a UTF-8 mark at the very start is
        // skipped, and any other is bytes that are not UTF-8.
        Input = new StreamWriter(input, Terminal.Utf8) { AutoFlush = true };
        Output = new StreamReader(output, _outputCheck.Utf8, detectEncodingFromByteOrderMarks: false);
        Error = new StreamReader(error, LenientUtf8, detectEncodingFromByteOrderMarks: false);
    }

    /// <summary>How long the client's streams, and a talk over them, get to end after the client has gone.</summary>
    public static TimeSpan AfterTheEnd { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Held by a client's start from the making of the client's ends of its pipes to the
    /// start's end, by which this process has closed its copies of the ends of a client that
    /// started. A start elsewhere in this process that
    /// hands its program every handle this process may hand on, as <c>Process.Start</c>
    /// does, would give that program those ends, and the client's output would end only
    /// when that program does: seen on 2026-12-21 in 3 of 40 starts of a client beside such
    /// starts. RegisterAI makes no such start, and each of its clients is handed its three
    /// handles alone. The suite makes them, and each takes this first.
    /// </summary>
    internal static Lock InheritableEnds { get; } = new();

    /// <summary>
    /// What a test watches of the starts in its own flow, and plants in them; null in every
    /// other flow. A start Windows refused leaves nothing to see from outside.
    /// </summary>
    internal static AsyncLocal<StartWatch?> Watch { get; } = new();

    /// <summary>The client's standard input, UTF-8. Closing it is how the client learns there is no more.</summary>
    public StreamWriter Input { get; }

    /// <summary>The client's standard output, UTF-8, with U+FFFD for each byte that is not.</summary>
    public StreamReader Output { get; }

    /// <summary>The client's standard error, UTF-8, with U+FFFD for each byte that is not.</summary>
    public StreamReader Error { get; }

    /// <summary>
    /// Whether what was read of the client's standard output so far was UTF-8. Its standard
    /// error decides nothing.
    /// </summary>
    public bool OutputIsUtf8 => !_outputCheck.Met;

    /// <summary>Starts a client.</summary>
    /// <param name="executable">The client, a full path to a program. A batch file, whose arguments cmd.exe would change, and a file that is not a Windows program are refused before Windows is asked for them.</param>
    /// <param name="arguments">Its arguments, one element each. Each reaches it unchanged.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="environment">Variables to set on top of this process's own.</param>
    /// <param name="failure">Why it did not start, null when it did: the job that could not be made, or the start Windows refused, each with Windows' own reason.</param>
    /// <returns>The running client, or null when it did not start.</returns>
    public static ClientProcess? Start(string executable, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, out string? failure)
    {
        ArgumentNullException.ThrowIfNull(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);

        // Windows is never handed a batch file, whose arguments cmd.exe would read a second
        // time, or a file that is not a Windows program, for which Windows may put up its
        // dialog for a 16-bit application and wait for a person: seen on 2026-12-21 for a
        // text file named with .exe. npm keeps a shell script where Claude Code's program
        // goes until the package's install script has run.
        if (Refusal(executable) is { } refusal)
        {
            failure = refusal;

            return null;
        }

        var commandLine = CommandLine(executable, arguments);
        var variables = environment.Count is 0 ? null : EnvironmentBlock(environment);
        JobHandle? job = null;
        ProcessEnd? process = null;
        AnonymousPipeServerStream? input = null;
        AnonymousPipeServerStream? output = null;
        AnonymousPipeServerStream? error = null;

        // Held to the end of the start, when the client's ends of its pipes are closed here.
        using var inheritable = InheritableEnds.EnterScope();

        try
        {
            // Without the job no client is started: it is what ends the client with this
            // process. A refusal here is the job's, whatever its error, and never a start's.
            job = CreateJob(out var refused);

            if (refused is not 0)
            {
                failure = NoJob(executable, refused);

                return null;
            }

            input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            error = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            Watch.Value?.WhileInheritable?.Invoke();
            process = Create(executable, commandLine, variables, workingDirectory, job, input, output, error, out refused);

            // Windows refuses an app execution alias when a job comes with it, and starts it
            // without one: measured 2026-12-21. Such a client is started without the job list,
            // and what that start says is what is reported. It joins a job right after its
            // start, running: ended in between, RegisterAI leaves it to run to its own end,
            // where one created suspended to join first would stay suspended for good. The
            // job of the refused start refuses that join with access denied, measured the
            // same day, so the client gets a new job with the same two limits.
            if (refused is AccessDenied && !IsDenied(executable))
            {
                job.Dispose();
                job = CreateJob(out refused);

                if (refused is not 0)
                {
                    failure = NoJob(executable, refused);

                    return null;
                }

                process = Create(executable, commandLine, variables, workingDirectory, job: null, input, output, error, out refused);

                // A join Windows refuses leaves the client outside the job: the budget's stop,
                // which ends the client by its handle, still ends it, and neither RegisterAI's
                // own end nor Dispose does. Windows refused the join of a client that had
                // ended already in 5 of 5 tries, and of a running one only with the job of the
                // refused start, in 1 of 1, measured 2026-12-21.
                _ = process is not null && AssignProcessToJobObject(job, process.SafeWaitHandle);
            }

            if (process is null)
            {
                failure = NotStarted(executable, workingDirectory, refused);

                return null;
            }

            failure = null;

            var client = new ClientProcess(job, process, input, output, error);
            (job, process, input, output, error) = (null, null, null, null, null);

            return client;
        }
        finally
        {
            input?.Dispose();
            output?.Dispose();
            error?.Dispose();
            job?.Dispose();
            process?.Dispose();
        }
    }

    /// <summary>Waits until the client has ended.</summary>
    /// <param name="cancellationToken">Ends the wait, and not the client.</param>
    /// <returns>Its exit code.</returns>
    public async Task<int> EndAsync(CancellationToken cancellationToken)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = ThreadPool.RegisterWaitForSingleObject(
            _process,
            static (state, _) => ((TaskCompletionSource)state!).TrySetResult(),
            ended,
            Timeout.Infinite,
            executeOnlyOnce: true);

        try
        {
            await ended.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = wait.Unregister(null);
        }

        return GetExitCodeProcess(_process.SafeWaitHandle, out var exitCode)
            ? unchecked((int)exitCode)
            : throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    /// <summary>Ends the client, and nothing it started, and waits until it has gone.</summary>
    /// <returns>When it has.</returns>
    public async Task StopAsync()
    {
        // Refused when the client ended by itself a moment before.
        if (TerminateProcess(_process.SafeWaitHandle, unchecked((uint)-1)))
        {
            _ = await EndAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// What readings of a client's streams held, once the client has gone. A process it
    /// left behind with its streams in hand would hold them open for as long as that
    /// lives, so the wait is bounded, and then nothing of it is known.
    /// </summary>
    /// <param name="readings">The readings, each of a whole stream.</param>
    /// <returns>What they held, each trimmed, one after the other.</returns>
    public static async Task<string> CollectAsync(params Task<string>[] readings)
    {
        try
        {
            var said = await Task.WhenAll(readings).WaitAsync(AfterTheEnd).ConfigureAwait(false);

            return string.Join('\n', said.Select(text => text.Trim()).Where(text => text.Length > 0));
        }
        catch (TimeoutException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Lets go of the client. One that still runs in its job, because something failed on
    /// the way, is ended by this; one whose join Windows refused is not.
    /// </summary>
    public void Dispose()
    {
        // The pipes and not the writer: a writer closed with text left in it sends that
        // text first, and there may be nobody to take it.
        _input.Dispose();
        _output.Dispose();
        _error.Dispose();
        _job.Dispose();
        _process.Dispose();
    }

    /// <summary>
    /// The command line Windows hands the client, from which the client's own runtime makes
    /// its arguments again. An argument goes in as it is unless it is empty or holds a blank
    /// or a quote. Then it goes in quotes, a quote inside is written <c>\"</c>, and the
    /// backslashes before a quote or before the closing one are doubled. These are the rules
    /// <c>ProcessStartInfo.ArgumentList</c> follows, blanks beyond the space and the tab
    /// included, read from .NET 10.0.16.
    /// </summary>
    /// <param name="executable">The client.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <returns>The command line.</returns>
    internal static string CommandLine(string executable, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(executable);
        ArgumentNullException.ThrowIfNull(arguments);

        var line = new StringBuilder().Append('"').Append(executable.AsSpan().Trim()).Append('"');

        foreach (var argument in arguments)
        {
            _ = line.Append(' ');

            if (argument.Length > 0 && !argument.Any(character => char.IsWhiteSpace(character) || character is '"'))
            {
                _ = line.Append(argument);
                continue;
            }

            var backslashes = 0;
            _ = line.Append('"');

            foreach (var character in argument)
            {
                if (character is '\\')
                {
                    backslashes++;
                    continue;
                }

                _ = line.Append('\\', character is '"' ? (backslashes * 2) + 1 : backslashes).Append(character);
                backslashes = 0;
            }

            _ = line.Append('\\', backslashes * 2).Append('"');
        }

        return line.ToString();
    }

    /// <summary>
    /// Whether this account is denied the file itself: a program is read as well as run, and
    /// a file whose own rules forbid either cannot be started with a job or without.
    /// </summary>
    /// <param name="executable">The file.</param>
    /// <returns>Whether it is. An app execution alias is not: Windows opens none, and says so with another error.</returns>
    internal static bool IsDenied(string executable)
    {
        using var file = CreateFileW(executable, FileReadData | FileExecute | Synchronize, FileShare.Read | FileShare.Delete, 0, FileMode.Open, 0, 0);

        return file.IsInvalid && Marshal.GetLastPInvokeError() is AccessDenied;
    }

    /// <summary>
    /// Whether Windows would hand a file to cmd.exe: its extension is <c>.cmd</c> or
    /// <c>.bat</c>, in capitals or not, once the dots and blanks Windows drops at the end of
    /// a name are gone.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Whether its name makes it a batch file.</returns>
    internal static bool IsBatchFile(string path)
    {
        try
        {
            return Path.GetExtension(Path.GetFullPath(path)).ToUpperInvariant() is ".CMD" or ".BAT";
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether a file is a Windows program by its first bytes: <c>MZ</c>, and <c>PE\0\0</c>
    /// where the four bytes at 0x3C point. A file that cannot be opened to be read is left
    /// to Windows: an app execution alias opens for nobody, and is started by its own path;
    /// a file that is not there, a folder, one this account may not read and one somebody
    /// holds for himself each get an error of Windows' own.
    /// </summary>
    /// <param name="executable">The file, named as Windows will be given it.</param>
    /// <returns>Whether it is one; null when it could not be read.</returns>
    internal static bool? IsWindowsProgram(string executable)
    {
        try
        {
            using var file = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
            Span<byte> header = stackalloc byte[64];
            Span<byte> signature = stackalloc byte[4];

            if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length || header[0] is not (byte)'M' || header[1] is not (byte)'Z')
            {
                return false;
            }

            var at = BinaryPrimitives.ReadUInt32LittleEndian(header[0x3C..]);

            if (at > file.Length - signature.Length)
            {
                return false;
            }

            file.Position = at;

            return file.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false) == signature.Length && signature.SequenceEqual("PE\0\0"u8);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Why a file is not handed to Windows, or null when it is.</summary>
    private static string? Refusal(string executable) =>
        IsBatchFile(executable) ? $"'{executable}' is a batch file, which RegisterAI does not start: cmd.exe would change the arguments on the way."
        : IsWindowsProgram(executable) is false ? $"'{executable}' is not a Windows program."
        : null;

    /// <summary>This process's variables with some of them set, the way Windows takes them: sorted by name, each ended by a null and the whole by one more, which is the string's own.</summary>
    private static string EnvironmentBlock(IReadOnlyDictionary<string, string> changes)
    {
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            variables[(string)variable.Key] = (string?)variable.Value ?? string.Empty;
        }

        foreach (var (name, value) in changes)
        {
            variables[name] = value;
        }

        return string.Concat(variables.Select(variable => variable.Key + "=" + variable.Value + "\0"));
    }

    /// <summary>Why a client was not started when its job could not be made.</summary>
    private static string NoJob(string executable, int error) =>
        $"RegisterAI could not make the job that ends '{executable}' with it. {Marshal.GetPInvokeErrorMessage(error)}";

    /// <summary>The failure of a start, in the words <c>Process.Start</c> has for it.</summary>
    private static string NotStarted(string executable, string workingDirectory, int error)
    {
        var reason = error is BadExeFormat or MachineTypeMismatch
            ? "The specified executable is not a valid application for this OS platform."
            : Marshal.GetPInvokeErrorMessage(error);

        return $"An error occurred trying to start process '{executable}' with working directory '{workingDirectory}'. {reason}";
    }

    /// <summary>Makes the client's job, with its two limits. Its handle is this process's alone: no other can inherit it.</summary>
    private static unsafe JobHandle CreateJob(out int error)
    {
        var job = CreateJobObjectW(0, null);
        var limits = default(ExtendedLimits);
        limits.LimitFlags = KillOnJobClose | SilentBreakaway;

        error = !job.IsInvalid && SetInformationJobObject(job, ExtendedLimitInformation, &limits, (uint)sizeof(ExtendedLimits)) ? 0 : Marshal.GetLastPInvokeError();

        if (Watch.Value is { JobRefusals.Count: > 0 } watch && watch.JobRefusals.Dequeue() is var planted and not 0)
        {
            error = planted;
        }

        return job;
    }

    /// <summary>Asks Windows for the client, in the job when one is given.</summary>
    /// <returns>Its process, or null with Windows' error.</returns>
    private static unsafe ProcessEnd? Create(
        string executable,
        string commandLine,
        string? variables,
        string workingDirectory,
        JobHandle? job,
        AnonymousPipeServerStream input,
        AnonymousPipeServerStream output,
        AnonymousPipeServerStream error,
        out int refused)
    {
        var handles = stackalloc nint[]
        {
            input.ClientSafePipeHandle.DangerousGetHandle(),
            output.ClientSafePipeHandle.DangerousGetHandle(),
            error.ClientSafePipeHandle.DangerousGetHandle(),
        };
        var jobs = stackalloc nint[] { job?.DangerousGetHandle() ?? 0 };
        var count = job is null ? 1u : 2u;
        nuint size = 0;

        // The first call only says how much room the list takes.
        _ = InitializeProcThreadAttributeList(null, count, 0, ref size);
        var attributes = stackalloc byte[(int)size];

        if (!InitializeProcThreadAttributeList(attributes, count, 0, ref size))
        {
            refused = Marshal.GetLastPInvokeError();

            return null;
        }

        try
        {
            if (!UpdateProcThreadAttribute(attributes, 0, HandleList, handles, 3 * (nuint)sizeof(nint), 0, 0)
                || (job is not null && !UpdateProcThreadAttribute(attributes, 0, JobList, jobs, (nuint)sizeof(nint), 0, 0)))
            {
                refused = Marshal.GetLastPInvokeError();

                return null;
            }

            var startup = default(StartupInfoEx);
            startup.Size = (uint)sizeof(StartupInfoEx);
            startup.Flags = UseStandardHandles;
            startup.StandardInput = handles[0];
            startup.StandardOutput = handles[1];
            startup.StandardError = handles[2];
            startup.Attributes = attributes;

            // The executable is named apart from the command line, so Windows searches for
            // nothing. Windows may write into the command line, so it gets a copy.
            fixed (char* line = (commandLine + '\0').ToCharArray())
            fixed (char* block = variables)
            {
                Watch.Value?.Starts.Add(job is not null);

                if (Watch.Value is { OnlyCounts: true })
                {
                    refused = FileNotFound;

                    return null;
                }

                if (!CreateProcessW(executable, line, 0, 0, inheritHandles: true, ExtendedStartupInfo | NoWindow | UnicodeEnvironment, block, workingDirectory, &startup, out var created))
                {
                    refused = Marshal.GetLastPInvokeError();

                    return null;
                }

                refused = 0;
                new SafeWaitHandle(created.Thread, ownsHandle: true).Dispose();

                return new ProcessEnd(new SafeWaitHandle(created.Process, ownsHandle: true));
            }
        }
        finally
        {
            DeleteProcThreadAttributeList(attributes);

            // The values copied out above keep none of these open by themselves.
            GC.KeepAlive(input);
            GC.KeepAlive(output);
            GC.KeepAlive(error);
            GC.KeepAlive(job);
        }
    }

    /// <summary>
    /// UTF-8 for the client's standard output that reads on past a byte that is not UTF-8,
    /// with U+FFFD in its place, and remembers that it met one. A reading that stopped
    /// there would leave the rest in the pipe, and a client that writes on into a full pipe
    /// waits until the budget ends it.
    /// </summary>
    private sealed class Utf8Check : DecoderFallback
    {
        // U+FFFD, as UTF-8's own fallback has it: DecoderFallback.ReplacementFallback
        // writes a question mark, which reads as the client's own.
        private static readonly DecoderReplacementFallback Replacement = new("\uFFFD");

        private int _met;

        public Utf8Check()
        {
            // With the mark, the reader skips a UTF-8 mark at the very start.
            var utf8 = (Encoding)new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).Clone();
            utf8.DecoderFallback = this;
            Utf8 = utf8;
        }

        /// <summary>The encoding to read the stream with.</summary>
        public Encoding Utf8 { get; }

        /// <summary>Whether a byte that is not UTF-8 was read.</summary>
        public bool Met => Volatile.Read(ref _met) is 1;

        /// <inheritdoc/>
        public override int MaxCharCount => Replacement.MaxCharCount;

        /// <inheritdoc/>
        public override DecoderFallbackBuffer CreateFallbackBuffer() => new Noted(this, Replacement.CreateFallbackBuffer());

        /// <summary>The replacement, which notes that it was needed.</summary>
        private sealed class Noted(Utf8Check check, DecoderFallbackBuffer replacement) : DecoderFallbackBuffer
        {
            /// <inheritdoc/>
            public override int Remaining => replacement.Remaining;

            /// <inheritdoc/>
            public override bool Fallback(byte[] bytesUnknown, int index)
            {
                Volatile.Write(ref check._met, 1);

                return replacement.Fallback(bytesUnknown, index);
            }

            /// <inheritdoc/>
            public override char GetNextChar() => replacement.GetNextChar();

            /// <inheritdoc/>
            public override bool MovePrevious() => replacement.MovePrevious();

            /// <inheritdoc/>
            public override void Reset() => replacement.Reset();
        }
    }

    /// <summary>What <see cref="Watch"/> holds for a test.</summary>
    internal sealed class StartWatch
    {
        /// <summary>Each ask of Windows for a client, in order: true when the job list came with it.</summary>
        public List<bool> Starts { get; } = [];

        /// <summary>Windows' errors to answer the next jobs with, one each, where 0 makes the job as usual.</summary>
        public Queue<int> JobRefusals { get; } = new();

        /// <summary>
        /// Whether an ask is counted and not made: Windows is not asked for the client, and
        /// the start fails as for a file that is not there. A test that hands the start a
        /// file Windows must never see sets it, so that a start which gets that far shows in
        /// <see cref="Starts"/> and asks for nothing.
        /// </summary>
        public bool OnlyCounts { get; init; }

        /// <summary>
        /// Called on the starting thread once the client's ends of its pipes are made and
        /// can be inherited, before Windows is asked for the client: a test starts a program
        /// beside the start here.
        /// </summary>
        public Action? WhileInheritable { get; init; }
    }

    /// <summary>A job's handle.</summary>
    private sealed class JobHandle() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
    {
        /// <inheritdoc/>
        protected override bool ReleaseHandle() => CloseHandle(handle);
    }

    /// <summary>The client's process, as something to wait for: it is signalled when the client has ended.</summary>
    private sealed class ProcessEnd : WaitHandle
    {
        /// <summary>Takes over a process's handle.</summary>
        /// <param name="process">The handle.</param>
        public ProcessEnd(SafeWaitHandle process) => SafeWaitHandle = process;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial JobHandle CreateJobObjectW(nint security, string? name);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(JobHandle job, int informationClass, ExtendedLimits* information, uint size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool InitializeProcThreadAttributeList(byte* attributes, uint count, uint flags, ref nuint size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool UpdateProcThreadAttribute(byte* attributes, uint flags, nuint attribute, nint* value, nuint size, nint previous, nint returned);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static unsafe partial void DeleteProcThreadAttributeList(byte* attributes);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CreateProcessW(string application, char* commandLine, nint processSecurity, nint threadSecurity, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, char* environment, string workingDirectory, StartupInfoEx* startup, out ProcessInformation created);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(JobHandle job, SafeWaitHandle process);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeWaitHandle process, out uint exitCode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(SafeWaitHandle process, uint exitCode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string file, uint access, FileShare share, nint security, FileMode mode, uint flags, nint template);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    /// <summary><c>STARTUPINFOEXW</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct StartupInfoEx
    {
        public uint Size;
        public nint Reserved;
        public nint Desktop;
        public nint Title;
        public uint X;
        public uint Y;
        public uint Width;
        public uint Height;
        public uint WidthInCharacters;
        public uint HeightInCharacters;
        public uint FillAttribute;
        public uint Flags;
        public ushort ShowWindow;
        public ushort ReservedSize;
        public nint ReservedBytes;
        public nint StandardInput;
        public nint StandardOutput;
        public nint StandardError;
        public byte* Attributes;
    }

    /// <summary><c>PROCESS_INFORMATION</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process;
        public nint Thread;
        public uint ProcessId;
        public uint ThreadId;
    }

    /// <summary><c>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }
}
