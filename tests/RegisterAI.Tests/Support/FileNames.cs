// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;

namespace RegisterAI.Tests.Support;

/// <summary>The 8.3 spelling Windows gives a file.</summary>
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

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetShortPathNameW(string lpszLongPath, [Out] char[] lpszShortPath, uint cchBuffer);
}
