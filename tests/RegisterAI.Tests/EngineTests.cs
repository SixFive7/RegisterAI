// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Json.Nodes;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The decisions, in process: what each verb does to each state, for both harnesses and
/// both scopes, with the harness model answering every call and every call recorded.
/// The calls a test expects to be absent are asserted absent, because "refused" and
/// "tried and failed" differ only in whether anything ran.
/// </summary>
internal sealed class EngineTests
{
    private const string RemoveAdd = "remove add";
    private const string ListGet = "list get";
    private const string ListOnly = "list";

    /// <summary>
    /// Register is safe to repeat: the first adds, the next leave the entry alone, and
    /// only --replace rewrites it. One entry at the end, for each harness.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task RepeatedRegistersLeaveExactlyOneEntryAndOnlyReplaceRewritesIt()
    {
        using var bench = Bench.Create("repeat");
        string[] register = ["register", "--name", "demo", "--harness", "claude-code", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server];

        await Assert.That((await bench.RunAsync(register)).Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That((await bench.RunAsync(register)).Results[0].Action).IsEqualTo(Change.None);

        // Claude Code is read from its file, so a register with nothing to do runs nothing.
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("add");

        await Assert.That((await bench.RunAsync(With(register, "--replace"))).Results[0].Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs.Skip(1))).IsEqualTo(RemoveAdd);
        await Assert.That(JsonNode.Parse(await File.ReadAllTextAsync(bench.ClaudeUserFile))!["mcpServers"]!.AsObject().Count).IsEqualTo(1);

        // Codex, read through its own list command, and the settings of the caller's own
        // entry through its get command. A new entry has no approval, which the app-server
        // writes, and a rewrite of the caller's own entry is written in place by the
        // app-server, which keeps it.
        bench.Runner.Calls.Clear();
        string[] codex = ["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server];

        await Assert.That((await bench.RunAsync(codex)).Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list add list get app-server get");

        bench.Runner.Calls.Clear();
        await Assert.That((await bench.RunAsync(codex)).Results[0].Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(ListGet);

        bench.Runner.Calls.Clear();
        await Assert.That((await bench.RunAsync(With(codex, "--replace"))).Results[0].Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get");
    }

    /// <summary>
    /// An own entry gone stale is rewritten; a foreign one is refused with nothing run,
    /// unless --take-over says a person asked for exactly that.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnOwnStaleEntryIsRewrittenAndAForeignOneIsRefused()
    {
        using var bench = Bench.Create("stale");
        string[] register = ["register", "--name", "demo", "--harness", "claude-code", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server];

        // Own: under the root, naming a file an older version had.
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, Path.Combine(bench.Root, "old", "demo-mcp.exe"));

        var rewritten = (await bench.RunAsync(register)).Results[0];

        await Assert.That(rewritten.Before.State).IsEqualTo(State.OursStale);
        await Assert.That(rewritten.Action).IsEqualTo(Change.Replaced);
        await Assert.That(rewritten.After.State).IsEqualTo(State.Ours);
        await Assert.That(rewritten.After.Command).IsEqualTo(bench.Server);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(RemoveAdd);

        // Foreign: refused, the file unchanged, nothing run.
        bench.Runner.Calls.Clear();
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, @"D:\Other\demo-mcp.exe");
        var untouched = await File.ReadAllTextAsync(bench.ClaudeUserFile);

        var refused = await bench.RunAsync(register);

        await Assert.That(refused.Results[0].Action).IsEqualTo(Change.RefusedForeign);
        await Assert.That(refused.ExitCode).IsEqualTo(3);
        await Assert.That(refused.Results[0].Error!).Contains(@"D:\Other\demo-mcp.exe");
        await Assert.That(await File.ReadAllTextAsync(bench.ClaudeUserFile)).IsEqualTo(untouched);
        await Assert.That(bench.Runner.Calls).IsEmpty();

        var takenOver = await bench.RunAsync(With(register, "--take-over"));

        await Assert.That(takenOver.Results[0].Action).IsEqualTo(Change.Replaced);
        await Assert.That(takenOver.Results[0].After.State).IsEqualTo(State.Ours);
    }

    /// <summary>
    /// An own entry that already names the command is left as it is, arguments a person
    /// added included. One naming another file under the root is rewritten.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnOwnMatchingEntryIsLeftAloneArgumentsAndAll()
    {
        using var bench = Bench.Create("matching");
        string[] register = ["register", "--name", "demo", "--harness", "claude-code", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server];

        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server, ["--added-by-a-person"]);

        // The approval register writes is there, so the entry is all that could change.
        bench.ApproveInClaude();

        var kept = (await bench.RunAsync(register)).Results[0];

        await Assert.That(kept.Before.State).IsEqualTo(State.Ours);
        await Assert.That(kept.Action).IsEqualTo(Change.None);
        await Assert.That(kept.Before.Arguments).IsEquivalentTo(["--added-by-a-person"]);
        await Assert.That(bench.Runner.Calls).IsEmpty();

        // Another file of the same product, which exists: own, and not the one asked for.
        var other = Path.Combine(bench.Root, "demo-app.exe");
        await File.WriteAllTextAsync(other, "the product's window, not its server");
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, other);

        var repointed = (await bench.RunAsync(register)).Results[0];

        await Assert.That(repointed.Before.State).IsEqualTo(State.OursStale);
        await Assert.That(repointed.Action).IsEqualTo(Change.Replaced);
        await Assert.That(repointed.After.Command).IsEqualTo(bench.Server);
    }

