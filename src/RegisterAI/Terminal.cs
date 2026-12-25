// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RegisterAI;

/// <summary>
/// The two streams this tool writes, owned in one place.
/// </summary>
/// <remarks>
/// <para>
/// stdout carries exactly one document per run: a JSON document for
/// <c>status</c>, <c>register</c>, <c>unregister</c>, <c>describe</c> and every usage
/// error, and plain text for <c>help</c>, <c>license</c> and <c>--version</c>. stderr
/// carries diagnostics a person may want and a program can ignore.
/// </para>
/// <para>
/// Both are written as UTF-8 without a byte order mark and with LF line ends,
/// whatever the console's code page is. <c>System.Console</c> is banned in the product
/// (<c>BannedSymbols.txt</c>), here too: its streams drop what a closed pipe, a missing
/// handle or one that cannot be written does not take, and say nothing.
/// </para>
/// </remarks>
internal sealed partial class Terminal : IDisposable
{
    private readonly SafeFileHandle _output;
    private readonly SafeFileHandle _error;

    /// <summary>The process's own stdout and stderr, which are not this tool's to close.</summary>
    public Terminal()
    {
        _output = new SafeFileHandle(GetStdHandle(-11), ownsHandle: false);
        _error = new SafeFileHandle(GetStdHandle(-12), ownsHandle: false);
    }

    /// <summary>Two handles a test opened.</summary>
    /// <param name="output">Where the document goes.</param>
    /// <param name="error">Where diagnostics go.</param>
    public Terminal(SafeFileHandle output, SafeFileHandle error)
    {
        _output = output;
        _error = error;
    }

    /// <summary>UTF-8 with no byte order mark.</summary>
    public static UTF8Encoding Utf8 { get; } = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Writes the run's document to stdout.</summary>
    /// <param name="document">The document.</param>
    /// <returns>Why it was not written whole, in Windows' words, or null when it was.</returns>
    public string? WriteOutput(byte[] document) => Write(_output, document);

    /// <summary>Writes text to stderr with LF line ends. Where that fails there is no other place to say so.</summary>
    /// <param name="text">The text.</param>
    public void WriteDiagnostic(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        _ = Write(_error, Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n")));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
    }

    private static string? Write(SafeFileHandle handle, ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            if (!WriteFile(handle, bytes, bytes.Length, out var written, 0))
            {
                return Marshal.GetLastPInvokeErrorMessage();
            }

            // A pipe that does not wait for its reader takes nothing once it is full.
            if (written is 0)
            {
                return "It takes no more.";
            }

            bytes = bytes[written..];
        }

        return null;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int which);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteFile(SafeFileHandle file, ReadOnlySpan<byte> bytes, int count, out int written, nint overlapped);
}
