// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.Json;
using System.Text.Unicode;

namespace RegisterAI;

/// <summary>An entry as a harness has it. IsStdio is false for a remote server, which can have a command as well.</summary>
internal sealed record Entry(string? Command, IReadOnlyList<string> Arguments, IReadOnlyList<string> EnvironmentNames, bool IsStdio)
{
    /// <summary>Whether it is switched on, or null when the harness does not say.</summary>
    public bool? Enabled { get; init; }

    public string? DisabledReason { get; init; }

    /// <summary>The file it is in, when that is another than the harness's usual one.</summary>
    public string? File { get; init; }

    /// <summary>Whether a variable of the entry has this value. Null for a harness that hides the values.</summary>
    public Func<string, string, bool>? HasValue { get; init; }

    /// <summary>The settings, for a harness that gives them together with the entry.</summary>
    public Held Held { get; init; } = Held.Nothing;

    public bool Reads(string? command, IEnumerable<string> arguments, IEnumerable<string> names) =>
        IsStdio
        && string.Equals(Command, command, StringComparison.Ordinal)
        && Arguments.SequenceEqual(arguments, StringComparer.Ordinal)
        && EnvironmentNames.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(names.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
}

/// <summary>What the harness holds beside the entry: the approval of its tools and its time limits. A null approval is not known; "none" is not set.</summary>
internal sealed record Held(string? ToolApproval, EntrySettings? Settings = null)
{
    public static Held Nothing { get; } = new(ToolApproval: null);

    /// <summary>Why they could not be read, which becomes the error of the result.</summary>
    public string? Problem { get; init; }

    public IReadOnlyList<AdviceItem> Advice { get; init; } = [];
}

/// <summary>The time limits in seconds. Null is not set, or not known when Error says why.</summary>
internal sealed record EntrySettings(double? StartupTimeout, double? ToolTimeout, string? Error = null)
{
    public double? this[Setting limit] => limit is Setting.StartupTimeout ? StartupTimeout : ToolTimeout;

    /// <summary>A time limit as a harness prints it, or null when it is none.</summary>
    public static double? Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) && number >= 0 ? number : null;
}

/// <summary>What reading gave: an entry, none, or why that is not known. Only where there is none is one added.</summary>
internal sealed record Reading(Entry? Entry, string? Unreadable, bool IsUnknown = false)
{
    public static Reading Nothing { get; } = new(null, null);

    /// <summary>The harness is not there to be asked.</summary>
    public static Reading Unknown { get; } = new(null, null, IsUnknown: true);
}

internal static class Entries
{
    public static Reading FromJsonFile(string file, string member, string name)
    {
        ReadOnlyMemory<byte> text;

        try
        {
            if (SettingsFile.Read(file) is not { } bytes)
            {
                return Reading.Nothing;
            }

            text = Json.WithoutMark(bytes);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new Reading(null, $"'{file}' could not be read ({failure.Message}), so what is registered there is not known.");
        }

        if (!Utf8.IsValid(text.Span))
        {
            return new Reading(null, $"'{file}' is not UTF-8, so what is registered there is not known.");
        }

        // An empty file is what an interrupted write leaves. It does not show that nothing is registered.
        if (text.Span.Trim(" \t\r\n"u8).IsEmpty)
        {
            return new Reading(null, $"'{file}' exists and is empty, so what is registered there is not known.");
        }

        try
        {
            using var document = JsonDocument.Parse(text, Json.Nested);
            var root = document.RootElement;

            if (root.ValueKind is not JsonValueKind.Object)
            {
                return new Reading(null, $"'{file}' does not hold a JSON object, so what is registered there is not known.");
            }

            if (!root.TryGetProperty(member, out var servers))
            {
                return Reading.Nothing;
            }

            if (servers.ValueKind is not JsonValueKind.Object)
            {
                return new Reading(null, $"'{member}' in '{file}' is not an object, so what is registered there is not known.");
            }

            return servers.TryGetProperty(name, out var entry) ? new Reading(FromJson(entry), null) : Reading.Nothing;
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            // An unpaired surrogate can parse as JSON but fail when read as text.
            return new Reading(null, $"'{file}' is not readable JSON ({Json.Why(failure)}), so what is registered there is not known.");
        }
    }

    public static Entry FromJson(JsonElement entry)
    {
        if (entry.ValueKind is not JsonValueKind.Object)
        {
            return new Entry(null, [], [], IsStdio: false);
        }

        var stdio = (!entry.TryGetProperty("type", out _) || Text(entry, "type") is "stdio") && !entry.TryGetProperty("url", out _);

        var variables = entry.TryGetProperty("env", out var env) && env.ValueKind is JsonValueKind.Object
            ? env.EnumerateObject().Select(variable => (variable.Name, Value: Plain(variable.Value))).ToList()
            : [];

        return new Entry(Text(entry, "command"), Strings(entry, "args"), variables.ConvertAll(variable => variable.Name), stdio)
        {
            HasValue = (name, value) => variables.Exists(variable => variable.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && variable.Value == value),
        };
    }

    public static JsonDocument Open(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        return JsonDocument.Parse(stream);
    }

    public static string? Text(JsonElement owner, string property) =>
        owner.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;

    /// <summary>The text of a value, or null when it is not valid text. The rest of the entry is read all the same.</summary>
    private static string? Plain(JsonElement value)
    {
        try
        {
            return value.ToString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static List<string> Strings(JsonElement owner, string property) =>
        owner.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.Array
            ? [.. value.EnumerateArray().Select(item => item.ValueKind is JsonValueKind.String ? item.GetString()! : item.GetRawText())]
            : [];
}
