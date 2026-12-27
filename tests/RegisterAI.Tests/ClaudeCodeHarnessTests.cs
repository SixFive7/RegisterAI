// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

internal sealed class ClaudeCodeHarnessTests
{
    [Test]
    public async Task TheCheckSeesThePreferredFiles()
    {
        using var scratch = Scratch.Create("preferred");
        var profile = Directory.CreateDirectory(scratch.In("profile", ".claude")).Parent!.FullName;
        var moved = Directory.CreateDirectory(scratch.In("config")).FullName;
        await File.WriteAllTextAsync(Path.Combine(profile, ".claude", ".config.json"), Path.GetFileName(scratch.Folder));
        await File.WriteAllTextAsync(Path.Combine(moved, ".config.json"), Path.GetFileName(scratch.Folder));

        var paths = RealHarnesses.RealFiles(profile, moved, null, null);
        await Assert.That(await RealHarnesses.FilesHoldingAsync(scratch, paths)).IsEqualTo(".config.json .config.json");
    }

    [Test]
    public async Task TheFakeWritesThePreferredFile()
    {
        using var bench = Bench.Create("preferred");
        var preferred = Path.Combine(bench.Variables["CLAUDE_CONFIG_DIR"]!, ".config.json");
        await File.WriteAllTextAsync(preferred, "{}");
        var run = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--", bench.Server);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(preferred)).Contains("demo");
    }

    /// <summary>The files are in Latin-1, in Latin-1 behind the byte order mark of UTF-8, and in UTF-16. One in UTF-8 with that mark is read.</summary>
    [Test]
    public async Task AClaudeFileThatIsNotUtf8IsUnreadableAndSaysSo()
    {
        using var bench = Bench.Create("notutf8");
        const string Command = "C:\\Apps\\D\u00EBmo\\demo-mcp.exe";
        var json = "{\"mcpServers\": {\"demo\": {\"type\": \"stdio\", \"command\": \"" + Command.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"}}}";

        var latin1 = Encoding.Latin1.GetBytes(json);
        byte[][] contents = [latin1, [0xEF, 0xBB, 0xBF, .. latin1], [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(json)]];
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
        await Assert.That(marked.Results[0].Before.Entry!.Command).IsEqualTo(Command);
        await Assert.That(marked.Results[0].Error).IsNull();
    }

    /// <summary>The value of a variable can be on the same line, so the error only says where reading stops.</summary>
    [Test]
    public async Task AnErrorAboutADamagedFileRepeatsNothingOfIt()
    {
        using var bench = Bench.Create("damaged");
        await File.WriteAllTextAsync(bench.ClaudeUserFile, "{\n  \"on\": tru, \"env\": {\"TOKEN\": \"S3cret\"}\n}\n");

        var status = await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code");

        await Assert.That(status.ExitCode).IsEqualTo(4);
        await Assert.That(status.Results[0].Error).IsEqualTo($"'{bench.ClaudeUserFile}' is not readable JSON (reading stops at line 2, byte 12), so what is registered there is not known.");
    }

    [Test]
    public async Task TheCommandsNameTheScopeAndEndTheOptions()
    {
        var request = Bench.Parse("register", "--name", "demo", "--harness", "claude-code", "--env", "A=1", "--", "-dash.exe", "--stdio");

        await Assert.That(string.Join(' ', Bench.Claude.AddArguments(request))).IsEqualTo("mcp add demo --scope user --env A=1 -- -dash.exe --stdio");
        await Assert.That(string.Join(' ', Bench.Claude.RemoveArguments("demo"))).IsEqualTo("mcp remove demo --scope user");
    }

    /// <summary>Claude Code leaves an unset name as it is written. The same command can be the caller's own there and foreign in Codex.</summary>
    [Test]
    public async Task ClaudeCodeExpandsBracedVariablesAndCodexExpandsNothing()
    {
        using var bench = Bench.Create("expand");
        bench.Variables["DEMO_ROOT"] = bench.Root;
        bench.Variables["EMPTY"] = string.Empty;

        string? variable(string name) => bench.Variables.GetValueOrDefault(name);

        await Assert.That(Bench.Claude.Expand("${DEMO_ROOT}/demo-mcp.exe", variable)).IsEqualTo(bench.Root + "/demo-mcp.exe");
        await Assert.That(Bench.Claude.Expand("${NO_SUCH_NAME}/x", variable)).IsEqualTo("${NO_SUCH_NAME}/x");
        await Assert.That(Bench.Claude.Expand("${NO_SUCH_NAME:-fallback}/x", variable)).IsEqualTo("fallback/x");
        await Assert.That(Bench.Claude.Expand("${EMPTY:-fallback}/x", variable)).IsEqualTo("fallback/x");
        await Assert.That(Bench.Claude.Expand("no variable", variable)).IsEqualTo("no variable");

        const string Spelled = "${DEMO_ROOT}/demo-mcp.exe";
        var request = Bench.Parse("status", "--name", "demo", "--owned-root", bench.Root);
        var entry = new Entry(Spelled, [], [], IsStdio: true);

        await Assert.That(Ownership.Classify(entry, request, Ownership.Resolve(Spelled, Bench.Claude, bench.Machine))).IsEqualTo(State.Ours);
        await Assert.That(Ownership.Classify(entry, request, Ownership.Resolve(Spelled, Bench.Codex, bench.Machine))).IsEqualTo(State.Foreign);

        // When the call names this same text, it is the caller's own in Codex too, and stale, because Codex cannot start it.
        var named = Bench.Parse("status", "--name", "demo", "--", Spelled);

        await Assert.That(Ownership.Classify(entry, named, Ownership.Resolve(Spelled, Bench.Codex, bench.Machine))).IsEqualTo(State.OursStale);

        // A variable can hold more than one folder, so where a '..' behind it leads is not known.
        var branch = Path.Combine(bench.Root, @"${BRANCH}\..\demo-mcp.exe");
        var plain = Path.Combine(bench.Root, "demo-mcp.exe");

        foreach (var (held, given) in new[] { (branch, plain), (plain, branch) })
        {
            await Assert.That(Ownership.NamesCommand(new Entry(held, [], [], IsStdio: true), Bench.Parse("status", "--name", "demo", "--", given))).IsFalse();
        }
    }
}
