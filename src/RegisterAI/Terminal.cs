// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RegisterAI;

/// <summary>
/// The only way to stdout and stderr. It calls WriteFile itself, because .NET's console streams say nothing
/// when the reader has gone.
/// </summary>
internal sealed partial class Terminal : IDisposable
{
    private readonly SafeFileHandle _output;
    private readonly SafeFileHandle _error;

    /// <summary>A standard handle, which is never closed here.</summary>
    public Terminal()
    {
        _output = new SafeFileHandle(GetStdHandle(-11), ownsHandle: false);
        _error = new SafeFileHandle(GetStdHandle(-12), ownsHandle: false);
    }

    public Terminal(SafeFileHandle output, SafeFileHandle error)
    {
        _output = output;
        _error = error;
    }

    public static UTF8Encoding Utf8 { get; } = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Writes the document. Returns why it did not get there whole, or null.</summary>
    public string? WriteOutput(byte[] document) => Write(_output, document);

    public void WriteDiagnostic(string text)
    {
        _ = Write(_error, Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n")));
    }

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

            // A pipe that does not wait takes nothing when it is full, and calls that a success.
            if (written is 0)
            {
                return "It takes no more.";
            }

            bytes = bytes[written..];
        }

        return null;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int which);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteFile(SafeFileHandle file, ReadOnlySpan<byte> bytes, int count, out int written, nint overlapped);
}
