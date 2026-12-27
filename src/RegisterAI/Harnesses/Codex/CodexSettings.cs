// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;

namespace RegisterAI.Harnesses.Codex;

/// <summary>
/// A setting in the table of a server. Its aliases are older keys that Codex still reads: they are
/// taken out with every write, so that an old value cannot come back.
/// </summary>
internal sealed record CodexSetting(string Key, Setting? Limit, IReadOnlyList<string> Aliases)
{
    public static CodexSetting Approval { get; } =
        new("default_tools_approval_mode", null, []);

    public static IReadOnlyList<CodexSetting> All { get; } =
    [
        Approval,
        new("startup_timeout_sec", Setting.StartupTimeout, ["startup_timeout_ms"]),
        new("tool_timeout_sec", Setting.ToolTimeout, []),
    ];

    /// <summary>The value as Codex prints and takes it, or null when it is not set.</summary>
    public string? In(Held held) =>
        Limit is { } limit ? held.Settings?[limit]?.ToString(CultureInfo.InvariantCulture)
            : held.ToolApproval is ApprovalWords.None ? null
            : held.ToolApproval;

    public static double? Seconds(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds) && seconds >= 0 ? seconds : null;
}

internal static class CodexSettings
{
    /// <summary>The settings of an entry that has just been added.</summary>
    public static Held None { get; } = Of(_ => null);

    public static Held Of(Func<CodexSetting, string?> value)
    {
        return new(value(CodexSetting.Approval) ?? ApprovalWords.None, new EntrySettings(seconds(Setting.StartupTimeout), seconds(Setting.ToolTimeout)));

        double? seconds(Setting limit) => value(CodexSetting.All.Single(setting => setting.Limit == limit)) is { } text ? CodexSetting.Seconds(text) : null;
    }

    /// <summary>
    /// Reads them from the text of 'codex mcp get', because its JSON leaves the approval out. For an entry that is
    /// switched off Codex prints none of them, so this one call has it switched on, which is saved nowhere.
    /// </summary>
    public static async Task<Held> ReadAsync(HarnessRun run)
    {
        var name = run.Request.Name;
        var got = await run.RunAsync(["-c", $"mcp_servers.{name}.enabled=true", "mcp", "get", name]);

        return got.Answered ? FromGet(got.Printed, name) : Unread($"'codex mcp get {name}' {got.Ending}{run.Saying(got.Beside)}.");
    }

    /// <summary>
    /// Codex prints the settings after the arguments and the variables, either of which can hold a line that
    /// looks like a setting. So the last line of each key counts, and only after the last "env:".
    /// </summary>
    public static Held FromGet(string output, string name)
    {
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
