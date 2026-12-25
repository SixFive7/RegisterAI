// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>A rewrite of the caller's own Codex entry, written in place where Codex takes it.</summary>
internal static partial class Engine
{
    private sealed partial class ClientRun
    {
        /// <summary>
        /// Whether the caller's own Codex entry was written again in place, so that every key
        /// its table had beside the command, the arguments and the variables is still there.
        /// </summary>
        private bool _inPlace;

        /// <summary>
        /// Writes the entry as asked. A rewrite of the caller's own Codex entry is written in
        /// place first: its command, arguments and variables in one <c>config/batchWrite</c>
        /// to <c>codex app-server</c>, which leaves every other key of its table and the
        /// file's comments as they were. Only when Codex did not take that write, and nothing
        /// of it reached the file, is the entry removed and added again, the way every other
        /// write is made, and the advice then names what the old table had that this drops.
        /// </summary>
        /// <param name="before">The entry as it was found.</param>
        /// <param name="change">What is to be done.</param>
        /// <param name="manual">The command a person would run instead.</param>
        /// <returns>What was done.</returns>
        private async Task<ClientResult> RewriteAsync(EntryView before, Change change, string manual)
        {
            if (client is not ClientId.Codex || change is not Change.Replaced || before.State is not (State.Ours or State.OursStale))
            {
                return await WriteAsync(before, change, manual).ConfigureAwait(false);
            }

            var attempt = await WriteInPlaceAsync(before, manual).ConfigureAwait(false);

            if (attempt.Done is { } done)
            {
                return done;
            }

            var talk = attempt.Talked!.Talk;
            var why = $"Codex's app-server did not take the entry's command, arguments and variables in place: {OneLine(attempt.Why!)}.";
            var written = await WriteAsync(before, change, manual).ConfigureAwait(false);
            List<AdviceItem> advice = [.. written.Advice];

            if (written.Action is Change.Failed)
            {
                AddLeft(advice, attempt.Talked);

                return written with { Error = Redact(why + " " + written.Error), Advice = advice };
            }

            if (Dropped(talk, why) is { } dropped)
            {
                advice.Add(dropped);
            }

            AddLeft(advice, attempt.Talked);

            return written with { Advice = advice };
        }

