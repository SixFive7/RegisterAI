// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;

namespace RegisterAI;

/// <summary>Reads the product name of a program from the file itself.</summary>
internal static class VersionResource
{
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
