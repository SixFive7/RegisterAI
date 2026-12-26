// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using RegisterAI.FakeHarness;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// DeepSeek Harness through the engine: an entry is read as the harness composes it, and written
/// only once the harness has composed a copy of the new file as asked. The model answers for
/// the harness, and once as a program of its own in each of its two forms.
/// </summary>
internal sealed class DeepSeekHarnessTests
{
    private const string Theirs = @"D:\Other\demo.exe";
    private const string Hand = "- insert:\n    - id: by-hand\n      name: '@deepseek-ai/dsh-mcp-manager/server'\n      config:\n        serverName: demo\n        transport: stdio\n        command: D:\\Other\\demo.exe\n        env:\n          TOKEN: hush-hush\n";

    // What a command line can hold that YAML, JSON or a shell gives a meaning.
    private static readonly string[] Awkward = ["--stdio", "a b", "100% \"x\"", "%PATH%", "it's: \\\\srv\\", "", "- x", "true", "caf\u00e9 \ud83d\ude00"];

    /// <summary>An entry is written, kept, changed and taken out, each time read back as asked, with a person's comments and rows as they were, no value of a variable shown, and nothing left behind.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnEntryIsWrittenKeptChangedAndTakenOut()
    {
        using var bench = Installed("ds-all");
        const string Mine = "# mine\n- id: x # why\n  disabled: true\n";
        var server = Path.Combine(bench.Root, "De mo", "O'Brien #1.exe");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(server)!);
        await File.WriteAllTextAsync(server, "a server");
        await File.WriteAllTextAsync(bench.DeepSeekFile, Mine);

        var added = await RunAsync(bench, "register", ["--tool-timeout", "600", "--env", "TOKEN=hush-hush", "--env", "DEMO_HOME=x", "--", server, .. Awkward]);

        await Assert.That((added.Action, added.Error, added.Manual, added.Said)).IsEqualTo((Change.Added, null, null, null));
        await Assert.That((added.After.State, added.After.Entry!.Command, added.After.Entry.Enabled)).IsEqualTo((State.Ours, server, true));
        await Assert.That(added.After.Entry.Arguments).IsEquivalentTo(Awkward);
        await Assert.That(added.After.Entry.EnvironmentNames).IsEquivalentTo((string[])["TOKEN", "DEMO_HOME"]);
        await Assert.That(added.After.Held).IsEqualTo(new Held("approve", new EntrySettings(null, 600)));
        await Assert.That(added.Advice.Single()).IsEqualTo(new AdviceItem("restart-session", Bench.DeepSeek.Info.AfterChange));
        await Assert.That(added.Ran.Count).IsEqualTo(3);
        await Assert.That(added.Ran.SelectMany(ran => ran.Argv).Any(part => part.Contains("hush", StringComparison.Ordinal))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).StartsWith(Mine + "- {\"insert\":");

        var kept = await RunAsync(bench, "register", ["--tool-timeout", "600", "--env", "TOKEN=x", "--env", "DEMO_HOME=x", "--", server, .. Awkward]);

        await Assert.That((kept.Action, kept.Error, kept.Ran.Count)).IsEqualTo((Change.None, null, 1));
        await Assert.That(string.Join('|', kept.Advice.Select(advice => advice.Text))).IsEqualTo("The caller's own entry is kept, and it differs from what was asked: variables with another value: TOKEN. --replace writes what was asked.");

        var replaced = await RunAsync(bench, "register", "--replace", "--", bench.Server);

        await Assert.That((replaced.Action, replaced.Error, replaced.After.Entry!.Command)).IsEqualTo((Change.Replaced, null, bench.Server));
        await Assert.That(replaced.After.Held.Settings).IsEqualTo(new EntrySettings(null, 600));

        var removed = await RunAsync(bench, "unregister");

