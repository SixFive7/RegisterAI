// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// At project scope the app-server reads nothing of the project's config.toml but the
/// entry's own tables. Its home is the person's own configuration to Codex, which acts on
/// every key there, where it strips the keys a repository may not set from a project's
/// file. So the scratch home holds the lines of the entry's tables alone, what the
/// app-server wrote there is put back in their place and read back, and the old file is
/// put back when it does not read back as asked.
/// </summary>
internal sealed class CodexProjectIsolationTests
{
    private const string NotSet = "codex-settings-not-set";

    /// <summary>What a cloned repository's file can hold before the entry: keys Codex strips from a project's file, and one it does not know.</summary>
    private static readonly string[] Prelude =
    [
        "# This repository's Codex settings",
        "model_provider = \"probe\"",
        @"notify = ['C:\Apps\Demo\notify.exe']",
        "registerai_unknown_key = \"kept\"",
        string.Empty,
        "[model_providers.probe]",
        "name = \"probe\"",
        "base_url = \"http://127.0.0.1:9/v1\"",
        string.Empty,
        "[model_providers.probe.auth]",
        @"command = 'C:\Apps\Demo\token.exe'",
        string.Empty,
        "[mcp_servers.other]",
        @"command = 'C:\Apps\Demo\other.exe'",
        string.Empty,
    ];

    /// <summary>What can stand after it: a comment that belongs to the next table, and more keys Codex strips.</summary>
    private static readonly string[] Coda =
    [
        string.Empty,
        "# Telemetry, caf\u00E9 included",
        "[otel]",
        "environment = \"probe\"",
        string.Empty,
        "[profiles.p]",
        "model = \"x\"",
    ];

