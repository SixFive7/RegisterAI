// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>
/// The entry as DeepSeek Harness itself reads it, from --dump-config. That command writes profile files, so it runs in a
/// scratch home and gets the user's real files as patches: that of the app first and the home file after it, in
/// the order in which they count. It knows no profile "desktop", so "web" stands in for it.
/// </summary>
internal sealed partial class DeepSeekConfig(HarnessRun run)
{
    private const string Candidate = "registerai-candidate.yml";
    private const int LongestName = 32;

    private readonly string _app = Path.Combine(Path.GetDirectoryName(run.Config)!, "profiles", "desktop", DeepSeekFile.FileName);
    private Reading _found = Reading.Nothing;

    private Request Request => run.Request;

    public async Task<Reading> ReadAsync()
    {
        if (!Path.Exists(run.Config) && !Path.Exists(_app))
        {
            return Reading.Nothing;
        }

        if (run.Program is null)
        {
            return Reading.Unknown;
        }

        var (server, problem) = await ComposeAsync(null, dump => dump.Server(Request.Name));

        problem ??= server is { Entry: null } ? $"the row '{server.Row}' of '{server.File}' has a value of a form RegisterAI does not read" : null;

        return _found = problem is null ? new Reading(server?.Entry, null) : new Reading(null, $"What DeepSeek Harness has registered is not known: {problem}.");
    }

    /// <summary>
    /// Writes the caller's row. Its own row keeps what a person added to it. An entry of the caller that is in
    /// another row and switched off gets a new row that is off as well. A take-over starts with a new row.
    /// </summary>
    public Task<string?> WriteAsync() => EditAsync(
        own =>
        {
            var isOwn = run.View(_found).IsOwn;
            var row = DeepSeekFile.Row(Request, isOwn ? own : null);

            return isOwn && own is null && _found.Entry is { Enabled: false } ? DeepSeekFile.Off(row) : row;
        },
        new Entry(Request.Command, Request.Arguments, [.. Request.Environment.Select(pair => pair.Key)], IsStdio: true));

    public Task<string?> LimitAsync(Entry kept) => EditAsync(own => own is null ? null : DeepSeekFile.Limit(own, Request), kept);

    public Task<string?> RemoveAsync() => EditAsync(_ => null, null);

    /// <summary>
    /// Has the harness read a copy of the file as it is to be, and then writes it. An unchanged file is read as well, because
    /// a later row can override the caller's. The copy is read before the lock is taken, because other writers wait only two
    /// seconds for that. When the file changed meanwhile, nothing is written.
    /// </summary>
    private async Task<string?> EditAsync(Func<JsonObject?, JsonObject?> change, Entry? wanted)
    {
        if (wanted is not null && Request.Name.Length > LongestName)
        {
            return $"DeepSeek Harness takes a server name of at most {LongestName} characters, and '{Request.Name}' has {Request.Name.Length}. Nothing was changed.";
        }

        try
        {
            var before = SettingsFile.Read(run.Config);
            var planned = DeepSeekFile.Edit(before, Request.Name, change);
            var (wrong, unknown) = planned.Problem is null && (planned.Bytes ?? before) is { } bytes ? await ComposeAsync(bytes, dump => Wrong(dump, wanted)) : default;
            var unchanged = $"'{run.Config}' was not changed: ";

            if ((planned.Problem ?? wrong ?? unknown) is { } problem)
            {
                return $"{unchanged}{problem}.{(planned.Problem is not null && _found.Entry?.File == _app ? $" The entry is in '{_app}'." : string.Empty)}";
            }

            if (Request.DryRun)
            {
                return null;
            }

            var wrote = await SettingsFile.WriteAsync(
                run.Config,
                now => SettingsFile.Same(now, before) ? planned : Planned.Refused($"'{run.Config}' was left as it is: another program changed it while DeepSeek Harness tried the new one, so try again"),
                run.Left,
                takeLock: DeepSeekLock.TakeAsync);

            return wrote.Problem is null ? null : wrote.Problem + ".";
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return $"'{run.Config}' could not be read: {failure.Message.TrimEnd('.')}.";
        }
    }

