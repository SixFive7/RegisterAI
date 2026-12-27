// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>What only Claude Code does: how its file is read, its commands are spelled and a command's variables are expanded.</summary>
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

    /// <summary>
    /// A Claude Code file that is not UTF-8 is read the way one that is not JSON is, with a
    /// byte order mark or without one, and the error says why. A file in UTF-8 with the
    /// mark is read all the same.
    /// </summary>
    [Test]
    public async Task AClaudeFileThatIsNotUtf8IsUnreadableAndSaysSo()
    {
        using var bench = Bench.Create("notutf8");
        const string Command = "C:\\Apps\\D\u00EBmo\\demo-mcp.exe";
        var json = "{\"mcpServers\": {\"demo\": {\"type\": \"stdio\", \"command\": \"" + Command.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"}}}";

        // JSON in Latin-1, where Claude Code writes UTF-8: the letter is one byte and not two.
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

    /// <summary>
    /// A file with a word mistyped is unreadable, and the error says where reading stops
    /// and repeats nothing of the file: a variable's value may stand on the same line.
    /// </summary>
    [Test]
    public async Task AnErrorAboutADamagedFileRepeatsNothingOfIt()
    {
        using var bench = Bench.Create("damaged");
        await File.WriteAllTextAsync(bench.ClaudeUserFile, "{\n  \"on\": tru, \"env\": {\"TOKEN\": \"S3cret\"}\n}\n");

        var status = await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code");

        await Assert.That(status.ExitCode).IsEqualTo(4);
        await Assert.That(status.Results[0].Error).IsEqualTo($"'{bench.ClaudeUserFile}' is not readable JSON (reading stops at line 2, byte 12), so what is registered there is not known.");
    }

    /// <summary>Claude Code's own commands: the scope named, the variables after the name, and the separator.</summary>
    [Test]
    public async Task TheCommandsNameTheScopeAndEndTheOptions()
    {
        var request = Bench.Parse("register", "--name", "demo", "--harness", "claude-code", "--env", "A=1", "--", "-dash.exe", "--stdio");

        await Assert.That(string.Join(' ', Bench.Claude.AddArguments(request))).IsEqualTo("mcp add demo --scope user --env A=1 -- -dash.exe --stdio");
        await Assert.That(string.Join(' ', Bench.Claude.RemoveArguments("demo"))).IsEqualTo("mcp remove demo --scope user");
    }

    /// <summary>
    /// Claude Code expands ${NAME} and ${NAME:-default} and leaves an unset name as
    /// written; Codex expands nothing, so the same spelling is the caller's own in one
    /// harness and foreign in the other.
    /// </summary>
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

        // Named exactly, the spelling is the caller's own in Codex too, and stale there,
        // because Codex cannot start it.
        var named = Bench.Parse("status", "--name", "demo", "--", Spelled);

        await Assert.That(Ownership.Classify(entry, named, Ownership.Resolve(Spelled, Bench.Codex, bench.Machine))).IsEqualTo(State.OursStale);

        // The folder a variable holds can be two folders, so what follows it does not take it away.
        var other = new Entry(Path.Combine(bench.Root, @"${BRANCH}\..\demo-mcp.exe"), [], [], IsStdio: true);

        await Assert.That(Ownership.NamesCommand(other, Bench.Parse("status", "--name", "demo", "--", Path.Combine(bench.Root, "demo-mcp.exe")))).IsFalse();
    }
}
