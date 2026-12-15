// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;

namespace RegisterAI;

/// <summary>What a file's version resource says it is, read without starting the file.</summary>
/// <remarks>
/// <see cref="FileVersionInfo"/> asks Windows for the resource with
/// <c>GetFileVersionInfoEx</c>, which reads it out of the file inside this process and starts
/// no process of its own. It reads the strings of the first translation the resource lists.
/// A file with no version resource, such as a script, reads as having no product name.
/// </remarks>
internal static class VersionResource
{
    /// <summary>The product name in a file's version resource.</summary>
    /// <param name="file">A full path.</param>
    /// <returns>The name, or null when the file has none that can be read.</returns>
    public static string? ProductName(string file)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(file).ProductName is { Length: > 0 } name ? name : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
