// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Tests.Support;

internal static class RepositoryTree
{
    public static string Root { get; } = FindRoot();

    /// <summary>What a commit made now would hold: the tracked files, and the others that are not ignored. The paths have forward slashes.</summary>
    public static async Task<IReadOnlyList<string>> FilesAsync()
    {
        var listed = await Child.RunAsync(
            "git",
            ["-C", Root, "ls-files", "--cached", "--others", "--exclude-standard", "-z"],
            TimeSpan.FromSeconds(60));

        if (listed.ExitCode is not 0)
        {
            throw new InvalidOperationException($"git ls-files exited {listed.ExitCode}: {listed.Error}");
        }

        return [.. listed.Output
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .Where(file => File.Exists(FullPath(file)))
            .Order(StringComparer.Ordinal)];
    }

    public static string FullPath(string relative) =>
        Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>The text of a file, with its byte order mark when it has one.</summary>
    public static async Task<string> ReadTextAsync(string relative) => Child.Utf8.GetString(await File.ReadAllBytesAsync(FullPath(relative)));

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "RegisterAI.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"No folder above '{AppContext.BaseDirectory}' holds RegisterAI.slnx.");
    }
}
