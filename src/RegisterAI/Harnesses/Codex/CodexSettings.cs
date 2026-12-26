// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;

namespace RegisterAI.Harnesses.Codex;

/// <summary>
/// One of the settings RegisterAI writes in a Codex entry, beside the command, the
/// arguments and the environment that <c>codex mcp add</c> writes.
/// </summary>
/// <param name="Key">Codex's key under <c>[mcp_servers.&lt;name&gt;]</c>.</param>
/// <param name="Limit">The time limit it holds, in seconds; null for the approval, which is a word.</param>
/// <param name="Aliases">Older keys Codex reads in its place when it is not set, which every write of it clears.</param>
/// <remarks>
/// The words of the approval are Codex's <c>AppToolApproval</c> enum, and the two timeouts are
/// seconds Codex reads as a fraction, read in its source at rust-v0.178.0-alpha.5. Codex reads
/// <c>startup_timeout_ms</c> when <c>startup_timeout_sec</c> is not set, so clearing the
/// second leaves the first in force: every write of the startup timeout clears both.
/// </remarks>
internal sealed record CodexSetting(string Key, Setting? Limit, IReadOnlyList<string> Aliases)
{
    /// <summary>
    /// Whether Codex asks before it runs one of the server's tools: the one setting register
    /// writes on its own, as <see cref="ApprovalWords.Approve"/>, where an entry has none.
    /// </summary>
    public static CodexSetting Approval { get; } =
        new("default_tools_approval_mode", null, []);

    /// <summary>Every setting, in the order the writes list them.</summary>
    public static IReadOnlyList<CodexSetting> All { get; } =
    [
        Approval,
        new("startup_timeout_sec", Setting.StartupTimeout, ["startup_timeout_ms"]),
        new("tool_timeout_sec", Setting.ToolTimeout, []),
    ];

    /// <summary>What an entry has for it, as it is written, or null when it is not set or not known.</summary>
    /// <param name="held">What goes with the entry.</param>
    /// <returns>The value.</returns>
    public string? In(Held held)
    {
        ArgumentNullException.ThrowIfNull(held);

        return Limit is { } limit ? held.Settings?[limit]?.ToString(CultureInfo.InvariantCulture)
            : held.ToolApproval is ApprovalWords.None ? null
            : held.ToolApproval;
    }

    /// <summary>A number of seconds as Codex prints it, or null when it is not one.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The number.</returns>
    public static double? Seconds(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds) && seconds >= 0 ? seconds : null;
}

/// <summary>The settings Codex holds for one entry, read with <c>codex mcp get</c>.</summary>
internal static class CodexSettings
{
    /// <summary>An entry with none of the settings, which is what <c>codex mcp add</c> writes.</summary>
    public static Held None { get; } = Of(_ => null);

    /// <summary>What goes with an entry whose settings have these values.</summary>
    /// <param name="value">The value of each, or null when it is not set.</param>
    /// <returns>What goes with it.</returns>
    public static Held Of(Func<CodexSetting, string?> value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return new(value(CodexSetting.Approval) ?? ApprovalWords.None, new EntrySettings(seconds(Setting.StartupTimeout), seconds(Setting.ToolTimeout)));

        double? seconds(Setting limit) => value(CodexSetting.All.Single(setting => setting.Limit == limit)) is { } text ? CodexSetting.Seconds(text) : null;
    }

    /// <summary>
    /// Reads an entry's settings: <c>mcp get &lt;name&gt;</c> as text, the only read that
    /// prints <c>default_tools_approval_mode</c>, with the entry switched on for this one run
    /// by an override that is not saved, because a disabled entry prints only its name. The
    /// override fails for a name that has no entry, so it is asked only after the list showed
    /// one. Measured 2026-12-15 at codex-cli 0.178.0-alpha.5.
    /// </summary>
    /// <param name="run">The run. Its name keeps to letters, digits, '-' and '_'.</param>
    /// <returns>The settings, or why they could not be read.</returns>
    public static async Task<Held> ReadAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        var name = run.Request.Name;
        var got = await run.RunAsync(["-c", $"mcp_servers.{name}.enabled=true", "mcp", "get", name]).ConfigureAwait(false);

        return got.Answered ? FromGet(got.Printed, name) : Unread($"'codex mcp get {name}' {got.Ending}{run.Saying(got.Beside)}.");
    }

    /// <summary>
    /// Reads what <c>codex mcp get &lt;name&gt;</c> prints: a line with the name, then one
    /// line per property, two spaces in, as <c>  key: value</c>. A key that is not set is
    /// not printed.
    /// </summary>
    /// <param name="output">What it printed.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The settings, or why they could not be read.</returns>
    /// <remarks>
    /// The settings come after the entry's <c>env</c> line. An argument or a folder printed
    /// before that line can hold a line break, so a key is read only below the last
    /// <c>env</c> line. A variable's name on that line can hold one too, so the last line
    /// naming a key is taken: that is the setting when it is set, and otherwise the
    /// made-up line ends in the masked value, as in <c>1=*****</c>, which a run reports as
    /// unreadable or writes over. A disabled entry prints only its name and the word
    /// <c>disabled</c>, which is why the read is asked with <c>enabled</c> forced on.
    /// Measured 2026-12-15 at codex-cli 0.178.0-alpha.5.
    /// </remarks>
    public static Held FromGet(string output, string name)
    {
        ArgumentNullException.ThrowIfNull(output);

        var lines = output.ReplaceLineEndings("\n").Split('\n');
        var start = Array.FindIndex(lines, line => line.TrimEnd() == name);

        if (start < 0)
        {
            return Unread(lines.Any(line => line.StartsWith(name + " (disabled", StringComparison.Ordinal))
                ? "Codex printed the entry as disabled and none of its settings."
                : $"'codex mcp get {name}' printed no entry of that name.");
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var env = Array.FindLastIndex(lines, line => line.StartsWith("  env:", StringComparison.Ordinal));
        var from = Math.Max(start, env);

        foreach (var setting in CodexSetting.All)
        {
            var prefix = "  " + setting.Key + ":";
            var line = lines.Skip(from + 1).LastOrDefault(each => each.StartsWith(prefix, StringComparison.Ordinal));
            var value = line?[prefix.Length..].Trim();

            if (value is null or "" or "-")
            {
                values[setting.Key] = null;
            }
            else if (setting.Limit is not null && CodexSetting.Seconds(value) is null)
            {
                return Unread($"'codex mcp get {name}' printed {setting.Key} as '{value}', which is not a number of seconds.");
            }
            else
            {
                values[setting.Key] = value;
            }
        }

        return Of(setting => values[setting.Key]);
    }

    private static Held Unread(string error) =>
        new(ToolApproval: null, new EntrySettings(null, null, error)) { Problem = "The entry's Codex settings could not be read. " + error };
}
