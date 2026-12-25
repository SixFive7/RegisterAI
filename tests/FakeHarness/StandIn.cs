// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.FakeHarness;

/// <summary>
/// A process the fake harness starts and leaves behind, the way a real harness may start a
/// helper that outlives it.
/// </summary>
/// <param name="File">Where the stand-in writes its own <see cref="FirstLook"/>, which is how a test learns its process id.</param>
/// <param name="HoldsThePipes">Whether it inherits the harness's standard handles, and with them holds the harness's output open.</param>
/// <remarks>
/// <c>FAKEHARNESS_STARTS</c> asks for one: <c>&lt;word&gt;|&lt;file&gt;</c> starts it in the
/// first call whose arguments hold the word, before the call does anything else, and
/// <c>&lt;word&gt;|&lt;file&gt;|holding</c> lets it inherit the harness's standard handles.
/// </remarks>
internal sealed record StandIn(string File, bool HoldsThePipes)
{
    /// <summary>The variable that asks for one.</summary>
    public const string Variable = "FAKEHARNESS_STARTS";

    /// <summary>The argument the fake harness's process starts it with, before the file.</summary>
    public const string Argument = "--fake-left-behind";

    /// <summary>What follows the file's name in the file that asks it to look again.</summary>
    public const string Ask = ".ask";

    /// <summary>What follows the file's name in the file that gets that second look.</summary>
    public const string Later = ".later";

    /// <summary>
    /// How long it runs when nothing ends it: longer than the suite gives any run of the
    /// tool, so that a run it holds up fails on that budget. A test ends it by its handle.
    /// </summary>
    public static TimeSpan Hold { get; } = TimeSpan.FromMinutes(5);

    /// <summary>The stand-in a call has to start, or null.</summary>
    /// <param name="arguments">The call's argument vector.</param>
    /// <param name="variable">Reads the environment it runs with.</param>
    /// <returns>It, or null.</returns>
    public static StandIn? For(IReadOnlyList<string> arguments, Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(variable);

        return variable(Variable)?.Split('|') is [var word, var file, .. var rest] && arguments.Contains(word) && !System.IO.File.Exists(file)
            ? new StandIn(file, rest is ["holding"])
            : null;
    }
}
