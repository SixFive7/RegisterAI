// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;

namespace RegisterAI.Tests.Support;

/// <summary>
/// What Claude Code and Codex answer to the commands that add, list and remove an entry, and how they store it, as one line, so that
/// the fakes and the real ones can be held to the same line.
/// </summary>
internal static class EntryDialect
{
    private const string Server = @"C:\Apps\Demo\demo-mcp.exe";

    public const string Expected =
        "claude: add 0 | stored stdio " + Server + " --stdio DEMO_HOME | again 1 already-exists | remove 0 | again 1 none-user"
        + " || codex: add 0 | again 0 | listed 0 demo stdio " + Server + " --stdio DEMO_HOME | remove 0 | again 0";

    public static async Task<string> HeardAsync(FakeHarnesses harnesses, Scratch scratch)
    {
        var sandbox = Tool.Sandbox(scratch);

        RealHarnesses.SeedClaude(sandbox);

        Task<ChildResult> say(string harness, params string[] arguments) => Child.RunAsync(harness, ["mcp", .. arguments], TimeSpan.FromSeconds(60), scratch.Folder, sandbox);

        static string has(ChildResult said, string words, string mark) => said.ExitCode + (said.Said.Contains(words, StringComparison.Ordinal) ? mark : " ?");

        var added = await say(harnesses.Claude, "add", "demo", "--scope", "user", "--env", "DEMO_HOME=x", "--", Server, "--stdio");
        var stored = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".claude.json")))!["mcpServers"]!["demo"]!;
        var addedAgain = await say(harnesses.Claude, "add", "demo", "--scope", "user", "--", Server);
        var removed = await say(harnesses.Claude, "remove", "demo", "--scope", "user");
        var removedAgain = await say(harnesses.Claude, "remove", "demo", "--scope", "user");

        var claude = $"claude: add {added.ExitCode} | stored {Shape(stored)} | again {has(addedAgain, "already exists in user config", " already-exists")} | remove {removed.ExitCode}"
            + $" | again {has(removedAgain, "No MCP server named \"demo\" in user scope", " none-user")}";

        added = await say(harnesses.Codex, "add", "demo", "--", Server);
        addedAgain = await say(harnesses.Codex, "add", "demo", "--env", "DEMO_HOME=x", "--", Server, "--stdio");
        var listed = await say(harnesses.Codex, "list", "--json");
        removed = await say(harnesses.Codex, "remove", "demo");
        removedAgain = await say(harnesses.Codex, "remove", "demo");
        var entry = JsonNode.Parse(listed.Output)!.AsArray().Single()!;

        return $"{claude} || codex: add {added.ExitCode} | again {addedAgain.ExitCode} | listed {listed.ExitCode} {entry["name"]} {Shape(entry["transport"]!)}"
            + $" | remove {removed.ExitCode} | again {removedAgain.ExitCode}";
    }

    private static string Shape(JsonNode entry) =>
        string.Join(' ', [entry["type"]!.GetValue<string>(), entry["command"]!.GetValue<string>(), .. entry["args"]!.AsArray().Select(argument => argument!.GetValue<string>()), .. entry["env"]!.AsObject().Select(variable => variable.Key)]);
}
