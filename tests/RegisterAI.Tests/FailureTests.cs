// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;
using RegisterAI.FakeHarness;
using RegisterAI.Harnesses.DeepSeek;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// No run fails in silence: whatever keeps <c>status</c>, <c>register</c> or
/// <c>unregister</c> from doing all that was asked gives an exit code that is not 0 and an
/// error in the document, and a document that cannot be written gives both on its own.
/// </summary>
internal sealed class FailureTests
{
    /// <summary>What a harness command can come to beside doing its work.</summary>
    private static readonly (string How, RunOutcome Outcome)[] Faults =
    [
        ("exits 1", new RunOutcome(1, "it went wrong", false, null) { Printed = string.Empty }),
        ("hangs", new RunOutcome(null, string.Empty, true, null) { Printed = string.Empty }),
        ("cannot be started", RunOutcome.NotStarted("Access is denied.")),
        ("prints what is not UTF-8", new RunOutcome(0, "\uFFFD", false, null) { Printed = "\uFFFD", NotUtf8 = true }),
        ("exits 0 and does nothing", new RunOutcome(0, string.Empty, false, null) { Printed = string.Empty }),
    ];

    /// <summary>What can be wrong with a file RegisterAI has to read.</summary>
    private static readonly (string How, Action<Bench, string> Plant)[] Unreadable =
    [
        ("is not JSON", (_, file) => File.WriteAllText(file, "{ // mine\n}")),
        ("is not UTF-8", (_, file) => File.WriteAllBytes(file, [.. "{\"model\": \""u8, 0xFF, .. "\"}"u8])),
        ("is a list", (_, file) => File.WriteAllText(file, "[]")),
        ("is empty", (_, file) => File.WriteAllText(file, string.Empty)),
        ("is a folder", (bench, file) =>
        {
            File.Delete(file);
            _ = Directory.CreateDirectory(file);
        }),
        ("is held open", (bench, file) => bench.Held.Add(new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))),
    ];

    /// <summary>
    /// The whole rule, one row for each failure the fake harnesses and the planted faults can
    /// produce, and rows that must succeed as the control. A command is the verb, the harness
    /// and the options beyond the name, the owned root and the server.
    /// </summary>
    private static IEnumerable<Row> Rows()
    {
        string[] codex = ["register", "codex"];
        string[] claude = ["register", "claude-code"];
        string[] withoutCodex = ["unregister", "codex"];
        string[] withoutClaude = ["unregister", "claude-code"];

        // Every way the app-server misbehaves: a new entry then lacks its approval, and the
        // caller's own entry is not written again.
        foreach (var mode in AppServerModel.Modes)
        {
            string[] options = ["--env", "DEMO=value", "--timeout", mode is "silent" or "stuck" or "warn-stuck" ? "1" : "30"];

            yield return new($"a new entry, app-server {mode}", mode is "noisy" or "no-batch-write" or "refuse-batch" or "ignore-batch" or "crash-after-batch" ? 0 : 6, [.. codex, .. options], Mode(mode));
            yield return new($"a rewrite, app-server {mode}", mode is "noisy" or "no-value-write" or "crash-after-batch" ? 0 : 1, [.. codex, "--replace", .. options], OldCodex + Mode(mode));
        }

        yield return new("a rewrite, and a setting beside it that is not taken", 6, [.. codex, "--replace", "--tool-timeout", "700"], OwnCodex + Mode("no-value-write"));
        yield return new("a Codex that does not know the key", 6, codex, bench => bench.Variables[CodexModel.LacksVariable] = "default_tools_approval_mode");

        foreach (var (how, outcome) in Faults)
        {
            yield return new($"claude mcp add {how}", 1, claude, Answers("add", outcome));
            yield return new($"claude mcp add of a rewrite {how}", 1, [.. claude, "--replace"], OwnClaude + Answers("add", outcome));
            yield return new($"claude mcp remove of a rewrite {how}", 1, [.. claude, "--replace"], OwnClaude + Answers("remove", outcome));
            yield return new($"claude mcp remove {how}", 1, withoutClaude, OwnClaude + Answers("remove", outcome));
            yield return new($"codex mcp add {how}", 1, codex, Answers("add", outcome));
            yield return new($"codex mcp add of an entry taken over {how}", 1, [.. codex, "--take-over"], ForeignCodex + Answers("add", outcome));
            yield return new($"codex mcp remove {how}", 1, withoutCodex, OwnCodex + Answers("remove", outcome));
            yield return new($"codex mcp list {how}, register", 4, codex, Answers("list", outcome));
            yield return new($"codex mcp list {how}, unregister", 4, withoutCodex, OwnCodex + Answers("list", outcome));
            yield return new($"codex mcp list {how}, status", 4, ["status", "codex"], OwnCodex + Answers("list", outcome));
            yield return new($"codex mcp list after the add {how}", 1, codex, Answers("list", outcome, from: 2));
            yield return new($"codex mcp list after the remove {how}", 1, withoutCodex, OwnCodex + Answers("list", outcome, from: 2));
            yield return new($"codex mcp get {how}, a new entry", 6, codex, Answers("get", outcome));
            yield return new($"codex mcp get {how}, a new entry and unset", 6, [.. codex, "--tool-approval", "unset"], Answers("get", outcome));
            yield return new($"codex mcp get {how}, a kept entry", 6, codex, OwnCodex + Answers("get", outcome));
            yield return new($"codex mcp get {how}, a kept entry and unset", 6, [.. codex, "--tool-approval", "unset"], OwnCodex + Answers("get", outcome));
            yield return new($"codex mcp get {how}, a dry run", 6, [.. codex, "--dry-run"], OwnCodex + Answers("get", outcome));
            yield return new($"codex mcp get {how}, status", 6, ["status", "codex"], OwnCodex + Answers("get", outcome));
            yield return new($"codex app-server {how}", 6, codex, bench => bench.Runner.Talked = outcome);
            yield return new($"codex app-server of a rewrite {how}", 1, [.. codex, "--replace"], OldCodex + (bench => bench.Runner.Talked = outcome));
        }

        foreach (var (how, plant) in Unreadable)
        {
            var settings = At(plant, bench => bench.ClaudeSettingsFile);
            var entries = At(plant, bench => bench.ClaudeUserFile);

            yield return new($"settings.json {how}, a new entry", 6, claude, settings);
            yield return new($"settings.json {how}, a kept entry", 6, claude, OwnClaude + settings);
            yield return new($"settings.json {how}, approve", 6, [.. claude, "--tool-approval", "approve"], settings);
            yield return new($"settings.json {how}, unset", 6, [.. claude, "--tool-approval", "unset"], settings);
            yield return new($"settings.json {how}, a dry run", 6, [.. claude, "--dry-run"], settings);
            yield return new($"settings.json {how}, unregister", 6, withoutClaude, OwnClaude + settings);
            yield return new($"settings.json {how}, a dry run of unregister", 6, [.. withoutClaude, "--dry-run"], OwnClaude + settings);
            yield return new($"settings.json {how}, status", 6, ["status", "claude-code"], OwnClaude + settings);
            yield return new($".claude.json {how}, register", 4, claude, entries);
            yield return new($".claude.json {how}, unregister", 4, withoutClaude, entries);
            yield return new($".claude.json {how}, status", 4, ["status", "claude-code"], entries);
        }

        foreach (var (how, plant) in new (string, Action<Bench>)[]
        {
            ("is read-only", bench => File.SetAttributes(bench.ClaudeSettingsFile, FileAttributes.ReadOnly)),
            ("cannot be replaced", bench => bench.Held.Add(new FileStream(bench.ClaudeSettingsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))),
        })
        {
            yield return new($"settings.json {how}, register", 6, claude, (bench => File.WriteAllText(bench.ClaudeSettingsFile, "{}")) + plant);
            yield return new($"settings.json {how}, unset", 6, [.. claude, "--tool-approval", "unset"], OwnClaude + plant);
            yield return new($"settings.json {how}, unregister", 6, withoutClaude, OwnClaude + plant);
        }

        foreach (var (how, content) in new[]
        {
            ("names a key twice", "{\"model\": \"a\", \"model\": \"b\""),
            ("holds half a character", "{\"model\": \"\\ud800\""),
        })
        {
            void without(Bench bench) => File.WriteAllText(bench.ClaudeSettingsFile, content + "}");
            void with(Bench bench) => File.WriteAllText(bench.ClaudeSettingsFile, content + ", \"permissions\": {\"allow\": [\"mcp__demo__*\"]}}");

            yield return new($"settings.json {how}, register", 6, claude, without);
            yield return new($"settings.json {how}, a dry run", 6, [.. claude, "--dry-run"], without);
            yield return new($"settings.json {how}, unset", 6, [.. claude, "--tool-approval", "unset"], OwnClaude + with);
            yield return new($"settings.json {how}, unregister", 6, withoutClaude, OwnClaude + with);
            yield return new($"settings.json {how}, a dry run of unregister", 6, [.. withoutClaude, "--dry-run"], OwnClaude + with);
            yield return new($"settings.json {how}, approved already", 0, claude, OwnClaude + with);
            yield return new($"settings.json {how}, status", 0, ["status", "claude-code"], OwnClaude + with);
        }

        yield return new(".claude.json holds half a character in the entry", 4, claude, bench => File.WriteAllText(bench.ClaudeUserFile, "{\"mcpServers\": {\"demo\": {\"command\": \"\\ud800\"}}}"));
        yield return new(".claude.json holds half a character in a name", 4, claude, bench => File.WriteAllText(bench.ClaudeUserFile, "{\"mcpServers\": {\"\\ud800\": {}}}"));
        yield return new(".claude.json holds half a character in a project's name", 6, withoutClaude, bench => File.WriteAllText(bench.ClaudeUserFile, "{\"projects\": {\"C:/src\": {\"mcpServers\": {\"\\ud800\": {}}}}}"));

        yield return new("claude is not found, register", 5, claude, NoHarness);
        yield return new("claude is not found, unregister", 5, withoutClaude, OwnClaude + NoHarness);
        yield return new("codex is not found, register", 5, codex, NoHarness);
        yield return new("codex is not found, unregister", 5, withoutCodex, NoHarness);
        yield return new("codex is not found, status", 5, ["status", "codex"], NoHarness);
        yield return new("no harness is found, all", 5, ["register", "all"], NoHarness);
        yield return new("a missing harness beside one that lacks its approval", 6, ["register", "all"], NoCodex + (bench => File.WriteAllText(bench.ClaudeSettingsFile, "[]")));

        foreach (var row in DeepSeekRows())
        {
            yield return row;
        }

        yield return new("the time is spent before the entry is written", 1, codex, Spend("list", 29));
        yield return new("the time is spent before the entry is removed", 1, withoutCodex, OwnCodex + Spend("list", 29));
        yield return new("the time is spent before the entry is written again", 1, [.. codex, "--replace"], OwnCodex + Spend("get", 29));
        yield return new("the time is spent between the remove and the add", 1, [.. codex, "--take-over"], ForeignCodex + Spend("remove", 30));
        yield return new("the time is spent before Claude Code's approval", 6, claude, Spend("add", 29));
        yield return new("the time is spent before Codex's approval", 6, codex, Spend("add", 29));
        yield return new("the time is spent by the harness before", 4, ["register", "all"], Spend("add", 30));

        yield return new("a name that gets no approval", 6, [.. claude, "--name", "demo__x"]);
        yield return new("a name that gets no approval, approve", 6, [.. claude, "--name", "demo__x", "--tool-approval", "approve"]);
        yield return new("a name that gets no approval, unset over a rule of its form", 6, [.. claude, "--name", "demo__x", "--tool-approval", "unset"], bench => File.WriteAllText(bench.ClaudeSettingsFile, "{\"permissions\": {\"allow\": [\"mcp__demo__x__*\"]}}"));
        yield return new("another's entry, register", 3, codex, ForeignCodex);
        yield return new("another's entry, unregister", 3, withoutClaude, bench => Bench.WriteClaudeEntry(bench.ClaudeUserFile, @"D:\Other\demo-mcp.exe"));
        yield return new("a command line that is not understood", 2, ["register"]);
        yield return new("no verb", 2, ["nonsense"]);
        yield return new("a harness that cannot be started at all", 1, claude, bench => bench.Runner.Throws = true);
        yield return new("a defect in RegisterAI", 1, claude, bench => bench.Runner.Answer = _ => throw new NotSupportedException("planted"));

        // The control: all of it was done, or a person or their organisation chose otherwise.
        foreach (var harness in new[] { "claude-code", "codex", "deepseek-harness", "all" })
        {
            yield return new($"{harness}, a new entry", 0, ["register", harness], HasDeepSeek);
            yield return new($"{harness}, a kept entry", 0, ["register", harness], OwnEntries);
            yield return new($"{harness}, a rewrite", 0, ["register", harness, "--replace"], OwnEntries);
            yield return new($"{harness}, an entry taken over", 0, ["register", harness, "--take-over"], ForeignCodex + ForeignDeepSeek + (bench => Bench.WriteClaudeEntry(bench.ClaudeUserFile, @"D:\Other\demo-mcp.exe")));
            yield return new($"{harness}, approve", 0, ["register", harness, "--tool-approval", "approve"], HasDeepSeek);
            yield return new($"{harness}, unset", 0, ["register", harness, "--tool-approval", "unset"], OwnEntries);
            yield return new($"{harness}, a dry run", 0, ["register", harness, "--dry-run"], HasDeepSeek);
            yield return new($"{harness}, unregister", 0, ["unregister", harness], OwnEntries);
            yield return new($"{harness}, unregister of nothing", 0, ["unregister", harness], HasDeepSeek);
            yield return new($"{harness}, a dry run of unregister", 0, ["unregister", harness, "--dry-run"], OwnEntries);
            yield return new($"{harness}, status", 0, ["status", harness], OwnEntries);
            yield return new($"{harness}, status of nothing", 0, ["status", harness], HasDeepSeek);
        }

        yield return new("all, time limits that one of them does not have", 0, ["register", "all", "--startup-timeout", "60", "--tool-timeout", "600"], HasDeepSeek);
        yield return new("all, a time limit Codex does not take", 6, ["register", "all", "--tool-timeout", "600"], HasDeepSeek + (bench => bench.Variables[CodexModel.LacksVariable] = "tool_timeout_sec"));
        yield return new("all, a time limit DeepSeek Harness does not take", 6, ["register", "all", "--tool-timeout", "5"], OwnEntries + Answers("--profile", Faults[0].Outcome, from: 2));
        yield return new("a missing harness with all", 0, ["register", "all"], NoCodex) { Said = true };
        yield return new("a missing harness with all, status", 0, ["status", "all"], NoCodex) { Said = true };
        yield return new("an own entry with other arguments, which is kept", 0, codex, OldCodex);
        yield return new("an entry a person switched off", 0, codex, OwnCodex + (bench => Bench.SetCodexKeys(bench.CodexHome, ("enabled", false))));
        yield return new("a setting an organisation's layer overrides", 0, [.. codex, "--tool-approval", "approve"], bench => bench.Variables[CodexModel.ManagedVariable] = "default_tools_approval_mode=prompt");
        yield return new("an ask rule of a person that wins", 0, [.. claude, "--tool-approval", "approve"], bench => File.WriteAllText(bench.ClaudeSettingsFile, "{\"permissions\": {\"ask\": [\"mcp__*\"]}}"));
        yield return new("a deny rule of an organisation that wins", 0, claude, bench => bench.Registry["HKLM" + ClaudeElsewhereTests.PolicyValue] = "{\"permissions\": {\"deny\": [\"mcp__demo__*\"]}}");
        yield return new("a first codex mcp get that fails", 0, codex, Answers("get", Faults[0].Outcome, to: 1));
        yield return new("no time is left once Claude Code's entry is removed", 0, withoutClaude, OwnClaude + Spend("remove", 30));
        yield return new("a name that gets no approval, unset", 0, [.. claude, "--name", "demo__x", "--tool-approval", "unset"]);
    }

    /// <summary>
    /// The rows of the harness whose file RegisterAI writes: each call that fails, before the
    /// write and after it, each state of the file, and each entry RegisterAI does not change.
    /// </summary>
    private static IEnumerable<Row> DeepSeekRows()
    {
        const string Call = "--profile";
        string[] register = ["register", "deepseek-harness"];
        string[] unregister = ["unregister", "deepseek-harness"];
        string[] status = ["status", "deepseek-harness"];
        string[] limit = [.. register, "--tool-timeout", "5"];
        string[] rewrite = [.. register, "--replace", "--env", "DEMO=value"];

        foreach (var (how, outcome) in Faults)
        {
            yield return new($"dsh, read {how}, register", 4, register, OwnDeepSeek + Answers(Call, outcome));
            yield return new($"dsh, read {how}, unregister", 4, unregister, OwnDeepSeek + Answers(Call, outcome));
            yield return new($"dsh, read {how}, status", 4, status, OwnDeepSeek + Answers(Call, outcome));
            yield return new($"dsh, try of a new entry {how}", 1, register, HasDeepSeek + Answers(Call, outcome, to: 1));
            yield return new($"dsh, try of a new entry {how}, a dry run", 1, [.. register, "--dry-run"], HasDeepSeek + Answers(Call, outcome));
            yield return new($"dsh, read after a new entry {how}", 1, register, HasDeepSeek + Answers(Call, outcome, from: 2));
            yield return new($"dsh, try of a rewrite {how}", 1, rewrite, OwnDeepSeek + Answers(Call, outcome, from: 2, to: 2));
            yield return new($"dsh, read after a rewrite {how}", 1, rewrite, OwnDeepSeek + Answers(Call, outcome, from: 3));
            yield return new($"dsh, try of an entry taken over {how}", 1, [.. register, "--take-over"], ForeignDeepSeek + Answers(Call, outcome, from: 2, to: 2));
            yield return new($"dsh, try without the entry {how}", 1, unregister, OwnDeepSeek + Answers(Call, outcome, from: 2, to: 2));
            yield return new($"dsh, try without the entry {how}, a dry run", 1, [.. unregister, "--dry-run"], OwnDeepSeek + Answers(Call, outcome, from: 2));
            yield return new($"dsh, read after the entry is out {how}", 1, unregister, OwnDeepSeek + Answers(Call, outcome, from: 3));
            yield return new($"dsh, try of a time limit {how}", 6, limit, OwnDeepSeek + Answers(Call, outcome, from: 2));
            yield return new($"dsh, try of a time limit {how}, a dry run", 6, [.. limit, "--dry-run"], OwnDeepSeek + Answers(Call, outcome, from: 2));
        }

        foreach (var (how, plant) in Unreadable.Where(each => each.How is not "is a list"))
        {
            var file = OwnDeepSeek + At(plant, bench => bench.DeepSeekFile);

            yield return new($"cordis.patch.yml {how}, register", 4, register, file);
            yield return new($"cordis.patch.yml {how}, unregister", 4, unregister, file);
            yield return new($"cordis.patch.yml {how}, status", 4, status, file);
        }

        foreach (var (how, plant) in new (string, Action<Bench>)[]
        {
            ("is read-only", bench => File.SetAttributes(bench.DeepSeekFile, FileAttributes.ReadOnly)),
            ("cannot be replaced", bench => bench.Held.Add(new FileStream(bench.DeepSeekFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))),
            ("is locked by a program that runs", bench => File.WriteAllText(bench.DeepSeekFile + ".lock", string.Create(CultureInfo.InvariantCulture, $"{Environment.ProcessId}\n"))),
        })
        {
            yield return new($"cordis.patch.yml {how}, a new entry", 1, [.. register, "--timeout", "1"], HasDeepSeek + (bench => File.WriteAllText(bench.DeepSeekFile, "[]\n")) + plant);
            yield return new($"cordis.patch.yml {how}, a rewrite", 1, [.. rewrite, "--timeout", "1"], OwnDeepSeek + plant);
            yield return new($"cordis.patch.yml {how}, a time limit", 6, [.. limit, "--timeout", "1"], OwnDeepSeek + plant);
            yield return new($"cordis.patch.yml {how}, unregister", 1, [.. unregister, "--timeout", "1"], OwnDeepSeek + plant);
        }

        // A comment is all of it that is not UTF-8, which the harness reads past.
        yield return new("cordis.patch.yml has a letter that is not UTF-8", 1, register, HasDeepSeek + (bench => File.WriteAllBytes(bench.DeepSeekFile, [.. "# caf"u8, 0xE9, .. "\n[]\n"u8])));

        foreach (var (how, command, exitCode) in new[] { ("another's", @"D:\Other\demo-mcp.exe", 3), ("the caller's", null, 1) })
        {
            var byHand = HasDeepSeek + (bench => File.WriteAllText(bench.DeepSeekFile, $"- insert:\n    - id: by-hand\n      config:\n        serverName: demo\n        command: {command ?? bench.Server}\n"));

            yield return new($"dsh, {how} entry in another form, unregister", exitCode, unregister, byHand);
            yield return new($"dsh, {how} entry in another form, a rewrite", exitCode, [.. register, "--replace"], byHand);
            yield return new($"dsh, {how} entry in another form, --take-over", command is null ? 0 : 1, [.. register, "--take-over"], byHand);
            yield return new($"dsh, {how} entry in another form, a time limit", command is null ? 6 : 3, limit, byHand);
        }

        yield return new("dsh is not found, register", 5, register, OwnDeepSeek + NoHarness);
        yield return new("dsh is not found, unregister", 5, unregister, OwnDeepSeek + NoHarness);
        yield return new("dsh is not found, status", 5, status, OwnDeepSeek + NoHarness);
        yield return new("dsh is not found and has no file, register", 5, register);
        yield return new("dsh has no Node.js", 5, register, HasDeepSeek + (bench => File.Delete(Path.Combine(bench.Harnesses, "node.exe"))));
        yield return new("dsh, a name of 33 characters", 1, [.. register, "--name", new string('a', 33)], HasDeepSeek);
        yield return new("dsh, a name of 33 characters, a dry run", 1, [.. register, "--name", new string('a', 33), "--dry-run"], HasDeepSeek);
        yield return new("dsh, the time is spent before the entry is written again", 1, rewrite, OwnDeepSeek + Spend(Call, 29));
        yield return new("dsh, the time is spent before the entry is removed", 1, unregister, OwnDeepSeek + Spend(Call, 29));
        yield return new("dsh, the time is spent before a time limit", 6, limit, OwnDeepSeek + Spend(Call, 30));
        yield return new("dsh, the time is spent before the entry is read back", 1, register, HasDeepSeek + Spend(Call, 30));
    }

    /// <summary>
    /// Each row ends with its exit code, and an error is in the document, for the whole run
    /// or for a harness, where the row says so: with every exit code but 0.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task NoFailureIsSilent()
    {
        var rows = Rows().ToList();
        var ended = await Task.WhenAll(rows.Select(RunAsync));
        var wrong = rows.Zip(ended).Where(pair => pair.First.Meant != pair.Second).Select(pair => $"{pair.First.Name}: {pair.Second}, and not {pair.First.Meant}").ToList();

        await Assert.That(rows.Select(row => row.Name).Distinct().Count()).IsEqualTo(rows.Count);

        if (wrong.Count > 0)
        {
            Assert.Fail($"{wrong.Count} of {rows.Count} rows ended otherwise:\n{string.Join('\n', wrong)}");
        }
    }

    /// <summary>
    /// A defect ends in a document with exit code 1 that names it, with the exception on
    /// standard error, and says where a person finds what the harnesses hold now.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ADefectIsSaidInTheDocumentAndOnStandardError()
    {
        using var bench = Bench.Create("defect");
        bench.Runner.Answer = _ => throw new NotSupportedException("planted");

        var (exitCode, output, error) = await RunAsync(bench, ["register", "--name", "demo", "--harness", "claude-code", "--", bench.Server]);
        var document = JsonNode.Parse(output)!;

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That((int)document["exitCode"]!).IsEqualTo(1);
        await Assert.That((string)document["error"]!).IsEqualTo("RegisterAI stopped on an unexpected error: NotSupportedException: planted. Run 'registerai status' to see what each harness holds.");
        await Assert.That(error).StartsWith("System.NotSupportedException: planted\n");
    }

    /// <summary>
    /// The published executable with a standard output nobody reads ends with an exit code
    /// that is not 0 and says why on standard error, also when it did all that was asked.
    /// </summary>
    /// <param name="command">The command line, before the fake harnesses.</param>
    /// <param name="exitCode">How it ends.</param>
    /// <param name="own">The exit code the document would have held.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("--version", 1, 0)]
    [Arguments("describe", 1, 0)]
    [Arguments("register", 2, 2)]
    [Arguments("register --name demo --harness claude-code", 1, 0)]
    public async Task ADocumentNobodyReadsIsAFailure(string command, int exitCode, int own)
    {
        ArgumentNullException.ThrowIfNull(command);

        using var scratch = Scratch.Create("closed");
        var sandbox = Tool.Sandbox(scratch);
        var arguments = command.Split(' ');

        if (arguments.Length > 1)
        {
            arguments = [.. arguments, .. FakeHarnesses.Install(scratch).Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"];
        }

        var run = await Child.RunAsync(Published.Require(), arguments, Tool.Budget, environment: sandbox, closeOutput: true);

        await Assert.That(run.ExitCode).IsEqualTo(exitCode);
        await Assert.That(run.Error).StartsWith("RegisterAI could not write to its standard output: ");
        await Assert.That(run.Error).EndsWith($" What was asked itself ended with exit code {own}.\n");

        if (arguments.Length > 1)
        {
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".claude.json"))).Contains("\"demo\"");
        }
    }

    /// <summary>
    /// A standard output that is not there, or that cannot be written, is a failure as well,
    /// in Windows' words; without a standard error too, the exit code alone says it.
    /// </summary>
    /// <param name="there">Whether there is a handle, which is then one that only reads.</param>
    /// <param name="why">What Windows says of it.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true, 5)]
    [Arguments(false, 6)]
    public async Task AnOutputThatCannotBeWrittenIsAFailure(bool there, int why)
    {
        using var bench = Bench.Create("unwritable");
        var file = bench.Scratch.In("file");
        var error = bench.Scratch.In("error");

        await File.WriteAllTextAsync(file, "as it was");

        using var output = there ? File.OpenHandle(file, FileMode.Open, FileAccess.Read) : new SafeFileHandle(0, ownsHandle: false);

        using (var terminal = new Terminal(output, output))
        {
            await Assert.That(await Cli.RunAsync(["--version"], terminal, bench.Machine)).IsEqualTo(1);

            using var diagnostics = File.OpenHandle(error, FileMode.Create, FileAccess.Write);
            using var heard = new Terminal(output, diagnostics);

            await Assert.That(await Cli.RunAsync(["--version"], heard, bench.Machine)).IsEqualTo(1);
        }

        await Assert.That(await File.ReadAllTextAsync(error)).IsEqualTo(
            $"RegisterAI could not write to its standard output: {Marshal.GetPInvokeErrorMessage(why)} What was asked itself ended with exit code 0.\n");

        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("as it was");
    }

    private static readonly Action<Bench> OwnClaude = bench =>
    {
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);
        bench.ApproveInClaude();
    };

    private static readonly Action<Bench> OwnCodex = bench =>
    {
        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "approve"), ("env", new JsonObject { ["DEMO"] = "value" }));
    };

    private static readonly Action<Bench> HasDeepSeek = bench => bench.InstallDeepSeek();

    private static readonly Action<Bench> OwnDeepSeek = HasDeepSeek + (bench => WriteDeepSeek(bench, bench.Server));

    private static readonly Action<Bench> ForeignDeepSeek = HasDeepSeek + (bench => WriteDeepSeek(bench, @"D:\Other\demo-mcp.exe"));

    private static readonly Action<Bench> OldCodex = OwnCodex + (bench => Bench.SetCodexKeys(bench.CodexHome, ("args", new JsonArray("--old"))));

    private static readonly Action<Bench> ForeignCodex = bench => bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");

    private static readonly Action<Bench> OwnEntries = OwnClaude + OwnCodex + OwnDeepSeek;

    private static readonly Action<Bench> NoHarness = bench => bench.Variables["PATH"] = string.Empty;

    private static readonly Action<Bench> NoCodex = bench => File.Delete(Path.Combine(bench.Harnesses, "codex.exe"));

    /// <summary>Writes RegisterAI's line for a command into DeepSeek Harness's file.</summary>
    private static void WriteDeepSeek(Bench bench, string command) =>
        File.WriteAllBytes(bench.DeepSeekFile, DeepSeekFile.Edit(null, "demo", _ => DeepSeekFile.Row(Bench.Parse("register", "--name", "demo", "--harness", "all", "--", command), null)).Bytes!);

    private static Action<Bench> At(Action<Bench, string> plant, Func<Bench, string> file) => bench => plant(bench, file(bench));

    private static Action<Bench> Mode(string mode) => bench => bench.Variables[AppServerModel.ModeVariable] = mode;

    /// <summary>Has the calls of one verb end this way, all of them or those from one to another.</summary>
    private static Action<Bench> Answers(string verb, RunOutcome outcome, int from = 1, int to = int.MaxValue) => bench => bench.Runner.Answer = _ =>
        bench.Runner.Verbs[^1] == verb && bench.Runner.Verbs.Count(each => each == verb) is var nth && nth >= from && nth <= to ? outcome : null;

    /// <summary>Stops the clock, and lets this many of the run's 30 seconds pass in the first call of one verb.</summary>
    private static Action<Bench> Spend(string verb, double seconds) => bench =>
    {
        var clock = new StoppedClock();

        bench.Clock = clock;
        bench.Runner.Answer = _ =>
        {
            if (bench.Runner.Verbs[^1] == verb && bench.Runner.Verbs.Count(each => each == verb) is 1)
            {
                clock.Pass(seconds);
            }

            return null;
        };
    };

    private static async Task<string> RunAsync(Row row)
    {
        using var bench = Bench.Create("failure");

        row.Plant?.Invoke(bench);

        var arguments = row.Command is [var verb, var harness, .. var options]
            ? [verb, .. options.Contains("--name") ? [] : new[] { "--name", "demo" }, "--harness", harness, "--owned-root", bench.Root, .. options, .. verb is "register" ? ["--", bench.Server] : Array.Empty<string>()]
            : row.Command;
        var (exitCode, output, _) = await RunAsync(bench, arguments);
        var document = JsonNode.Parse(output)!;

        return Row.Reads(
            exitCode == (int)document["exitCode"]! ? exitCode : -1,
            document["results"]!.AsArray().Append(document).Any(item => (string?)item!["error"] is { Length: > 0 }));
    }

    /// <summary>One command line through the whole of the product but its process.</summary>
    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(Bench bench, string[] arguments)
    {
        var (output, error) = (bench.Scratch.In("output"), bench.Scratch.In("error"));
        int exitCode;

        using (var document = File.OpenHandle(output, FileMode.Create, FileAccess.Write))
        using (var diagnostics = File.OpenHandle(error, FileMode.Create, FileAccess.Write))
        using (var terminal = new Terminal(document, diagnostics))
        {
            exitCode = await Cli.RunAsync(arguments, terminal, bench.Machine);
        }

        return (exitCode, await File.ReadAllTextAsync(output), await File.ReadAllTextAsync(error));
    }

    /// <summary>One way a run can go.</summary>
    /// <param name="Name">What goes wrong, or what must succeed.</param>
    /// <param name="ExitCode">The exit code that says so.</param>
    /// <param name="Command">The verb, the harness and further options, or a whole command line of one word.</param>
    /// <param name="Plant">What makes it go that way.</param>
    private sealed record Row(string Name, int ExitCode, string[] Command, Action<Bench>? Plant = null)
    {
        /// <summary>Whether an error is in the document: with every exit code but 0, and for a harness that a call for all did not find.</summary>
        public bool Said { get; init; } = ExitCode is not 0;

        /// <summary>How the row has to end.</summary>
        public string Meant => Reads(ExitCode, Said);

        /// <summary>How a run ended, in words.</summary>
        public static string Reads(int exitCode, bool said) => $"exit code {exitCode} with {(said ? "an" : "no")} error";
    }
}