        /// <summary>
        /// Writes the caller's own Codex entry again in place, within what is left of the
        /// budget, and reads it back. At project scope the app-server writes into a copy of
        /// the project's config.toml, which is put back only when Codex said it took the
        /// write. An app-server that stopped before it said so is judged by the entry as it
        /// reads back: written when it reads as asked and no longer as before, not written
        /// when it still reads as before and not as asked, and not known otherwise, which
        /// fails, because removing it and adding it again could undo what it took.
        /// </summary>
        /// <returns>The result when the attempt decided the run; otherwise the conversation and why it did not take the write.</returns>
        private async Task<InPlace> WriteInPlaceAsync(EntryView before, string manual)
        {
            var left = Left;
            var needed = Needed(1);

            if (left < needed)
            {
                _ran.Add(new Ran([_clientPath!, .. CodexAppServer.Arguments], null, false));

                return new(Result(before, Change.Failed, Holding(before, null)) with
                {
                    Manual = manual,
                    Error = $"{client.Info().Executable} was not started: {TooLate("writing the entry again", needed, left)}. Nothing was changed. Run it again with a larger --timeout.",
                });
            }

            var entry = new CodexAppServer.Entry(request.Name, request.Command!, request.Arguments, request.Environment);
            var talked = request.Scope is Scope.Project
                ? await TalkInProjectAsync([], whateverIsLeft: false, entry).ConfigureAwait(false)
                : await TalkAsync([], whateverIsLeft: false, entry: entry).ConfigureAwait(false);
            var talk = talked.Talk;

            // At project scope a write Codex took reaches the project's file when the copy
            // was put back, or when it left the copy as it was, which then already held it.
            var reached = talk.Batch is { Written: true } && (request.Scope is not Scope.Project || talked.Put || talked.After is null);
            var untold = request.Scope is not Scope.Project && talk.BatchSent && talk.Batch is null;

            if (!reached && !untold)
            {
                return new(null, talked, NotTaken(talked));
            }

            var (reading, unknown) = await ReadAsync().ConfigureAwait(false);
            var after = View(reading, unknown);
            var unlike = Unlike(reading);

            if (untold)
            {
                var stopped = $"Codex's app-server stopped before it said whether it took the entry's command, arguments and variables in place: {OneLine(Stopped(talk, talked.Outcome))}.";
                var asBefore = reading.Entry is { } found && Reads(found, before.Command, before.Arguments, before.EnvironmentNames);

                if (unlike is not null && asBefore)
                {
                    return new(null, talked, Stopped(talk, talked.Outcome));
                }

                if (unlike is not null || asBefore)
                {
                    var reads = unlike is null
                        ? "The entry reads back the same either way, because Codex does not print a variable's value"
                        : reading.Unreadable is not null
                            ? "The entry could not be read back"
                            : reading.Entry is null
                                ? $"No entry named '{request.Name}' reads back"
                                : "The entry reads back neither as it was nor as asked";

                    return new(FailedInPlace(before, after, manual, talked, $"{stopped} {reads}, so RegisterAI did not remove it and add it again. Run it again."));
                }
            }
            else if (unlike is not null && talked.Put)
            {
                // What was put into the project's file and does not read back as asked is
                // taken out again.
                var took = $"Codex's app-server took the entry's command, arguments and variables in place, but once that was put into '{_config}' {unlike}";
                var back = await CodexProjectHome.PutOldBackAsync(_config, talked.New!, talked.Old!).ConfigureAwait(false);

                return new(back.Written
                    ? FailedInPlace(before, before, manual, talked, $"{took}, so RegisterAI put the file back as it was. Nothing was changed. Run it again.")
                    : FailedInPlace(before, after, manual, talked, $"{took}, and RegisterAI could not put the file back as it was: {back.Problem}."));
            }
            else if (unlike is not null)
            {
                return new(FailedInPlace(before, after, manual, talked, $"Codex's app-server took the entry's command, arguments and variables in place, but {unlike}."));
            }

            _inPlace = true;
            after = Approved(Holding(after, await ReadSettingsAsync(after).ConfigureAwait(false)));

            List<AdviceItem> advice = [.. ChangeAdvice(Change.Replaced, after)];

            AddLeft(advice, talked);

            return new(Result(before, Change.Replaced, after) with
            {
                Said = Redact(string.Join('\n', _said)),
                Manual = manual,
                Advice = advice,
            });
        }

        /// <summary>Why a write in place that did not reach the file was not taken, as a clause.</summary>
        private static string NotTaken(Talked talked)
        {
            if (talked.Before is { } before)
            {
                return before;
            }

            return talked.Talk.Batch switch
            {
                { Written: false, Refusal: var refusal } => "Codex refused the write: " + refusal,
                { Written: true } => "Codex took the write into a copy of the project's config.toml, and " + talked.After,
                _ => Stopped(talked.Talk, talked.Outcome),
            };
        }

        /// <summary>A rewrite in place that failed, with what the conversation said.</summary>
        private ClientResult FailedInPlace(EntryView before, EntryView after, string manual, Talked talked, string error)
        {
            List<AdviceItem> advice = [];

            AddLeft(advice, talked);

            return Result(before, Change.Failed, after) with
            {
                Said = Redact(string.Join('\n', _said)),
                Manual = manual,
                Advice = advice,
                Error = Redact(error),
            };
        }

