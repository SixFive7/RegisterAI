// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>
/// Anthropic's Claude Code. Its command writes and removes an entry, its file is read, and
/// the approval of a server's tools is a rule in the user's settings.json
/// (<see cref="ClaudePermission"/>).
/// </summary>
/// <remarks>
/// <para>
/// It exits 1 for every failure it has, a duplicate included.
/// </para>
/// <para>
/// A write cut off half way: measured 2026-12-15, an add ended in the middle left Claude
/// Code's own lock behind in 3 of 13 tries, and the next add took 10 to 13 s. A whole write
/// took 0.47 to 2.4 s then, and 0.47 to 1.75 s in 90 tries on 2026-12-21.
/// </para>
/// </remarks>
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

    /// <summary>
    /// <c>.config.json</c> inside its configuration folder when that file exists, and
    /// otherwise <c>.claude.json</c>: inside <c>CLAUDE_CONFIG_DIR</c> when that is set, beside
    /// the profile's <c>.claude</c> when it is not. Read from its own code on 2026-09-22 at
    /// 2.1.278.
    /// </summary>
    /// <param name="machine">The machine.</param>
    /// <returns>The file.</returns>
    public override string ConfigFile(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var preferred = Path.Combine(Info.HomeFolder(machine), ".config.json");

        return File.Exists(preferred) ? preferred : Path.Combine(machine.Variable(Info.Home.Variable) is { Length: > 0 } moved ? moved : machine.Profile, ".claude.json");
    }

    /// <inheritdoc/>
    public override Task<Reading> ReadAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return Task.FromResult(Entries.FromJsonFile(run.Config, "mcpServers", run.Request.Name));
    }

    /// <summary>
    /// The general arguments with the scope named, so that the entry is the user's. The
    /// variables stay after the name: <c>--env</c> takes every value up to the next option,
    /// and a name written after it would be read as one more.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The arguments.</returns>
    public override IReadOnlyList<string> AddArguments(Request request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return ["mcp", "add", request.Name, "--scope", "user", .. base.AddArguments(request).Skip(3)];
    }

    /// <summary>The scope is named, so that a remove never reaches a project's entry.</summary>
    /// <param name="name">The server's name.</param>
    /// <returns>The arguments.</returns>
    public override IReadOnlyList<string> RemoveArguments(string name) => ["mcp", "remove", name, "--scope", "user"];

    /// <summary>
    /// Expands <c>${NAME}</c> and <c>${NAME:-default}</c>. A variable that is not set, without
    /// a default, stays as written.
    /// </summary>
    public override string Expand(string command, Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(variable);

        if (!command.Contains("${", StringComparison.Ordinal))
        {
            return command;
        }

        var result = new StringBuilder(command.Length);
        var index = 0;

        while (index < command.Length)
        {
            var open = command.IndexOf("${", index, StringComparison.Ordinal);
            var close = open < 0 ? -1 : command.IndexOf('}', open + 2);

            if (open < 0 || close < 0)
            {
                _ = result.Append(command, index, command.Length - index);
                break;
            }

            _ = result.Append(command, index, open - index);

            var inner = command[(open + 2)..close];
            var marker = inner.IndexOf(":-", StringComparison.Ordinal);
            var name = marker < 0 ? inner : inner[..marker];
            var found = variable(name);

            _ = result.Append(found switch
            {
                { Length: > 0 } => found,
                _ when marker >= 0 => inner[(marker + 2)..],
                null => command[open..(close + 1)],
                _ => found,
            });

            index = close + 1;
        }

        return result.ToString();
    }

    /// <inheritdoc/>
    public override Task<Held> HeldAsync(HarnessRun run, Entry entry) => Task.FromResult(Permission(run).Held());

    /// <inheritdoc/>
    public override Task<HarnessResult> SettleAsync(HarnessRun run, HarnessResult result) => Permission(run).ApproveAsync(result);

    /// <inheritdoc/>
    public override Task<HarnessResult> ForgetAsync(HarnessRun run, HarnessResult result) => Permission(run).ForgetAsync(result);

    private ClaudePermission Permission(HarnessRun run) => new(run, Path.Combine(Info.HomeFolder(run.Machine), "settings.json"));
}
