// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Unicode;

namespace RegisterAI;

/// <summary>A harness's process, started without a shell and without a window, in RegisterAI's own job where there is one.</summary>
internal sealed class HarnessProcess : IDisposable
{
    private readonly Process _process;
    private readonly StreamReader _lines;

    private HarnessProcess(Process process)
    {
        _process = process;

        // Read as Latin-1, which keeps every byte, and decoded line by line: a line that is
        // not UTF-8 then spoils no line before it.
        _lines = new StreamReader(process.StandardOutput.BaseStream, Encoding.Latin1, detectEncodingFromByteOrderMarks: false);
    }

    public static TimeSpan AfterTheEnd { get; } = TimeSpan.FromSeconds(5);

    public StreamWriter Input => _process.StandardInput;

    public bool OutputIsUtf8 { get; private set; } = true;

    public static HarnessProcess? Start(string executable, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, out string? failure)
    {
        // cmd.exe changes a batch file's arguments, and a text file named .exe can make Windows open a dialog.
        failure = Refusal(executable);

        if (failure is not null)
        {
            return null;
        }

#pragma warning disable RS0030 // The one place a harness is started.
        var start = new ProcessStartInfo(executable, arguments)
        {
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Terminal.Utf8,

            // A harness that inherits the caller's pipe would keep the caller waiting after RegisterAI has ended.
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

    /// <summary>The next line, or null at the end and at a line that is not UTF-8. OutputIsUtf8 tells the two apart.</summary>
    public async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        if (!OutputIsUtf8 || await _lines.ReadLineAsync(cancellationToken) is not { } line)
        {
            return null;
        }

        var bytes = Encoding.Latin1.GetBytes(line);

        OutputIsUtf8 = Utf8.IsValid(bytes);

        return OutputIsUtf8 ? Text(bytes) : null;
    }

    /// <summary>Everything it prints. The pipe is read to its end first, because a full pipe stops the writer.</summary>
    public async Task<string> ReadOutputAsync()
    {
        var bytes = await ReadAsync(_process.StandardOutput);

        OutputIsUtf8 = Utf8.IsValid(bytes);

        return Text(bytes);
    }

    public async Task<string> ReadErrorAsync() => Text(await ReadAsync(_process.StandardError));

    public Task DrainAsync() => _process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);

    public async Task<int> EndAsync(CancellationToken cancellationToken)
    {
        await _process.WaitForExitAsync(cancellationToken);

        return _process.ExitCode;
    }

    /// <summary>Stops the process that was started, and none that it started itself.</summary>
    public Task StopAsync()
    {
        _process.Kill();

        return _process.WaitForExitAsync();
    }

    /// <summary>Waits for the end of the output, for a bounded time: a program the harness started can hold the pipe open.</summary>
    public static async Task<string> CollectAsync(params Task<string>[] readings)
    {
        try
        {
            var said = await Task.WhenAll(readings).WaitAsync(AfterTheEnd);

            return string.Join('\n', said.Select(text => text.Trim()).Where(text => text.Length > 0));
        }
        catch (TimeoutException)
        {
            return "(its output could not be read to its end, because a process it started still holds it)";
        }
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
        }

        _lines.Dispose();
        _process.Dispose();
    }

    /// <summary>Whether the file is a batch file. The path is normalized first, because Windows drops spaces and dots at its end.</summary>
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

    /// <summary>Whether the file is a Windows program, by its signatures. Null when it cannot be read: Windows then says why at the start.</summary>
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

    internal static string? Refusal(string executable) =>
        IsBatchFile(executable) ? $"'{executable}' is a batch file, which RegisterAI does not start: cmd.exe would change the arguments on the way."
        : IsWindowsProgram(executable) is false ? $"'{executable}' is not a Windows program."
        : null;

    private static async Task<byte[]> ReadAsync(StreamReader stream)
    {
        using var bytes = new MemoryStream();
        await stream.BaseStream.CopyToAsync(bytes);

        return bytes.ToArray();
    }

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(Json.WithoutMark(bytes).Span);
}
