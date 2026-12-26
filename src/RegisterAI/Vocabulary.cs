// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>What a harness has under a server's name, as this tool judges it.</summary>
internal enum State
{
    /// <summary>No entry of that name.</summary>
    Absent,

    /// <summary>The caller's own entry, naming a file that exists, and naming the command when one was given.</summary>
    Ours,

    /// <summary>The caller's own entry, naming a missing file or something other than the command.</summary>
    OursStale,

    /// <summary>An entry the caller did not write.</summary>
    Foreign,

    /// <summary>The configuration could not be read.</summary>
    Unreadable,

    /// <summary>The harness that answers the question was not found.</summary>
    Unknown,
}

/// <summary>What one verb did to one harness's entry.</summary>
internal enum Change
{
    /// <summary>Nothing needed doing.</summary>
    None,

    /// <summary>The entry was written where there was none.</summary>
    Added,

    /// <summary>The entry was written again: in place, or removed and added.</summary>
    Replaced,

    /// <summary>The entry was kept, and its approval or a time limit was written and reads back.</summary>
    Updated,

    /// <summary>The entry was removed.</summary>
    Removed,

    /// <summary>The call left the harness out, so its entry was read and nothing was written.</summary>
    Excepted,

    /// <summary>The entry belongs to someone else, so nothing was run.</summary>
    RefusedForeign,

    /// <summary>The configuration could not be read, so nothing was run.</summary>
    RefusedUnreadable,

    /// <summary>The harness was not found, so nothing could be run.</summary>
    HarnessNotFound,

    /// <summary>A harness command failed or timed out, or the result could not be confirmed.</summary>
    Failed,
}

/// <summary>
/// The words this tool publishes. Every one of them is part of the output contract:
/// a caller matches on them, so a change here is a schema change.
/// </summary>
internal static class Vocabulary
{
    /// <summary>The schema number every JSON document carries.</summary>
    public const int Schema = 1;

    /// <summary>The advice that an approval or a time limit does not read as asked, which more than one harness gives.</summary>
    public const string SettingsNotSet = "settings-not-set";

    /// <summary>The tool's name in every document.</summary>
    public const string Tool = "registerai";

    /// <summary>Each state's word and meaning, in the order help and describe list them.</summary>
    public static IReadOnlyList<(State State, string Word, string Meaning)> States { get; } =
    [
        (State.Absent, "absent", "No entry of that name."),
        (State.Ours, "ours", "The caller's own entry, naming a file that exists (and <command>, when given)."),
        (State.OursStale, "ours-stale", "The caller's own entry, naming a missing file or something other than <command>."),
        (State.Foreign, "foreign", "An entry the caller did not write."),
        (State.Unreadable, "unreadable", "The configuration could not be read. Nothing is assumed."),
        (State.Unknown, "unknown", "The harness that answers this question was not found."),
    ];

    /// <summary>Each action's word and meaning.</summary>
    public static IReadOnlyList<(Change Change, string Word, string Meaning)> Actions { get; } =
    [
        (Change.None, "none", "Nothing needed doing, so nothing was written; or a setting that differed could not be set, which exit code 6 and the error say."),
        (Change.Added, "added", "The entry was written where there was none."),
        (Change.Replaced, "replaced", "The entry was written again: in place where the harness can do that, otherwise removed and added."),
        (Change.Updated, "updated", "The entry was kept, and the approval of the server's tools or a time limit was written and reads back."),
        (Change.Removed, "removed", "The entry was removed."),
        (Change.Excepted, "excepted", "The call left this harness out with --except-harness. The entry was read, and nothing was written."),
        (Change.RefusedForeign, "refused-foreign", "The entry belongs to someone else. Nothing was run."),
        (Change.RefusedUnreadable, "refused-unreadable", "The configuration could not be read. Nothing was run."),
        (Change.HarnessNotFound, "harness-not-found", "The harness's executable was not found. Nothing was run."),
        (Change.Failed, "failed", "A harness command failed or timed out, or a change could not be made or confirmed."),
    ];

    /// <summary>Each advice code and the condition it reports.</summary>
    public static IReadOnlyList<(string Code, string Meaning)> Advice { get; } =
    [
        ("restart-session", "What is open in the harness does not see the change yet. The text says what to restart or to start anew."),
        ("restart-for-path", "The harness finds a bare command on the PATH it started with; one started before a PATH change needs a restart."),
        ("entry-disabled", "The caller's own entry is switched off in the harness, so the harness does not start the server. RegisterAI leaves it off."),
        ("entry-differs", "The caller's own entry names the command and was kept, and its arguments or variables are not those asked for. The text names what differs, a variable by its name and never its value; --replace writes what was asked."),
        (SettingsNotSet, "The approval of the server's tools or a time limit does not read as asked for or written by default, or could not be read. The entry itself is as asked, and the exit code is 6, unless a choice of the person or of their organisation is why, a call for every harness has a time limit that RegisterAI does not set in this one, or an approval is to be taken away in a harness that does not ask."),
        ("approval-overridden", "A rule outside the user's own settings wins over the approval of the server's tools: an organisation's, which holds in every project, or a project's, which holds there. Or a settings file of theirs was not read, so whether one wins is not known. RegisterAI changes neither."),
    ];

    /// <summary>Each exit code, its short name and its meaning.</summary>
    public static IReadOnlyList<(int Code, string Name, string Meaning)> ExitCodes { get; } =
    [
        (0, "done", "Done, or nothing needed doing."),
        (1, "failed", "A harness command failed or timed out, a change is not confirmed, or output was not written."),
        (2, "usage", "The command line was not understood. Nothing was run."),
        (3, "foreign", "Refused: the entry belongs to someone else."),
        (4, "unreadable", "Refused: a harness's configuration could not be read."),
        (5, "harness-not-found", "The harness was not found. In a call for every harness, only when none was found."),
        (6, "settings-not-set", "The entry is as asked, but a setting that goes with it is not."),
    ];

    /// <summary>With several harnesses, the exit code is the first of these that applies.</summary>
    public static IReadOnlyList<int> ExitCodeOrder { get; } = [1, 4, 3, 5, 6, 0];

    /// <summary>A state's published word.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The word.</returns>
    public static string Word(this State state) => States.Single(entry => entry.State == state).Word;

    /// <summary>An action's published word.</summary>
    /// <param name="change">The action.</param>
    /// <returns>The word.</returns>
    public static string Word(this Change change) => Actions.Single(entry => entry.Change == change).Word;
}
