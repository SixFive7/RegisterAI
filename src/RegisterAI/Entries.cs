// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Json;

namespace RegisterAI;

/// <summary>One server entry, as a harness holds it.</summary>
/// <param name="Command">The command, or null when the entry names none.</param>
/// <param name="Arguments">Its arguments.</param>
/// <param name="EnvironmentNames">The names of its environment variables. Their values can be asked about (<see cref="HasValue"/>) and not read.</param>
/// <param name="IsStdio">Whether it is a local command at all: an entry with a URL or another transport is not.</param>
internal sealed record Entry(string? Command, IReadOnlyList<string> Arguments, IReadOnlyList<string> EnvironmentNames, bool IsStdio)
{
    /// <summary>Whether the harness has the entry switched on, or null when it does not say.</summary>
    public bool? Enabled { get; init; }

    /// <summary>Why the harness has it switched off, in its own words, or null when it gives no reason beyond a person's choice.</summary>
    public string? DisabledReason { get; init; }

    /// <summary>The file it is in, where a harness has more than one and the read says which; null for <see cref="Harnesses.HarnessRun.Config"/>.</summary>
    public string? File { get; init; }

    /// <summary>Whether a variable of it is set to a value, where the harness shows values; null where it does not. Nothing gives the value itself.</summary>
    public Func<string, string, bool>? HasValue { get; init; }

    /// <summary>What goes with it, where the read that found it gives that as well.</summary>
    public Held Held { get; init; } = Held.Nothing;

    /// <summary>Whether it has this command, these arguments in this order and variables of these names.</summary>
    /// <param name="command">The command.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="names">The variables' names.</param>
    /// <returns>Whether it has.</returns>
    public bool Reads(string? command, IEnumerable<string> arguments, IEnumerable<string> names) =>
        string.Equals(Command, command, StringComparison.Ordinal)
        && Arguments.SequenceEqual(arguments, StringComparer.Ordinal)
        && EnvironmentNames.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(names.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
}

/// <summary>What goes with the caller's own entry beside its command line.</summary>
/// <param name="ToolApproval">
/// How its tools are approved, in one word for every harness: <see cref="ApprovalWords.Approve"/>,
/// another word the harness has for it, <see cref="ApprovalWords.None"/> when nothing is set,
/// or null when that is not known or the harness has no such thing.
/// </param>
/// <param name="Settings">Its time limits, or null when they were not read or RegisterAI sets none in the harness.</param>
internal sealed record Held(string? ToolApproval, EntrySettings? Settings = null)
{
    /// <summary>Nothing that is known.</summary>
    public static Held Nothing { get; } = new(ToolApproval: null);

    /// <summary>Why it is not all known, as a sentence, or null. It is a status's error.</summary>
    public string? Problem { get; init; }

    /// <summary>What a status says of it.</summary>
    public IReadOnlyList<AdviceItem> Advice { get; init; } = [];
}

/// <summary>An entry's time limits, in seconds, each null when it is not set.</summary>
/// <param name="StartupTimeout">How long the harness waits for the server to start.</param>
/// <param name="ToolTimeout">How long the harness waits for one call of a tool.</param>
/// <param name="Error">Why they could not be read, or null; both are then null and mean not known.</param>
internal sealed record EntrySettings(double? StartupTimeout, double? ToolTimeout, string? Error = null)
{
    /// <summary>One limit.</summary>
    /// <param name="limit">Which.</param>
    public double? this[Setting limit] => limit is Setting.StartupTimeout ? StartupTimeout : ToolTimeout;
}

/// <summary>What reading a harness's configuration found.</summary>
/// <param name="Entry">The entry under the name, or null when there is none.</param>
/// <param name="Unreadable">Why the configuration could not be read, when it could not.</param>
/// <param name="IsUnknown">Whether it takes the harness's program, which was not found.</param>
internal sealed record Reading(Entry? Entry, string? Unreadable, bool IsUnknown = false)
{
    /// <summary>Nothing under the name.</summary>
    public static Reading Nothing { get; } = new(null, null);

