// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;

namespace RegisterAI.Tests.Support;

/// <summary>
/// A folder under the repository's .work\tests, removed when the test is done. A test writes nowhere else: not in the
/// profile, not in the folder for temporary files, and never in the real configuration of a harness.
/// </summary>
internal sealed class Scratch : IDisposable
{
    private Scratch(string folder) => Folder = folder;

    public string Folder { get; }

    public static Scratch Create(string label)
    {
        var name = string.Create(CultureInfo.InvariantCulture, $"{label}-{Guid.NewGuid():N}")[..(label.Length + 9)];
        var folder = Path.Combine(RepositoryTree.Root, ".work", "tests", name);

        _ = Directory.CreateDirectory(folder);

        return new Scratch(folder);
    }

    public string In(params string[] parts) => Path.Combine([Folder, .. parts]);

    /// <summary>Writes a file, with the folders it needs, and returns its path.</summary>
    public static string Write(string file, string text = "")
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);

        return file;
    }

    public void Dispose() => Remove(new DirectoryInfo(Folder));

    /// <summary>Removes the folder and what is in it. A junction or a link to a folder goes without what it leads to.</summary>
    private static void Remove(DirectoryInfo directory)
    {
        if (!directory.Exists)
        {
            return;
        }

        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo child && !child.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                Remove(child);
                continue;
            }

            // Git marks its object files read-only.
            entry.Attributes &= ~FileAttributes.ReadOnly;
            Delete(entry);
        }

        Delete(directory);
    }

    /// <summary>Tries for ten seconds, because Windows keeps the file of a program that has just ended for a moment, longer on a busy machine.</summary>
    private static void Delete(FileSystemInfo entry)
    {
        for (var left = 100; ; left--)
        {
            try
            {
                entry.Delete();

                return;
            }
            catch (Exception failure) when (left > 0 && failure is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }
}
