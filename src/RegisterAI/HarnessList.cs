// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>The harnesses this version supports, in the fixed order every report lists them.</summary>
internal enum HarnessId
{
    /// <summary>Anthropic's Claude Code.</summary>
    ClaudeCode,

    /// <summary>OpenAI's Codex.</summary>
    Codex,
}

/// <summary>
/// What a caller, a person or <c>describe</c> needs to know about one harness.
/// </summary>
/// <param name="Id">The harness.</param>
/// <param name="Word">Its id on the command line and in every document.</param>
/// <param name="Name">Its name in a sentence.</param>
/// <param name="Executable">The executable this tool runs, by file name.</param>
/// <param name="Reads">How this tool reads an entry: <c>file</c> or <c>harness-command</c>.</param>
/// <param name="ExpandsVariables">The variable spellings the harness expands in a command, if any.</param>
/// <param name="UserConfig">Where a user-scope entry lives.</param>
/// <param name="Search">Where the executable is looked for, in order, when no --harness-exe names it.</param>
internal sealed record HarnessInfo(
    HarnessId Id,
    string Word,
    string Name,
    string Executable,
    string Reads,
    IReadOnlyList<string> ExpandsVariables,
    string UserConfig,
    IReadOnlyList<string> Search);

/// <summary>The harness table. Every per-harness difference visible to a caller is here.</summary>
internal static class HarnessList
{
    /// <summary>How every harness in this version is written to.</summary>
    public const string Writes = "harness-command";

    /// <summary>Both harnesses, Claude Code first.</summary>
    public static IReadOnlyList<HarnessInfo> All { get; } =
    [
        new(
            HarnessId.ClaudeCode,
            "claude-code",
            "Claude Code",
            "claude.exe",
            "file",
            ["${NAME}", "${NAME:-default}"],
            "%CLAUDE_CONFIG_DIR%\\.claude.json when that variable is set, else %USERPROFILE%\\.claude.json",
            [
                "PATH, a file whose product name is Claude Code",
                "%USERPROFILE%\\.local\\bin, a file whose product name is Claude Code",
                "an npm global install, <prefix>\\node_modules\\@anthropic-ai\\claude-code for each PATH folder holding claude.cmd and then %APPDATA%\\npm: bin\\claude.exe, else the claude.exe of the platform package claude-code-win32-x64 or claude-code-win32-arm64 beside or inside it, a file whose product name is Claude Code",
                "the VS Code extension, %USERPROFILE%\\.vscode\\extensions\\<folder>\\resources\\native-binary\\claude.exe, the folder extensions.json names for anthropic.claude-code, else the highest version that .obsolete does not list, a file whose product name is Claude Code",
            ]),
        new(
            HarnessId.Codex,
            "codex",
            "Codex",
            "codex.exe",
            "harness-command",
            [],
            "%CODEX_HOME%\\config.toml when that variable is set, else %USERPROFILE%\\.codex\\config.toml",
            [
                "PATH",
                "%USERPROFILE%\\.local\\bin",
                "the Codex desktop app's package OpenAI.Codex_2p2nqsd0c76g0, <install folder>\\app\\resources\\codex.exe",
                "the Codex desktop app's manifest, %LOCALAPPDATA%\\OpenAI\\Codex\\chrome-native-hosts-v2.json",
                "an npm global install, %APPDATA%\\npm\\node_modules\\@openai\\codex",
            ]),
    ];

    /// <summary>A harness's row.</summary>
    /// <param name="id">The harness.</param>
    /// <returns>Its row.</returns>
    public static HarnessInfo Info(this HarnessId id) => All.Single(harness => harness.Id == id);
}