    private string? Wrong(DeepSeekDump dump, Entry? wanted)
    {
        var id = DeepSeekFile.Id(Request.Name);
        var server = dump.Server(Request.Name);
        var own = server?.Row == id && Path.GetFileName(server.File) == Candidate;

        return wanted is null ? own ? "DeepSeek Harness still has the entry without it" : null
            : dump.HoldsOther(id, Request.Name) ? $"another row has the id '{id}', and this one would replace it"
            : server is null ? "DeepSeek Harness does not show the new entry"
            : !own ? $"the row '{server.Row}' of {(Path.GetFileName(server.File) == Candidate ? "this file" : $"'{server.File}'")} has a server of that name, which RegisterAI did not write and which has to be taken out by hand"
            : server.Entry is { } shown && shown.Reads(wanted.Command, wanted.Arguments, wanted.EnvironmentNames)
                && Request.Settings.All(limit => shown.Held.Settings?[limit.Key] == limit.Value) ? null
            : "DeepSeek Harness does not read the new entry back as it was asked for";
    }

    /// <summary>
    /// Asks the harness for its configuration, with the home file as it is or a candidate in its place. What it prints can
    /// hold secrets, so none of it goes into a message.
    /// </summary>
    private async Task<(T? Found, string? Problem)> ComposeAsync<T>(byte[]? candidate, Func<DeepSeekDump, T?> ask)
        where T : class
    {
        var folder = Path.Combine(run.Machine.Temporary, $"registerai-dsh-{Guid.NewGuid():N}");
        var file = candidate is null ? run.Config : Path.Combine(folder, Candidate);

        try
        {
            _ = Directory.CreateDirectory(folder);

            // The copy can hold secrets, so Windows deletes it when it is closed, also when this process is killed.
            using var copy = candidate is null ? null : new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read | FileShare.Delete, 0, FileOptions.DeleteOnClose);
            copy?.Write(candidate);

            string[] files = [.. new[] { _app, file }.Where(Path.Exists)];
            var outcome = await run.RunAsync(["--profile", "web", .. files.SelectMany(each => new[] { "--patch", each }), "--dump-config"], home: folder);

            // Before the copy is closed, because another handle on it can keep its name.
            Clear(folder);

            if (outcome.Answered)
            {
                return (ask(new DeepSeekDump(outcome.Printed)), null);
            }

            // Only the place: the message can quote secrets from the file.
            var refused = Array.Find(files, each => outcome.Output.Contains(each, StringComparison.OrdinalIgnoreCase));
            var place = Place().Match(outcome.Output) is { Success: true } found ? $"line {found.Groups[1]}, column {found.Groups[2]} of" : "the rows of";

            return (null, refused is null || outcome.ExitCode is null or 0
                ? $"DeepSeek Harness {(outcome.Held ? "left a program that holds its output" : outcome.Ending)} when it was asked for its configuration"
                : $"DeepSeek Harness cannot read {place} {(refused == _app || candidate is null ? $"'{refused}'" : "the new file")}");
        }
        catch (Exception failure) when (failure is FormatException or IOException or UnauthorizedAccessException)
        {
            return (null, failure is FormatException ? failure.Message : failure.Message.TrimEnd('.'));
        }
        finally
        {
            Clear(folder);
        }
    }

    /// <summary>Empties and deletes the scratch folder. A link in it is not followed.</summary>
    private static void Clear(string folder)
    {
        var all = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

        try
        {
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", all).OrderByDescending(entry => entry.FullName.Length).Append(new DirectoryInfo(folder)))
            {
                entry.Delete();
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Another program still has a file open.
        }
    }

    [GeneratedRegex("at line ([0-9]+), column ([0-9]+)", RegexOptions.CultureInvariant)]
    private static partial Regex Place();
}