        /// <summary>
        /// What removing the entry and adding it again dropped: every key of the old table
        /// beside the command, the arguments, the variables and the settings RegisterAI
        /// carries over, with its value where the value says how the entry and its tools are
        /// used and nothing more; or, when the table could not be read, what may be gone.
        /// </summary>
        /// <param name="talk">The conversation that read the table.</param>
        /// <param name="why">Why the write in place was not taken, as a sentence.</param>
        /// <returns>The advice, or null when nothing was dropped.</returns>
        private AdviceItem? Dropped(CodexAppServer talk, string why)
        {
            const string Again = "RegisterAI removed the entry and added it again with the settings it carries";

            if (talk.Table is not { } table)
            {
                var unread = talk.TableUnread is { } reason && reason != talk.Failure ? $" ({reason})" : string.Empty;

                return new(SettingsNotSet, Redact($"{why} {Again}, and the old entry's table in '{_config}' could not be read first{unread}, so any rule it had for one tool, any list of disabled tools and every other key it had beside those settings are gone, and the entry's approval holds for each of its tools."), null);
            }

            var carried = CodexSetting.All.SelectMany(setting => setting.Aliases.Prepend(setting.Key)).ToHashSet(StringComparer.Ordinal);
            var gone = table.Where(pair => !carried.Contains(pair.Key)).ToList();

            if (gone.Count is 0)
            {
                return null;
            }

            var named = gone.Select(pair => Shown(pair.Key) ? $"{pair.Key} = {Clip(pair.Value)}" : $"{pair.Key}, whose value is not repeated here");
            var tools = gone.Any(pair => pair.Key is "enabled_tools" or "disabled_tools" || pair.Key.StartsWith("tools.", StringComparison.Ordinal))
                ? " The entry's approval now holds for each of its tools."
                : string.Empty;

            return new(SettingsNotSet, Redact($"{why} {Again}, so these keys of the old entry in '{_config}' are gone: {string.Join("; ", named)}.{tools}"), null);
        }

        /// <summary>Whether a key's value is repeated in the advice: those that say whether the entry and which of its tools are used, and how.</summary>
        private static bool Shown(string key) =>
            key is "enabled" or "required" or "enabled_tools" or "disabled_tools" or "env_vars" or "cwd"
            || key.StartsWith("tools.", StringComparison.Ordinal);

        /// <summary>How the entry reads back where it is not as asked, as a clause, or null when it is.</summary>
        private string? Unlike(Reading reading)
        {
            if (reading.Unreadable is { } unreadable)
            {
                return "the entry could not be read back: " + unreadable.TrimEnd('.');
            }

            if (reading.Entry is not { } entry)
            {
                return $"no entry named '{request.Name}' reads back";
            }

            return Reads(entry, request.Command, request.Arguments, request.Environment.Select(pair => pair.Key))
                ? null
                : $"the entry reads back as '{entry.Command}' with {entry.Arguments.Count} argument(s) and {entry.EnvironmentNames.Count} variable(s), not as written";
        }

        /// <summary>Whether an entry has this command, these arguments and variables of these names.</summary>
        private static bool Reads(Entry entry, string? command, IEnumerable<string> arguments, IEnumerable<string> names) =>
            string.Equals(entry.Command, command, StringComparison.Ordinal)
            && entry.Arguments.SequenceEqual(arguments, StringComparer.Ordinal)
            && entry.EnvironmentNames.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(names.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

        /// <summary>Adds the advice about a scratch home that could not be removed, which holds the values of the variables.</summary>
        private static void AddLeft(List<AdviceItem> advice, Talked? talked)
        {
            if (talked?.Left is { } left)
            {
                advice.Add(left);
            }
        }

        /// <summary>Words on one line, without a full stop at the end.</summary>
        private static string OneLine(string text) =>
            string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).TrimEnd('.');

        /// <summary>How a write in place went.</summary>
        /// <param name="Done">The result, when the attempt decided the run.</param>
        /// <param name="Talked">The conversation, when the entry is to be removed and added again.</param>
        /// <param name="Why">Why the write in place was not taken, as a clause.</param>
        private sealed record InPlace(ClientResult? Done, Talked? Talked = null, string? Why = null);
    }
}
