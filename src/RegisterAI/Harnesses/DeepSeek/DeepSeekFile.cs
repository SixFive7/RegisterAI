// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>
/// Edits cordis.patch.yml: a YAML list in which the caller's row is one line of JSON. The rest of the text stays as it is.
/// When no row is left the file becomes [], because the harness does not start with an empty one.
/// </summary>
internal static partial class DeepSeekFile
{
    public const string FileName = "cordis.patch.yml";

    private const string Kind = "@deepseek-ai/dsh-mcp-client";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The harness's home folder. It reads a ~ at the start of DSH_HOME as the profile folder.</summary>
    public static string Home(string? moved, string profile) =>
        string.IsNullOrWhiteSpace(moved) ? Path.Combine(profile, ".dsh") : Path.GetFullPath(moved is "~" or ['~', '/' or '\\', ..] ? profile + moved[1..] : moved, profile);

    public static string Id(string name) => "mcp-server-" + name;

    /// <summary>The key of a time limit, which is in milliseconds.</summary>
    public static string Key(Setting limit) => limit is Setting.StartupTimeout ? "startupTimeoutMs" : "toolCallTimeoutMs";

    /// <summary>
    /// The file with one row changed. The change gets the caller's row, or null when there is none, and returns the new row,
    /// or null to remove it.
    /// </summary>
    public static Planned Edit(byte[]? bytes, string name, Func<JsonObject?, JsonObject?> change)
    {
        string text;

        try
        {
            text = Utf8.GetString(bytes ?? []);
        }
        catch (DecoderFallbackException)
        {
            return Planned.Refused("it is not UTF-8");
        }

        // Each line keeps its own carriage return.
        var lines = text.Split('\n').ToList();
        var end = lines[0].EndsWith('\r') ? "\r" : string.Empty;
        var first = lines.FindIndex(IsContent);
        var empty = first >= 0 && lines[first].TrimEnd() is "[]" && lines.FindLastIndex(IsContent) == first;
        var dash = first < 0 || empty ? string.Empty : Dash().Match(lines[first]) is { Success: true } found ? found.Groups[1].Value : null;

        if (dash is null)
        {
            return Planned.Refused("it does not begin with a list of one row below the other, to which RegisterAI can add a line");
        }

        // The place of the last of the caller's rows, once the ones before it are gone.
        var own = Enumerable.Range(0, lines.Count).Select(start => (Start: start, Found: Own(lines, start, dash, name))).Where(each => each.Found.Row is not null).ToList();
        var at = own.Count is 0 ? -1 : own[^1].Start - own.SkipLast(1).Sum(each => each.Found.Lines);
        var row = change(own.LastOrDefault().Found.Row);

        if (row is null && at < 0)
        {
            return Planned.Refused("RegisterAI's own line for this server is not in it, so the entry has to be changed or taken out by hand");
        }

        if (row is not null && lines[^1].Length > 0)
        {
            lines[^1] += end;
            lines.Add(string.Empty);
        }

        own.Reverse();
        own.ForEach(each => lines.RemoveRange(each.Start, each.Found.Lines));

        if (empty)
        {
            lines.RemoveAt(at = first);
        }

        if (row is not null || !lines.Exists(IsContent))
        {
            lines.Insert(at < 0 ? lines.Count - 1 : at, (row is null ? "[]" : dash + "- " + row.ToJsonString(Plain)) + end);
        }

        var made = Utf8.GetBytes(string.Join('\n', lines));

        return made.AsSpan().SequenceEqual(bytes) ? Planned.Unchanged : new Planned(made, null);
    }

    /// <summary>The row for a request. The caller's present row is kept but for what the request says, and a new one gets the switch and the time limits of the entry it covers.</summary>
    public static JsonObject Row(Request request, JsonObject? own, Entry? covered = null)
    {
        var row = own ?? new JsonObject
        {
            ["insert"] = new JsonArray(new JsonObject { ["id"] = Id(request.Name), ["name"] = Kind, ["config"] = new JsonObject { ["serverName"] = request.Name, ["transport"] = "stdio" } }),
        };
        var config = Config(row);

        if (own is null && covered is not null)
        {
            if (covered.Enabled is false)
            {
                row["insert"]![0]!["disabled"] = true;
            }

            foreach (var limit in Enum.GetValues<Setting>().Where(limit => covered.Held.Settings?[limit] is not null))
            {
                config[Key(limit)] = covered.Held.Settings![limit] * 1000;
            }
        }

        config["command"] = request.Command;
        config["args"] = new JsonArray([.. request.Arguments.Select(argument => (JsonNode)argument)]);
        config["env"] = new JsonObject(request.Environment.Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)pair.Value)));

        return Limit(row, request);
    }

    public static JsonObject Limit(JsonObject row, Request request)
    {
        foreach (var (limit, seconds) in request.Settings)
        {
            if (seconds is { } given)
            {
                Config(row)[Key(limit)] = given * 1000;
            }
            else
            {
                _ = Config(row).Remove(Key(limit));
            }
        }

        return row;
    }

    private static JsonObject Config(JsonObject row) => row["insert"]![0]!["config"]!.AsObject();

    /// <summary>
    /// The caller's row at this line and the number of its lines, or nothing. The harness's own settings editor can break
    /// the JSON over more lines. It counts only when it holds this one server and can be written back without loss.
    /// </summary>
    private static (JsonObject? Row, int Lines) Own(List<string> lines, int start, string dash, string name)
    {
        var text = lines[start].StartsWith(dash + "- {", StringComparison.Ordinal) ? lines[start][(dash.Length + 2)..].TrimEnd('\r') : string.Empty;

        for (var next = start + 1; text.Length > 0; next++)
        {
            try
            {
                return JsonNode.Parse(text) is JsonObject { Count: 1 } row
                    && row["insert"] is JsonArray { Count: 1 } rows && rows[0] is JsonObject server && server["config"] is JsonObject config
                    && Is(server["id"], Id(name)) && Is(server["name"], Kind) && Is(config["serverName"], name) && row.ToJsonString(Plain) is not null ? (row, next - start) : default;
            }
            catch (Exception failure) when (failure is JsonException or ArgumentException or InvalidOperationException)
            {
                // The row goes on on the next line, or is no JSON that can be kept.
                var more = next == lines.Count ? null : lines[next].Trim(' ', '\r');

                if (more is null || (more.Length > 0 && !lines[next].StartsWith(dash + " ", StringComparison.Ordinal)))
                {
                    break;
                }

                // As YAML folds a quoted text: a backslash at the end joins two lines, an empty line is a line
                // feed, and an escaped space at the start of a line is a space.
                text = more.Length is 0 ? text + "\\n"
                    : ((text.Length - text.TrimEnd('\\').Length) % 2 is 1 ? text[..^1] : lines[next - 1].Trim(' ', '\r').Length is 0 ? text : text + " ")
                        + Escape().Replace(lines[next].Trim('\r').TrimStart(' '), found => found.Value is @"\ " ? " " : found.Value);
            }
        }

        return default;
    }

    private static bool Is(JsonNode? node, string text) => node is JsonValue value && value.TryGetValue(out string? held) && held == text;

    private static bool IsContent(string line) => line.Trim() is { Length: > 0 } text && text[0] is not '#' && text is not "---";

    [GeneratedRegex(@"\\.", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();

    [GeneratedRegex("^( *)-(?: |\r?$)", RegexOptions.CultureInvariant)]
    private static partial Regex Dash();
}
