// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

internal sealed class DecisionTableTests
{
    /// <summary>The table of docs/reference/rules.md and what status answers, with the exit code of each row.</summary>
    public static IEnumerable<Func<(Verb Verb, State State, string Flags, bool NamesCommand, Change Action, int ExitCode)>> Table()
    {
        yield return () => (Verb.Status, State.Absent, "", false, Change.None, 0);
        yield return () => (Verb.Status, State.Ours, "", true, Change.None, 0);
        yield return () => (Verb.Status, State.OursStale, "", false, Change.None, 0);
        yield return () => (Verb.Status, State.Foreign, "", false, Change.None, 0);
        yield return () => (Verb.Status, State.Unreadable, "", false, Change.None, 4);
        yield return () => (Verb.Status, State.Unknown, "", false, Change.None, 5);

        yield return () => (Verb.Register, State.Absent, "", false, Change.Added, 0);
        yield return () => (Verb.Register, State.Ours, "", true, Change.None, 0);
        yield return () => (Verb.Register, State.Ours, "replace", true, Change.Replaced, 0);
        yield return () => (Verb.Register, State.OursStale, "", true, Change.None, 0);
        yield return () => (Verb.Register, State.OursStale, "replace", true, Change.Replaced, 0);
        yield return () => (Verb.Register, State.OursStale, "", false, Change.Replaced, 0);
        yield return () => (Verb.Register, State.Foreign, "", false, Change.RefusedForeign, 3);
        yield return () => (Verb.Register, State.Foreign, "replace", false, Change.RefusedForeign, 3);
        yield return () => (Verb.Register, State.Foreign, "take-over", false, Change.Replaced, 0);
        yield return () => (Verb.Register, State.Unreadable, "take-over", false, Change.RefusedUnreadable, 4);
        yield return () => (Verb.Register, State.Unknown, "", false, Change.HarnessNotFound, 5);

        yield return () => (Verb.Unregister, State.Absent, "", false, Change.None, 0);
        yield return () => (Verb.Unregister, State.Ours, "", true, Change.Removed, 0);
        yield return () => (Verb.Unregister, State.OursStale, "", false, Change.Removed, 0);
        yield return () => (Verb.Unregister, State.Foreign, "", false, Change.RefusedForeign, 3);
        yield return () => (Verb.Unregister, State.Unreadable, "", false, Change.RefusedUnreadable, 4);
        yield return () => (Verb.Unregister, State.Unknown, "", false, Change.HarnessNotFound, 5);
    }

    [Test]
    [MethodDataSource(nameof(Table))]
    public async Task TheStateByVerbTable((Verb Verb, State State, string Flags, bool NamesCommand, Change Action, int ExitCode) row)
    {
        var request = new Request
        {
            Verb = row.Verb,
            Name = "demo",
            Harnesses = [Bench.Claude],
            Replace = row.Flags is "replace",
            TakeOver = row.Flags is "take-over",
        };

        var action = row.Verb is Verb.Status ? Change.None : Engine.Decide(request, row.State, row.NamesCommand);
        var view = new EntryView(row.State);
        var result = new HarnessResult { Harness = Bench.Claude, Before = view, Action = action, After = view };

        await Assert.That(action).IsEqualTo(row.Action);
        await Assert.That(Engine.ExitCode(request, [result])).IsEqualTo(row.ExitCode);
    }

    /// <summary>Callers match on these words, so a change of one is a change of the contract.</summary>
    [Test]
    public async Task ThePublishedWordsAreFixed()
    {
        await Assert.That(string.Join(' ', Vocabulary.States.Select(state => state.Word)))
            .IsEqualTo("absent ours ours-stale foreign unreadable unknown");
        await Assert.That(string.Join(' ', Vocabulary.Actions.Select(action => action.Word)))
            .IsEqualTo("none added replaced updated removed excepted refused-foreign refused-unreadable harness-not-found failed");
        await Assert.That(string.Join(' ', Vocabulary.Advice.Select(advice => advice.Code)))
            .IsEqualTo("restart-session restart-for-path entry-disabled entry-differs settings-not-set approval-overridden");
        await Assert.That(string.Join(' ', Vocabulary.ExitCodes.Select(code => code.Code + "=" + code.Name)))
            .IsEqualTo("0=done 1=failed 2=usage 3=foreign 4=unreadable 5=harness-not-found 6=settings-not-set");
        await Assert.That(string.Join(' ', Vocabulary.ExitCodeOrder)).IsEqualTo("1 4 3 5 6 0");
        await Assert.That(Describe.Schema()).Contains("\"schema\": { \"const\": 1 }");
        await Assert.That(string.Join(", ", CommandLine.Verbs.Select(verb => verb.Name)))
            .IsEqualTo("status, register, unregister, describe, license, help");

        // Every member of the enums has its word.
        await Assert.That(Vocabulary.States.Select(state => state.State).Distinct().Count()).IsEqualTo(Enum.GetValues<State>().Length);
        await Assert.That(Vocabulary.Actions.Select(action => action.Change).Distinct().Count()).IsEqualTo(Enum.GetValues<Change>().Length);
    }

    [Test]
    public async Task SeveralHarnessesTakeTheFirstCodeThatAppliesAndAllForgivesOneMissingHarness()
    {
        static HarnessResult of(Change change, string? error = null)
        {
            var view = new EntryView(State.Absent);

            return new HarnessResult { Harness = Bench.Claude, Before = view, Action = change, After = view, Error = error };
        }

        var named = Bench.Parse("register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--", "x.exe");
        var all = Bench.Parse("register", "--name", "demo", "--", "x.exe");

        await Assert.That(Engine.ExitCode(named, [of(Change.RefusedForeign), of(Change.Failed)])).IsEqualTo(1);
        await Assert.That(Engine.ExitCode(named, [of(Change.RefusedForeign), of(Change.RefusedUnreadable)])).IsEqualTo(4);
        await Assert.That(Engine.ExitCode(named, [of(Change.HarnessNotFound), of(Change.RefusedForeign)])).IsEqualTo(3);
        await Assert.That(Engine.ExitCode(named, [of(Change.Added), of(Change.HarnessNotFound)])).IsEqualTo(5);
        await Assert.That(Engine.ExitCode(all, [of(Change.Added), of(Change.HarnessNotFound)])).IsEqualTo(0);
        await Assert.That(Engine.ExitCode(all, [of(Change.HarnessNotFound), of(Change.HarnessNotFound)])).IsEqualTo(5);
        await Assert.That(Engine.ExitCode(all, [of(Change.None), of(Change.Removed)])).IsEqualTo(0);
        await Assert.That(Engine.ExitCode(named, [of(Change.Added, "no approval"), of(Change.HarnessNotFound)])).IsEqualTo(5);
        await Assert.That(Engine.ExitCode(all, [of(Change.Added, "no approval"), of(Change.HarnessNotFound)])).IsEqualTo(6);
        await Assert.That(Engine.ExitCode(named, [of(Change.Added), of(Change.None, "no approval")])).IsEqualTo(6);
    }
}
