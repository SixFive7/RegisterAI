// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// Codex's settings at project scope, against the client model in process. The app-server
/// writes only the configuration of the home it runs in and leaves its own files there, so
/// it runs in a scratch home made in the temporary folder for one conversation, holding a
/// copy of the project's config.toml. What it wrote there is put back over the project's
/// file in one step, only while that file is still what was copied, and the scratch home
/// is removed entry by entry.
/// </summary>
internal sealed class CodexProjectSettingsTests
{
    private const string NotSet = "codex-settings-not-set";
    private const string Left = "codex-copy-left";

    /// <summary>
    /// A project register approves the server's tools in the project's config.toml, as at
    /// user scope, through an app-server that ran in a home of its own; that home is gone
    /// after the run, and nothing of the app-server's own reaches the project or the user's
    /// home. Status reads the approval back.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AProjectRegisterApprovesTheToolsThroughAScratchHome()
    {
        using var bench = Bench.Create("codexprojapprove");
        var home = Path.Combine(bench.Project, ".codex");

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(added.After.ToolApproval).IsEqualTo("approve");
        await Assert.That(Values(added.After.Codex)).IsEqualTo("approve - -");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("add list get app-server get");
        await Assert.That(ClientModel.LoadServers(home)["demo"]!["default_tools_approval_mode"]!.GetValue<string>()).IsEqualTo("approve");
        await Assert.That(string.Join(' ', added.Advice.Select(item => item.Code))).IsEqualTo("codex-new-thread codex-trust-project");

        var talk = bench.Runner.Calls.Single(call => call.Arguments.Contains("app-server"));
        var scratchHome = talk.Environment["CODEX_HOME"];

        await Assert.That(Path.GetDirectoryName(scratchHome)).IsEqualTo(bench.Temp);
        await Assert.That(talk.Directory).IsEqualTo(scratchHome);
        await Assert.That(Directory.GetFileSystemEntries(bench.Temp)).IsEmpty();
        await Assert.That(Entries(home)).IsEqualTo(ClientModel.CodexStateFile);
        await Assert.That(File.Exists(Path.Combine(bench.CodexHome, AppServerModel.Residue[0]))).IsFalse();

        bench.Runner.Calls.Clear();
        var again = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(again.Before.ToolApproval).IsEqualTo("approve");
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");

        var status = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(status.Before.ToolApproval).IsEqualTo("approve");
    }

