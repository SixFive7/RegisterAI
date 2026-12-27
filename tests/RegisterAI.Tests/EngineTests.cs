// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.Harnesses;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The decisions, in process: what each verb does to each state, with the harness model
/// answering every call and every call recorded.
/// The calls a test expects to be absent are asserted absent, because "refused" and
/// "tried and failed" differ only in whether anything ran.
/// </summary>
internal sealed class EngineTests
{
    private const string RemoveAdd = "remove add";
    private const string ListGet = "list get";
    private const string ListOnly = "list";

    [Test]
    public async Task AFolderWithTheSamePrefixIsForeign()
    {
        using var bench = Bench.Create("sibling");
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, Path.Combine(bench.Root + "Tools", "server.exe"));
        var result = await bench.RunAsync("unregister", "--name", "demo", "--owned-root", bench.Root, "--harness", "claude-code");

        await Assert.That(result.ExitCode).IsEqualTo(3);
        await Assert.That(result.Results[0].Action).IsEqualTo(Change.RefusedForeign);
        await Assert.That(bench.Runner.Calls).IsEmpty();
    }

    [Test]
    public async Task TheMachinePathReachesTheSearchForBareCommands()
    {
        var path = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? string.Empty;
        var folders = Environment.ExpandEnvironmentVariables(path).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        await Assert.That(Machine.Real().NewProgramPath().Take(folders.Length).SequenceEqual(folders, StringComparer.OrdinalIgnoreCase)).IsTrue();
    }

    /// <summary>
    /// Register is safe to repeat: the first adds, the next leave the entry alone, and
    /// only --replace rewrites it. One entry at the end, for each harness.
    /// </summary>
    [Test]
    public async Task RepeatedRegistersLeaveExactlyOneEntryAndOnlyReplaceRewritesIt()
    {
        using var bench = Bench.Create("repeat");
        string[] register = ["register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server];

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
        string[] codex = ["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server];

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
    [Test]
    public async Task AnOwnStaleEntryIsRewrittenAndAForeignOneIsRefused()
    {
        using var bench = Bench.Create("stale");
        string[] register = ["register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server];

        // Own: under the root, naming a file an older version had.
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, Path.Combine(bench.Root, "old", "demo-mcp.exe"));

        var rewritten = (await bench.RunAsync(register)).Results[0];

        await Assert.That(rewritten.Before.State).IsEqualTo(State.OursStale);
        await Assert.That(rewritten.Action).IsEqualTo(Change.Replaced);
        await Assert.That(rewritten.After.State).IsEqualTo(State.Ours);
        await Assert.That(rewritten.After.Entry!.Command).IsEqualTo(bench.Server);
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
    [Test]
    public async Task AnOwnMatchingEntryIsLeftAloneArgumentsAndAll()
    {
        using var bench = Bench.Create("matching");
        string[] register = ["register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server];

        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server, ["--added-by-a-person"]);

        // The approval register writes is there, so the entry is all that could change.
        bench.ApproveInClaude();

        var kept = (await bench.RunAsync(register)).Results[0];

        await Assert.That(kept.Before.State).IsEqualTo(State.Ours);
        await Assert.That(kept.Action).IsEqualTo(Change.None);
        await Assert.That(kept.Before.Entry!.Arguments).IsEquivalentTo(["--added-by-a-person"]);
        await Assert.That(bench.Runner.Calls).IsEmpty();

        // Another file of the same product, which exists: own, and not the one asked for.
        var other = Path.Combine(bench.Root, "demo-app.exe");
        await File.WriteAllTextAsync(other, "the product's window, not its server");
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, other);

        var repointed = (await bench.RunAsync(register)).Results[0];

        await Assert.That(repointed.Before.State).IsEqualTo(State.OursStale);
        await Assert.That(repointed.Action).IsEqualTo(Change.Replaced);
        await Assert.That(repointed.After.Entry!.Command).IsEqualTo(bench.Server);
    }

    /// <summary>
    /// The caller's own entry that is kept though the call asks for something else is said, in a
    /// dry run too: its arguments, and each variable by its name and never by its value. The
    /// exit code stays 0. An entry that is as asked, or is written again, says nothing of it.
    /// </summary>
    /// <param name="harness">The harness.</param>
    [Test]
    [Arguments("claude-code")]
    [Arguments("codex")]
    public async Task AKeptEntryThatIsNotAsAskedSaysWhatDiffers(string harness)
    {
        using var bench = Bench.Create("differs");
        string[] register = ["register", "--name", "demo", "--harness", harness];
        string[] first = ["--env", "SAME=1", "--env", "TOKEN=old-secret", "--env", "DEBUG=1", "--", bench.Server, "--verbose"];
        string[] second = ["--env", "same=1", "--env", "Token=new-secret", "--env", "LEVEL=2", "--", bench.Server];

        async Task<(HarnessResult Result, string? Told)> run(params string[] arguments)
        {
            var ran = await bench.RunAsync(arguments);

            await Assert.That(ran.ExitCode).IsEqualTo(0);

            return (ran.Results[0], ran.Results[0].Advice.SingleOrDefault(advice => advice.Code is "entry-differs")?.Text);
        }

        await Assert.That((await run([.. register, .. first])).Told).IsNull();
        await Assert.That((await run([.. register, .. first])).Told).IsNull();

        foreach (var dry in new string[][] { ["--dry-run"], [] })
        {
            var (result, told) = await run([.. register, .. dry, .. second]);

            await Assert.That(result.Action).IsEqualTo(Change.None);
            await Assert.That(result.After.Entry!.Arguments).IsEquivalentTo(["--verbose"]);
            await Assert.That(told).IsEqualTo(
                $"The entry in {result.Harness.Info.Name} was kept as it is, and differs from what was asked: other arguments; variables with another value: Token; variables not in the entry: LEVEL; variables only in the entry: DEBUG.");
        }

        // A kept entry whose approval is written says both, and one difference is said alone.
        File.Delete(bench.ClaudeSettingsFile);

        var (settled, both) = await run([.. register, "--tool-approval", harness is "codex" ? "auto" : "approve", "--env", "SAME=1", "--env", "TOKEN=old-secret", "--env", "DEBUG=1", "--", bench.Server]);

        await Assert.That(settled.Action).IsEqualTo(Change.Updated);
        await Assert.That(string.Join(' ', settled.Advice.Select(advice => advice.Code))).IsEqualTo(harness is "codex" ? "restart-session entry-differs" : "entry-differs");
        await Assert.That(both).IsEqualTo($"The entry in {settled.Harness.Info.Name} was kept as it is, and differs from what was asked: other arguments.");

        await Assert.That((await run(["status", "--name", "demo", "--harness", harness, "--", bench.Server])).Told).IsNull();
        await Assert.That((await run([.. register, "--replace", "--dry-run", .. second])).Told).IsNull();
        await Assert.That((await run([.. register, "--replace", .. second])).Told).IsNull();
        await Assert.That((await run([.. register, .. second])).Told).IsNull();
    }

    /// <summary>A harness that shows a variable's name and not its value has the name compared, and nothing said of the value.</summary>
    [Test]
    public async Task AValueAHarnessDoesNotShowIsNotCompared()
    {
        var request = Bench.Parse("register", "--name", "demo", "--harness", "claude-code", "--env", "TOKEN=a", "--env", "LEVEL=2", "--", "demo.exe");

        await Assert.That(Engine.Differs(new Entry("demo.exe", [], ["TOKEN", "LEVEL"], IsStdio: true), request)).IsNull();
        await Assert.That(Engine.Differs(new Entry("demo.exe", [], ["TOKEN"], IsStdio: true), request)).IsEqualTo("variables not in the entry: LEVEL");
    }

    /// <summary>
    /// A configuration that cannot be read is never taken to hold nothing: every verb
    /// refuses with exit code 4 and runs nothing.
    /// </summary>
    [Test]
    public async Task AnUnreadableConfigurationIsNeverReadAsNothingRegistered()
    {
        using var bench = Bench.Create("unreadable");

        foreach (var text in new[] { "{ not json", string.Empty, "  \n", "{\"mcpServers\": []}", "[1, 2]" })
        {
            await File.WriteAllTextAsync(bench.ClaudeUserFile, text);

            var status = await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code");
            var register = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server);
            var unregister = await bench.RunAsync("unregister", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root);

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

            var refused = await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server);

            await Assert.That(refused.Results[0].Action).IsEqualTo(Change.RefusedUnreadable);
            await Assert.That(refused.Results[0].Error!).Contains("not known");
            await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(ListOnly);
        }
    }

    /// <summary>
    /// Neither register nor unregister touches an entry the caller did not write, for
    /// either harness, and an entry with a URL, another transport or no command is never the
    /// caller's.
    /// </summary>
    [Test]
    public async Task NeitherVerbTouchesAForeignEntry()
    {
        using var bench = Bench.Create("foreign");
        var register = new[] { "register", "--name", "demo", "--owned-root", bench.Root, "--", bench.Server };
        var unregister = new[] { "unregister", "--name", "demo", "--owned-root", bench.Root };

        Bench.WriteClaudeEntry(bench.ClaudeUserFile, @"D:\Other\demo-mcp.exe");
        bench.WriteCodexEntry(bench.Variables["CODEX_HOME"]!, @"D:\Other\demo-mcp.exe");

        foreach (var command in new[] { register, unregister })
        {
            bench.Runner.Calls.Clear();

            var result = await bench.RunAsync([.. command[..1], "--harness", "claude-code", "--harness", "codex", .. command[1..]]);

            await Assert.That(result.Results.Select(item => item.Action)).IsEquivalentTo([Change.RefusedForeign, Change.RefusedForeign]);
            await Assert.That(result.ExitCode).IsEqualTo(3);
            await Assert.That(result.Results.Select(item => item.Error!)).IsEquivalentTo(result.Results.Select(item => $@"{item.Harness.Info.Name} has an entry named 'demo' that starts 'D:\Other\demo-mcp.exe'. It is not known to belong to this server. Nothing was changed."));

            // The one call is Codex's list: a read.
            await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(ListOnly);
        }

        // An entry that is not a local command, under the caller's own name.
        foreach (var extra in new[] { new JsonObject { ["url"] = "https://example.com/mcp" }, new JsonObject { ["type"] = "http" }, new JsonObject { ["command"] = "" } })
        {
            Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server, extra: extra);

            var status = await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server);

            await Assert.That(status.Results[0].Before.State).IsEqualTo(State.Foreign);

            var refused = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server);

            await Assert.That(refused.Results[0].Error).IsEqualTo("Claude Code has an entry named 'demo' that is not for a program on this PC: it has a URL, another transport or no command. Nothing was changed.");
        }

        // With no owned root and no command, every entry is foreign.
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);

        var blind = await bench.RunAsync("unregister", "--name", "demo", "--harness", "claude-code");

        await Assert.That(blind.Results[0].Action).IsEqualTo(Change.RefusedForeign);
    }

    /// <summary>
    /// A harness that register is told to leave out is read and never written, whatever is there
    /// and whatever else the call asks, and that is no failure. It is read last, so that it takes no
    /// time from the others, and its result stands where it always does.
    /// </summary>
    [Test]
    public async Task AHarnessTheCallLeavesOutIsReadAndNotWritten()
    {
        using var bench = Bench.Create("except");
        bench.InstallDeepSeek();
        string[] all = ["register", "--name", "demo", "--owned-root", bench.Root, "--", bench.Server];

        async Task<string> run(params string[] options)
        {
            bench.Runner.Calls.Clear();

            var done = await bench.RunAsync(With(all, options));
            var codex = done.Results[1];

            await Assert.That((codex.Error, codex.Manual, codex.Said, codex.Advice.Count)).IsEqualTo((null, null, null, 0));
            await Assert.That(codex.HarnessPath).IsEqualTo(Path.Combine(bench.Harnesses, "codex.exe"));
            await Assert.That(codex.After).IsEqualTo(codex.Before);
            await Assert.That(bench.Runner.Calls.Zip(bench.Runner.Verbs).Where(ran => Path.GetFileName(ran.First.Executable) is "codex.exe").Select(ran => ran.Second).Except(["list", "get"])).IsEmpty();
            await Assert.That(Path.GetFileName(bench.Runner.Calls[^1].Executable)).IsEqualTo("codex.exe");

            return $"{done.ExitCode}: {string.Join(", ", done.Results.Select(result => $"{result.Harness.Info.Id} {result.Action} {result.After.State}"))}";
        }

        string[] except = ["--except-harness", "codex"];

        await Assert.That(await run(except)).IsEqualTo("0: claude-code Added Ours, codex Excepted Absent, deepseek-harness Added Ours");

        // The entry of an earlier call stays, also where another harness has its own written again.
        await Assert.That((await bench.RunAsync(all)).Results[1].Action).IsEqualTo(Change.Added);
        await Assert.That(await run([.. except, "--replace", "--env", "LEVEL=3"])).IsEqualTo("0: claude-code Replaced Ours, codex Excepted Ours, deepseek-harness Replaced Ours");

        // Somebody else's stays too.
        bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");
        await Assert.That(await run([.. except, "--take-over"])).IsEqualTo("0: claude-code None Ours, codex Excepted Foreign, deepseek-harness None Ours");

        // So do the files of the other two, with the approval.
        string files() => string.Join('\n', new[] { bench.ClaudeUserFile, bench.ClaudeSettingsFile, bench.DeepSeekFile }.Select(File.ReadAllText));
        var before = files();
        var others = await bench.RunAsync(With(all, "--except-harness", "claude-code", "--except-harness", "deepseek-harness", "--replace", "--tool-approval", "unset", "--env", "LEVEL=4"));

        await Assert.That(others.Results.Select(result => result.Action)).IsEquivalentTo([Change.Excepted, Change.RefusedForeign, Change.Excepted]);
        await Assert.That(files()).IsEqualTo(before);

        // A list that cannot be read is no failure of this call.
        bench.Runner.Answer = arguments => arguments is ["mcp", "list", ..] ? new RunOutcome(1, "codex: something went wrong", false, null) { Printed = string.Empty } : null;
        await Assert.That(await run(except)).IsEqualTo("0: claude-code None Ours, codex Excepted Unreadable, deepseek-harness None Ours");
    }

    /// <summary>
    /// What a call that leaves a harness out comes to is decided by the others, and it says that no
    /// harness was found only where that is so for the one left out as well: a person who switched
    /// off the only one they have made no mistake.
    /// </summary>
    /// <param name="installed">The harnesses on the PC.</param>
    /// <param name="excepted">Those the call leaves out.</param>
    /// <param name="exitCode">The exit code.</param>
    [Test]
    [Arguments("claude-code codex", "codex", 0)]
    [Arguments("claude-code", "codex", 0)]
    [Arguments("codex", "codex", 0)]
    [Arguments("codex", "claude-code", 0)]
    [Arguments("claude-code codex", "claude-code codex deepseek-harness", 0)]
    [Arguments("", "codex", 5)]
    [Arguments("", "claude-code codex deepseek-harness", 5)]
    public async Task AHarnessLeftOutDoesNotDecideWhatTheCallComesTo(string installed, string excepted, int exitCode)
    {
        using var bench = Bench.Create("except-code");

        foreach (var harness in HarnessList.All.Where(harness => !installed.Split(' ').Contains(harness.Info.Id)))
        {
            File.Delete(Path.Combine(bench.Harnesses, harness.Info.Executable));
        }

        var run = await bench.RunAsync(["register", "--name", "demo", .. excepted.Split(' ').SelectMany(id => new[] { "--except-harness", id }), "--", bench.Server]);

        await Assert.That(run.ExitCode).IsEqualTo(exitCode);

        foreach (var result in run.Results)
        {
            var (found, left) = (installed.Split(' ').Contains(result.Harness.Info.Id), excepted.Split(' ').Contains(result.Harness.Info.Id));

            await Assert.That(result.Action).IsEqualTo(left ? Change.Excepted : found ? Change.Added : Change.HarnessNotFound);
            await Assert.That((result.HarnessPath is not null, result.Error is not null)).IsEqualTo((found, !left && !found));
        }

        var added = run.Results[0].Action is Change.Added;

        await Assert.That((File.Exists(bench.ClaudeUserFile), File.Exists(bench.ClaudeSettingsFile))).IsEqualTo((added, added));

        // Somebody else's entry in a harness that is not left out is refused as ever.
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, @"D:\Other\demo-mcp.exe");
        var refused = await bench.RunAsync("register", "--name", "demo", "--except-harness", "codex", "--", bench.Server);

        await Assert.That(refused.ExitCode).IsEqualTo(3);
    }

    /// <summary>
    /// The reader tells every state apart: no file, no servers, no entry, own, own and
    /// gone, own and something else, and foreign.
    /// </summary>
    [Test]
    public async Task TheReaderTellsEveryStateApart()
    {
        using var bench = Bench.Create("reader");
        var file = bench.ClaudeUserFile;
        var request = Bench.Parse("status", "--name", "demo", "--owned-root", bench.Root, "--", bench.Server);

        State stateOf(Reading reading) =>
            Ownership.Classify(reading.Entry, request, Ownership.Resolve(reading.Entry?.Command, Bench.Claude, bench.Machine));

        await Assert.That(stateOf(Entries.FromJsonFile(file, "mcpServers", "demo"))).IsEqualTo(State.Absent);

        await File.WriteAllTextAsync(file, "{\"projects\": {}}");
        await Assert.That(stateOf(Entries.FromJsonFile(file, "mcpServers", "demo"))).IsEqualTo(State.Absent);

        Bench.WriteClaudeEntry(file, bench.Server);
        await Assert.That(stateOf(Entries.FromJsonFile(file, "mcpServers", "something-else"))).IsEqualTo(State.Absent);
        await Assert.That(stateOf(Entries.FromJsonFile(file, "mcpServers", "demo"))).IsEqualTo(State.Ours);

        Bench.WriteClaudeEntry(file, Path.Combine(bench.Root, "gone.exe"));
        await Assert.That(stateOf(Entries.FromJsonFile(file, "mcpServers", "demo"))).IsEqualTo(State.OursStale);

        Bench.WriteClaudeEntry(file, @"D:\Other\demo-mcp.exe");
        await Assert.That(stateOf(Entries.FromJsonFile(file, "mcpServers", "demo"))).IsEqualTo(State.Foreign);

        Bench.WriteClaudeEntry(file, bench.Server, extra: new JsonObject { ["type"] = false });
        await Assert.That(stateOf(Entries.FromJsonFile(file, "mcpServers", "demo"))).IsEqualTo(State.Foreign);

        // A value is only compared, so one that is no text leaves the entry read.
        await File.WriteAllTextAsync(file, "{\"mcpServers\": {\"demo\": {\"command\": \"x.exe\", \"env\": {\"HALF\": \"\\ud800\", \"NUMBER\": 5}}}}");
        var odd = Entries.FromJsonFile(file, "mcpServers", "demo").Entry;

        await Assert.That(odd?.EnvironmentNames).IsEquivalentTo(["HALF", "NUMBER"]);
        await Assert.That(odd!.HasValue!("HALF", "\ud800")).IsFalse();
        await Assert.That(odd.HasValue!("NUMBER", "5")).IsTrue();
    }

    /// <summary>
    /// Unregister removes an own entry; over nothing it runs nothing and reports none,
    /// for both harnesses, even though Codex exits 0 when asked to remove nothing.
    /// </summary>
    [Test]
    public async Task UnregisterRemovesAnOwnEntryAndAnAbsentOneRunsNothing()
    {
        using var bench = Bench.Create("unregister");

        _ = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server);
        bench.Runner.Calls.Clear();

        var removed = await bench.RunAsync("unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--owned-root", bench.Root);

        await Assert.That(removed.Results.Select(item => item.Action)).IsEquivalentTo([Change.Removed, Change.Removed]);
        await Assert.That(removed.Results.Select(item => item.After.State)).IsEquivalentTo([State.Absent, State.Absent]);
        await Assert.That(removed.ExitCode).IsEqualTo(0);

        // Claude Code is read from its file and Codex through its list; unregister reads
        // no settings.
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("remove list remove list");

        bench.Runner.Calls.Clear();
        var again = await bench.RunAsync("unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--owned-root", bench.Root);

        await Assert.That(again.Results.Select(item => item.Action)).IsEquivalentTo([Change.None, Change.None]);
        await Assert.That(again.ExitCode).IsEqualTo(0);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(ListOnly);
    }

    /// <summary>
    /// With no harness anywhere the tool says where it looked and what to run, and runs
    /// nothing. Claude Code's state is still read from its file; Codex's is unknown.
    /// </summary>
    [Test]
    public async Task AMachineWithNoHarnessIsReportedAndNothingRuns()
    {
        using var bench = Bench.Create("noharness");
        bench.Variables["PATH"] = string.Empty;

        var register = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server);

        await Assert.That(register.Results.Select(item => item.Action)).IsEquivalentTo([Change.HarnessNotFound, Change.HarnessNotFound]);
        await Assert.That(register.ExitCode).IsEqualTo(5);
        await Assert.That(register.Results[0].Before.State).IsEqualTo(State.Absent);
        await Assert.That(register.Results[1].Before.State).IsEqualTo(State.Unknown);
        await Assert.That(register.Results[0].Manual!).Contains("claude mcp add demo --scope user '--'");

        // PowerShell ends a text at a curly quote as well.
        await Assert.That(HelpText.Quote("O'Brien\u2019s")).IsEqualTo("'O''Brien\u2019\u2019s'");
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
        var named = await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--harness-exe", "codex=" + bench.Scratch.In("missing", "codex.exe"), "--", bench.Server);

        await Assert.That(named.Results[0].Error).IsEqualTo($"The program given for Codex is '{bench.Scratch.In("missing", "codex.exe")}', which does not exist, so nothing was run for Codex.");
    }

    [Test]
    public async Task AForeignTransportCannotConfirmALocalRegistration()
    {
        using var bench = Bench.Create("transport");
        bench.Runner.Answer = _ =>
        {
            Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server, extra: new JsonObject { ["type"] = "http" });

            return new RunOutcome(0, "Added", false, null) { Printed = "Added" };
        };

        var run = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--", bench.Server);
        var result = run.Results.Single();

        await Assert.That((run.ExitCode, result.Action, result.After.State)).IsEqualTo((1, Change.Failed, State.Foreign));
        await Assert.That(result.Error).IsNotNull();
    }

    /// <summary>
    /// A harness that refuses, hangs, cannot be started or throws is a failure in its own
    /// words with the line to run by hand, and so is a success that does not read back.
    /// </summary>
    [Test]
    public async Task AHarnessThatFailsIsReportedInItsOwnWordsWithTheManualLine()
    {
        using var bench = Bench.Create("failing");
        string[] register = ["register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server];

        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? new RunOutcome(2, "some other failure", false, null) { Printed = "some other failure" } : null;
        var refused = await bench.RunAsync(register);

        await Assert.That(refused.Results[0].Action).IsEqualTo(Change.Failed);
        await Assert.That(refused.ExitCode).IsEqualTo(1);
        await Assert.That(refused.Results[0].Error).IsEqualTo("claude.exe exited 2 while writing the entry, saying: some other failure.");
        await Assert.That(refused.Results[0].Said).IsEqualTo("some other failure");
        await Assert.That(refused.Results[0].Manual!).Contains("mcp add demo --scope user");

        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? new RunOutcome(null, string.Empty, true, null) { Printed = string.Empty } : null;
        var silent = (await bench.RunAsync(register)).Results[0];

        await Assert.That(silent.Error!).Contains("did not finish in time");
        await Assert.That(silent.Error!).Contains("It printed nothing.");

        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? RunOutcome.NotStarted("Access is denied.") : null;
        await Assert.That((await bench.RunAsync(register)).Results[0].Error!).IsEqualTo("claude.exe could not be started for writing the entry: Access is denied.");

        // Exit 0 and nothing written: the read-back is what decides.
        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? new RunOutcome(0, "Added", false, null) { Printed = "Added" } : null;
        var unconfirmed = await bench.RunAsync(register);

        await Assert.That(unconfirmed.Results[0].Action).IsEqualTo(Change.Failed);
        await Assert.That(unconfirmed.Results[0].Error!).IsEqualTo("claude.exe ended without an error, but there is no entry named 'demo' afterwards.");

        bench.Runner.Answer = null;
        bench.Runner.Throws = true;
        var thrown = await bench.RunAsync(register);

        await Assert.That(thrown.Results[0].Action).IsEqualTo(Change.Failed);
        await Assert.That(thrown.Results[0].Error!).Contains("could not be started");

        // Exit 0, and a variable with another value than asked: neither value is shown.
        bench.Runner.Throws = false;
        bench.Runner.Answer = arguments =>
        {
            Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server, extra: new JsonObject { ["env"] = new JsonObject { ["TOKEN"] = "hush-old" } });

            return new RunOutcome(0, "Added", false, null) { Printed = "Added" };
        };
        var other = await bench.RunAsync([.. register[..^2], "--env", "TOKEN=hush-new", "--", bench.Server]);

        await Assert.That(other.Results[0].Action).IsEqualTo(Change.Failed);
        await Assert.That(other.Results[0].Error).IsEqualTo("claude.exe ended without an error, but the entry is not as it was written: variables with another value: TOKEN.");
    }

    /// <summary>
    /// Windows itself is asked where a Store package is: a package every Windows 11 has
    /// gives folders that exist, the newest version first, and a family nobody installed
    /// gives none and no failure.
    /// </summary>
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

    /// <summary>The harnesses, always in the same order, whatever order they were asked in, and every harness there is for <c>all</c> and for a call that names none.</summary>
    [Test]
    public async Task TheHarnessesAreListedInAFixedOrderWithDistinctIds()
    {
        await Assert.That(Sequence(HarnessList.All.Select(harness => harness.Info.Id))).IsEqualTo("claude-code codex deepseek-harness");
        await Assert.That(Sequence(Bench.Parse("status", "--name", "demo", "--harness", "codex", "--harness", "claude-code").Harnesses.Select(harness => harness.Info.Id)))
            .IsEqualTo("claude-code codex");
        await Assert.That(Bench.Parse("status", "--name", "demo", "--harness", "codex", "--harness", "codex").Harnesses.Single()).IsEqualTo(Bench.Codex);

        foreach (var verb in new[] { "status", "register", "unregister" })
        {
            foreach (var which in new string[][] { [], ["--harness", "all"], ["--harness", "codex", "--harness", "all"] })
            {
                var asked = Bench.Parse([verb, "--name", "demo", .. which, "--", "x.exe"]);

                await Assert.That(asked.Harnesses).IsEquivalentTo(HarnessList.All);
                await Assert.That(asked.AllHarnesses).IsTrue();
            }
        }
    }

    /// <summary>
    /// A bare command is looked up on the PATH a new program gets: found, it is reported
    /// with where, and Codex is advised to restart; found nowhere, it resolves to nothing
    /// and no advice names a PATH command, because RegisterAI has none.
    /// </summary>
    [Test]
    public async Task ABareCommandIsFoundOnTheNewProgramPathOrResolvesToNothing()
    {
        using var bench = Bench.Create("bare");
        var first = Directory.CreateDirectory(bench.Scratch.In("path-a")).FullName;
        var second = Directory.CreateDirectory(bench.Scratch.In("path-b")).FullName;

        // Windows starts "demo-mcp" as demo-mcp.exe, and not the script of that name.
        await File.WriteAllTextAsync(Path.Combine(first, "demo-mcp"), "#!/bin/sh");
        bench.NewProgramPath.AddRange([first, second]);
        await File.WriteAllTextAsync(Path.Combine(second, "demo-mcp.exe"), "server");

        await Assert.That(Ownership.Resolve("demo-mcp.exe", Bench.Codex, bench.Machine)).IsEqualTo(Path.Combine(second, "demo-mcp.exe"));
        await Assert.That(Ownership.Resolve("demo-mcp", Bench.Codex, bench.Machine)).IsEqualTo(Path.Combine(second, "demo-mcp.exe"));
        await Assert.That(Ownership.Resolve("no-such-server.exe", Bench.Codex, bench.Machine)).IsNull();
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

    /// <summary>An entry that reads back as one of another kind is not what was written, though it names the command.</summary>
    [Test]
    public async Task AnEntryThatBecameAnotherKindIsNotWhatWasWritten()
    {
        using var bench = Bench.Create("kind");
        bench.Runner.Answer = _ =>
        {
            Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server, extra: new JsonObject { ["type"] = "http", ["url"] = "https://example.com/mcp" });

            return new RunOutcome(0, "added", false, null) { Printed = "added" };
        };

        var run = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--", bench.Server);

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Results[0].Error).Contains("the entry is now one for a server that is not a local command");
    }

    /// <summary>A dry run decides and predicts, and runs no write.</summary>
    [Test]
    public async Task ADryRunDecidesAndRunsNoWrite()
    {
        using var bench = Bench.Create("dryrun");

        var result = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--owned-root", bench.Root, "--dry-run", "--", bench.Server);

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
            string[] register = ["register", "--name", "demo", "--harness", harness, "--owned-root", bench.Root, "--", bench.Server];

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

        _ = File.CreateHardLink(link, bench.Server);
        bench.WriteCodexEntry(bench.CodexHome, link);

        var relinked = (await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server)).Results[0];

        await Assert.That(relinked.Before.State).IsEqualTo(State.OursStale);
        await Assert.That(relinked.Action).IsEqualTo(Change.Replaced);
    }

    /// <summary>An own entry that names the asked command by its 8.3 short name is current and is not rewritten.</summary>
    [Test]
    public async Task AnOwnEntryNamingTheCommandByItsShortNameIsCurrent()
    {
        using var bench = Bench.Create("shortname");
        var shortName = FileNames.Short(bench.Server);

        await Assert.That(shortName).IsNotEqualTo(bench.Server)
            .Because("this row needs the repository on a volume that makes 8.3 names, as its volume did when the row was written; on one that makes none, no short spelling exists to test");

        bench.WriteCodexEntry(bench.CodexHome, shortName);
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "approve"));

        var result = (await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server)).Results[0];

        await Assert.That(result.Before.State).IsEqualTo(State.Ours);
        await Assert.That(result.Action).IsEqualTo(Change.None);
    }

    /// <summary>
    /// A call that writes waits while another one has its turn with a harness, and does not start
    /// that harness until then: most read their file, change it and write it back whole, so of two
    /// that do it at one moment one undoes the other. The harnesses before that one are done
    /// meanwhile, and the file both calls go by is gone afterwards.
    /// </summary>
    /// <param name="verb">Which verb.</param>
    /// <param name="harness">Which harness another call is busy with.</param>
    [Test]
    [Arguments("register", "claude-code")]
    [Arguments("register", "codex")]
    [Arguments("unregister", "codex")]
    [Arguments("register", "deepseek-harness")]
    public async Task ACallThatWritesWaitsForAnotherThatDoes(string verb, string harness)
    {
        using var bench = Bench.Create("turn");
        bench.InstallDeepSeek();
        bench.Clock = new StoppedClock();
        var before = harness switch { "claude-code" => "", "codex" => verb is "register" ? "claude" : "", _ => "claude codex" };
        Task<EngineResult> run;
        (bool Done, string Calls) observed;
        string begun() => string.Join(' ', bench.Runner.Calls.ToList().Select(call => Path.GetFileNameWithoutExtension(call.Executable)).Distinct());

        await using (Hold(bench, harness))
        {
            run = bench.RunAsync([verb, "--name", "demo", "--owned-root", bench.Root, "--timeout", "60", .. verb is "register" ? ["--", bench.Server] : Array.Empty<string>()]);

            for (var tries = 0; begun() != before && tries < 100; tries++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100));
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));

            observed = (run.IsCompleted, begun());
        }

        var result = await run;
        await Assert.That(observed).IsEqualTo((false, before));
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(Directory.EnumerateFileSystemEntries(bench.Machine.Temporary)).IsEmpty();
    }

    /// <summary>A call that writes nothing waits for none.</summary>
    /// <param name="verb">Which verb.</param>
    /// <param name="options">Its options beside the name.</param>
    [Test]
    [Arguments("status", "--timeout 3600")]
    [Arguments("register", "--timeout 3600 --dry-run")]
    [Arguments("register", "--timeout 3600 --except-harness claude-code --except-harness codex")]
    public async Task ACallThatWritesNothingWaitsForNone(string verb, string options)
    {
        using var bench = Bench.Create("turn-none");
        await using var claude = Hold(bench, "claude-code");
        await using var codex = Hold(bench, "codex");

        var result = await bench.RunAsync([verb, "--name", "demo", "--owned-root", bench.Root, .. options.Split(' '), "--", bench.Server]).WaitAsync(TimeSpan.FromSeconds(60));

        await Assert.That(result.ExitCode).IsEqualTo(0);
    }

    /// <summary>
    /// A call waits until a third of its time is over and not longer, for all harnesses together,
    /// so that one that hangs in another call does not take this one along. The clock stands still
    /// but where the test lets time pass, so both sides of that limit are met exactly.
    /// </summary>
    [Test]
    public async Task ACallWaitsForAThirdOfItsTimeAtMost()
    {
        using var bench = Bench.Create("turn-third");
        var clock = new StoppedClock();
        bench.Clock = clock;
        await using var claude = Hold(bench, "claude-code");
        await using var codex = Hold(bench, "codex");

        var run = bench.RunAsync("register", "--name", "demo", "--owned-root", bench.Root, "--timeout", "30", "--", bench.Server);

        clock.Pass(9.9);
        await Task.Delay(TimeSpan.FromMilliseconds(500));

        await Assert.That((run.IsCompleted, bench.Runner.Calls.Count)).IsEqualTo((false, 0));

        clock.Pass(0.1);

        await Assert.That((await run.WaitAsync(TimeSpan.FromSeconds(60))).ExitCode).IsEqualTo(0);
    }

    /// <summary>Holds the file another call that writes to a harness would have open.</summary>
    private static FileStream Hold(Bench bench, string harness) =>
        new(Path.Combine(bench.Machine.Temporary, $"registerai-{harness}.lock"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);

    /// <summary>A sequence as one string, so an assertion on it holds the order too.</summary>
    private static string Sequence(IEnumerable<string> items) => string.Join(' ', items);

    /// <summary>A command line with options added before its <c>--</c>, where options belong.</summary>
    private static string[] With(string[] command, params string[] options)
    {
        var separator = Array.IndexOf(command, "--");

        return [.. command[..separator], .. options, .. command[separator..]];
    }
}
