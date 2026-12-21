// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Security.Cryptography;

namespace RegisterAI;

/// <summary>
/// How settings reach a Codex project's <c>config.toml</c>. Codex's app-server writes only
/// the configuration of the home it runs in, and leaves its own files in that home, so it
/// runs in a scratch home made in the temporary folder for one conversation, holding a copy
/// of the project's file. What it wrote there is put back over the project's file in one
/// step, only while that file is still what was copied, and the scratch home is removed
/// entry by entry.
/// </summary>
/// <remarks>
/// <para>
/// Measured 2026-12-21 at codex-cli 0.179.0-alpha.5.1, in scratch homes. An app-server
/// asked to write to a project's file refuses with <c>configLayerReadonly</c>, "Only writes
/// to the user config are allowed". Run in a home holding a copy of the project's file, it
/// wrote the settings into the copy and kept its comments and every other key, and the
/// copy put back read as written in the trusted project. In a fresh home it left 73 or 74
/// files there, about 1 MB: its state databases with their <c>-shm</c> and <c>-wal</c>
/// files, an installation id, a sandbox log and the system skills, in a tree four folders
/// deep. With the executable warm, a conversation in a fresh home took 0.38 to 0.69 s in 5
/// runs; the first start of the executable took 9.7 s.
/// </para>
/// <para>
/// The scratch home is made fresh for every conversation and removed after it, so that
/// RegisterAI keeps no files of its own and no copy of a project's file, which can hold
/// the values of an entry's variables, outlives the run. Everything in it was put there by
/// RegisterAI or by the app-server it started there, and the removal never follows a link
/// out of it.
/// </para>
/// </remarks>
internal static class CodexProjectHome
{
    /// <summary>The configuration file of a Codex home.</summary>
    public const string ConfigName = "config.toml";

    /// <summary>Makes a scratch home holding a copy of a project's configuration.</summary>
    /// <param name="temp">The folder to make it in.</param>
    /// <param name="config">The bytes of the project's <c>config.toml</c>.</param>
    /// <param name="failure">Why it could not be made, or null.</param>
    /// <returns>The home, or null.</returns>
    public static string? Make(string temp, byte[] config, out string? failure)
    {
        ArgumentNullException.ThrowIfNull(config);

        var home = Path.Combine(temp, string.Create(CultureInfo.InvariantCulture, $"registerai-codex-{Environment.ProcessId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}"));

        try
        {
            if (Path.Exists(home))
            {
                failure = $"'{home}' exists already";
                return null;
            }

            _ = Directory.CreateDirectory(home);

            using (var stream = new FileStream(Path.Combine(home, ConfigName), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(config);
            }

            failure = null;
            return home;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            _ = Remove(home);
            failure = $"'{home}' could not be made: {problem.Message}";
            return null;
        }
    }

    /// <summary>
    /// Puts what the app-server wrote into the copy back over the project's file, in one
    /// step and read back, while the project's file is still what was copied.
    /// </summary>
    /// <param name="project">The project's <c>config.toml</c>.</param>
    /// <param name="copied">What it held when it was copied.</param>
    /// <param name="home">The scratch home.</param>
    /// <param name="budget">The time there is.</param>
    /// <returns>How it ended.</returns>
    public static async Task<PutBack> PutBackAsync(string project, byte[] copied, string home, TimeSpan budget)
    {
        ArgumentNullException.ThrowIfNull(copied);

        byte[]? written;

        try
        {
            written = SettingsFile.Read(Path.Combine(home, ConfigName));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new PutBack(false, false, $"the copy could not be read: {failure.Message}");
        }

        if (written is null)
        {
            return new PutBack(false, false, "the app-server left no config.toml in the scratch home");
        }

        if (written.AsSpan().SequenceEqual(copied))
        {
            return new PutBack(false, false, null);
        }

        var moved = false;
        var wrote = await SettingsFile.WriteAsync(
            project,
            current =>
            {
                if (current is not null && current.AsSpan().SequenceEqual(copied))
                {
                    return new Planned(written, null);
                }

                moved = true;
                return Planned.Refused($"'{project}' changed while the settings were written into a copy of it, so the copy was not put back");
            },
            budget,
            locked: false).ConfigureAwait(false);

        return new PutBack(wrote.Written, moved && !wrote.Written, wrote.Problem);
    }

    /// <summary>
    /// Removes a scratch home one entry at a time, deepest first, a read-only file included,
    /// and unlinks a junction or a link without following it out of the home.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <returns>What could not be removed, each with why; empty when all of it went.</returns>
    public static List<string> Remove(string home)
    {
        var left = new List<string>();

        Remove(new DirectoryInfo(home), left);

        return left;
    }

    private static void Remove(DirectoryInfo folder, List<string> left)
    {
        List<FileSystemInfo> entries;

        try
        {
            if (!folder.Exists)
            {
                return;
            }

            entries = [.. folder.EnumerateFileSystemInfos()];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            left.Add(Named(folder, failure));
            return;
        }

        var before = left.Count;

        foreach (var entry in entries)
        {
            if (entry is DirectoryInfo inner && !inner.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                Remove(inner, left);
                continue;
            }

            try
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                {
                    entry.Attributes &= ~FileAttributes.ReadOnly;
                }

                entry.Delete();
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                left.Add(Named(entry, failure));
            }
        }

        // A folder something in it could not leave stays, and that something is named.
        if (left.Count > before)
        {
            return;
        }

        try
        {
            folder.Delete();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            left.Add(Named(folder, failure));
        }
    }

    /// <summary>An entry that stays, with why, for a sentence.</summary>
    private static string Named(FileSystemInfo entry, Exception failure) => $"'{entry.FullName}' ({failure.Message.TrimEnd('.')})";
}

/// <summary>How putting a scratch home's copy back over a project's file ended.</summary>
/// <param name="Written">Whether the copy was put back and reads back as written.</param>
/// <param name="Moved">Whether the project's file had changed since it was copied, so nothing was put back.</param>
/// <param name="Problem">Why it was not put back, or does not read back; null when it was, or when the copy did not change.</param>
internal readonly record struct PutBack(bool Written, bool Moved, string? Problem);