    /// <summary>
    /// A configuration that cannot be read is never taken to hold nothing: every verb
    /// refuses with exit code 4 and runs nothing.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnUnreadableConfigurationIsNeverReadAsNothingRegistered()
    {
        using var bench = Bench.Create("unreadable");

        foreach (var text in new[] { "{ not json", string.Empty, "  \n", "{\"mcpServers\": []}", "[1, 2]" })
        {
            await File.WriteAllTextAsync(bench.ClaudeUserFile, text);

            var status = await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code");
            var register = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server);
            var unregister = await bench.RunAsync("unregister", "--name", "demo", "--harness", "claude-code", "--scope", "user", "--owned-root", bench.Root);

            await Assert.That(status.Results[0].Before.State).IsEqualTo(State.Unreadable);
            await Assert.That(status.ExitCode).IsEqualTo(4);
            await Assert.That(status.Results[0].Error!).Contains("not known");
            await Assert.That(register.Results[0].Action).IsEqualTo(Change.RefusedUnreadable);
            await Assert.That(unregister.Results[0].Action).IsEqualTo(Change.RefusedUnreadable);
            await Assert.That(register.ExitCode).IsEqualTo(4);
        }

        await Assert.That(bench.Runner.Calls).IsEmpty();

        // Codex: a list that fails, and a list that is not JSON.
        foreach (var answer in new[] { new RunOutcome(1, "codex: something went wrong", false, null) { Printed = string.Empty }, new RunOutcome(0, "codex: unrecognized subcommand", false, null) { Printed = "codex: unrecognized subcommand" } })
        {
            bench.Runner.Calls.Clear();
            bench.Runner.Answer = arguments => arguments is ["mcp", "list", ..] ? answer : null;

            var refused = await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server);