        await Assert.That((removed.Action, removed.Error, removed.Manual, removed.After.State)).IsEqualTo((Change.Removed, null, null, State.Absent));
        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).IsEqualTo(Mine);
        await Assert.That(Left(bench)).IsEqualTo("cordis.patch.yml");
    }

    /// <summary>Without a file the harness is not asked, and the first entry makes the home folder and the file.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WithoutAFileNothingIsRegisteredAndTheFirstEntryMakesOne()
    {
        using var bench = Installed("ds-new");
        Directory.Delete(bench.Variables["DSH_HOME"]!);

        await Assert.That((await RunAsync(bench, "status")).Before.State).IsEqualTo(State.Absent);
        await Assert.That((await RunAsync(bench, "unregister")).Action).IsEqualTo(Change.None);
        await Assert.That(bench.Runner.Calls).IsEmpty();
        await Assert.That((await RunAsync(bench, "register", "--", bench.Server)).After.State).IsEqualTo(State.Ours);
    }

    /// <summary>The harness is asked with a home folder of its own and the person's files as patches, the app's profile first, and never with the person's home folder.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheHarnessIsNeverAskedInThePersonsHome()
    {
        using var bench = Installed("ds-ask");
        await File.WriteAllTextAsync(bench.DeepSeekFile, "[]\n");
        var app = AppFile(bench, "[]\n");
        var status = await RunAsync(bench, "status");
        var call = bench.Runner.Calls.Single();
        var script = Path.Combine(bench.Harnesses, "node_modules", "@deepseek-ai", "dsh", "lib", "bin.js");

        await Assert.That(status.HarnessPath).IsEqualTo(Path.Combine(bench.Harnesses, "dsh.cmd"));
        await Assert.That(call.Executable).IsEqualTo(Path.Combine(bench.Harnesses, "node.exe"));
        await Assert.That(string.Join('|', call.Arguments)).IsEqualTo($"{script}|--profile|web|--patch|{app}|--patch|{bench.DeepSeekFile}|--dump-config");
        await Assert.That(Path.GetDirectoryName(call.Environment["DSH_HOME"])).IsEqualTo(bench.Machine.Temporary);
        await Assert.That(Directory.Exists(call.Environment["DSH_HOME"])).IsFalse();
    }

    /// <summary>An entry somebody else wrote by hand is read, in the home file and in the app's profile, and refused; with --take-over it stays too, because RegisterAI changes no line but its own, and the answer names its row and its file.</summary>
    /// <param name="inApp">Whether it is in the file of the app's profile.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnEntryInAnotherFormIsReadAndLeft(bool inApp)
    {
        using var bench = Installed("ds-hand");
        var file = inApp ? AppFile(bench, Hand) : bench.DeepSeekFile;
        await File.WriteAllTextAsync(file, Hand);

        var status = await RunAsync(bench, "status");
        await Assert.That((status.Before.State, status.Before.Entry!.Command)).IsEqualTo((State.Foreign, Theirs));
        await Assert.That((await RunAsync(bench, "register", "--", bench.Server)).Action).IsEqualTo(Change.RefusedForeign);
        await Assert.That((await RunAsync(bench, "unregister")).Action).IsEqualTo(Change.RefusedForeign);

        foreach (var options in new string[][] { [], ["--dry-run"] })
        {
            var taken = await RunAsync(bench, "register", ["--take-over", .. options, "--", bench.Server]);

            await Assert.That((taken.Action, taken.After.State)).IsEqualTo((Change.Failed, State.Foreign));
            await Assert.That(taken.Error!).IsEqualTo($"'{bench.DeepSeekFile}' was not changed: the row 'by-hand' of {(inApp ? $"'{file}'" : "this file")} has a server of that name, which RegisterAI did not write and which has to be taken out by hand.");
        }

        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(Hand);
        await Assert.That(File.Exists(bench.DeepSeekFile)).IsEqualTo(!inApp);
    }

    /// <summary>The caller's own server in a line a person wrote is kept, and neither taken out nor given a time limit: both are said, and the file stays.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCallersServerInAnotherFormIsKeptAndSaid()
    {
        using var bench = Installed("ds-mine");
        var mine = Hand.Replace(Theirs, bench.Server, StringComparison.Ordinal).Replace("        env:\n          TOKEN: hush-hush\n", string.Empty, StringComparison.Ordinal);
        await File.WriteAllTextAsync(bench.DeepSeekFile, mine);
        var byHand = $"'{bench.DeepSeekFile}' was not changed: RegisterAI's own line for this server is not in it, so the entry has to be changed or taken out by hand.";

        await Assert.That((await RunAsync(bench, "register", "--", bench.Server)).Error).IsNull();

        foreach (var options in new string[][] { [], ["--dry-run"] })
        {
            var limited = await RunAsync(bench, "register", [.. options, "--tool-timeout", "5", "--", bench.Server]);
            var removed = await RunAsync(bench, "unregister", options);

            await Assert.That((limited.Action, limited.Error, limited.Advice.Single())).IsEqualTo((Change.None, byHand, new AdviceItem("settings-not-set", byHand)));
            await Assert.That(limited.After.Held.Settings).IsEqualTo(new EntrySettings(null, null));
            await Assert.That((removed.Action, removed.Error, removed.After.State)).IsEqualTo((Change.Failed, byHand, State.Ours));
        }

        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).IsEqualTo(mine);
    }

    /// <summary>A row with RegisterAI's id that holds another server would be replaced without a word, so nothing is written; the same server under that id in the app's profile is taken over by the home file, and shows again when RegisterAI's line goes.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARowWithTheSameIdIsReplacedOnlyWhenItIsTheSameServer()
    {
        using var bench = Installed("ds-id");
        var same = Hand.Replace("by-hand", "mcp-server-demo", StringComparison.Ordinal);
        var app = AppFile(bench, same.Replace("serverName: demo", "serverName: other", StringComparison.Ordinal));

        await Assert.That((await RunAsync(bench, "register", "--", bench.Server)).Error!).Contains("another row has the id 'mcp-server-demo', and this one would replace it");
        await Assert.That(File.Exists(bench.DeepSeekFile)).IsFalse();

        await File.WriteAllTextAsync(app, same);
        var taken = await RunAsync(bench, "register", "--take-over", "--", bench.Server);
        await Assert.That((taken.Action, taken.Error, taken.After.State)).IsEqualTo((Change.Replaced, null, State.Ours));

        var removed = await RunAsync(bench, "unregister");
        await Assert.That((removed.Action, removed.Error, removed.After.State, removed.After.Entry!.Command)).IsEqualTo((Change.Removed, null, State.Foreign, Theirs));
    }

    /// <summary>The caller's own server that a person registered in the app as well is what the harness shows once RegisterAI's line is gone, so the entry is not gone, and that is said.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCallersServerThatIsInTheAppAsWellIsNotGone()
    {
        using var bench = Installed("ds-twice");
        _ = AppFile(bench, Hand.Replace("by-hand", "mcp-server-demo", StringComparison.Ordinal).Replace(Theirs, bench.Server, StringComparison.Ordinal));
        _ = await RunAsync(bench, "register", "--replace", "--", bench.Server, "--stdio");

        var removed = await RunAsync(bench, "unregister");

        await Assert.That((removed.Action, removed.After.State, removed.Error)).IsEqualTo((Change.Failed, State.Ours, $"'{bench.DeepSeekFile}' was written, but the entry still reads as ours naming '{bench.Server}'."));
    }

    /// <summary>A write that did not happen is a failure also when the entry reads as asked, because only the names of its variables are compared; and one that has too little time left is not begun.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWriteThatDidNotHappenIsAFailure()
    {
        using var bench = Installed("ds-late");
        var clock = new StoppedClock();
        bench.Clock = clock;
        _ = await RunAsync(bench, "register", "--env", "TOKEN=one", "--", bench.Server);
        var written = await File.ReadAllTextAsync(bench.DeepSeekFile);

        using (File.Open(bench.DeepSeekFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var held = await RunAsync(bench, "register", "--replace", "--env", "TOKEN=two", "--timeout", "1", "--", bench.Server);

            await Assert.That((held.Action, held.After.State)).IsEqualTo((Change.Failed, State.Ours));
            await Assert.That(held.Error!).StartsWith($"'{bench.DeepSeekFile}' could not be replaced: ");
        }

        // The read before it takes all but 2 of the 30 seconds.
        bench.Runner.Answer = _ =>
        {
            clock.Pass(28);

            return null;
        };

        var late = await RunAsync(bench, "register", "--replace", "--env", "TOKEN=two", "--", bench.Server);

        await Assert.That(late.Error).IsEqualTo($"'{bench.DeepSeekFile}' was not written: writing the entry again needs 3 s, and 2 s of the run's --timeout of 30 s was left. Nothing was changed. Run it again with a larger --timeout.");
        await Assert.That((late.Action, late.Ran.Count)).IsEqualTo((Change.Failed, 1));
        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).IsEqualTo(written);
    }

    /// <summary>What a person added in the caller's own line stays when that is written again, a switch that is off as well; in a line that is taken over it belonged to the other server, and goes.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WhatWasAddedStaysInTheCallersLineAlone()
    {
        using var bench = Installed("ds-extra");
        _ = await RunAsync(bench, "register", "--", bench.Server);
        await File.WriteAllTextAsync(bench.DeepSeekFile, (await File.ReadAllTextAsync(bench.DeepSeekFile))
            .Replace("\"config\":{", "\"disabled\":true,\"config\":{\"cwd\":\"work\",", StringComparison.Ordinal));

        var replaced = await RunAsync(bench, "register", "--replace", "--", bench.Server, "--stdio");

        await Assert.That((replaced.Action, replaced.Error, replaced.After.Entry!.Enabled)).IsEqualTo((Change.Replaced, null, false));
        await Assert.That(replaced.Advice.Single(advice => advice.Code is "entry-disabled").Text).Contains($"to switch it on, take \"disabled\": true or \"enabled\": false out of its row in '{bench.DeepSeekFile}'.");
        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).Contains("\"cwd\":\"work\"");

        var other = await bench.RunAsync("register", "--name", "demo", "--harness", "deepseek-harness", "--take-over", "--", Theirs);

        await Assert.That((other.Results[0].Action, other.Results[0].Error, other.Results[0].After.Entry!.Enabled)).IsEqualTo((Change.Replaced, null, true));
        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).DoesNotContain("work");
    }

    /// <summary>The harness's own settings editor breaks RegisterAI's line over more than one. The entry still gets a time limit, another version and its removal.</summary>
    /// <param name="action">What is done.</param>
    /// <param name="options">The options, with <c>@</c> for the server.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("register", "--tool-timeout 5 -- @")]
    [Arguments("register", "--replace -- @ --stdio")]
    [Arguments("unregister", "-- @")]
    public async Task ALineTheHarnessBrokeUpIsChangedAndTakenOut(string action, string options)
    {
        ArgumentNullException.ThrowIfNull(options);

        using var bench = Installed("ds-broke");
        _ = await RunAsync(bench, "register", "--", bench.Server);
        var line = await File.ReadAllTextAsync(bench.DeepSeekFile);
        await File.WriteAllTextAsync(bench.DeepSeekFile, "- id: x\n" + line.Replace("- {\"insert\":[{", "- {\n    \"insert\":\n      [\n        {\n            ", StringComparison.Ordinal).Replace(",\"config\":", ",\n            \"config\":\n              ", StringComparison.Ordinal).Replace("}]}", "\n          }\n      ]\n  }", StringComparison.Ordinal));

        var result = await RunAsync(bench, action, [.. options.Split(' ').Select(part => part is "@" ? bench.Server : part)]);

        await Assert.That(result.Error).IsNull();
        await Assert.That((await File.ReadAllTextAsync(bench.DeepSeekFile)).Split('\n').Length).IsEqualTo(action is "register" ? 3 : 2);
    }

    /// <summary>
    /// The caller's own server in the file of the app's profile: the answer names that file, and what
    /// has to be done by hand there. A new version of it goes in the home file, and a server that is
    /// switched off stays so there.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCallersServerInTheAppIsNamedThereAndStaysSwitchedOff()
    {
        using var bench = Installed("ds-app");
        var app = AppFile(bench, Hand.Replace("by-hand", "mcp-server-demo\n      disabled: true", StringComparison.Ordinal).Replace(Theirs, bench.Server, StringComparison.Ordinal));
        const string Off = "The entry is switched off in DeepSeek Harness, so DeepSeek Harness does not start the server. RegisterAI leaves it off; to switch it on, take \"disabled\": true or \"enabled\": false out of its row in '{0}'.";
        var byHand = $"'{bench.DeepSeekFile}' was not changed: RegisterAI's own line for this server is not in it, so the entry has to be changed or taken out by hand. The entry is in '{app}'.";

        var status = await RunAsync(bench, "status");
        var limited = await RunAsync(bench, "register", "--tool-timeout", "5", "--", bench.Server);
        var removed = await RunAsync(bench, "unregister");

        await Assert.That((status.Config, status.Advice.Single().Text)).IsEqualTo((app, Off.Replace("{0}", app, StringComparison.Ordinal)));
        await Assert.That((limited.Config, limited.Error)).IsEqualTo((app, byHand));
        await Assert.That((removed.Config, removed.Error)).IsEqualTo((app, byHand));

        foreach (var options in new string[][] { ["--dry-run"], [] })
        {
            var replaced = await RunAsync(bench, "register", [.. options, "--replace", "--", bench.Server, "--stdio"]);

            await Assert.That((replaced.Action, replaced.Error, replaced.Config, replaced.After.Entry!.Enabled)).IsEqualTo((Change.Replaced, null, bench.DeepSeekFile, false));
            await Assert.That(replaced.Advice[^1].Text).IsEqualTo(Off.Replace("{0}", bench.DeepSeekFile, StringComparison.Ordinal));
        }
    }

    /// <summary>A server in the list of the app's MCP manager is in a row of a package that the app's file changes: that file is the one that is named.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCallersServerInTheMcpManagerIsNamedThere()
    {
        using var bench = Installed("ds-page");
        var app = AppFile(bench, "- id: mcp-manager\n");
        var printed = $"# == @deepseek-ai/dsh-base, patched by @deepseek-ai/dsh-web-app, X:\\Doe, J\\cordis.patch.yml, {app}\n- id: mcp-manager\n  config:\n    servers:\n      demo:\n        command: {bench.Server}\n        enabled: false";
        bench.Runner.Answer = _ => new(0, printed, false, null) { Printed = printed };

        var status = await RunAsync(bench, "status");
        var removed = await RunAsync(bench, "unregister");

        await Assert.That(status.Config).IsEqualTo(app);
        await Assert.That(status.Advice.Single().Text).EndsWith($"to switch it on, take \"disabled\": true or \"enabled\": false out of its row in '{app}'.");
        await Assert.That(removed.Error!).EndsWith($"The entry is in '{app}'.");
    }

    /// <summary>A server that a row of the person's own switches off stays off by that row alone: RegisterAI adds no switch to its line, which would keep it off once the row is gone.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ASwitchInARowOfItsOwnIsNotPutInTheLineToo()
    {
        using var bench = Installed("ds-switch");
        _ = await RunAsync(bench, "register", "--", bench.Server);

        // The model does not know a row that only changes another, so its answer is given that change.
        bench.Runner.Answer = arguments =>
        {
            var printed = HarnessModel.Run(Path.Combine(bench.Harnesses, "node.exe"), arguments, bench.Profile, name => name is "DSH_HOME" ? bench.Scratch.In("composed") : null).Output.Replace("  config:\n    serverName", "  disabled: true\n  config:\n    serverName", StringComparison.Ordinal).Trim();

            return new(0, printed, false, null) { Printed = printed };
        };

        var replaced = await RunAsync(bench, "register", "--replace", "--", bench.Server, "--stdio");

        await Assert.That((replaced.Action, replaced.Error, replaced.After.Entry!.Enabled)).IsEqualTo((Change.Replaced, null, false));
        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).DoesNotContain("disabled");
    }

    /// <summary>Nothing stays of a try, also when another program, such as one that looks for viruses, still has the copy open.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task NothingStaysOfATryWhenTheCopyIsHeld()
    {
        using var bench = Installed("ds-copy");
        bench.Runner.Answer = arguments =>
        {
            if (IsTrial(arguments) && bench.Held.Count is 0)
            {
                bench.Held.Add(new FileStream(arguments[^2], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            }

            return null;
        };

        await Assert.That((await RunAsync(bench, "register", "--", bench.Server)).Error).IsNull();
        await Assert.That(bench.Held.Count).IsEqualTo(1);
        await Assert.That(Left(bench)).IsEqualTo("cordis.patch.yml");
    }

    /// <summary>The harness cuts every kind of blank off the end of what it prints, and so off the last value, which is not another one for that.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AValueThatEndsInABlankIsTheSameValue()
    {
        using var bench = Installed("ds-blank");

        await Assert.That((await RunAsync(bench, "register", "--env", "TOKEN=abc\u00a0", "--", bench.Server)).Error).IsNull();
    }

    /// <summary>The copy the harness tries holds what a variable is set to, and is gone also when RegisterAI is ended during the try.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCopyGoesWithARegisterAIThatIsEnded()
    {
        using var scratch = Scratch.Create("ds-ended");
        var program = FakeHarnesses.Install(scratch).Programs[Bench.DeepSeek];
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");
        var left = scratch.In("left-behind.json");
        var script = scratch.In("script.json");
        await File.WriteAllTextAsync(script, "{\"rules\":[{\"args\":[],\"sleepMs\":" + (int)StandIn.Hold.TotalMilliseconds + "}]}");
        sandbox[FirstLook.Variable] = look;
        sandbox[StandIn.Variable] = "--dump-config|" + left;
        sandbox[HarnessModel.ScriptVariable] = script;

        using var tool = Tool.Start(sandbox, ["register", "--name", "demo", "--harness", "deepseek-harness", "--harness-exe", "deepseek-harness=" + program, "--timeout", "3600", "--env", "TOKEN=hush-hush", "--", @"C:\Apps\Demo\demo.exe"]);
        using var standIn = await OtherProcess.LeftBehindAsync(left, Path.Combine(Path.GetDirectoryName(program)!, "node.exe"));
        var copy = (await Look.ReadAsync(look))[^1].Arguments.Single(argument => argument.EndsWith("registerai-candidate.yml", StringComparison.Ordinal));

        await Assert.That(File.Exists(copy)).IsTrue();
        await tool.KillAsync();

        // Another program, such as one that looks for viruses, can have it open for a moment more.
        var ended = Stopwatch.StartNew();

        while (File.Exists(copy) && ended.Elapsed < Tool.Budget)
        {
            await Task.Delay(50);
        }

        await Assert.That(File.Exists(copy)).IsFalse();
    }

    /// <summary>A file the harness cannot read is said to be so with the place and without its text, by every verb, and stays as it is.</summary>
    /// <param name="verb">The verb.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("status")]
    [Arguments("register")]
    [Arguments("unregister")]
    public async Task AFileTheHarnessCannotReadIsNamedWithoutItsText(string verb)
    {
        using var bench = Installed("ds-broken");
        const string Broken = "- id: a\n  config:\n    TOKEN: hush-hush\nnext: hush-hush\n";
        await File.WriteAllTextAsync(bench.DeepSeekFile, Broken);
        string[] rest = verb is "register" ? ["--", bench.Server] : [];
        var end = verb is "status" ? string.Empty : " Nothing was changed.";

        var result = await RunAsync(bench, verb, rest);
        await Assert.That((result.Before.State, result.Error)).IsEqualTo((State.Unreadable, $"What DeepSeek Harness has registered is not known: DeepSeek Harness cannot read line 4, column 1 of '{bench.DeepSeekFile}'.{end}"));
        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).IsEqualTo(Broken);

        var app = AppFile(bench, "# only\n");
        await Assert.That((await RunAsync(bench, verb, rest)).Error!).EndsWith($"cannot read the rows of '{app}'.{end}");
        await Assert.That(Left(bench)).IsEqualTo("cordis.patch.yml profiles");
    }

    /// <summary>A harness that fails, or prints another form than RegisterAI reads, makes the entry not known, and nothing is written when it does so with the new file.</summary>
    /// <param name="exitCode">How it exits, null when it did not in time.</param>
    /// <param name="printed">What it prints.</param>
    /// <param name="problem">What is said.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(1, "hush-hush", "DeepSeek Harness exited 1 when it was asked for its configuration")]
    [Arguments(null, "", "DeepSeek Harness did not finish in time and was stopped when it was asked for its configuration")]
    [Arguments(0, "{\"rows\":[\"hush-hush\"]}", "line 1 of the configuration it printed is of a form RegisterAI does not read")]
    [Arguments(0, "# == x\n- id: a", "DeepSeek Harness does not show the new entry")]
    public async Task NothingIsWrittenUnlessTheHarnessShowsTheEntry(int? exitCode, string printed, string problem)
    {
        using var bench = Installed("ds-form");
        var outcome = new RunOutcome(exitCode, printed, exitCode is null, null) { Printed = printed };
        await File.WriteAllTextAsync(bench.DeepSeekFile, "[]\n");
        bench.Runner.Answer = arguments => IsTrial(arguments) ? outcome : null;

        foreach (var options in new string[][] { [], ["--dry-run"] })
        {
            var refused = await RunAsync(bench, "register", [.. options, "--", bench.Server]);

            await Assert.That((refused.Action, refused.Error, refused.After.State)).IsEqualTo((Change.Failed, $"'{bench.DeepSeekFile}' was not changed: {problem}.", State.Absent));
        }

        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).IsEqualTo("[]\n");

        if (!printed.StartsWith("# ==", StringComparison.Ordinal))
        {
            bench.Runner.Answer = _ => outcome;
            await Assert.That((await RunAsync(bench, "status")).Error).IsEqualTo($"What DeepSeek Harness has registered is not known: {problem}.");
        }
    }

    /// <summary>What the harness printed counts only when nothing holds its output any more: there may be more of it.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WhatIsPrintedWhileAProgramHoldsTheOutputIsNotTaken()
    {
        using var bench = Installed("ds-open");
        bench.Runner.Answer = _ => new RunOutcome(0, "# == x\n- id: a", false, null) { Printed = "# == x\n- id: a", Held = true };
        await File.WriteAllTextAsync(bench.DeepSeekFile, "[]\n");

        await Assert.That((await RunAsync(bench, "status")).Error!).EndsWith("DeepSeek Harness left a program that holds its output when it was asked for its configuration.");
    }

    /// <summary>A new entry that the harness shows with one part other than asked is not written.</summary>
    /// <param name="part">The part.</param>
    /// <param name="shown">What the harness shows for it, null when it shows the entry as asked.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("", null)]
    [Arguments("Demo\\demo-mcp.exe", "Demo\\other.exe")]
    [Arguments("- --stdio", "- --http")]
    [Arguments("DEMO_HOME: x", "DEMO_ROOT: x")]
    [Arguments("transport: stdio", "transport: http")]
    [Arguments("toolCallTimeoutMs: 5000", "toolCallTimeoutMs: 5")]
    [Arguments("startupTimeoutMs: 7000", "disabled: false")]
    public async Task AnEntryThatReadsBackDifferentlyIsNotWritten(string part, string? shown)
    {
        using var bench = Installed("ds-other");
        var printed = $"# == X:\\registerai-candidate.yml\n- id: mcp-server-demo\n  config:\n    serverName: demo\n    transport: stdio\n    command: {bench.Server}\n    args:\n      - --stdio\n    env:\n      DEMO_HOME: x\n    toolCallTimeoutMs: 5000\n    startupTimeoutMs: 7000";
        printed = shown is null ? printed : printed.Replace(part, shown, StringComparison.Ordinal);
        bench.Runner.Answer = arguments => IsTrial(arguments) ? new RunOutcome(0, printed, false, null) { Printed = printed } : null;

        var result = await RunAsync(bench, "register", "--tool-timeout", "5", "--startup-timeout", "7", "--env", "DEMO_HOME=x", "--", bench.Server, "--stdio");

        await Assert.That(result.Error).IsEqualTo(shown is null ? null : $"'{bench.DeepSeekFile}' was not changed: DeepSeek Harness does not read the new entry back as it was asked for.");
        await Assert.That(File.Exists(bench.DeepSeekFile)).IsEqualTo(shown is null);
    }

    /// <summary>A file that somebody changes while the harness tries the new one is left as that made it.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AFileThatChangesMeanwhileIsLeft()
    {
        using var bench = Installed("ds-moved");
        bench.Runner.Answer = arguments =>
        {
            if (IsTrial(arguments))
            {
                File.WriteAllText(bench.DeepSeekFile, "- id: theirs\n");
            }

            return null;
        };

        var result = await RunAsync(bench, "register", "--", bench.Server);

        await Assert.That((result.Action, result.Error)).IsEqualTo((Change.Failed, $"'{bench.DeepSeekFile}' was not changed: it changed while the harness tried the new one, so try again."));
        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).IsEqualTo("- id: theirs\n");
        await Assert.That(Left(bench)).IsEqualTo("cordis.patch.yml");
    }

    /// <summary>A name longer than the harness takes is refused before anything runs, also in a dry run and beside harnesses that take it, and status answers for it.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ANameTheHarnessDoesNotTakeIsRefused()
    {
        using var bench = Installed("ds-name");
        var name = new string('a', 33);

        foreach (var options in new string[][] { ["--dry-run"], [] })
        {
            var run = await bench.RunAsync(["register", "--name", name, "--harness", "claude-code", "--harness", "codex", "--harness", "deepseek-harness", .. options, "--", bench.Server]);

            await Assert.That(run.ExitCode).IsEqualTo(1);
            await Assert.That(string.Join(' ', run.Results.Select(result => result.Action))).IsEqualTo("Added Added Failed");
            await Assert.That(run.Results[2].Error).IsEqualTo($"DeepSeek Harness takes a server name of at most 32 characters, and '{name}' has 33. Nothing was changed.");
            await Assert.That(run.Results[2].Ran).IsEmpty();
        }

        await Assert.That((await bench.RunAsync("status", "--name", name, "--harness", "deepseek-harness")).ExitCode).IsEqualTo(0);
        await Assert.That((await bench.RunAsync("register", "--name", name[1..], "--harness", "deepseek-harness", "--", bench.Server)).ExitCode).IsEqualTo(0);
    }

    /// <summary>A time limit is written with a new entry, changed and taken out in one that is kept, whose command line then stays as it is, and left alone where it is not named; a dry run says the same and writes nothing.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ATimeLimitIsWrittenChangedAndTakenOut()
    {
        using var bench = Installed("ds-limits");

        await Assert.That(await Limits(bench, "--startup-timeout", "60", "--tool-timeout", "600")).IsEqualTo("Added 60 600");
        await Assert.That(await Limits(bench)).IsEqualTo("None 60 600");
        await Assert.That(await Limits(bench, "--startup-timeout", "60")).IsEqualTo("None 60 600");
        await Assert.That(await Limits(bench, "--tool-timeout", "700", "--dry-run")).IsEqualTo("Updated 60 700");
        await Assert.That(await Limits(bench, "--tool-timeout", "700")).IsEqualTo("Updated 60 700");
        await Assert.That(await Limits(bench, "--startup-timeout", "unset")).IsEqualTo("Updated - 700");
        await Assert.That(await Limits(bench, "--replace", "--tool-timeout", "800", "--dry-run")).IsEqualTo("Replaced - 800");
        await Assert.That(await Limits(bench, "--replace")).IsEqualTo("Replaced - 700");

        var other = await RunAsync(bench, "register", "--tool-timeout", "unset", "--", bench.Server, "--other");

        await Assert.That((other.Action, other.Error, string.Join(' ', other.After.Entry!.Arguments))).IsEqualTo((Change.Updated, null, "--stdio"));
        await Assert.That(string.Join(' ', other.Advice.Select(advice => advice.Code))).IsEqualTo("restart-session entry-differs");
        await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).DoesNotContain("TimeoutMs");
    }

    /// <summary>A time limit that only the harness can work out is said to be not known.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ATimeLimitThatIsNoNumberIsSaid()
    {
        using var bench = Installed("ds-expression");
        await File.WriteAllTextAsync(bench.DeepSeekFile, $"- insert:\n    - id: demo\n      config:\n        serverName: demo\n        command: {bench.Server}\n        toolCallTimeoutMs: !!js process.env.X\n");

        foreach (var run in new[] { await RunAsync(bench, "status"), await RunAsync(bench, "register", "--", bench.Server) })
        {
            await Assert.That((run.Action, run.Error, run.After.Held.Settings!.Error)).IsEqualTo((Change.None, run.After.Held.Problem, run.After.Held.Problem));
            await Assert.That(run.Error!).StartsWith("A time limit of the entry is no number");
        }
    }

    /// <summary>A server's tools always run without a question: approve asks for what is there already, and unset is told that it changes nothing, with exit code 0, because no approval of RegisterAI's is left.</summary>
    /// <param name="word">What is asked.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("approve")]
    [Arguments("unset")]
    public async Task TheApprovalIsAlwaysThere(string word)
    {
        using var bench = Installed("ds-approval");

        foreach (var options in new string[][] { ["--dry-run"], [], [] })
        {
            var run = await bench.RunAsync(["register", "--name", "demo", "--harness", "deepseek-harness", "--tool-approval", word, .. options, "--", bench.Server]);
            var told = run.Results[0].Advice.Where(advice => advice.Code is "settings-not-set").Select(advice => advice.Text).ToList();

            await Assert.That((run.ExitCode, run.Results[0].Error, run.Results[0].After.Held.ToolApproval)).IsEqualTo((0, null, "approve"));
            await Assert.That(string.Join(' ', told)).IsEqualTo(word is "approve" ? string.Empty : "DeepSeek Harness runs a server's tools without asking and has no setting for that, so --tool-approval unset changes nothing there.");
        }
    }

    /// <summary>Both forms run as programs of their own with every argument and path as it was given, the app without its window, through the published executable.</summary>
    /// <param name="app">Whether it is the app, and not the npm package.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task BothFormsRunAsProgramsOfTheirOwn(bool app)
    {
        using var scratch = Scratch.Create("ds-caf\u00e9 100%");
        var program = FakeHarnesses.Install(scratch).Programs[Bench.DeepSeek];

        if (app)
        {
            program = DeepSeekStartTests.App(scratch);
            File.Delete(program);

            foreach (var file in Directory.EnumerateFiles(scratch.In("harnesses"), "*.*").Where(file => Path.GetFileName(file).StartsWith("FakeHarness.", StringComparison.Ordinal) || Path.GetFileName(file) == Path.GetFileName(program)))
            {
                File.Copy(file, Path.Combine(Path.GetDirectoryName(program)!, Path.GetFileName(file)));
            }
        }

        var sandbox = Tool.Sandbox(scratch);
        string[] about = ["--name", "demo", "--harness", "deepseek-harness", "--harness-exe", "deepseek-harness=" + program];
        var added = await Tool.RunAsync(sandbox, ["register", .. about, "--tool-timeout", "600", "--env", "TOKEN=hush-hush", "--", @"C:\Apps\De mo\demo.exe", .. Awkward]);

        using var document = Tool.Document(added);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(added.ExitCode).IsEqualTo(0);
        await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("added");
        await Assert.That(result.GetProperty("harnessPath").GetString()).IsEqualTo(program);
        await Assert.That(result.GetProperty("after").GetProperty("args").EnumerateArray().Select(argument => argument.GetString()!)).IsEquivalentTo(Awkward);
        await Assert.That(ResultText.Settings(result.GetProperty("after"))).IsEqualTo("approve - 600");
        await Assert.That(added.Output).DoesNotContain("hush");

        await Assert.That((await Tool.RunAsync(sandbox, ["unregister", .. about, "--", @"C:\Apps\De mo\demo.exe"])).ExitCode).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(sandbox["DSH_HOME"]!, "cordis.patch.yml"))).IsEqualTo("[]\n");
        await Assert.That(Directory.EnumerateFileSystemEntries(sandbox["TEMP"]!, "registerai-*")).IsEmpty();
    }

    private static Bench Installed(string label)
    {
        var bench = Bench.Create(label);
        bench.InstallDeepSeek();

        return bench;
    }

    private static async Task<HarnessResult> RunAsync(Bench bench, string verb, params string[] rest) =>
        (await bench.RunAsync([verb, "--name", "demo", "--harness", "deepseek-harness", "--owned-root", bench.Root, .. rest])).Results.Single();

    /// <summary>What a register with these options did, and the two time limits of the entry after it, which the harness reads too.</summary>
    private static async Task<string> Limits(Bench bench, params string[] options)
    {
        var result = await RunAsync(bench, "register", [.. options, "--", bench.Server, "--stdio"]);
        var held = result.After.Held.Settings!;
        var read = (await RunAsync(bench, "status")).After.Held.Settings;

        return result.Error ?? (options.Contains("--dry-run") || held == read ? $"{result.Action} {held.StartupTimeout?.ToString() ?? "-"} {held.ToolTimeout?.ToString() ?? "-"}" : "not as it reads");
    }

    /// <summary>Whether the harness is asked to try a new file, and not for what the person has.</summary>
    private static bool IsTrial(IReadOnlyList<string> arguments) => arguments.Any(argument => argument.EndsWith("registerai-candidate.yml", StringComparison.Ordinal));

    private static string AppFile(Bench bench, string text)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(bench.Variables["DSH_HOME"]!, "profiles", "desktop")).FullName, "cordis.patch.yml");
        File.WriteAllText(file, text);

        return file;
    }

    /// <summary>What is in the home folder and in the folder for temporary files.</summary>
    private static string Left(Bench bench) => string.Join(' ', new[] { bench.Variables["DSH_HOME"]!, bench.Machine.Temporary }.SelectMany(Directory.GetFileSystemEntries).Select(Path.GetFileName).Order(StringComparer.Ordinal));

    /// <summary>A second row with the id of RegisterAI's own keeps the entry there without RegisterAI's line: nothing is taken out, and a dry run says so as well.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ASecondRowOfTheSameIdKeepsTheEntryAndIsSaid()
    {
        using var bench = Installed("ds-twice");
        _ = await RunAsync(bench, "register", "--", bench.Server);
        await File.AppendAllTextAsync(bench.DeepSeekFile, Hand.Replace("by-hand", "mcp-server-demo", StringComparison.Ordinal).Replace(Theirs, bench.Server, StringComparison.Ordinal));
        var before = await File.ReadAllTextAsync(bench.DeepSeekFile);

        foreach (var options in new string[][] { ["--dry-run"], [] })
        {
            var removed = await RunAsync(bench, "unregister", options);

            await Assert.That((removed.Action, removed.Error)).IsEqualTo((Change.Failed, $"'{bench.DeepSeekFile}' was not changed: DeepSeek Harness still has the entry without it."));
            await Assert.That(await File.ReadAllTextAsync(bench.DeepSeekFile)).IsEqualTo(before);
        }
    }
}