    /// <summary>The program that answers was not found.</summary>
    public static Reading Unknown { get; } = new(null, null, IsUnknown: true);
}

/// <summary>Reads an entry in the JSON most harnesses keep one in, and never writes.</summary>
/// <remarks>
/// A configuration that cannot be read is never reported as holding nothing. The two
/// are different answers and only one of them permits writing: a reader that turned
/// a locked or half-written file into "nothing registered" would let register write
/// over whatever is really there.
/// </remarks>
internal static class Entries
{
    // Strict, as Terminal.Utf8 is, and with the byte order mark as its preamble. A reader
    // skips a mark its encoding names and keeps that encoding; a mark it finds by itself
    // makes it decode with the lenient Encoding.UTF8, which puts U+FFFD where a byte is
    // not UTF-8.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    /// <summary>Reads the entry of a name from a harness's JSON file.</summary>
    /// <param name="file">The file.</param>
    /// <param name="member">The member at its top that holds the entries by name.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>What the file holds.</returns>
    public static Reading FromJsonFile(string file, string member, string name)
    {
        string text;

        try
        {
            // The harness may hold the file open; sharing read, write and delete
            // keeps this reader from failing because a session is running.
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, StrictUtf8, detectEncodingFromByteOrderMarks: true);

            text = reader.ReadToEnd();
        }
        catch (Exception failure) when (failure is FileNotFoundException or DirectoryNotFoundException)
        {
            return Reading.Nothing;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new Reading(null, $"'{file}' could not be read ({failure.Message}), so what is registered there is not known.");
        }
        catch (DecoderFallbackException)
        {
            return new Reading(null, $"'{file}' is not UTF-8, so what is registered there is not known.");
        }

        // A file that exists and is empty is what a write cut short leaves. The harness
        // never writes one, so it is not taken to mean that nothing is registered.
        if (text.Trim().Length is 0)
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
            // An escaped half of a surrogate pair is JSON, and no text can be made of it.
            return new Reading(null, $"'{file}' is not readable JSON ({Json.Why(failure)}), so what is registered there is not known.");
        }
    }

    /// <summary>
    /// An entry with its <c>command</c>, <c>args</c> and <c>env</c>. One with a <c>url</c>, or
    /// with a <c>type</c> other than stdio, is not a local command, whatever its name.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The entry.</returns>
    public static Entry FromJson(JsonElement entry)
    {
        if (entry.ValueKind is not JsonValueKind.Object)
        {
            return new Entry(null, [], [], IsStdio: false);
        }

        var stdio = (!entry.TryGetProperty("type", out var type) || type.ValueKind is not JsonValueKind.String || type.GetString() is "stdio")
            && !entry.TryGetProperty("url", out _);

        var variables = entry.TryGetProperty("env", out var env) && env.ValueKind is JsonValueKind.Object
            ? env.EnumerateObject().Select(variable => (variable.Name, Value: Plain(variable.Value))).ToList()
            : [];

        return new Entry(Text(entry, "command"), Strings(entry, "args"), variables.ConvertAll(variable => variable.Name), stdio)
        {
            HasValue = (name, value) => variables.Exists(variable => variable.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && variable.Value == value),
        };
    }

    /// <summary>A JSON file, read while the program it belongs to may hold it open.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The document.</returns>
    public static JsonDocument Open(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        return JsonDocument.Parse(stream);
    }

    /// <summary>A member's text, or null when it is not there or is no text.</summary>
    /// <param name="owner">The object.</param>
    /// <param name="property">The member.</param>
    /// <returns>The text.</returns>
    public static string? Text(JsonElement owner, string property) =>
        owner.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;

    /// <summary>A variable's value as text, or null when no text can be made of it: it is compared and never given, so that leaves the entry read.</summary>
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
