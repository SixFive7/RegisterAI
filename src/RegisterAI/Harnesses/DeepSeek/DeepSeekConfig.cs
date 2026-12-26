// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>
/// The person's configuration of DeepSeek Harness, in its home folder: read by asking the
/// harness what it composes, and changed in one line of the home file, once the harness has
/// composed a copy with that line in it as asked.
/// </summary>
/// <remarks>
/// <c>--dump-config</c> makes the files of the profile it is asked for and does not take the
/// app's own, <c>desktop</c>. So it is asked for <c>web</c> in a home folder made for the call,
/// with the person's files as <c>--patch</c> in the order the app reads them: its profile's
/// file, then the home file, which holds for every profile.
/// </remarks>
/// <param name="run">The run.</param>
internal sealed partial class DeepSeekConfig(HarnessRun run)
{
    private const string Candidate = "registerai-candidate.yml";
    private const int LongestName = 32;

    private readonly string _app = Path.Combine(Path.GetDirectoryName(run.Config)!, "profiles", "desktop", DeepSeekFile.FileName);
    private Reading _found = Reading.Nothing;

    private Request Request => run.Request;

    /// <summary>What the harness has under the name asked for, or why that is not known.</summary>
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

        var (server, problem) = await ComposeAsync(null, dump => dump.Server(Request.Name)).ConfigureAwait(false);

        problem ??= server is { Entry: null } ? $"the row '{server.Row}' of '{server.File}' has a value of a form RegisterAI does not read" : null;

        return _found = problem is null ? new Reading(server?.Entry, null) : new Reading(null, $"What DeepSeek Harness has registered is not known: {problem}.");
    }

    /// <summary>
    /// Writes the entry asked for in RegisterAI's line, or gives what went wrong as a sentence. What a
    /// person added in the caller's own line stays, and one that is switched off in another line
    /// stays so. In one that is taken over it was added to another server, and goes.
    /// </summary>
    public Task<string?> WriteAsync() => EditAsync(
        own =>
        {
            var isOwn = run.View(_found).IsOwn;
            var row = DeepSeekFile.Row(Request, isOwn ? own : null);

            return isOwn && own is null && _found.Entry is { Enabled: false } ? DeepSeekFile.Off(row) : row;
        },
        new Entry(Request.Command, Request.Arguments, [.. Request.Environment.Select(pair => pair.Key)], IsStdio: true));

    /// <summary>Writes the time limits asked for in RegisterAI's line and leaves the rest of the entry as it was read, or gives what went wrong as a sentence.</summary>
    public Task<string?> LimitAsync(Entry kept) => EditAsync(own => own is null ? null : DeepSeekFile.Limit(own, Request), kept);

    /// <summary>Takes RegisterAI's line out, or gives what went wrong as a sentence.</summary>
    public Task<string?> RemoveAsync() => EditAsync(_ => null, null);

    /// <summary>
    /// The harness tries the new file before the lock is taken: it needs half a second or more
    /// for that, and its own writers wait 2 seconds for the lock. A home file that is another one
    /// by then is left alone. A dry run ends with the try.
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
            var (wrong, unknown) = planned.Bytes is { } bytes ? await ComposeAsync(bytes, dump => Wrong(dump, wanted)).ConfigureAwait(false) : default;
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
                takeLock: DeepSeekLock.TakeAsync).ConfigureAwait(false);

            return wrote.Problem is null ? null : wrote.Problem + ".";
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return $"'{run.Config}' could not be read: {failure.Message.TrimEnd('.')}.";
        }
    }

    /// <summary>What is wrong with what the harness composes from the new file, or null.</summary>
    private string? Wrong(DeepSeekDump dump, Entry? wanted)
    {
        var id = DeepSeekFile.Id(Request.Name);
        var server = dump.Server(Request.Name);
        var own = server?.Row == id && Path.GetFileName(server.File) == Candidate;

        return wanted is null ? own ? "DeepSeek Harness still has the entry without it" : null
            : dump.HoldsOther(id, Request.Name) ? $"another row has the id '{id}', and this one would replace it"
            : server is null ? "DeepSeek Harness does not show the new entry"
            : !own ? $"the row '{server.Row}' of {(Path.GetFileName(server.File) == Candidate ? "this file" : $"'{server.File}'")} has a server of that name, which RegisterAI did not write and which has to be taken out by hand"
            : server.Entry is { IsStdio: true } shown && shown.Reads(wanted.Command, wanted.Arguments, wanted.EnvironmentNames)
                && Request.Settings.All(limit => shown.Held.Settings?[limit.Key] == limit.Value) ? null
            : "DeepSeek Harness does not read the new entry back as it was asked for";
    }

    /// <summary>Has the harness compose the person's files, with these bytes in place of the home file when there are any, and gives what is asked of the result, or why there is none.</summary>
    private async Task<(T? Found, string? Problem)> ComposeAsync<T>(byte[]? candidate, Func<DeepSeekDump, T?> ask)
        where T : class
    {
        var folder = Path.Combine(run.Machine.Temporary, $"registerai-dsh-{Guid.NewGuid():N}");
        var file = candidate is null ? run.Config : Path.Combine(folder, Candidate);

        try
        {
            _ = Directory.CreateDirectory(folder);

            // It holds what variables are set to, so Windows deletes it with the handle, also when RegisterAI is ended.
            using var copy = candidate is null ? null : new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read | FileShare.Delete, 0, FileOptions.DeleteOnClose);
            copy?.Write(candidate);

            string[] files = [.. new[] { _app, file }.Where(Path.Exists)];
            var outcome = await run.RunAsync(["--profile", "web", .. files.SelectMany(each => new[] { "--patch", each }), "--dump-config"], variables: new Dictionary<string, string> { ["DSH_HOME"] = folder }).ConfigureAwait(false);

            // While the copy is open: once it is closed, its name stays for as long as another program has it open.
            Clear(folder);

            if (outcome.Answered)
            {
                return (ask(new DeepSeekDump(outcome.Printed)), null);
            }

            // Its message repeats lines of the file it stopped at, which can hold what a
            // variable is set to, so the place is said and not its words.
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

    /// <summary>Removes the folder of a call one entry at a time, without going into a link. What cannot be removed stays in the temporary folder.</summary>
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
            // Held for a moment by another program.
        }
    }

    [GeneratedRegex("at line ([0-9]+), column ([0-9]+)", RegexOptions.CultureInvariant)]
    private static partial Regex Place();
}
