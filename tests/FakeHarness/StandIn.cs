// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.FakeHarness;

/// <summary>
/// A process that the fake harness leaves behind, as a real harness can leave a helper that outlives it. It writes its
/// FirstLook to the file, from which a test learns its process id. FAKEHARNESS_STARTS asks for one: "word|file" starts it
/// in the first call that has the word as an argument, and "word|file|holding" gives it the harness's standard handles,
/// with which it keeps the harness's output open.
/// </summary>
internal sealed record StandIn(string File, bool HoldsThePipes)
{
    public const string Variable = "FAKEHARNESS_STARTS";

    public const string Argument = "--fake-left-behind";

    /// <summary>The end of the name of a file that a test makes to ask for a second look.</summary>
    public const string Ask = ".ask";

    /// <summary>The end of the name of the file that gets this second look.</summary>
    public const string Later = ".later";

    /// <summary>How long it runs when no test ends it. This is longer than any run of RegisterAI may take, so a run that waits for it fails.</summary>
    public static TimeSpan Hold { get; } = TimeSpan.FromMinutes(5);

    public static StandIn? For(IReadOnlyList<string> arguments, Func<string, string?> variable) =>
        variable(Variable)?.Split('|') is [var word, var file, .. var rest] && arguments.Contains(word) && !System.IO.File.Exists(file)
            ? new StandIn(file, rest is ["holding"])
            : null;
}
