// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Globalization;

namespace RegisterAI;

/// <summary>An entry as a result reports it.</summary>
/// <param name="State">Whose it is.</param>
/// <param name="Command">Its command.</param>
/// <param name="Arguments">Its arguments.</param>
/// <param name="EnvironmentNames">Its environment variables' names.</param>
/// <param name="ResolvesTo">The file its command resolves to.</param>
/// <param name="Codex">The settings of a Codex entry that exists; null for Claude Code and where there is no entry.</param>
internal sealed record EntryView(State State, string? Command, IReadOnlyList<string> Arguments, IReadOnlyList<string> EnvironmentNames, string? ResolvesTo, CodexSettings? Codex = null);

/// <summary>One client command that ran.</summary>
/// <param name="Argv">The client and its arguments, environment values redacted.</param>
/// <param name="ExitCode">Its exit code, or null.</param>
/// <param name="TimedOut">Whether it was stopped for running too long.</param>
internal sealed record Ran(IReadOnlyList<string> Argv, int? ExitCode, bool TimedOut);

/// <summary>A condition worth telling the caller, with a command that addresses it when there is one.</summary>
/// <param name="Code">The published code.</param>
/// <param name="Text">The sentence.</param>
/// <param name="Command">A command a person can run, or null.</param>
internal sealed record AdviceItem(string Code, string Text, string? Command);

/// <summary>What one verb found and did for one client.</summary>
internal sealed record ClientResult
{
    /// <summary>The client.</summary>
    public required ClientId Client { get; init; }

    /// <summary>The scope.</summary>
    public required Scope Scope { get; init; }

    /// <summary>The project folder, for project scope.</summary>
    public string? Project { get; init; }

    /// <summary>The client executable used, or null when none was found.</summary>
    public string? ClientPath { get; init; }

    /// <summary>The file the entry lives in.</summary>
    public string? Config { get; init; }

    /// <summary>The entry before anything ran. For status, the answer.</summary>
    public required EntryView Before { get; init; }

    /// <summary>What was done.</summary>
    public Change Action { get; init; }

    /// <summary>The entry afterwards: read back after a write, predicted in a dry run.</summary>
    public required EntryView After { get; init; }

    /// <summary>The client commands that ran, reads and writes.</summary>
    public IReadOnlyList<Ran> Ran { get; init; } = [];

    /// <summary>What the client printed while writing.</summary>
    public string? Said { get; init; }

    /// <summary>Conditions worth telling the caller.</summary>
    public IReadOnlyList<AdviceItem> Advice { get; init; } = [];

    /// <summary>The line that makes the same change by hand.</summary>
    public string? Manual { get; init; }

    /// <summary>Why the result is not what was asked for, or null.</summary>
    public string? Error { get; init; }
}

/// <summary>A whole run's results and exit code.</summary>
/// <param name="Results">One per client, in the fixed order.</param>
/// <param name="ExitCode">The exit code.</param>
internal sealed record EngineResult(IReadOnlyList<ClientResult> Results, int ExitCode)
{
    /// <summary>What status found on the user PATH; null for every other verb.</summary>
    public PathReport? Path { get; init; }
}

/// <summary>
/// Reads each client's entry, decides, runs the client's own command, reads the entry
/// back, and reports. It never edits a client's file and never touches an entry that
/// is not the caller's own.
/// </summary>
/// <remarks>
/// <para>
/// Every write is followed by a read of the same configuration, and the write counts
/// as done only when that read shows the entry the caller asked for. A client's exit
/// code alone is not trusted: Claude Code exits 1 for every failure it has, a duplicate
/// included, and Codex exits 0 when it removes something that was not there.
/// </para>
/// <para>
/// A Codex entry's settings are read with <c>codex mcp get</c> and written through
/// <c>codex app-server</c>, only when one differs from what is asked or a rewrite of the
/// entry dropped one the caller's own entry had. A setting that does not read back as
/// written is reported with the <c>codex-settings-not-set</c> advice, never as a failed
/// registration: a Codex too old for a key, or one whose app-server cannot write it,
/// still gets its entry.
/// </para>
/// </remarks>
internal static class Engine
{
    /// <summary>Runs status, register or unregister for every client asked about.</summary>
    /// <param name="request">What was asked.</param>
    /// <param name="machine">The machine.</param>
    /// <returns>The results and the exit code.</returns>
    public static async Task<EngineResult> RunAsync(Request request, Machine machine)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(machine);