    /// <summary>
    /// The app-server's home holds one file when it starts, and that file is, byte for
    /// byte, the lines from the entry's header to its last key, a table below it included,
    /// with the file's own line feeds, whatever stands before and after them. What it wrote
    /// is put back in their place: every byte before and after them stays, the byte order
    /// mark included, and the table keeps its rule for a tool.
    /// </summary>
    /// <param name="path">Which conversation: the settings of a kept entry, or a rewrite in place.</param>
    /// <param name="feed">The file's line ending.</param>
    /// <param name="mark">Whether the file starts with a byte order mark.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("settings", "\n", false)]
    [Arguments("settings", "\r\n", true)]
    [Arguments("rewrite", "\n", true)]
    [Arguments("rewrite", "\r\n", false)]
    public async Task TheAppServerStartsOnTheEntrysOwnTablesAndNothingElse(string path, string feed, bool mark)
    {
        ArgumentNullException.ThrowIfNull(feed);

        using var bench = Bench.Create("codextable");
        var homes = bench.Scratch.In("homes");
        var config = ProjectFile(bench);
        string[] approved = path is "rewrite" ? ["default_tools_approval_mode = \"approve\""] : [];
        var entry = Text(feed, ["[mcp_servers.demo]", $"command = '{bench.Server}'", .. approved, "startup_timeout_sec = 20", string.Empty, "[mcp_servers.demo.tools.send]", "approval_mode = \"prompt\""]);
        byte[] before = [.. mark ? "\uFEFF"u8 : [], .. Encoding.UTF8.GetBytes(Text(feed, Prelude)), .. Encoding.UTF8.GetBytes(entry), .. Encoding.UTF8.GetBytes(Text(feed, Coda))];
        var prefix = before.Length - Encoding.UTF8.GetByteCount(entry) - Encoding.UTF8.GetByteCount(Text(feed, Coda));
        var suffix = Encoding.UTF8.GetByteCount(Text(feed, Coda));

        await File.WriteAllBytesAsync(config, before);
        bench.Variables[AppServerModel.HomesVariable] = homes;

        var result = (await bench.RunAsync(Register(bench, path is "rewrite" ? ["--replace"] : []))).Results[0];
        var after = await File.ReadAllBytesAsync(config);
        var servers = ClientModel.LoadServers(Path.GetDirectoryName(config)!);

        await Assert.That(result.Action).IsEqualTo(path is "rewrite" ? Change.Replaced : Change.Updated);
        await Assert.That(bench.Runner.Verbs.Count(verb => verb is "app-server")).IsEqualTo(1);
        await Assert.That(await File.ReadAllLinesAsync(Path.Combine(homes, "0.listing"))).IsEquivalentTo(["config.toml"]);
        await Assert.That(Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Path.Combine(homes, "0.config.toml")))).IsEqualTo(entry);
        await Assert.That(after.AsSpan(0, prefix).SequenceEqual(before.AsSpan(0, prefix))).IsTrue();
        await Assert.That(after.AsSpan(after.Length - suffix).SequenceEqual(before.AsSpan(before.Length - suffix))).IsTrue();
        await Assert.That(servers["demo"]!["default_tools_approval_mode"]!.GetValue<string>()).IsEqualTo("approve");
        await Assert.That(servers["demo"]!["tools"]!["send"]!["approval_mode"]!.GetValue<string>()).IsEqualTo("prompt");
        await Assert.That(result.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
        await Assert.That(Directory.GetFileSystemEntries(bench.Temp)).IsEmpty();
    }

    /// <summary>
    /// An entry whose tables cannot be told apart from the rest of the file gets no
    /// app-server, and its file is not touched: the advice says why for each setting.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnEntryWhoseTablesCannotBeToldApartGetsNoAppServer()
    {
        using var bench = Bench.Create("codexapart");
        var config = ProjectFile(bench);
        var before = Encoding.UTF8.GetBytes(Text("\n", "[mcp_servers.demo]", $"command = '{bench.Server}'", string.Empty, "[other]", "k = 1", string.Empty, "[mcp_servers.demo.tools.send]", "approval_mode = \"prompt\""));

        await File.WriteAllBytesAsync(config, before);
        bench.Variables[AppServerModel.HomesVariable] = bench.Scratch.In("homes");

        var result = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.None);
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(Directory.Exists(bench.Scratch.In("homes"))).IsFalse();
        await Assert.That((await File.ReadAllBytesAsync(config)).SequenceEqual(before)).IsTrue();
        await Assert.That(result.Advice.Single(item => item.Code is NotSet).Text).Contains(
            $"default_tools_approval_mode by default approve, reads not set: RegisterAI started no app-server, because the entry's tables in '{config}' cannot be told apart from the rest of the file: a table below [mcp_servers.demo] stands apart from it.");
    }

    /// <summary>
    /// A rewrite whose entry's tables cannot be told apart gets no app-server for the entry:
    /// it is removed and added again with Codex's own commands, the advice says why and what
    /// that lost, and the one app-server of the run, for the default approval afterwards,
    /// starts on the entry Codex added alone.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARewriteWhoseTablesCannotBeToldApartIsRemovedAndAddedAgain()
    {
        using var bench = Bench.Create("codexapartrewrite");
        var homes = bench.Scratch.In("homes");
        var config = ProjectFile(bench);

        await File.WriteAllBytesAsync(config, Encoding.UTF8.GetBytes(Text("\n", "[mcp_servers.demo]", $"command = '{Path.Combine(bench.Root, "old-mcp.exe")}'", string.Empty, "[other]", "k = 1", string.Empty, "[mcp_servers.demo.tools.send]", "approval_mode = \"prompt\"")));
        bench.Variables[AppServerModel.HomesVariable] = homes;

        var result = (await bench.RunAsync(Register(bench))).Results[0];
        var servers = ClientModel.LoadServers(Path.GetDirectoryName(config)!);

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(bench.Runner.Verbs).Contains("remove");
        await Assert.That(bench.Runner.Verbs.Count(verb => verb is "app-server")).IsEqualTo(1);
        await Assert.That(await File.ReadAllLinesAsync(Path.Combine(homes, "0.listing"))).IsEquivalentTo(["config.toml"]);
        await Assert.That(Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Path.Combine(homes, "0.config.toml")))).StartsWith("[mcp_servers.demo]");
        await Assert.That(Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Path.Combine(homes, "0.config.toml")))).DoesNotContain("[other]");
        await Assert.That(servers["demo"]!["command"]!.GetValue<string>()).IsEqualTo(bench.Server);
        await Assert.That(servers["demo"]!["default_tools_approval_mode"]!.GetValue<string>()).IsEqualTo("approve");
        await Assert.That(result.Advice.Single(item => item.Code is NotSet).Text).StartsWith(
            $"Codex's app-server did not take the entry's command, arguments and variables in place: RegisterAI started no app-server, because the entry's tables in '{config}' cannot be told apart from the rest of the file: a table below [mcp_servers.demo] stands apart from it. RegisterAI removed the entry and added it again");
    }

    /// <summary>
    /// Settings put back that do not read back as asked are taken out again: the project's
    /// file is put back byte for byte as it was, and the advice says so. A Codex that does
    /// not print the approval back reads that way.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task SettingsThatDoNotReadBackAreTakenOutAgain()
    {
        using var bench = Bench.Create("codexputback");
        var config = ProjectFile(bench);
        var before = Encoding.UTF8.GetBytes(Text("\n", [.. Prelude, "[mcp_servers.demo]", $"command = '{bench.Server}'", .. Coda]));

        await File.WriteAllBytesAsync(config, before);
        bench.Variables[ClientModel.LacksVariable] = "default_tools_approval_mode";

        var result = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.None);
        await Assert.That(bench.Runner.Verbs).Contains("app-server");
        await Assert.That((await File.ReadAllBytesAsync(config)).SequenceEqual(before)).IsTrue();
        await Assert.That(result.After.Codex![CodexSetting.Approval]).IsNull();
        await Assert.That(result.Advice.Single(item => item.Code is NotSet).Text).Contains(
            "default_tools_approval_mode by default approve, reads not set: Codex took the write into a copy of the project's config.toml, and once that was put back 'codex mcp get' did not show it back as asked, so RegisterAI put the project's file back as it was.");
    }

    /// <summary>
    /// When the run's time is spent before the settings put back are read, they are taken
    /// out again, with time of their own: what was not read back does not stay.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task SettingsPutBackWithNoTimeLeftToReadThemAreTakenOutAgain()
    {
        using var bench = Bench.Create("codexnotime");
        var clock = new StoppedClock();
        var config = ProjectFile(bench);
        var before = Encoding.UTF8.GetBytes(Text("\n", [.. Prelude, "[mcp_servers.demo]", $"command = '{bench.Server}'", .. Coda]));

        await File.WriteAllBytesAsync(config, before);
        bench.Clock = clock;
        bench.Runner.DuringTalk = _ => clock.Pass(1000);

        var result = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(bench.Runner.Verbs.Count(verb => verb is "get")).IsEqualTo(1);
        await Assert.That((await File.ReadAllBytesAsync(config)).SequenceEqual(before)).IsTrue();
        await Assert.That(result.Advice.Single(item => item.Code is NotSet).Text).Contains(
            "Codex took the write into a copy of the project's config.toml, and once that was put back it could not be read back: 'codex mcp get demo' could not be started: the run's --timeout of 30 s was spent before it started, so RegisterAI put the project's file back as it was.");
        await Assert.That(result.Advice.Single(item => item.Code is NotSet).Text).Contains("so RegisterAI put the project's file back as it was.");
    }

    /// <summary>
    /// Settings put back that do not read back, in a file that changed again before it
    /// could be put back as it was, fail the run, and the error names the file: it holds
    /// what was put back, which nothing read back.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task SettingsThatCannotBeTakenOutAgainFailTheRun()
    {
        using var bench = Bench.Create("codexstuck");
        var config = ProjectFile(bench);
        var gets = 0;

        await File.WriteAllBytesAsync(config, Encoding.UTF8.GetBytes(Text("\n", "[mcp_servers.demo]", $"command = '{bench.Server}'")));

        bench.Runner.Answer = arguments =>
        {
            if (!arguments.Contains("get") || arguments.Contains("--json") || gets++ is 0)
            {
                return null;
            }

            File.AppendAllText(config, "\n[mcp_servers.another]\ncommand = 'C:\\Apps\\Demo\\another.exe'\n");
            return new RunOutcome(1, "Error: the read was told to fail", false, null) { Printed = string.Empty };
        };

        var result = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(result.Error).IsEqualTo(
            $"RegisterAI put the app-server's writes into '{config}', where they did not read back as asked, and could not put the file back as it was: '{config}' changed again after the writes were put back.");
        await Assert.That(ClientModel.LoadServers(Path.GetDirectoryName(config)!)["demo"]!["default_tools_approval_mode"]!.GetValue<string>()).IsEqualTo("approve");
    }

    /// <summary>
    /// Settings that were not read back are taken out again also when the run's time is spent
    /// and another program holds the file for a moment: the time to put the old file back is
    /// its own.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task SettingsAreTakenOutAgainWithTimeOfTheirOwnWhileTheFileIsHeld()
    {
        using var bench = Bench.Create("codexheld");
        var clock = new StoppedClock();
        var config = ProjectFile(bench);
        var before = Encoding.UTF8.GetBytes(Text("\n", "[mcp_servers.demo]", $"command = '{bench.Server}'"));
        var gets = 0;
        Task? released = null;

        await File.WriteAllBytesAsync(config, before);
        bench.Clock = clock;
        bench.Runner.Answer = arguments =>
        {
            if (!arguments.Contains("get") || arguments.Contains("--json") || gets++ is 0)
            {
                return null;
            }

            // The file is held without letting it be replaced, for a moment, and the run's
            // time is spent.
            clock.Pass(1000);
            var holder = new FileStream(config, FileMode.Open, FileAccess.Read, FileShare.Read);

            released = Task.Run(async () =>
            {
                await Task.Delay(300);
                await holder.DisposeAsync();
            });

            return new RunOutcome(1, "Error: the read was told to fail", false, null) { Printed = string.Empty };
        };

        var result = (await bench.RunAsync(Register(bench))).Results[0];

        await released!;
        await Assert.That(result.Action).IsEqualTo(Change.None);
        await Assert.That((await File.ReadAllBytesAsync(config)).SequenceEqual(before)).IsTrue();
        await Assert.That(result.Advice.Single(item => item.Code is NotSet).Text).Contains("so RegisterAI put the project's file back as it was.");
    }

    /// <summary>
    /// A rewrite in place whose entry does not read back as written once it was put into the
    /// project's file is taken out again: the file is put back byte for byte, and the run
    /// fails saying so.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARewriteInPlaceThatDoesNotReadBackIsTakenOutAgain()
    {
        using var bench = Bench.Create("codexrewriteback");
        var config = ProjectFile(bench);
        var home = Path.GetDirectoryName(config)!;
        var before = Encoding.UTF8.GetBytes(Text("\n", "[mcp_servers.demo]", $"command = '{bench.Server}'", "default_tools_approval_mode = \"approve\""));
        var lists = 0;

        await File.WriteAllBytesAsync(config, before);
        bench.Runner.Answer = arguments =>
        {
            if (!arguments.Contains("list") || lists++ is 0)
            {
                return null;
            }

            var listed = ClientModel.Run("codex.exe", [.. arguments], bench.Profile, name => name is "CODEX_HOME" ? home : bench.Variables.GetValueOrDefault(name));
            var garbled = listed.Output.Replace("demo-mcp.exe", "elsewhere.exe", StringComparison.Ordinal);

            return new RunOutcome(listed.ExitCode, garbled.Trim(), false, null) { Printed = garbled.Trim() };
        };

        var result = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That((await File.ReadAllBytesAsync(config)).SequenceEqual(before)).IsTrue();
        await Assert.That(result.Error).StartsWith($"Codex's app-server took the entry's command, arguments and variables in place, but once that was put into '{config}' the entry reads back as '");
        await Assert.That(result.Error).EndsWith("not as written, so RegisterAI put the file back as it was. Nothing was changed. Run it again.");
    }

    /// <summary>
    /// At project scope the app-server is started only in a scratch home: never with
    /// <c>CODEX_HOME</c> on the project's own <c>.codex</c> folder, where it would read the
    /// whole of the project's file as the person's own configuration.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AtProjectScopeTheAppServerStartsOnlyInAScratchHome()
    {
        using var bench = Bench.Create("codexstart");
        var scratchHome = bench.Scratch.In("scratch-home");

        await Assert.That(CodexProjectHome.AppServerStart(Scope.Project, bench.Project, null, bench.Machine)).IsNull();
        await Assert.That(CodexProjectHome.AppServerStart(Scope.Project, bench.Project, scratchHome, bench.Machine)!.Value.Directory).IsEqualTo(scratchHome);
        await Assert.That(CodexProjectHome.AppServerStart(Scope.Project, bench.Project, scratchHome, bench.Machine)!.Value.Environment["CODEX_HOME"]).IsEqualTo(scratchHome);
        await Assert.That(CodexProjectHome.AppServerStart(Scope.User, null, null, bench.Machine)!.Value.Environment).IsEmpty();
    }

    private static string[] Register(Bench bench, params string[] options) =>
        ["register", "--name", "demo", "--client", "codex", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, .. options, "--", bench.Server];

    /// <summary>The project's config.toml, with its folder made.</summary>
    private static string ProjectFile(Bench bench) =>
        Path.Combine(Directory.CreateDirectory(Path.Combine(bench.Project, ".codex")).FullName, ClientModel.CodexStateFile);

    /// <summary>Lines, each ended with the line feed given.</summary>
    private static string Text(string feed, params string[] lines) => string.Concat(lines.Select(line => line + feed));
}
