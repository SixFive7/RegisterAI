// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>A rewrite of the caller's own Codex entry, written in place.</summary>
internal static partial class Engine
{
    private sealed partial class HarnessRun
    {
        /// <summary>
        /// Writes the caller's own Codex entry again in place: its command, arguments and
        /// variables in one <c>config/batchWrite</c> to <c>codex app-server</c>, which leaves
        /// every other key of its table and the file's comments as they were. The entry is
        /// then read back, and the write counts when it reads as asked and Codex said it took
        /// the write, or stopped before it said so and the entry no longer reads as before.
        /// Otherwise the run fails: removing the entry and adding it again would drop every
        /// other key of its table.
        /// </summary>
        /// <param name="before">The entry as it was found.</param>
        /// <param name="manual">The command a person would run instead.</param>
        /// <returns>What was done.</returns>
        private async Task<HarnessResult> WriteInPlaceAsync(EntryView before, string manual)
        {
            if (Left < Needed(1))
            {
                return NotStarted(before, [_harnessPath!, .. CodexAppServer.Arguments], manual, "writing the entry again", Needed(1));
            }

            var talked = await TalkAsync([], new CodexAppServer.Entry(request.Name, request.Command!, request.Arguments, request.Environment)).ConfigureAwait(false);
            var (reading, unknown) = await ReadAsync().ConfigureAwait(false);
            var after = View(reading, unknown);
            var unlike = Unlike(reading);
            var asBefore = reading.Entry is { } found && Reads(found, before.Command, before.Arguments, before.EnvironmentNames);
            var took = talked.Talk.Batch is { Written: true };

            if (unlike is not null || (!took && asBefore))
            {
                var what = took
                    ? $"Codex's app-server took the entry's command, arguments and variables in place, but {unlike}."
                    : NotTaken(talked, reading, asBefore, asAsked: unlike is null);
                var again = talked.Outcome.TimedOut ? "Run it again with a larger --timeout." : "Run it again, after an update of Codex if it keeps failing.";

                return Result(before, Change.Failed, after) with
                {
                    Said = Redact(string.Join('\n', _said)),
                    Manual = manual,
                    Error = Redact($"{what} {again} To write the entry afresh, run unregister and then register; every other key of its table is then gone."),
                };
            }

            after = Approved(Holding(after, await ReadSettingsAsync(after).ConfigureAwait(false)));

            return Result(before, Change.Replaced, after) with
            {
                Said = Redact(string.Join('\n', _said)),
                Manual = manual,
                Advice = ChangeAdvice(Change.Replaced, after),
            };
        }

        /// <summary>Why a write in place was not taken, in Codex's own words, and how the entry stands now.</summary>
        /// <param name="talked">The conversation.</param>
        /// <param name="reading">The entry as it reads back.</param>
        /// <param name="asBefore">Whether it reads as it did before the write.</param>
        /// <param name="asAsked">Whether it reads as asked, which it can do both ways when only a variable's value is new.</param>
        private string NotTaken(Talked talked, Reading reading, bool asBefore, bool asAsked)
        {
            var untold = talked.Talk is { BatchSent: true, Batch: null };
            var why = talked.Talk.Batch?.Refusal is { } refusal ? "Codex refused the write: " + refusal : Stopped(talked.Talk, talked.Outcome);
            var stands = reading switch
            {
                { Unreadable: not null } when !untold => "Nothing was written",
                { Unreadable: { } unread } => "The entry could not be read back, so whether it was written is not known: " + OneLine(unread),
                { Entry: null } => $"No entry named '{request.Name}' reads back",
                _ when !asBefore => "The entry reads back neither as it was nor as asked",
                _ when untold && asAsked => "The entry reads back the same either way, because RegisterAI compares a variable by its name alone, so whether it was written is not known",
                _ => "The entry is as it was",
            };

            return $"Codex's app-server {(untold ? "stopped before it said whether it took" : "did not take")} the entry's command, arguments and variables in place: {OneLine(why)}. {stands}.";
        }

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

        /// <summary>Words on one line, without a full stop at the end.</summary>
        private static string OneLine(string text) =>
            string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).TrimEnd('.');
    }
}
