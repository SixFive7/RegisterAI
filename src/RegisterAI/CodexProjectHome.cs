// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Security.Cryptography;

namespace RegisterAI;

/// <summary>
/// How settings reach a Codex project's <c>config.toml</c>. Codex's app-server writes only
/// the configuration of the home it runs in, and leaves its own files in that home, so it
/// runs in a scratch home made in the temporary folder for one conversation, holding the
/// lines of the entry's own tables from the project's file and nothing else, as
/// <see cref="CodexProjectTable"/> finds them. What it wrote there is put back in place of
/// those lines in one step, only while the project's file is still what was read, and the
/// scratch home is removed entry by entry. When that does not read back as asked, the old
/// file is put back.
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
/// <para>
/// The home is the person's own configuration to Codex, which acts on every key of it,
/// where it strips the keys a repository may not set from a project's file. So only the
/// entry's own tables go into it, and the app-server is never started with
/// <c>CODEX_HOME</c> on the project's own <c>.codex</c> folder.
/// </para>
/// </remarks>
internal static class CodexProjectHome
{
    /// <summary>The configuration file of a Codex home.</summary>
    public const string ConfigName = "config.toml";

    /// <summary>
    /// The time a project's file is given to be put back as it was, whatever is left of the
    /// run's budget: what was put back and not read back as asked does not stay for want of it.
    /// </summary>
    public static TimeSpan PutOldBackBudget { get; } = SettingsFile.LockWait;

    /// <summary>
    /// Where <c>codex app-server</c> is started and with which variables: in a scratch home
    /// with <c>CODEX_HOME</c> set to it when there is one, else in the user's own Codex home,
    /// and at project scope never without a scratch home, because with <c>CODEX_HOME</c> on the
    /// project's <c>.codex</c> folder it would read the whole of the project's file as the
    /// person's own configuration.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="project">The project, at project scope.</param>
    /// <param name="home">The scratch home, or null.</param>
    /// <param name="machine">The machine.</param>
    /// <returns>The folder and the variables, or null when it is not to be started.</returns>
    public static (string Directory, IReadOnlyDictionary<string, string> Environment)? AppServerStart(Scope scope, string? project, string? home, Machine machine)
    {
        if (home is not null)
        {
            return (home, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [ClientRules.CodexHome] = home });
        }

        return scope is Scope.Project
            ? null
            : (ClientRules.WorkingDirectory(ClientId.Codex, scope, project, machine), ClientRules.Environment(ClientId.Codex, scope, project));
    }

    /// <summary>Makes a scratch home whose <c>config.toml</c> holds what it is given.</summary>
    /// <param name="temp">The folder to make it in.</param>
    /// <param name="config">The bytes: the lines of the entry's own tables from the project's <c>config.toml</c>.</param>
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
    /// Puts what the app-server wrote in the scratch home in place of the entry's tables in
    /// the project's file, in one step and read back, while the project's file is still what
    /// was read, and only when it wrote the entry's own tables and nothing else.
    /// </summary>
    /// <param name="project">The project's <c>config.toml</c>.</param>
    /// <param name="copied">What it held when the entry's tables were taken from it.</param>
    /// <param name="range">Where they stand in it.</param>
    /// <param name="name">The entry's name.</param>
    /// <param name="home">The scratch home.</param>
    /// <param name="budget">The time there is.</param>
    /// <returns>How it ended.</returns>
    public static async Task<PutBack> PutBackAsync(string project, byte[] copied, TableRange range, string name, string home, TimeSpan budget)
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

        if (written.AsSpan().SequenceEqual(copied.AsSpan(range.Start, range.End - range.Start)))
        {
            return new PutBack(false, false, null);
        }

        if (CodexProjectTable.Splice(copied, range, written, name, out var problem) is not { } spliced)
        {
            return new PutBack(false, false, problem + ", so the copy was not put back");
        }

        var moved = false;
        var wrote = await SettingsFile.WriteAsync(
            project,
            current =>
            {
                if (current is not null && current.AsSpan().SequenceEqual(copied))
                {
                    return new Planned(spliced, null);
                }

                moved = true;
                return Planned.Refused($"'{project}' changed while the app-server wrote into a copy of it, so the copy was not put back");
            },
            budget,
            locked: false).ConfigureAwait(false);

        return new PutBack(wrote.Written, moved && !wrote.Written, wrote.Problem, wrote.Written ? spliced : null);
    }

    /// <summary>
    /// Puts a project's file back as it was before the app-server's writes were put in it,
    /// while it still holds what was put there, with <see cref="PutOldBackBudget"/>.
    /// </summary>
    /// <param name="project">The project's <c>config.toml</c>.</param>
    /// <param name="spliced">What was put there.</param>
    /// <param name="copied">What it held before.</param>
    /// <returns>How it ended.</returns>
    public static Task<Wrote> PutOldBackAsync(string project, byte[] spliced, byte[] copied)
    {
        ArgumentNullException.ThrowIfNull(spliced);
        ArgumentNullException.ThrowIfNull(copied);

        return SettingsFile.WriteAsync(
            project,
            current => current is not null && current.AsSpan().SequenceEqual(spliced)
                ? new Planned(copied, null)
                : Planned.Refused($"'{project}' changed again after the writes were put back"),
            PutOldBackBudget,
            locked: false);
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

/// <summary>How putting what the app-server wrote in a scratch home back into a project's file ended.</summary>
/// <param name="Written">Whether it was put back and reads back as written.</param>
/// <param name="Moved">Whether the project's file had changed since it was read, so nothing was put back.</param>
/// <param name="Problem">Why it was not put back, or does not read back; null when it was, or when the copy did not change.</param>
/// <param name="Spliced">What the project's file was made, when it was put back.</param>
internal readonly record struct PutBack(bool Written, bool Moved, string? Problem, byte[]? Spliced = null);