            await Assert.That(refused.Results[0].Action).IsEqualTo(Change.RefusedUnreadable);
            await Assert.That(refused.Results[0].Error!).Contains("not known");
            await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(ListOnly);
        }
    }

    /// <summary>
    /// A Claude Code file that is not UTF-8 is read the way one that is not JSON is, with a
    /// byte order mark or without one, and the error says why. A file in UTF-8 with the
    /// mark is read as before.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AClaudeFileThatIsNotUtf8IsUnreadableAndSaysSo()
    {
        using var bench = Bench.Create("notutf8");
        const string Command = "C:\\Apps\\D\u00EBmo\\demo-mcp.exe";
        var json = "{\"mcpServers\": {\"demo\": {\"type\": \"stdio\", \"command\": \"" + Command.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"}}}";

        // JSON in Latin-1, where Claude Code writes UTF-8: the letter is one byte and not two.
        var latin1 = Encoding.Latin1.GetBytes(json);
        byte[][] contents = [latin1, [0xEF, 0xBB, 0xBF, .. latin1]];
        var file = bench.ClaudeUserFile;

        foreach (var bytes in contents)
        {
            await File.WriteAllBytesAsync(file, bytes);

            var status = await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code");
            var register = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server);
            var unregister = await bench.RunAsync("unregister", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root);

            await Assert.That(status.Results[0].Before.State).IsEqualTo(State.Unreadable);
            await Assert.That(status.ExitCode).IsEqualTo(4);
            await Assert.That(status.Results[0].Error).IsEqualTo($"'{file}' is not UTF-8, so what is registered there is not known.");
            await Assert.That(register.Results[0].Action).IsEqualTo(Change.RefusedUnreadable);
            await Assert.That(register.ExitCode).IsEqualTo(4);
            await Assert.That(unregister.Results[0].Action).IsEqualTo(Change.RefusedUnreadable);
        }

        await Assert.That(bench.Runner.Calls).IsEmpty();

        await File.WriteAllBytesAsync(bench.ClaudeUserFile, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(json)]);

        var marked = await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code");

        await Assert.That(marked.Results[0].Before.State).IsEqualTo(State.Foreign);
        await Assert.That(marked.Results[0].Before.Command).IsEqualTo(Command);
        await Assert.That(marked.Results[0].Error).IsNull();
    }

    /// <summary>
    /// Neither register nor unregister touches an entry the caller did not write, for
    /// either harness, and an entry with a URL or another transport is never the caller's.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task NeitherVerbTouchesAForeignEntry()
    {
        using var bench = Bench.Create("foreign");
        var register = new[] { "register", "--name", "demo", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server };
        var unregister = new[] { "unregister", "--name", "demo", "--scope", "user", "--owned-root", bench.Root };

        Bench.WriteClaudeEntry(bench.ClaudeUserFile, @"D:\Other\demo-mcp.exe");
        bench.WriteCodexEntry(bench.Variables["CODEX_HOME"]!, @"D:\Other\demo-mcp.exe");

        foreach (var command in new[] { register, unregister })
        {
            bench.Runner.Calls.Clear();

            var result = await bench.RunAsync([.. command[..1], "--harness", "claude-code", "--harness", "codex", .. command[1..]]);

            await Assert.That(result.Results.Select(item => item.Action)).IsEquivalentTo([Change.RefusedForeign, Change.RefusedForeign]);
            await Assert.That(result.ExitCode).IsEqualTo(3);

            // The one call is Codex's list: a read.
            await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(ListOnly);
        }

        // An entry that is not a local command, under the caller's own name.
        foreach (var extra in new[] { new JsonObject { ["url"] = "https://example.com/mcp" }, new JsonObject { ["type"] = "http" } })
        {
            Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server, extra: extra);

            var status = await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server);

            await Assert.That(status.Results[0].Before.State).IsEqualTo(State.Foreign);
        }

        // With no owned root and no command, every entry is foreign.
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);

        var blind = await bench.RunAsync("unregister", "--name", "demo", "--harness", "claude-code", "--scope", "user");

        await Assert.That(blind.Results[0].Action).IsEqualTo(Change.RefusedForeign);
    }

    /// <summary>
    /// The reader tells every state apart: no file, no servers, no entry, own, own and
    /// gone, own and something else, foreign, and both shapes of Codex's list.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheReaderTellsEveryStateApart()
    {
        using var bench = Bench.Create("reader");
        var file = bench.ClaudeUserFile;
        var request = Bench.Parse("status", "--name", "demo", "--owned-root", bench.Root, "--", bench.Server);

        State stateOf(Reading reading) =>
            Ownership.Classify(reading.Entry, request, Ownership.Resolve(reading.Entry?.Command, HarnessId.ClaudeCode, bench.Machine));

        await Assert.That(stateOf(Entries.FromClaudeFile(file, "demo"))).IsEqualTo(State.Absent);

        await File.WriteAllTextAsync(file, "{\"projects\": {}}");
        await Assert.That(stateOf(Entries.FromClaudeFile(file, "demo"))).IsEqualTo(State.Absent);

        Bench.WriteClaudeEntry(file, bench.Server);
        await Assert.That(stateOf(Entries.FromClaudeFile(file, "something-else"))).IsEqualTo(State.Absent);
        await Assert.That(stateOf(Entries.FromClaudeFile(file, "demo"))).IsEqualTo(State.Ours);

        Bench.WriteClaudeEntry(file, Path.Combine(bench.Root, "gone.exe"));
        await Assert.That(stateOf(Entries.FromClaudeFile(file, "demo"))).IsEqualTo(State.OursStale);

        Bench.WriteClaudeEntry(file, @"D:\Other\demo-mcp.exe");
        await Assert.That(stateOf(Entries.FromClaudeFile(file, "demo"))).IsEqualTo(State.Foreign);

        // Codex: a bare array, the same inside a wrapper, another server's entry, and words.
        var listed = "[{\"name\":\"demo\",\"enabled\":true,\"transport\":{\"type\":\"stdio\",\"command\":" + System.Text.Json.JsonSerializer.Serialize(bench.Server) + ",\"args\":[\"--stdio\"],\"env\":{\"A\":\"1\"}}}]";

        var bare = Entries.FromCodexList(listed, "demo");
        var wrapped = Entries.FromCodexList("{\"servers\":" + listed + "}", "demo");

        await Assert.That(bare.Entry!.Command).IsEqualTo(bench.Server);
        await Assert.That(bare.Entry.Arguments).IsEquivalentTo(["--stdio"]);
        await Assert.That(bare.Entry.EnvironmentNames).IsEquivalentTo(["A"]);
        await Assert.That(wrapped.Entry!.Command).IsEqualTo(bench.Server);
        await Assert.That(Entries.FromCodexList(listed, "other").Entry).IsNull();
        await Assert.That(Entries.FromCodexList("not json", "demo").Unreadable).IsNotNull();
        await Assert.That(Entries.FromCodexList("{\"something\": 1}", "demo").Unreadable).IsNotNull();
    }

    /// <summary>
    /// Claude Code expands ${NAME} and ${NAME:-default} and leaves an unset name as
    /// written; Codex expands nothing, so the same spelling is the caller's own in one
    /// harness and foreign in the other.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ClaudeCodeExpandsBracedVariablesAndCodexExpandsNothing()
    {
        using var bench = Bench.Create("expand");
        bench.Variables["DEMO_ROOT"] = bench.Root;
        bench.Variables["EMPTY"] = string.Empty;

        string? variable(string name) => bench.Variables.GetValueOrDefault(name);

        await Assert.That(Ownership.Expand("${DEMO_ROOT}/demo-mcp.exe", variable)).IsEqualTo(bench.Root + "/demo-mcp.exe");
        await Assert.That(Ownership.Expand("${NO_SUCH_NAME}/x", variable)).IsEqualTo("${NO_SUCH_NAME}/x");
        await Assert.That(Ownership.Expand("${NO_SUCH_NAME:-fallback}/x", variable)).IsEqualTo("fallback/x");
        await Assert.That(Ownership.Expand("${EMPTY:-fallback}/x", variable)).IsEqualTo("fallback/x");
        await Assert.That(Ownership.Expand("no variable", variable)).IsEqualTo("no variable");

        const string Spelled = "${DEMO_ROOT}/demo-mcp.exe";
        var request = Bench.Parse("status", "--name", "demo", "--owned-root", bench.Root);
        var entry = new Entry(Spelled, [], [], IsStdio: true);

        await Assert.That(Ownership.Classify(entry, request, Ownership.Resolve(Spelled, HarnessId.ClaudeCode, bench.Machine))).IsEqualTo(State.Ours);
        await Assert.That(Ownership.Classify(entry, request, Ownership.Resolve(Spelled, HarnessId.Codex, bench.Machine))).IsEqualTo(State.Foreign);

        // Named exactly, the spelling is the caller's own in Codex too, and stale there,
        // because Codex cannot start it.
        var named = Bench.Parse("status", "--name", "demo", "--", Spelled);

        await Assert.That(Ownership.Classify(entry, named, Ownership.Resolve(Spelled, HarnessId.Codex, bench.Machine))).IsEqualTo(State.OursStale);
    }

    /// <summary>
    /// Unregister removes an own entry; over nothing it runs nothing and reports none,
    /// for both harnesses, even though Codex exits 0 when asked to remove nothing.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task UnregisterRemovesAnOwnEntryAndAnAbsentOneRunsNothing()
    {
        using var bench = Bench.Create("unregister");

        _ = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server);
        bench.Runner.Calls.Clear();

        var removed = await bench.RunAsync("unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--owned-root", bench.Root);

        await Assert.That(removed.Results.Select(item => item.Action)).IsEquivalentTo([Change.Removed, Change.Removed]);
        await Assert.That(removed.Results.Select(item => item.After.State)).IsEquivalentTo([State.Absent, State.Absent]);
        await Assert.That(removed.ExitCode).IsEqualTo(0);

        // Claude Code is read from its file and Codex through its list; unregister reads
        // no settings.
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("remove list remove list");

        bench.Runner.Calls.Clear();
        var again = await bench.RunAsync("unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--owned-root", bench.Root);

        await Assert.That(again.Results.Select(item => item.Action)).IsEquivalentTo([Change.None, Change.None]);
        await Assert.That(again.ExitCode).IsEqualTo(0);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(ListOnly);
    }

    /// <summary>
    /// With no harness anywhere the tool says where it looked and what to run, and runs
    /// nothing. Claude Code's state is still read from its file; Codex's is unknown.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AMachineWithNoHarnessIsReportedAndNothingRuns()
    {
        using var bench = Bench.Create("noharness");
        bench.Variables["PATH"] = string.Empty;

        var register = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server);

        await Assert.That(register.Results.Select(item => item.Action)).IsEquivalentTo([Change.HarnessNotFound, Change.HarnessNotFound]);
        await Assert.That(register.ExitCode).IsEqualTo(5);
        await Assert.That(register.Results[0].Before.State).IsEqualTo(State.Absent);
        await Assert.That(register.Results[1].Before.State).IsEqualTo(State.Unknown);
        await Assert.That(register.Results[0].Manual!).Contains("claude mcp add demo --scope user --");
        await Assert.That(register.Results[1].Error!).Contains("chrome-native-hosts-v2.json");
        await Assert.That(bench.Runner.Calls).IsEmpty();

        // status answers for Claude Code from its file; with all, a missing harness is
        // exit 5 only when every harness is missing.
        var all = await bench.RunAsync("status", "--name", "demo");
        var codex = await bench.RunAsync("status", "--name", "demo", "--harness", "codex");

        await Assert.That(all.ExitCode).IsEqualTo(0);
        await Assert.That(codex.ExitCode).IsEqualTo(5);
        await Assert.That(codex.Results[0].Error!).Contains("not known");

        // A named executable that is not there is reported as such.
        var named = await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", "codex=" + bench.Scratch.In("missing", "codex.exe"), "--", bench.Server);

        await Assert.That(named.Results[0].Error!).Contains("--harness-exe names");
    }

    /// <summary>
    /// A harness that refuses, hangs, cannot be started or throws is a failure in its own
    /// words with the line to run by hand, and so is a success that does not read back.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AHarnessThatFailsIsReportedInItsOwnWordsWithTheManualLine()
    {
        using var bench = Bench.Create("failing");
        string[] register = ["register", "--name", "demo", "--harness", "claude-code", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server];

        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? new RunOutcome(2, "some other failure", false, null) { Printed = "some other failure" } : null;
        var refused = await bench.RunAsync(register);

        await Assert.That(refused.Results[0].Action).IsEqualTo(Change.Failed);
        await Assert.That(refused.ExitCode).IsEqualTo(1);
        await Assert.That(refused.Results[0].Error!).Contains("exited 2");
        await Assert.That(refused.Results[0].Said).IsEqualTo("some other failure");
        await Assert.That(refused.Results[0].Manual!).Contains("mcp add demo --scope user");

        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? new RunOutcome(null, string.Empty, true, null) { Printed = string.Empty } : null;
        await Assert.That((await bench.RunAsync(register)).Results[0].Error!).Contains("did not finish in time");

        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? RunOutcome.NotStarted("Access is denied") : null;
        await Assert.That((await bench.RunAsync(register)).Results[0].Error!).Contains("Access is denied");

        // Exit 0 and nothing written: the read-back is what decides.
        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? new RunOutcome(0, "Added", false, null) { Printed = "Added" } : null;
        var unconfirmed = await bench.RunAsync(register);

        await Assert.That(unconfirmed.Results[0].Action).IsEqualTo(Change.Failed);
        await Assert.That(unconfirmed.Results[0].Error!).Contains("reads back");

        bench.Runner.Answer = null;
        bench.Runner.Throws = true;
        var thrown = await bench.RunAsync(register);

        await Assert.That(thrown.Results[0].Action).IsEqualTo(Change.Failed);
        await Assert.That(thrown.Results[0].Error!).Contains("could not be started");
    }

    /// <summary>Each harness's own commands, with the separator, and no scope flag for Codex.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCommandsAreEachHarnessesOwnAndTheSeparatorIsThere()
    {
        var request = Bench.Parse("register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--env", "A=1", "--", "-dash.exe", "--stdio");

        await Assert.That(Sequence(HarnessRules.AddArguments(HarnessId.ClaudeCode, request)))
            .IsEqualTo("mcp add demo --scope user --env A=1 -- -dash.exe --stdio");
        await Assert.That(Sequence(HarnessRules.AddArguments(HarnessId.Codex, request)))
            .IsEqualTo("mcp add demo --env A=1 -- -dash.exe --stdio");
        await Assert.That(Sequence(HarnessRules.RemoveArguments(HarnessId.ClaudeCode, "demo"))).IsEqualTo("mcp remove demo --scope user");
        await Assert.That(Sequence(HarnessRules.RemoveArguments(HarnessId.Codex, "demo"))).IsEqualTo("mcp remove demo");
        await Assert.That(Sequence(HarnessRules.ListArguments())).IsEqualTo("mcp list --json");
    }

    /// <summary>
    /// The search finds a named executable first, then PATH, then the profile's
    /// .local\bin, then the Codex desktop app's own package, its manifest and the npm
    /// layout; the refusal names every place it looked.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheSearchOrderHoldsAndTheRefusalNamesEveryPlace()
    {
        using var bench = Bench.Create("search");
        var plain = Bench.Parse("status", "--name", "demo");

        await Assert.That(HarnessRules.Locate(HarnessId.Codex, plain, bench.Machine)).IsEqualTo(Path.Combine(bench.Harnesses, "codex.exe"));

        var named = Path.Combine(bench.Scratch.In("named"), "codex.exe");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(named)!);
        await File.WriteAllTextAsync(named, "named");

        await Assert.That(HarnessRules.Locate(HarnessId.Codex, Bench.Parse("status", "--name", "demo", "--harness-exe", "codex=" + named), bench.Machine)).IsEqualTo(named);

        bench.Variables["PATH"] = string.Empty;

        var localBin = Directory.CreateDirectory(Path.Combine(bench.Profile, ".local", "bin")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(localBin, "claude.exe"), VersionResources.ClaudeCode);
        await Assert.That(HarnessRules.Locate(HarnessId.ClaudeCode, plain, bench.Machine)).IsEqualTo(Path.Combine(localBin, "claude.exe"));

        // The desktop app names its CLI in a manifest, and puts it nowhere on PATH.
        var desktop = Path.Combine(bench.Profile, "desktop", "codex.exe");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(desktop)!);
        await File.WriteAllTextAsync(desktop, "desktop");
        var manifest = Path.Combine(bench.Machine.LocalAppData, "OpenAI", "Codex", "chrome-native-hosts-v2.json");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        await File.WriteAllTextAsync(manifest, new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["paths"] = new JsonObject { ["codexCliPath"] = desktop } }) }.ToJsonString());

        await Assert.That(HarnessRules.Locate(HarnessId.Codex, plain, bench.Machine)).IsEqualTo(desktop);

        // The app's own package holds the command-line tool the app runs, and the manifest
        // can name an older copy. A package folder without the file is passed by.
        var newest = Directory.CreateDirectory(Path.Combine(bench.Profile, "package-2")).FullName;
        var older = Path.Combine(bench.Profile, "package-1", "app", "resources", "codex.exe");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(older)!);
        await File.WriteAllTextAsync(older, "the app's own");
        bench.PackageFolders["OpenAI.Codex_2p2nqsd0c76g0"] = [newest, Path.Combine(bench.Profile, "package-1")];

        await Assert.That(HarnessRules.Locate(HarnessId.Codex, plain, bench.Machine)).IsEqualTo(older);

        await File.WriteAllTextAsync(Path.Combine(localBin, "codex.exe"), "the person's own");
        await Assert.That(HarnessRules.Locate(HarnessId.Codex, plain, bench.Machine)).IsEqualTo(Path.Combine(localBin, "codex.exe"));
        File.Delete(Path.Combine(localBin, "codex.exe"));

        bench.PackageFolders.Clear();
        File.Delete(manifest);
        var npm = Path.Combine(bench.Machine.AppData, "npm", "node_modules", "@openai", "codex", "bin", "codex.exe");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(npm)!);
        await File.WriteAllTextAsync(npm, "npm");

        await Assert.That(HarnessRules.Locate(HarnessId.Codex, plain, bench.Machine)).IsEqualTo(npm);

        File.Delete(npm);
        var refusal = HarnessRules.NotFound(HarnessId.Codex, plain, bench.Machine);

        await Assert.That(HarnessRules.Locate(HarnessId.Codex, plain, bench.Machine)).IsNull();
        await Assert.That(refusal).Contains("codex.exe was not found on PATH");
        await Assert.That(refusal).Contains(localBin);
        await Assert.That(refusal).Contains("in the Codex desktop app's package 'OpenAI.Codex_2p2nqsd0c76g0'");
        await Assert.That(refusal).Contains(manifest);
        await Assert.That(refusal).Contains(Path.Combine(bench.Machine.AppData, "npm", "node_modules", "@openai", "codex"));
        await Assert.That(refusal).Contains("--harness-exe codex=<path>");
    }

    /// <summary>
    /// Windows itself is asked where a Store package is: a package every Windows 11 has
    /// gives folders that exist, the newest version first, and a family nobody installed
    /// gives none and no failure.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WindowsTellsWhereAStorePackageIs()
    {
        var folders = Machine.Real().PackageFolders("Microsoft.Windows.ShellExperienceHost_cw5n1h2txyewy");

        await Assert.That(folders.Count).IsGreaterThanOrEqualTo(1);

        foreach (var folder in folders)
        {
            await Assert.That(Directory.Exists(folder)).IsTrue().Because(folder);
            await Assert.That(Path.GetFileName(folder)).StartsWith("Microsoft.Windows.ShellExperienceHost_").Or.StartsWith("ShellExperienceHost_");
        }

        await Assert.That(Machine.Real().PackageFolders("RegisterAI.NoSuchPackage_0000000000000").Count).IsEqualTo(0);
        await Assert.That(Machine.Real().PackageFolders("not a family name").Count).IsEqualTo(0);
    }

    /// <summary>
    /// A package's version is compared as numbers, so 26.1218 is above 26.99, and a name
    /// without one comes last.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheNewestStorePackageComesFirst()
    {
        string[] names = ["OpenAI.Codex_26.99.1.0_x64__2p2nqsd0c76g0", "odd", "OpenAI.Codex_26.1218.6710.0_x64__2p2nqsd0c76g0"];

        await Assert.That(string.Join(' ', StorePackages.NewestFirst(names))).IsEqualTo($"{names[2]} {names[0]} {names[1]}");
    }

    /// <summary>
    /// A batch file the Codex desktop manifest names is passed over, as the search passes
    /// over every batch file, because cmd.exe would read the harness's arguments a second
    /// time. The search goes on to npm, and the refusal names the file and why.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ABatchFileTheDesktopManifestNamesIsPassedOver()
    {
        using var bench = Bench.Create("searchbatch");
        var plain = Bench.Parse("status", "--name", "demo");
        var shim = Path.Combine(bench.Profile, "desktop", "codex.cmd");
        var manifest = Path.Combine(bench.Machine.LocalAppData, "OpenAI", "Codex", "chrome-native-hosts-v2.json");
        var npm = Path.Combine(bench.Machine.AppData, "npm", "node_modules", "@openai", "codex", "bin", "codex.exe");

        bench.Variables["PATH"] = string.Empty;
        _ = Directory.CreateDirectory(Path.GetDirectoryName(shim)!);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(npm)!);
        await File.WriteAllTextAsync(shim, "@\"%~dp0codex.exe\" %*\r\n");
        await File.WriteAllTextAsync(manifest, new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["paths"] = new JsonObject { ["codexCliPath"] = shim } }) }.ToJsonString());
        await File.WriteAllTextAsync(npm, "npm");

        await Assert.That(HarnessRules.Locate(HarnessId.Codex, plain, bench.Machine)).IsEqualTo(npm);

        File.Delete(npm);

        await Assert.That(HarnessRules.Locate(HarnessId.Codex, plain, bench.Machine)).IsNull();
        await Assert.That(HarnessRules.NotFound(HarnessId.Codex, plain, bench.Machine)).Contains($" Passed over: '{shim}', a batch file, which RegisterAI does not start.");
    }

    /// <summary>Both harnesses, always in the same order, whatever order they were asked in, and <c>all</c> for every harness there is.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task BothHarnessesAreListedInAFixedOrderWithDistinctIds()
    {
        await Assert.That(Sequence(HarnessList.All.Select(harness => harness.Word))).IsEqualTo("claude-code codex");
        await Assert.That(Sequence(Bench.Parse("status", "--name", "demo", "--harness", "codex", "--harness", "claude-code").Harnesses.Select(harness => harness.Info().Word)))
            .IsEqualTo("claude-code codex");
        await Assert.That(Bench.Parse("status", "--name", "demo", "--harness", "codex", "--harness", "codex").Harnesses).IsEquivalentTo([HarnessId.Codex]);
        await Assert.That(Bench.Parse("register", "--name", "demo", "--harness", "all", "--", "x.exe").Harnesses).IsEquivalentTo(HarnessList.All.Select(harness => harness.Id));
    }

    /// <summary>
    /// A bare command is looked up on the PATH a new program gets: found, it is reported
    /// with where, and Codex is advised to restart; found nowhere, it resolves to nothing
    /// and no advice names a PATH command, because RegisterAI has none.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ABareCommandIsFoundOnTheNewProgramPathOrResolvesToNothing()
    {
        using var bench = Bench.Create("bare");
        var first = Directory.CreateDirectory(bench.Scratch.In("path-a")).FullName;
        var second = Directory.CreateDirectory(bench.Scratch.In("path-b")).FullName;

        bench.NewProgramPath.AddRange([first, second]);
        await File.WriteAllTextAsync(Path.Combine(second, "demo-mcp.exe"), "server");

        await Assert.That(Ownership.Resolve("demo-mcp.exe", HarnessId.Codex, bench.Machine)).IsEqualTo(Path.Combine(second, "demo-mcp.exe"));
        await Assert.That(Ownership.Resolve("demo-mcp", HarnessId.Codex, bench.Machine)).IsEqualTo(Path.Combine(second, "demo-mcp.exe"));
        await Assert.That(Ownership.Resolve("no-such-server.exe", HarnessId.Codex, bench.Machine)).IsNull();
        await Assert.That(Ownership.IsBareName("demo-mcp.exe")).IsTrue();
        await Assert.That(Ownership.IsBareName(@"C:\Apps\demo-mcp.exe")).IsFalse();

        var found = await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--", "demo-mcp.exe");

        await Assert.That(found.Results[0].After.ResolvesTo).IsEqualTo(Path.Combine(second, "demo-mcp.exe"));
        await Assert.That(found.Results[0].Advice.Select(advice => advice.Code)).Contains("restart-for-path");

        var missing = await bench.RunAsync("status", "--name", "demo", "--harness", "codex", "--", "demo-mcp.exe");

        await Assert.That(missing.Results[0].Before.State).IsEqualTo(State.Ours);

        File.Delete(Path.Combine(second, "demo-mcp.exe"));
        var gone = await bench.RunAsync("status", "--name", "demo", "--harness", "codex", "--", "demo-mcp.exe");

        await Assert.That(gone.Results[0].Before.State).IsEqualTo(State.OursStale);
        await Assert.That(gone.Results[0].Before.ResolvesTo).IsNull();
        await Assert.That(gone.Results[0].Advice).IsEmpty();
    }

    /// <summary>A dry run decides and predicts, and runs no write.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ADryRunDecidesAndRunsNoWrite()
    {
        using var bench = Bench.Create("dryrun");

        var result = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--owned-root", bench.Root, "--dry-run", "--", bench.Server);

        await Assert.That(result.Results.Select(item => item.Action)).IsEquivalentTo([Change.Added, Change.Added]);
        await Assert.That(result.Results.Select(item => item.After.State)).IsEquivalentTo([State.Ours, State.Ours]);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(ListOnly);
        await Assert.That(File.Exists(bench.ClaudeUserFile)).IsFalse();
    }

    /// <summary>
    /// An own entry that names the asked command spelled another way, with forward
    /// slashes, in other case, with a doubled separator, '.' or '..', is current and is not
    /// rewritten, for both harnesses. A hard link reaches the same file today and is another
    /// path, which an update can point at another file, so that entry is rewritten.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnOwnEntrySpellingTheCommandAnotherWayIsCurrent()
    {
        using var bench = Bench.Create("spelling");
        var folder = Path.GetDirectoryName(bench.Server)!;
        var file = Path.GetFileName(bench.Server);
        string[] spellings =
        [
            bench.Server.Replace('\\', '/'),
            bench.Server.ToUpperInvariant().Replace('\\', '/'),
            folder + @"\\" + file,
            folder + @"\..\Demo\" + file,
            folder + @"\.\" + file,
        ];

        foreach (var harness in new[] { "codex", "claude-code" })
        {
            string[] register = ["register", "--name", "demo", "--harness", harness, "--scope", "user", "--owned-root", bench.Root, "--", bench.Server];

            foreach (var spelled in spellings)
            {
                // The approval register writes is there, so the spelling is all that could
                // make the entry change.
                if (harness is "codex")
                {
                    bench.WriteCodexEntry(bench.CodexHome, spelled);
                    Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "approve"));
                }
                else
                {
                    Bench.WriteClaudeEntry(bench.ClaudeUserFile, spelled);
                    bench.ApproveInClaude();
                }

                bench.Runner.Calls.Clear();

                var result = (await bench.RunAsync(register)).Results[0];

                await Assert.That(result.Before.State).IsEqualTo(State.Ours).Because($"{harness} names {spelled}");
                await Assert.That(result.Action).IsEqualTo(Change.None).Because($"{harness} names {spelled}");
                await Assert.That(bench.Runner.Verbs).DoesNotContain("add");
            }
        }

        var link = Path.Combine(folder, "linked-" + file);

        FileNames.HardLink(link, bench.Server);
        bench.WriteCodexEntry(bench.CodexHome, link);

        var relinked = (await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server)).Results[0];

        await Assert.That(relinked.Before.State).IsEqualTo(State.OursStale);
        await Assert.That(relinked.Action).IsEqualTo(Change.Replaced);
    }

    /// <summary>An own entry that names the asked command by its 8.3 short name is current and is not rewritten.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnOwnEntryNamingTheCommandByItsShortNameIsCurrent()
    {
        using var bench = Bench.Create("shortname");
        var shortName = FileNames.Short(bench.Server);

        await Assert.That(shortName).IsNotEqualTo(bench.Server)
            .Because("this row needs the repository on a volume that makes 8.3 names, as its volume did when the row was written; on one that makes none, no short spelling exists to test");

        bench.WriteCodexEntry(bench.CodexHome, shortName);
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "approve"));

        var result = (await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server)).Results[0];

        await Assert.That(result.Before.State).IsEqualTo(State.Ours);
        await Assert.That(result.Action).IsEqualTo(Change.None);
    }

    /// <summary>A sequence as one string, so an assertion on it holds the order too.</summary>
    private static string Sequence(IEnumerable<string> items) => string.Join(' ', items);

    /// <summary>A command line with options added before its <c>--</c>, where options belong.</summary>
    private static string[] With(string[] command, params string[] options)
    {
        var separator = Array.IndexOf(command, "--");

        return [.. command[..separator], .. options, .. command[separator..]];
    }
}