        var clock = Stopwatch.StartNew();
        var results = new List<ClientResult>();

        foreach (var client in request.Clients)
        {
            var run = new ClientRun(client, request, machine, clock);
            results.Add(await run.ExecuteAsync().ConfigureAwait(false));
        }

        // status reads the user PATH too, for entries naming a folder that is gone. It
        // never removes one: that is 'path remove', when somebody asks for it.
        return new EngineResult(results, ExitCode(request, results))
        {
            Path = request.Verb is Verb.Status ? UserPath.Inspect(machine.UserPath, machine.Variable) : null,
        };
    }

    /// <summary>
    /// The exit code: the first of 1, 4, 3, 5 and 0 that any client's result calls for,
    /// except that with <c>--client all</c> a client that was not found counts only when
    /// none was found.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="results">The results.</param>
    /// <returns>The exit code.</returns>
    public static int ExitCode(Request request, IReadOnlyList<ClientResult> results)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(results);

        var codes = results.Select(result => CodeOf(request.Verb, result)).ToList();

        foreach (var code in Vocabulary.ExitCodeOrder)
        {
            var applies = code is 5
                ? codes.Contains(5) && (!request.AllClients || codes.All(each => each is 5))
                : code is 0 || codes.Contains(code);

            if (applies)
            {
                return code;
            }
        }

        return 0;
    }

    /// <summary>What one result calls for, alone.</summary>
    /// <param name="verb">The verb.</param>
    /// <param name="result">The result.</param>
    /// <returns>1, 3, 4, 5 or 0.</returns>
    public static int CodeOf(Verb verb, ClientResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (verb is Verb.Status)
        {
            return result.Before.State switch
            {
                State.Unreadable => 4,
                State.Unknown => 5,
                _ => 0,
            };
        }

        return result.Action switch
        {
            Change.Failed => 1,
            Change.RefusedUnreadable => 4,
            Change.RefusedForeign => 3,
            Change.ClientNotFound => 5,
            _ => 0,
        };
    }

    /// <summary>
    /// What a verb does about a state: the state-by-verb table, in one place. A write
    /// that needs a client which was not found becomes <see cref="Change.ClientNotFound"/>
    /// in the caller.
    /// </summary>
    /// <param name="request">The verb and its flags.</param>
    /// <param name="state">The entry's state.</param>
    /// <param name="namesCommand">Whether the entry names exactly the caller's command.</param>
    /// <returns>The action.</returns>
    public static Change Decide(Request request, State state, bool namesCommand)
    {
        ArgumentNullException.ThrowIfNull(request);

        return (request.Verb, state) switch
        {
            (_, State.Unknown) => Change.ClientNotFound,
            (_, State.Unreadable) => Change.RefusedUnreadable,
            (Verb.Register, State.Foreign) => request.TakeOver ? Change.Replaced : Change.RefusedForeign,
            (Verb.Register, State.Absent) => Change.Added,
            (Verb.Register, State.Ours) => request.Replace ? Change.Replaced : Change.None,

            // Own and stale: rewritten, unless it already names the command and only the
            // file is missing, which a rewrite would not change.
            (Verb.Register, State.OursStale) => namesCommand && !request.Replace ? Change.None : Change.Replaced,
            (Verb.Unregister, State.Foreign) => Change.RefusedForeign,
            (Verb.Unregister, State.Absent) => Change.None,
            (Verb.Unregister, State.Ours or State.OursStale) => Change.Removed,
            _ => Change.None,
        };
    }

    /// <summary>One client's part of a run.</summary>
    private sealed class ClientRun(ClientId client, Request request, Machine machine, Stopwatch clock)
    {
        private const string SettingsNotSet = "codex-settings-not-set";

        private readonly List<Ran> _ran = [];
        private readonly List<string> _said = [];
        private readonly string? _clientPath = ClientRules.Locate(client, request, machine);
        private readonly string _config = ClientRules.ConfigFile(client, request.Scope, request.Project, machine);

        public async Task<ClientResult> ExecuteAsync()
        {
            var (reading, unknown) = await ReadAsync().ConfigureAwait(false);
            var before = View(reading, unknown);

            before = before with { Codex = await ReadSettingsAsync(before).ConfigureAwait(false) };

            if (request.Verb is Verb.Status)
            {
                return Result(before, Change.None, before) with
                {
                    Advice = PathAdvice(before),
                    Error = reading.Unreadable ?? (unknown ? ClientRules.NotFound(client, request, machine, forStatus: true) : null),
                };
            }

            var change = Decide(request, before.State, Ownership.NamesCommand(reading.Entry, request));

            if ((change is Change.Added or Change.Replaced or Change.Removed) && _clientPath is null)
            {
                change = Change.ClientNotFound;
            }

            var manual = ClientRules.Manual(client, request.Scope, request, add: request.Verb is Verb.Register);

            if (change is not (Change.Added or Change.Replaced or Change.Removed))
            {
                var kept = Result(before, change, before) with
                {
                    Manual = manual,
                    Advice = change is Change.None ? PathAdvice(before) : [],
                    Error = change switch
                    {
                        Change.RefusedForeign => Foreign(before),
                        Change.RefusedUnreadable => reading.Unreadable + " Nothing was changed.",
                        Change.ClientNotFound => ClientRules.NotFound(client, request, machine),
                        _ => null,
                    },
                };

                return await SettleAsync(kept).ConfigureAwait(false);
            }

            if (request.DryRun)
            {
                var predicted = change is Change.Removed ? Empty(State.Absent) : Wanted();

                return await SettleAsync(Result(before, change, predicted) with { Manual = manual, Advice = ChangeAdvice(change, predicted) }).ConfigureAwait(false);
            }

            return await SettleAsync(await WriteAsync(before, change, manual).ConfigureAwait(false)).ConfigureAwait(false);
        }

        /// <summary>
        /// Makes a registered Codex entry's settings read as wanted: what the caller named,
        /// and for a rewrite of the caller's own entry, every setting the old entry had and
        /// the caller did not name, because <c>codex mcp add</c> writes none of them. Only
        /// the settings that differ are written, all in one conversation with
        /// <c>codex app-server</c>, and each is read back before it counts.
        /// </summary>
        private async Task<ClientResult> SettleAsync(ClientResult result)
        {
            if (request.Verb is not Verb.Register || client is not ClientId.Codex || result.Action is not (Change.None or Change.Added or Change.Replaced))
            {
                return result;
            }

            var (target, lost) = Target(result);
            var current = result.After.Codex ?? CodexSettings.None;
            var differing = CodexSetting.All
                .Where(setting => target.ContainsKey(setting.Key) && (current.Error is not null || !setting.Same(current[setting], target[setting.Key])))
                .ToList();

            if (differing.Count is 0)
            {
                return Settled(result, result.After, updated: false, [], lost);
            }

            // Only a setting carried over from the old entry gets here: the options are
            // refused at project scope.
            if (request.Scope is Scope.Project)
            {
                return Settled(
                    result,
                    result.After,
                    updated: false,
                    [.. differing.Select(setting => new Missing(setting, target[setting.Key], Reads(current, setting), "writing the entry again dropped it, and RegisterAI writes Codex settings only at --scope user, because at --scope project Codex's app-server would put its own files into the project's .codex folder"))],
                    lost);
            }

            var changes = differing.ToDictionary(setting => setting.Key, setting => target[setting.Key], StringComparer.Ordinal);

            if (request.DryRun)
            {
                return Settled(result, result.After with { Codex = current.With(changes) }, updated: true, [], lost);
            }

            var (talk, outcome) = await TalkAsync([.. differing.SelectMany(setting => CodexAppServer.EditsFor(request.Name, setting, target[setting.Key]))]).ConfigureAwait(false);
            var read = await GetSettingsAsync().ConfigureAwait(false);
            var missing = CodexSetting.All
                .Where(setting => target.ContainsKey(setting.Key) && (read.Error is not null || !setting.Same(read[setting], target[setting.Key])))
                .Select(setting => new Missing(setting, target[setting.Key], Reads(read, setting), Why(setting, talk, outcome, read)))
                .ToList();

            // A setting counts as updated only when it was written and reads back as asked.
            var updated = differing.Any(setting => missing.All(item => item.Setting != setting));

            return Settled(result, result.After with { Codex = read }, updated, missing, lost) with
            {
                Said = Redact(string.Join('\n', _said)),
            };
        }

        /// <summary>
        /// The settings wanted for the entry: those the caller named, and for a rewrite of
        /// the caller's own entry, those the old entry had that the caller did not name.
        /// A foreign entry taken over passes nothing on: its settings were somebody else's,
        /// and an approval mode is a grant this caller was never given.
        /// </summary>
        private (Dictionary<string, string?> Target, AdviceItem? Lost) Target(ClientResult result)
        {
            var target = new Dictionary<string, string?>(request.CodexAsked, StringComparer.Ordinal);

            if (result.Action is not Change.Replaced || result.Before.State is not (State.Ours or State.OursStale) || result.Before.Codex is not { } old)
            {
                return (target, null);
            }

            if (old.Error is { } unread)
            {
                return (target, new(SettingsNotSet, $"The old entry's Codex settings could not be read before it was written again, so any it had that were not named are gone. {unread}", null));
            }

            foreach (var setting in CodexSetting.All.Where(setting => !target.ContainsKey(setting.Key) && old[setting] is not null))
            {
                target[setting.Key] = old[setting];
            }

            return (target, null);
        }

        /// <summary>
        /// The result with its entry's settings as they now read, the action that follows
        /// from them, and the advice about any that did not take. A kept entry becomes
        /// <see cref="Change.Updated"/> only when a setting was written and reads back.
        /// </summary>
        private ClientResult Settled(ClientResult result, EntryView after, bool updated, List<Missing> missing, AdviceItem? lost)
        {
            var action = result.Action is Change.None && updated ? Change.Updated : result.Action;
            var advice = action is Change.Updated && result.Action is Change.None ? ChangeAdvice(action, after) : [.. result.Advice];

            if (missing.Count > 0)
            {
                advice.Add(NotSet(missing));
            }

            if (lost is not null)
            {
                advice.Add(lost);
            }

            return result with { Action = action, After = after, Advice = advice };
        }

        /// <summary>Why one setting does not read as it was written.</summary>
        private static string Why(CodexSetting setting, CodexAppServer talk, RunOutcome outcome, CodexSettings read)
        {
            var answers = talk.Answers.Where(answer => answer.Edit.Setting == setting).ToList();

            if (answers.FirstOrDefault(answer => !answer.Written) is { } refused)
            {
                return "Codex refused the write: " + refused.Refusal;
            }

            if (!answers.Any(answer => answer.Edit.KeyPath.EndsWith("." + setting.Key, StringComparison.Ordinal)))
            {
                return Stopped(talk, outcome);
            }

            if (read.Error is { } unread)
            {
                return "it could not be read back: " + unread;
            }

            return answers.Any(answer => answer.Status is "okOverridden")
                ? "Codex took the write and reports that a layer above the user configuration overrides it"
                : "Codex took the write, and 'codex mcp get' does not show it back, which is how a Codex that does not know the key answers";
        }

        /// <summary>How a conversation ended before it answered a write.</summary>
        private static string Stopped(CodexAppServer talk, RunOutcome outcome)
        {
            if (outcome.Failure is { } failure)
            {
                return "'codex app-server' could not be started: " + failure;
            }

            var said = outcome.Output.Length > 0 ? ", saying: " + Clip(outcome.Output) : string.Empty;

            return outcome.TimedOut
                ? $"'codex app-server' did not answer in time and was stopped{(talk.Failure is { } how ? " (" + how + ")" : string.Empty)}{said}"
                : $"'codex app-server' exited {outcome.ExitCode}{(talk.Failure is { } why ? ", and " + why : string.Empty)}{said}";
        }

        /// <summary>What a setting reads as, for a sentence: its value, <c>not set</c>, or <c>not known</c> when the read failed.</summary>
        private static string Reads(CodexSettings settings, CodexSetting setting) =>
            settings.Error is not null ? "not known" : settings[setting] ?? "not set";

        private static AdviceItem NotSet(List<Missing> missing)
        {
            var items = missing.Select(item => $"{item.Setting.Key} asked {item.Wanted ?? "not set"}, reads {item.Reads}: {item.Why.TrimEnd('.')}");

            return new(
                SettingsNotSet,
                $"Codex did not take {(missing.Count is 1 ? "this setting" : "these settings")} for the entry, which is registered as it reads: {string.Join("; ", items)}.",
                null);
        }

        /// <summary>Writes settings through one conversation with <c>codex app-server</c>, within what is left of the budget.</summary>
        private async Task<(CodexAppServer Talk, RunOutcome Outcome)> TalkAsync(List<CodexAppServer.Edit> edits)
        {
            var talk = new CodexAppServer(edits);
            var remaining = request.Timeout - clock.Elapsed;
            RunOutcome outcome;

            if (remaining <= TimeSpan.Zero)
            {
                outcome = new RunOutcome(null, string.Empty, false, Spent());
            }
            else
            {
                try
                {
                    outcome = await machine.Converser.ConverseAsync(
                        _clientPath!,
                        CodexAppServer.Arguments,
                        ClientRules.WorkingDirectory(client, request.Scope, request.Project, machine),
                        ClientRules.Environment(client, request.Scope, request.Project),
                        remaining,
                        talk.TalkAsync).ConfigureAwait(false);
                }
                catch (Exception failure) when (failure is IOException or InvalidOperationException or UnauthorizedAccessException)
                {
                    outcome = new RunOutcome(null, string.Empty, false, failure.Message);
                }
            }

            _ran.Add(new Ran([_clientPath!, .. CodexAppServer.Arguments], outcome.ExitCode, outcome.TimedOut));
            _said.AddRange(talk.Transcript);

            if (outcome.Output.Length > 0)
            {
                _said.Add(outcome.Output);
            }

            return (talk, outcome);
        }

        /// <summary>
        /// A Codex entry's settings, read where they are compared or reported: for the
        /// caller's own entry, by status and by register. A foreign entry's settings are not
        /// the caller's to compare, and unregister has nothing to compare them with, so
        /// neither costs a read.
        /// </summary>
        private async Task<CodexSettings?> ReadSettingsAsync(EntryView view) =>
            client is ClientId.Codex && request.Verb is not Verb.Unregister && view.State is State.Ours or State.OursStale
                ? await GetSettingsAsync().ConfigureAwait(false)
                : null;

        private async Task<CodexSettings> GetSettingsAsync()
        {
            var got = await RunAsync(ClientRules.SettingsArguments(request.Name), write: false).ConfigureAwait(false);

            return got.Succeeded
                ? CodexSettings.FromGet(got.Output, request.Name)
                : CodexSettings.Unread($"'codex mcp get {request.Name}' {got.Ending}{(got.Output.Length > 0 ? ", saying: " + Clip(got.Output) : string.Empty)}.");
        }

        private string Spent() =>
            string.Create(CultureInfo.InvariantCulture, $"the run's --timeout of {request.Timeout.TotalSeconds} s was spent before it started");

        private async Task<ClientResult> WriteAsync(EntryView before, Change change, string manual)
        {
            var home = request.Scope is Scope.Project && client is ClientId.Codex ? ClientRules.ProjectHome(request.Project!) : null;
            var createdHome = false;

            // Codex refuses a home that does not exist, and making a folder in somebody's
            // project is a change, so it is made only for a write that needs it.
            if (home is not null && change is not Change.Removed && !Directory.Exists(home))
            {
                _ = Directory.CreateDirectory(home);
                createdHome = true;
            }

            RunOutcome? last = null;

            if (change is Change.Replaced or Change.Removed)
            {
                last = await RunAsync(ClientRules.RemoveArguments(client, request.Scope, request.Name), write: true).ConfigureAwait(false);
            }

            if (change is Change.Added or Change.Replaced)
            {
                last = await RunAsync(ClientRules.AddArguments(client, request.Scope, request), write: true).ConfigureAwait(false);
            }

            var (reading, unknown) = await ReadAsync().ConfigureAwait(false);
            var after = View(reading, unknown);
            var error = Confirm(change, last!, reading, after);

            if (error is null)
            {
                after = after with { Codex = await ReadSettingsAsync(after).ConfigureAwait(false) };
            }
            else if (createdHome)
            {
                RemoveIfEmpty(home!);
            }

            return Result(before, error is null ? change : Change.Failed, after) with
            {
                Said = _said.Count > 0 ? Redact(string.Join('\n', _said)) : null,
                Manual = manual,
                Advice = error is null ? ChangeAdvice(change, after) : [],
                Error = error,
            };
        }

        /// <summary>Why a write is not confirmed, or null when the entry reads as asked.</summary>
        private string? Confirm(Change change, RunOutcome last, Reading reading, EntryView after)
        {
            var executable = client.Info().Executable;

            if (!last.Succeeded)
            {
                return $"{executable} {last.Ending} while {(change is Change.Removed ? "removing" : "writing")} the entry. What it printed is in 'said'.";
            }

            if (change is Change.Removed)
            {
                return after.State is State.Absent
                    ? null
                    : $"{executable} exited 0, but the entry still reads as {after.State.Word()}{(after.Command is { } left ? " naming '" + left + "'" : string.Empty)}.";
            }

            var entry = reading.Entry;
            var asked = request.Environment.Select(pair => pair.Key).Order(StringComparer.OrdinalIgnoreCase);

            if (reading.Unreadable is { } unreadable)
            {
                return $"{executable} exited 0, but the entry could not be read back: {unreadable}";
            }

            if (entry is null
                || !string.Equals(entry.Command, request.Command, StringComparison.Ordinal)
                || !entry.Arguments.SequenceEqual(request.Arguments, StringComparer.Ordinal)
                || !entry.EnvironmentNames.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(asked, StringComparer.OrdinalIgnoreCase))
            {
                return entry is null
                    ? $"{executable} exited 0, but no entry named '{request.Name}' reads back."
                    : $"{executable} exited 0, but the entry reads back as '{entry.Command}' with {entry.Arguments.Count} argument(s) and {entry.EnvironmentNames.Count} variable(s), not as written.";
            }

            return null;
        }

        private async Task<(Reading Reading, bool Unknown)> ReadAsync()
        {
            if (client is ClientId.ClaudeCode)
            {
                return (Entries.FromClaudeFile(_config, request.Name), false);
            }

            if (_clientPath is null)
            {
                return (Reading.Nothing, true);
            }

            // A project with no Codex home holds no entry, and Codex refuses to be asked
            // about a home that does not exist.
            if (request.Scope is Scope.Project && !Directory.Exists(ClientRules.ProjectHome(request.Project!)))
            {
                return (Reading.Nothing, false);
            }

            var listed = await RunAsync(ClientRules.ListArguments(), write: false).ConfigureAwait(false);

            return listed.Succeeded
                ? (Entries.FromCodexList(listed.Output, request.Name), false)
                : (new Reading(null, $"'codex mcp list --json' {listed.Ending}{(listed.Output.Length > 0 ? ", saying: " + Clip(listed.Output) : string.Empty)}, so what Codex has registered is not known."), false);
        }

        private async Task<RunOutcome> RunAsync(List<string> arguments, bool write)
        {
            var remaining = request.Timeout - clock.Elapsed;
            var argv = new List<string> { _clientPath! };

            // The value after each --env is shown by its name alone.
            for (var index = 0; index < arguments.Count; index++)
            {
                argv.Add(index > 0 && arguments[index - 1] is "--env" && arguments[index].IndexOf('=', StringComparison.Ordinal) is > 0 and var equals
                    ? arguments[index][..equals] + "=<redacted>"
                    : arguments[index]);
            }

            RunOutcome outcome;

            if (remaining <= TimeSpan.Zero)
            {
                outcome = new RunOutcome(null, string.Empty, false, Spent());
            }
            else
            {
                try
                {
                    outcome = await machine.Runner.RunAsync(
                        _clientPath!,
                        arguments,
                        ClientRules.WorkingDirectory(client, request.Scope, request.Project, machine),
                        ClientRules.Environment(client, request.Scope, request.Project),
                        remaining).ConfigureAwait(false);
                }
                catch (Exception failure) when (failure is IOException or InvalidOperationException or UnauthorizedAccessException)
                {
                    outcome = new RunOutcome(null, string.Empty, false, failure.Message);
                }
            }

            _ran.Add(new Ran(argv, outcome.ExitCode, outcome.TimedOut));

            if (write && outcome.Output.Length > 0)
            {
                _said.Add(outcome.Output);
            }

            if (client is ClientId.Codex && request.Scope is Scope.Project)
            {
                RemoveResidue(ClientRules.ProjectHome(request.Project!));
            }

            return outcome;
        }

        private EntryView View(Reading reading, bool unknown)
        {
            if (unknown)
            {
                return Empty(State.Unknown);
            }

            if (reading.Unreadable is not null)
            {
                return Empty(State.Unreadable);
            }

            var entry = reading.Entry;
            var resolved = Ownership.Resolve(entry?.Command, client, machine);

            return new EntryView(
                Ownership.Classify(entry, request, resolved),
                entry?.Command,
                entry?.Arguments ?? [],
                entry?.EnvironmentNames ?? [],
                resolved);
        }

        /// <summary>The entry the caller asked for, as a dry run predicts it. A Codex entry written by <c>codex mcp add</c> has none of the settings.</summary>
        private EntryView Wanted()
        {
            var wanted = new Entry(request.Command, request.Arguments, [.. request.Environment.Select(pair => pair.Key)], IsStdio: true);
            var resolved = Ownership.Resolve(request.Command, client, machine);

            return new EntryView(
                Ownership.Classify(wanted, request, resolved),
                wanted.Command,
                wanted.Arguments,
                wanted.EnvironmentNames,
                resolved,
                client is ClientId.Codex ? CodexSettings.None : null);
        }

        private static EntryView Empty(State state) => new(state, null, [], [], null);

        private ClientResult Result(EntryView before, Change change, EntryView after) => new()
        {
            Client = client,
            Scope = request.Scope,
            Project = request.Project,
            ClientPath = _clientPath,
            Config = _config,
            Before = before,
            Action = change,
            After = after,
            Ran = _ran,
        };

        private string Foreign(EntryView before) =>
            before.Command is null
                ? $"The entry named '{request.Name}' is not a local command (it has a URL, another transport or no command), so it is not the caller's. Nothing was changed."
                : $"The entry names '{before.Command}', which is not under an owned root and is not the command given. Nothing was changed.";

        private List<AdviceItem> ChangeAdvice(Change change, EntryView after)
        {
            var advice = new List<AdviceItem>();
            var written = change is not Change.Removed;

            if (client is ClientId.ClaudeCode)
            {
                advice.Add(new("claude-restart-session", "Claude Code reads its MCP configuration when a session starts. Sessions already open do not see this change until they are restarted.", null));

                if (written && request.Scope is Scope.Project)
                {
                    advice.Add(new("claude-approve-project", "Claude Code asks each person to approve this server the first time a session opens in that folder.", null));
                }
            }
            else
            {
                advice.Add(new("codex-new-thread", "Codex does not pick up this change in a thread that is already open. Start a new thread to use it.", null));

                if (written && request.Scope is Scope.Project)
                {
                    advice.Add(new("codex-trust-project", "Codex reads a project's own configuration only in a project it trusts, so this entry does nothing until Codex trusts that folder.", null));
                }
            }

            if (written)
            {
                advice.AddRange(PathAdvice(after));
            }

            return advice;
        }

        /// <summary>
        /// For a bare command: whether the folder it needs is on the PATH a new program
        /// gets, and where that PATH finds it. Nothing here changes the PATH: the advice
        /// names 'registerai path add' for the folder --path-folder gave, and a person or a
        /// program runs it.
        /// </summary>
        private List<AdviceItem> PathAdvice(EntryView entry)
        {
            if (entry.Command is not { } command || !Ownership.IsBareName(client is ClientId.ClaudeCode ? Ownership.Expand(command, machine.Variable) : command))
            {
                return [];
            }

            var name = client.Info().Name;

            // The folder the caller named: it has to be on the PATH, whatever else the
            // bare name finds first.
            if (request.PathFolder is { } needed)
            {
                if (!machine.NewProgramPath().Any(folder => UserPath.Names(folder, needed)))
                {
                    return
                    [
                        new(
                            "path-missing",
                            $"'{needed}' is not on the PATH a newly started program gets, so {name} does not find '{command}' there. The command puts it on the user PATH; 'registerai path remove' with the same folder takes it off again.",
                            UserPath.AddCommand(needed)),
                    ];
                }
            }
            else if (entry.ResolvesTo is null)
            {
                return
                [
                    new(
                        "path-missing",
                        $"No folder on the PATH a newly started program gets holds '{command}', so {name} cannot start this entry. Put the folder that holds it on the user PATH with 'registerai path add <folder>'; 'registerai path remove <folder>' takes it off again. Name that folder with --path-folder and this advice carries the exact command.",
                        null),
                ];
            }

            return client is ClientId.Codex && entry.ResolvesTo is not null
                ? [new("codex-restart-for-path", $"'{command}' is found on PATH at '{entry.ResolvesTo}'. A Codex started before that folder was on PATH does not find it until Codex is restarted.", null)]
                : [];
        }

        /// <summary>Removes every value given with --env from a client's words. Values shorter than three characters are left, because they would match too much.</summary>
        private string Redact(string text) =>
            request.Environment
                .Where(pair => pair.Value.Length >= 3)
                .Aggregate(text, (current, pair) => current.Replace(pair.Value, "<redacted>", StringComparison.Ordinal));

        private static string Clip(string text) => text.Length <= 300 ? text : text[..300] + " (cut)";

        /// <summary>
        /// Removes the empty folders a Codex run leaves in a project's home, innermost
        /// first and only while empty, and never above the home: <c>tmp\arg0</c>, which
        /// codex-cli 0.159 left, and <c>tmp\arg0-windows</c>, which 0.178 leaves instead,
        /// measured 2026-12-15.
        /// </summary>
        private static void RemoveResidue(string home)
        {
            foreach (var folder in new[] { Path.Combine(home, "tmp", "arg0"), Path.Combine(home, "tmp", "arg0-windows"), Path.Combine(home, "tmp") })
            {
                if (!RemoveIfEmpty(folder))
                {
                    return;
                }
            }
        }

        /// <summary>A setting that does not read as it was wanted, and why.</summary>
        /// <param name="Setting">The setting.</param>
        /// <param name="Wanted">The value wanted, or null for not set.</param>
        /// <param name="Reads">What it reads as: its value, <c>not set</c> or <c>not known</c>.</param>
        /// <param name="Why">Why, as a clause.</param>
        private sealed record Missing(CodexSetting Setting, string? Wanted, string Reads, string Why);

        private static bool RemoveIfEmpty(string folder)
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder);
                }

                return true;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Not empty, or not this tool's to remove: left as it is.
                return false;
            }
        }
    }
}
