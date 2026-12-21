// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;

namespace RegisterAI;

/// <summary>The kind of value a Codex setting holds.</summary>
internal enum SettingKind
{
    /// <summary>One word from a fixed list.</summary>
    Word,

    /// <summary>A number of seconds.</summary>
    Seconds,
}

/// <summary>
/// One of the settings RegisterAI writes in a Codex entry, beside the command, the
/// arguments and the environment that <c>codex mcp add</c> writes.
/// </summary>
/// <param name="Key">Codex's key under <c>[mcp_servers.&lt;name&gt;]</c>.</param>
/// <param name="Option">The register option that sets it.</param>
/// <param name="Member">Its member in a result's <c>codex</c> object.</param>
/// <param name="Kind">The kind of value.</param>
/// <param name="Words">The words it takes, for <see cref="SettingKind.Word"/>.</param>
/// <param name="Aliases">Older keys Codex reads in its place when it is not set, which every write of it clears.</param>
/// <remarks>
/// The words are Codex's <c>AppToolApproval</c> enum, and the two timeouts are seconds
/// Codex reads as a fraction, read in its source at rust-v0.178.0-alpha.5. Codex reads
/// <c>startup_timeout_ms</c> when <c>startup_timeout_sec</c> is not set, so clearing the
/// second leaves the first in force: every write of the startup timeout clears both.
/// </remarks>
internal sealed record CodexSetting(string Key, string Option, string Member, SettingKind Kind, IReadOnlyList<string> Words, IReadOnlyList<string> Aliases)
{
    /// <summary>The value that asks for a key to be removed.</summary>
    public const string Unset = "unset";

    /// <summary>The longest timeout an option accepts, a day.</summary>
    public const int MaximumSeconds = 86400;

    /// <summary>
    /// Whether Codex asks before it runs one of the server's tools: the one setting register
    /// writes on its own, as <see cref="ApprovalWords.Approve"/>, where an entry has none.
    /// </summary>
    public static CodexSetting Approval { get; } =
        new("default_tools_approval_mode", "--codex-tool-approval", "toolApproval", SettingKind.Word, ["auto", "prompt", "writes", ApprovalWords.Approve], []);

    /// <summary>Every setting, in the order help, the documents and the writes list them.</summary>
    public static IReadOnlyList<CodexSetting> All { get; } =
    [
        Approval,
        new("startup_timeout_sec", "--codex-startup-timeout", "startupTimeout", SettingKind.Seconds, [], ["startup_timeout_ms"]),
        new("tool_timeout_sec", "--codex-tool-timeout", "toolTimeout", SettingKind.Seconds, [], []),
    ];

    /// <summary>Whether two values, each as Codex prints it or null when not set, are the same.</summary>
    /// <param name="first">One value.</param>
    /// <param name="second">The other.</param>
    /// <returns>Whether they are the same setting.</returns>
    public bool Same(string? first, string? second)
    {
        if (first is null || second is null)
        {
            return first is null && second is null;
        }

        return Kind is SettingKind.Seconds && Seconds(first) is { } one && Seconds(second) is { } other
            ? one.Equals(other)
            : string.Equals(first, second, StringComparison.Ordinal);
    }

    /// <summary>A number of seconds as Codex prints it, or null when it is not one.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The number.</returns>
    public static double? Seconds(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds) && seconds >= 0 ? seconds : null;
}

/// <summary>
/// The settings Codex holds for one entry, each as <c>codex mcp get</c> prints it, or
/// why they could not be read.
/// </summary>
internal sealed class CodexSettings
{
    private CodexSettings(IReadOnlyDictionary<string, string?> values, string? error)
    {
        Values = values;
        Error = error;
    }

    /// <summary>An entry with none of the settings, which is what <c>codex mcp add</c> writes.</summary>
    public static CodexSettings None { get; } = new(CodexSetting.All.ToDictionary(setting => setting.Key, _ => (string?)null, StringComparer.Ordinal), null);

    /// <summary>Each setting's value by key, or null where the key is not set.</summary>
    public IReadOnlyDictionary<string, string?> Values { get; }

    /// <summary>Why the settings could not be read, or null when they were.</summary>
    public string? Error { get; }

    /// <summary>One setting's value, or null when it is not set or not known.</summary>
    /// <param name="setting">The setting.</param>
    /// <returns>The value as Codex prints it.</returns>
    public string? this[CodexSetting setting] => Values.GetValueOrDefault(setting.Key);

    /// <summary>Settings that could not be read.</summary>
    /// <param name="error">Why.</param>
    /// <returns>The settings, every value unknown.</returns>
    public static CodexSettings Unread(string error) => new(None.Values, error);

    /// <summary>These settings with some values replaced, as a write of them would leave them.</summary>
    /// <param name="changes">The new values by key, null to remove one.</param>
    /// <returns>The settings.</returns>
    public CodexSettings With(IReadOnlyDictionary<string, string?> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        var values = new Dictionary<string, string?>(Values, StringComparer.Ordinal);

        foreach (var (key, value) in changes)
        {
            values[key] = value;
        }

        return new(values, null);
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
    public static CodexSettings FromGet(string output, string name)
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
            else if (setting.Kind is SettingKind.Seconds && CodexSetting.Seconds(value) is null)
            {
                return Unread($"'codex mcp get {name}' printed {setting.Key} as '{value}', which is not a number of seconds.");
            }
            else
            {
                values[setting.Key] = value;
            }
        }

        return new(values, null);
    }
}
