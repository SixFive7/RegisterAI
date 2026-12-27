// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>Anthropic's Claude Code. Its command writes and removes the user's entry. RegisterAI reads it from the file, and writes the approval of its tools in settings.json.</summary>
internal sealed class ClaudeCodeHarness : Harness
{
    /// <summary>The product name in the version resource of its own executable. The Claude desktop app has a <c>claude.exe</c> as well.</summary>
    private const string Product = "Claude Code";

    /// <inheritdoc/>
    public override HarnessInfo Info { get; } = new(
        "claude-code",
        "Claude Code",
        "claude.exe",
        ("CLAUDE_CONFIG_DIR", ".claude"),
        "%CLAUDE_CONFIG_DIR%\\.claude.json when that variable is set, else %USERPROFILE%\\.claude.json",
        [
            "an npm global install, <prefix>\\node_modules\\@anthropic-ai\\claude-code for each PATH folder holding claude.cmd and then %APPDATA%\\npm: bin\\claude.exe, else the claude.exe of the platform package claude-code-win32-x64 or claude-code-win32-arm64 beside or inside it",
            "the VS Code extension, %USERPROFILE%\\.vscode\\extensions\\<folder>\\resources\\native-binary\\claude.exe, the folder extensions.json names for anthropic.claude-code, else the highest version that .obsolete does not list",
            "in all of these, PATH included, only a file whose product name is Claude Code is taken",
        ],
        "Claude Code reads its MCP configuration when a session starts. Sessions already open do not see this change until they are restarted.")
    {
        ReadsFile = true,
        ExpandsVariables = ["${NAME}", "${NAME:-default}"],
        Writing = "Claude Code has no command that approves a server's tools, so RegisterAI adds one rule, mcp__<name>__*, to the user's settings.json itself, and keeps every other key and value in it.",
    };

    /// <inheritdoc/>
    public override IEnumerable<Place> Places(Machine machine) => ClaudeCodePlaces.All(machine);

    /// <inheritdoc/>
    public override string? NotThisProgram(string file) => VersionResource.ProductName(file) switch
    {
        Product => null,
        null => "whose product name could not be read",
        var product => $"whose product name is '{product}'",
    };

    /// <summary>A <c>.config.json</c> in the configuration folder, which older versions wrote, goes before <c>.claude.json</c>.</summary>
    public override string ConfigFile(Machine machine)
    {
        var home = Info.HomeFolder(machine);
        var preferred = Path.Combine(home, ".config.json");

        return File.Exists(preferred) ? preferred : Path.Combine(machine.Variable(Info.Home.Variable) is { Length: > 0 } ? home : machine.Profile, ".claude.json");
    }

    /// <inheritdoc/>
    public override Task<Reading> ReadAsync(HarnessRun run) => Task.FromResult(Entries.FromJsonFile(run.Config, "mcpServers", run.Request.Name));

    /// <summary>The name stands before <c>--env</c>, which takes every value up to the next option.</summary>
    public override IReadOnlyList<string> AddArguments(Request request) =>
        ["mcp", "add", request.Name, "--scope", "user", .. base.AddArguments(request).Skip(3)];

    /// <inheritdoc/>
    public override IReadOnlyList<string> RemoveArguments(string name) => ["mcp", "remove", name, "--scope", "user"];

    /// <summary>
    /// Expands <c>${NAME}</c> and <c>${NAME:-default}</c>. A variable that is not set, without
    /// a default, stays as written.
    /// </summary>
    public override string Expand(string command, Func<string, string?> variable)
    {
        var open = command.IndexOf("${", StringComparison.Ordinal);

        if (open < 0)
        {
            return command;
        }

        var result = new StringBuilder(command.Length);
        var start = 0;

        while (open >= 0)
        {
            var close = command.IndexOf('}', open + 2);

            if (close < 0)
            {
                break;
            }

            var inner = command[(open + 2)..close];
            var marker = inner.IndexOf(":-", StringComparison.Ordinal);
            var value = variable(marker < 0 ? inner : inner[..marker]);

            _ = result.Append(command, start, open - start);
            _ = result.Append(marker >= 0 && string.IsNullOrEmpty(value)
                ? inner[(marker + 2)..]
                : value ?? command[open..(close + 1)]);
            start = close + 1;
            open = command.IndexOf("${", start, StringComparison.Ordinal);
        }

        return result.Append(command, start, command.Length - start).ToString();
    }

    /// <inheritdoc/>
    public override Task<Held> ReadSettingsAsync(HarnessRun run, Entry entry) => Task.FromResult(Permission(run).Held());

    /// <inheritdoc/>
    public override Task<HarnessResult> ApplySettingsAsync(HarnessRun run, HarnessResult result) => Permission(run).ApproveAsync(result);

    /// <inheritdoc/>
    public override Task<HarnessResult> AfterUnregisterAsync(HarnessRun run, HarnessResult result) => Permission(run).ForgetAsync(result);

    private ClaudePermission Permission(HarnessRun run) => new(run, Path.Combine(Info.HomeFolder(run.Machine), "settings.json"));
}