    /// <summary>
    /// The Codex options are taken at project scope, <c>--tool-approval unset</c> takes the
    /// approval out there, and <c>--codex-tool-approval</c> wins for Codex over it.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCodexOptionsAreWrittenAtProjectScope()
    {
        using var bench = Bench.Create("codexprojoptions");

        var added = (await bench.RunAsync(Register(bench, "--codex-tool-timeout", "600"))).Results[0];

        await Assert.That(Values(added.After.Codex)).IsEqualTo("approve - 600");

        var unset = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(unset.Action).IsEqualTo(Change.Updated);
        await Assert.That(unset.After.ToolApproval).IsEqualTo("none");
        await Assert.That(Values(unset.After.Codex)).IsEqualTo("- - 600");

        var prompt = (await bench.RunAsync(Register(bench, "--codex-tool-approval", "prompt", "--tool-approval", "approve"))).Results[0];

        await Assert.That(prompt.After.ToolApproval).IsEqualTo("prompt");
        await Assert.That(Values(prompt.After.Codex)).IsEqualTo("prompt - 600");
        await Assert.That(prompt.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
        await Assert.That(Directory.GetFileSystemEntries(bench.Temp)).IsEmpty();
    }

    /// <summary>
    /// A project file another program writes while the app-server runs is not overwritten:
    /// the copy is made again and written again once, and a file that changes every time is
    /// left to the other program, with the advice saying so.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AProjectFileThatChangesWhileTheSettingsAreWrittenIsNotOverwritten()
    {
        using var bench = Bench.Create("codexprojmoved");
        var home = Path.Combine(bench.Project, ".codex");
        var changes = 0;

        bench.Runner.DuringTalk = _ =>
        {
            if (changes++ is 0)
            {
                AddServer(home, "other");
            }
        };

        var once = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(once.After.ToolApproval).IsEqualTo("approve");
        await Assert.That(bench.Runner.Verbs.Count(verb => verb is "app-server")).IsEqualTo(2);
        await Assert.That(ClientModel.LoadServers(home).ContainsKey("other")).IsTrue();
        await Assert.That(once.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        bench.Runner.DuringTalk = _ => AddServer(home, "another" + changes++);

        var always = (await bench.RunAsync(Register(bench, "--codex-tool-timeout", "600"))).Results[0];
        var servers = ClientModel.LoadServers(home);

        await Assert.That(Values(always.After.Codex)).IsEqualTo("approve - -");
        await Assert.That(always.Advice.Single(item => item.Code is NotSet).Text).Contains("tool_timeout_sec asked 600, reads not set: Codex took the write into a copy of the project's config.toml, and ");
        await Assert.That(always.Advice.Single(item => item.Code is NotSet).Text).Contains("changed while the app-server wrote into a copy of it");
        await Assert.That(servers.ContainsKey("another2") && servers.ContainsKey("another3")).IsTrue();
        await Assert.That(servers["demo"]!["tool_timeout_sec"]).IsNull();
        await Assert.That(Directory.GetFileSystemEntries(bench.Temp)).IsEmpty();
    }

    /// <summary>
    /// A scratch home that cannot be removed is named in the advice, because it holds a copy
    /// of the project's file; the settings were put back all the same.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AScratchHomeThatCannotBeRemovedIsNamed()
    {
        using var bench = Bench.Create("codexprojleft");
        var home = Path.Combine(bench.Project, ".codex");

        bench.Variables[AppServerModel.ModeVariable] = "hold";

        try
        {
            var added = (await bench.RunAsync(Register(bench))).Results[0];
            var left = Directory.GetFileSystemEntries(bench.Temp).Single();

            await Assert.That(added.After.ToolApproval).IsEqualTo("approve");
            await Assert.That(added.Advice.Single(item => item.Code is Left).Text).Contains(left);
            await Assert.That(added.Advice.Single(item => item.Code is Left).Text).Contains(AppServerModel.Residue[1]);
            await Assert.That(File.Exists(Path.Combine(left, AppServerModel.Residue[1]))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(left, ClientModel.CodexStateFile))).IsFalse();
            await Assert.That(ClientModel.LoadServers(home)["demo"]!["default_tools_approval_mode"]!.GetValue<string>()).IsEqualTo("approve");
        }
        finally
        {
            AppServerModel.Release();
        }
    }

    /// <summary>
    /// A dry run at project scope predicts the approval, starts no app-server and makes no
    /// scratch home.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ADryRunAtProjectScopePredictsTheApprovalAndStartsNoAppServer()
    {
        using var bench = Bench.Create("codexprojdry");

        _ = await bench.RunAsync(Register(bench, "--tool-approval", "unset"));
        bench.Runner.Calls.Clear();

        var predicted = (await bench.RunAsync(Register(bench, "--dry-run"))).Results[0];

        await Assert.That(predicted.Action).IsEqualTo(Change.Updated);
        await Assert.That(predicted.After.ToolApproval).IsEqualTo("approve");
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(Directory.GetFileSystemEntries(bench.Temp)).IsEmpty();
        await Assert.That(ClientModel.LoadServers(Path.Combine(bench.Project, ".codex"))["demo"]!["default_tools_approval_mode"]).IsNull();
    }

    /// <summary>
    /// The removal of a scratch home takes every file and folder in it, a read-only file
    /// included, unlinks a junction without following it out of the home, and names what
    /// it could not remove.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AScratchHomeIsRemovedEntryByEntryWithoutFollowingALink()
    {
        using var scratch = Scratch.Create("homeremoval");
        var home = Directory.CreateDirectory(scratch.In("home")).FullName;
        var outside = Directory.CreateDirectory(scratch.In("outside")).FullName;
        var kept = Path.Combine(outside, "somebody-elses.txt");
        var readOnly = Path.Combine(home, "skills", ".system", "marker");

        await File.WriteAllTextAsync(kept, "not the home's");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(readOnly)!);
        await File.WriteAllTextAsync(readOnly, "read-only");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        await File.WriteAllTextAsync(Path.Combine(home, "config.toml"), "copy");

        var link = await Child.RunAsync("cmd.exe", ["/d", "/c", "mklink", "/J", Path.Combine(home, "link"), outside], TimeSpan.FromSeconds(60));

        await Assert.That(link.ExitCode).IsEqualTo(0);
        await Assert.That(CodexProjectHome.Remove(home)).IsEmpty();
        await Assert.That(Directory.Exists(home)).IsFalse();
        await Assert.That(File.Exists(kept)).IsTrue();

        var held = Path.Combine(Directory.CreateDirectory(scratch.In("held")).FullName, "logs_2.sqlite");

        await File.WriteAllTextAsync(held, "open");
        await File.WriteAllTextAsync(Path.Combine(scratch.In("held"), "installation_id"), "id");

        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var left = CodexProjectHome.Remove(scratch.In("held"));

            await Assert.That(left.Count).IsEqualTo(1);
            await Assert.That(left[0]).Contains("logs_2.sqlite");
            await Assert.That(File.Exists(Path.Combine(scratch.In("held"), "installation_id"))).IsFalse();
        }
    }

    /// <summary>
    /// At project scope too, a rewrite of the caller's own entry that the app-server does not
    /// take in place removes the entry, adds it again and writes the old entry's settings
    /// back through the copy. Before the remove it reserves the time of all three, and once
    /// the remove has run the conversation that writes the settings back starts with
    /// whatever is left, because refusing it would lose them for good; the copy it wrote is
    /// put back also when that conversation took the rest of the budget.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARewriteAtProjectScopeReservesTheTimeOfTheSettingsItWritesBackAndWritesThemWithWhateverIsLeft()
    {
        static async Task<(ClientResult Result, string Verbs, string? Kept)> run(string verb, double seconds, double inSecondTalk = 0)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("codexprojcarrytime");
            var home = Path.Combine(bench.Project, ".codex");

            _ = await bench.RunAsync(Register(bench));
            Bench.SetCodexKeys(home, ("tool_timeout_sec", 700));
            bench.Variables[AppServerModel.ModeVariable] = "no-batch-write";
            bench.Runner.Calls.Clear();
            bench.Clock = clock;

            var passed = false;
            var talks = 0;

            bench.Runner.DuringTalk = _ =>
            {
                if (++talks is 2)
                {
                    clock.Pass(inSecondTalk);
                }
            };
            bench.Runner.Answer = _ =>
            {
                if (!passed && bench.Runner.Verbs[^1] == verb)
                {
                    passed = true;
                    clock.Pass(seconds);
                }

                return null;
            };

            var result = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];
            var kept = ClientModel.LoadServers(home)["demo"]?["tool_timeout_sec"]?.ToString();

            return (result, Sequence(bench.Runner.Verbs), kept);
        }

        // The add left less than a write needs, and the settings are written back all the same.
        var (late, talked, kept) = await run("add", 30 - 2.99);

        await Assert.That(talked).IsEqualTo("list get app-server remove add list get app-server get");
        await Assert.That(late.Action).IsEqualTo(Change.Replaced);
        await Assert.That(kept).IsEqualTo("700");
        await Assert.That(late.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        // Before the remove, three commands: the remove, the add and the conversation.
        var (enough, all, _) = await run("list", 30 - 9);

        await Assert.That(all).IsEqualTo("list get app-server remove add list get app-server get");
        await Assert.That(enough.Action).IsEqualTo(Change.Replaced);

        // The conversation that wrote the settings back into the copy took the rest of the
        // budget: the copy is put back, the read after it is not started, and what was not
        // read back is taken out again, with time of its own.
        var (spent, put, back) = await run("add", 30 - 2.99, inSecondTalk: 2.99);

        await Assert.That(put).IsEqualTo("list get app-server remove add list get app-server");
        await Assert.That(spent.Action).IsEqualTo(Change.Replaced);
        await Assert.That(back).IsNull();
        await Assert.That(spent.Advice.Single(item => item.Code is NotSet).Text).Contains(
            "tool_timeout_sec asked 700, reads not set: Codex took the write into a copy of the project's config.toml, and once that was put back it could not be read back: 'codex mcp get demo' could not be started: the run's --timeout of 30 s was spent before it started, so RegisterAI put the project's file back as it was.");

        var (refused, read, still) = await run("list", 30 - 8.99);

        await Assert.That(read).IsEqualTo("list get app-server");
        await Assert.That(refused.Action).IsEqualTo(Change.Failed);
        await Assert.That(still).IsEqualTo("700");
        await Assert.That(refused.Error).EndsWith(
            "codex.exe was not started: removing the entry, writing it again and writing back its settings needs 9 s, and 8.9 s of the run's --timeout of 30 s was left. Nothing was changed. Run it again with a larger --timeout.");
    }

    private static string[] Register(Bench bench, params string[] options) =>
        ["register", "--name", "demo", "--client", "codex", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, .. options, "--", bench.Server];

    private static string[] Status(Bench bench) =>
        ["status", "--name", "demo", "--client", "codex", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, "--", bench.Server];

    /// <summary>The three settings in order, '-' for one that is not set, or why they could not be read.</summary>
    private static string Values(CodexSettings? settings) =>
        settings switch
        {
            null => "null",
            { Error: { } error } => "unread: " + error,
            _ => string.Join(' ', CodexSetting.All.Select(setting => settings[setting] ?? "-")),
        };

    private static string Sequence(IEnumerable<string> items) => string.Join(' ', items);

    /// <summary>The names in a folder, in order.</summary>
    private static string Entries(string folder) =>
        string.Join(' ', Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

    /// <summary>What another program writing the project's file does: a server of its own added.</summary>
    private static void AddServer(string home, string name)
    {
        var servers = ClientModel.LoadServers(home);

        servers[name] = new JsonObject { ["command"] = name + ".exe", ["args"] = new JsonArray(), ["env"] = null };
        ClientModel.SaveServers(home, servers);
    }
}
