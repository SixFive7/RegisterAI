// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Unicode;

namespace RegisterAI;

/// <summary>
/// A harness this process started, with its three standard streams. This is the one place a
/// harness is started: directly and never through a shell, without a window, and in the job
/// this process is in, <see cref="OwnJob"/>.
/// </summary>
internal sealed class HarnessProcess : IDisposable
{
    // With the mark, a reader skips a UTF-8 mark at the very start. It is not told to look for
    // the mark of another encoding, which would read bytes that are not UTF-8 as if they were.
    private static readonly UTF8Encoding LenientUtf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: false);

    private readonly Process _process;
    private readonly StreamReader _lines;

    private HarnessProcess(Process process)
    {
        _process = process;

        // Latin-1 has a character for each byte, so a line's own bytes can be had back and
        // read as UTF-8 by themselves, whatever follows them in the pipe.
        _lines = new StreamReader(process.StandardOutput.BaseStream, Encoding.Latin1, detectEncodingFromByteOrderMarks: false);
    }

    /// <summary>How long the harness's streams, and a talk over them, get to end after the harness has gone.</summary>
    public static TimeSpan AfterTheEnd { get; } = TimeSpan.FromSeconds(5);

    /// <summary>The harness's standard input, UTF-8. Closing it is how the harness learns there is no more.</summary>
    public StreamWriter Input => _process.StandardInput;

    /// <summary>Whether what was read of the harness's standard output so far was UTF-8. Its standard error decides nothing.</summary>
    public bool OutputIsUtf8 { get; private set; } = true;

    /// <summary>Starts a harness.</summary>
    /// <param name="executable">The harness, a full path to a program. A batch file, whose arguments cmd.exe would change, and a file that is not a Windows program are refused before Windows is asked for them.</param>
    /// <param name="arguments">Its arguments, one element each. Each reaches it unchanged.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="environment">Variables to set on top of this process's own.</param>
    /// <param name="failure">Why it did not start, null when it did.</param>
    /// <returns>The running harness, or null when it did not start.</returns>
    public static HarnessProcess? Start(string executable, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, out string? failure)
    {
        ArgumentNullException.ThrowIfNull(environment);

        // Windows is never handed a batch file, whose arguments cmd.exe would read a second
        // time, or a file that is not a Windows program, for which Windows may put up its
        // dialog for a 16-bit application and wait for a person: seen on 2026-12-21 for a
        // text file named with .exe. An npm package can keep a shell script where its program
        // goes until its install script has run.
        failure = Refusal(executable);

        if (failure is not null)
        {
            return null;
        }

#pragma warning disable RS0030 // The one place a harness is started. See BannedSymbols.txt beside the project file.
        var start = new ProcessStartInfo(executable, arguments)
        {
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Terminal.Utf8,

            // Beside its three pipes it gets none of the handles RegisterAI's caller handed on:
            // a process it left running would hold open a pipe that caller reads to the end.
            InheritedHandles = [],
        };

        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }
#pragma warning restore RS0030

        try
        {
            return new HarnessProcess(Process.Start(start)!);
        }
        catch (Win32Exception refused)
        {
            failure = refused.Message;

            return null;
        }
    }

    /// <summary>The harness's next line of standard output, or null at its end and from the first line on that is not UTF-8.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>The line.</returns>
    public async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        if (!OutputIsUtf8 || await _lines.ReadLineAsync(cancellationToken).ConfigureAwait(false) is not { } line)
        {
            return null;
        }

        var bytes = Encoding.Latin1.GetBytes(line);

        OutputIsUtf8 = Utf8.IsValid(bytes);

        return OutputIsUtf8 ? Text(bytes) : null;
    }

    /// <summary>All of the harness's standard output, with U+FFFD for each byte that is not UTF-8.</summary>
    /// <returns>The text.</returns>
    public async Task<string> ReadOutputAsync()
    {
        var bytes = await ReadAsync(_process.StandardOutput).ConfigureAwait(false);

        OutputIsUtf8 = Utf8.IsValid(bytes);

        return Text(bytes);
    }

    /// <summary>All of the harness's standard error, with U+FFFD for each byte that is not UTF-8.</summary>
    /// <returns>The text.</returns>
    public async Task<string> ReadErrorAsync() => Text(await ReadAsync(_process.StandardError).ConfigureAwait(false));

    /// <summary>Reads what is left of the harness's standard output and drops it, so a full pipe never holds the harness up on its way out.</summary>
    /// <returns>When it has ended.</returns>
    public Task DrainAsync() => _process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);

    /// <summary>Waits until the harness has ended.</summary>
    /// <param name="cancellationToken">Ends the wait, and not the harness.</param>
    /// <returns>Its exit code.</returns>
    public async Task<int> EndAsync(CancellationToken cancellationToken)
    {
        await _process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        return _process.ExitCode;
    }

    /// <summary>Ends the harness, and nothing it started, and waits until it has gone.</summary>
    /// <returns>When it has.</returns>
    public Task StopAsync()
    {
        _process.Kill();

        return _process.WaitForExitAsync();
    }

    /// <summary>
    /// What readings of a harness's streams held, once the harness has gone. A process it
    /// left behind with its streams in hand would hold them open for as long as that
    /// lives, so the wait is bounded, and then what they held is not known and the text
    /// says why.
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
            return "(its output could not be read to its end, because a process it started still holds it)";
        }
    }

    /// <summary>Lets go of the harness, and ends one that still runs because something failed on the way.</summary>
    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
        }

        _lines.Dispose();
        _process.Dispose();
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
    /// to Windows, which has an error of its own for each.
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
    /// <param name="executable">The file.</param>
    /// <returns>Why, as a sentence.</returns>
    internal static string? Refusal(string executable) =>
        IsBatchFile(executable) ? $"'{executable}' is a batch file, which RegisterAI does not start: cmd.exe would change the arguments on the way."
        : IsWindowsProgram(executable) is false ? $"'{executable}' is not a Windows program."
        : null;

    private static async Task<byte[]> ReadAsync(StreamReader stream)
    {
        using var bytes = new MemoryStream();
        await stream.BaseStream.CopyToAsync(bytes).ConfigureAwait(false);

        return bytes.ToArray();
    }

    private static string Text(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), LenientUtf8, detectEncodingFromByteOrderMarks: false);

        return reader.ReadToEnd();
    }
}
