// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>
/// Whether a folder is in a git work tree, told from the folders alone: RegisterAI runs no
/// git, and so cannot tell what git ignores.
/// </summary>
internal static class GitWorkTree
{
    /// <summary>
    /// The folder at or above a folder that holds a <c>.git</c> folder, or the <c>.git</c>
    /// file a linked work tree and a submodule have in its place.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="boundary">A folder the walk does not go above, or null to walk to the root.</param>
    /// <returns>The work tree's folder, or null when there is none.</returns>
    public static string? Find(string folder, string? boundary)
    {
        ArgumentNullException.ThrowIfNull(folder);

        var stop = boundary is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(boundary));

        for (var current = new DirectoryInfo(Path.GetFullPath(folder)); current is not null; current = current.Parent)
        {
            var dot = Path.Combine(current.FullName, ".git");

            if (Directory.Exists(dot) || File.Exists(dot))
            {
                return current.FullName;
            }

            if (stop is not null && string.Equals(Path.TrimEndingDirectorySeparator(current.FullName), stop, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return null;
    }
}
