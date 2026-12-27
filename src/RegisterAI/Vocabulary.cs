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
        (State.Ours, "ours", "Your entry, and its program is there (and is <command>, when given)."),
        (State.OursStale, "ours-stale", "Your entry, but its program is missing or is not <command>."),
        (State.Foreign, "foreign", "An entry not known to be yours: its program is neither <command> nor under an --owned-root of this call."),
        (State.Unreadable, "unreadable", "The configuration could not be read. Nothing is assumed."),
        (State.Unknown, "unknown", "The harness has to be asked, and was not found."),
    ];

    public static IReadOnlyList<(Change Change, string Word, string Meaning)> Actions { get; } =
    [
        (Change.None, "none", "No entry was written or removed. A setting that could not be set stands in the error."),
        (Change.Added, "added", "The entry was written where there was none."),
        (Change.Replaced, "replaced", "The entry was written again, in place or by a remove and an add."),
        (Change.Updated, "updated", "The entry was kept, and its approval or a time limit was written."),
        (Change.Removed, "removed", "The entry was removed."),
        (Change.Excepted, "excepted", "--except-harness left this harness out. The entry was read, and nothing was written."),
        (Change.RefusedForeign, "refused-foreign", "The entry is not known to be yours. Nothing was written."),
        (Change.RefusedUnreadable, "refused-unreadable", "The configuration could not be read. Nothing was written."),
        (Change.HarnessNotFound, "harness-not-found", "The harness's program is needed and was not found. Nothing was written."),
        (Change.Failed, "failed", "A harness command failed or timed out, or a change could not be made or confirmed."),
    ];

    public static IReadOnlyList<(string Code, string Meaning)> Advice { get; } =
    [
        ("restart-session", "What is open in the harness does not see the change yet. The text says what to start anew."),
        ("restart-for-path", "The harness keeps the PATH it was started with, and may need a restart to find a command without a path."),
        ("entry-disabled", "Your entry is switched off, so the harness does not start the server. RegisterAI leaves it off."),
        ("entry-differs", "Your entry starts the same program with other arguments or variables, and was kept. --replace writes those of the call."),
        (SettingsNotSet, "The approval or a time limit is not as asked, or could not be read. The exit code is then 6, unless a rule of the person or their organisation decides or the harness has no such setting."),
        ("approval-overridden", "A rule of an organisation or a project wins over the user's settings, or one of their files could not be read. RegisterAI changes neither."),
    ];

    public static IReadOnlyList<(int Code, string Name, string Meaning)> ExitCodes { get; } =
    [
        (0, "done", "Done, or nothing needed doing."),
        (1, "failed", "A change failed or is not confirmed, or the output was not written."),
        (2, "usage", "The command line was not understood. Nothing was run."),
        (3, "foreign", "Refused: an entry is not known to be yours."),
        (4, "unreadable", "Refused: a harness's configuration could not be read."),
        (5, "harness-not-found", "A harness that is needed was not found. In a call for every harness: none of them was."),
        (6, "settings-not-set", "The entry is as asked, but its approval or a time limit is not, or could not be read."),
    ];

    /// <summary>The first of these that a result has is the exit code of the run.</summary>
    public static IReadOnlyList<int> ExitCodeOrder { get; } = [1, 4, 3, 5, 6, 0];

    public static string Word(this State state) => States.Single(entry => entry.State == state).Word;

    public static string Word(this Change change) => Actions.Single(entry => entry.Change == change).Word;
}
