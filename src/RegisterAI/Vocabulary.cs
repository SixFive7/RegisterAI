// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

internal enum State
{
    Absent,
    Ours,
    OursStale,
    Foreign,
    Unreadable,
    Unknown,
}

internal enum Change
{
    None,
    Added,
    Replaced,
    Updated,
    Removed,
    Excepted,
    RefusedForeign,
    RefusedUnreadable,
    HarnessNotFound,
    Failed,
}

/// <summary>The words of the output, which callers rely on, in the order of help and describe.</summary>
internal static class Vocabulary
{
    public const int Schema = 1;

    public const string SettingsNotSet = "settings-not-set";

    public const string Tool = "registerai";

    public static IReadOnlyList<(State State, string Word, string Meaning)> States { get; } =
    [
        (State.Absent, "absent", "No entry of that name."),
        (State.Ours, "ours", "The caller's own entry, naming a file that exists (and <command>, when given)."),
        (State.OursStale, "ours-stale", "The caller's own entry, naming a missing file or something other than <command>."),
        (State.Foreign, "foreign", "An entry the caller did not write."),
        (State.Unreadable, "unreadable", "The configuration could not be read. Nothing is assumed."),
        (State.Unknown, "unknown", "The harness that answers this question was not found."),
    ];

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

    public static IReadOnlyList<(string Code, string Meaning)> Advice { get; } =
    [
        ("restart-session", "What is open in the harness does not see the change yet. The text says what to restart or to start anew."),
        ("restart-for-path", "The harness finds a bare command on the PATH it started with; one started before a PATH change needs a restart."),
        ("entry-disabled", "The caller's own entry is switched off in the harness, so the harness does not start the server. RegisterAI leaves it off."),
        ("entry-differs", "The caller's own entry names the command and was kept, and its arguments or variables are not those asked for. The text names what differs, a variable by its name and never its value; --replace writes what was asked."),
        (SettingsNotSet, "The approval of the server's tools or a time limit does not read as asked for or written by default, or could not be read. The entry itself is as asked, and the exit code is 6, unless a choice of the person or of their organisation is why, a call for every harness has a time limit that RegisterAI does not set in this one, or an approval is to be taken away in a harness that does not ask."),
        ("approval-overridden", "A rule outside the user's own settings wins over the approval of the server's tools: an organisation's, which holds in every project, or a project's, which holds there. Or a settings file of theirs was not read, so whether one wins is not known. RegisterAI changes neither."),
    ];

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

    /// <summary>The first of these that a result has is the exit code of the run.</summary>
    public static IReadOnlyList<int> ExitCodeOrder { get; } = [1, 4, 3, 5, 6, 0];

    public static string Word(this State state) => States.Single(entry => entry.State == state).Word;

    public static string Word(this Change change) => Actions.Single(entry => entry.Change == change).Word;
}
