// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;

namespace RegisterAI.Tests.Harness;

/// <summary>The other names Windows gives a file: its 8.3 short name, and a hard link.</summary>
internal static partial class FileNames
{
    /// <summary>The 8.3 spelling of a path that exists; the path itself where the volume makes no short names.</summary>
    /// <param name="path">A full path that exists.</param>
    /// <returns>The short spelling.</returns>
    public static string Short(string path)
    {
        var buffer = new char[1024];
        var length = GetShortPathNameW(path, buffer, (uint)buffer.Length);

        return length is > 0 && length < buffer.Length
            ? new string(buffer, 0, (int)length)
            : throw new InvalidOperationException($"GetShortPathNameW failed for '{path}' with error {Marshal.GetLastPInvokeError()}.");
    }

    /// <summary>Gives an existing file a second name, on the same volume.</summary>
    /// <param name="link">The new name.</param>
    /// <param name="existing">The file.</param>
    public static void HardLink(string link, string existing)
    {
        if (!CreateHardLinkW(link, existing, IntPtr.Zero))
        {
            throw new InvalidOperationException($"CreateHardLinkW failed for '{link}' with error {Marshal.GetLastPInvokeError()}.");
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetShortPathNameW(string lpszLongPath, [Out] char[] lpszShortPath, uint cchBuffer);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);
}
