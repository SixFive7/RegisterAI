// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>
/// RegisterAI's line in <c>cordis.patch.yml</c>, the person's own file of DeepSeek Harness: one
/// row of a YAML list, written as JSON, which YAML reads too. Every other byte stays. A file
/// without a row stops the harness at its start in every profile, so the last row that goes
/// leaves <c>[]</c> behind, the empty list the harness itself writes.
/// </summary>
/// <remarks>
/// The harness's own settings editor writes the whole file again and breaks a long line over the
/// lines below it, each indented by more than the list. That is still RegisterAI's line, and a
/// change of it makes it one line again. Seen at 0.3.0-rc.4 on 2026-12-26.
/// </remarks>
internal static partial class DeepSeekFile
{
    /// <summary>The file's name, in the home folder and in the folder of a profile.</summary>
    public const string FileName = "cordis.patch.yml";

    private const string Kind = "@deepseek-ai/dsh-mcp-client";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The harness's home folder as the harness finds it, from what <c>DSH_HOME</c> holds and the profile folder.</summary>
    public static string Home(string? moved, string profile) =>
        string.IsNullOrWhiteSpace(moved) ? Path.Combine(profile, ".dsh") : Path.GetFullPath(moved is "~" or ['~', '/' or '\\', ..] ? profile + moved[1..] : moved, profile);

    /// <summary>The id of RegisterAI's row, which the harness's own pages give a server of that name too.</summary>
    public static string Id(string name) => "mcp-server-" + name;

    /// <summary>The key of a time limit, which is in milliseconds.</summary>
    public static string Key(Setting limit) => limit is Setting.StartupTimeout ? "startupTimeoutMs" : "toolCallTimeoutMs";

    /// <summary>
    /// The file with RegisterAI's line for a server changed. What <paramref name="change"/> makes of
    /// its row, or of null where there is none, takes the line's place or goes at the end, and with
    /// null the line goes.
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

        // Split at the line feed alone, so a carriage return stays with its line.
        var lines = text.Split('\n').ToList();
        var end = lines[0].EndsWith('\r') ? "\r" : string.Empty;
        var first = lines.FindIndex(IsContent);
        var empty = first >= 0 && lines[first].TrimEnd() is "[]" && lines.FindLastIndex(IsContent) == first;
        var dash = first < 0 || empty ? string.Empty : Dash().Match(lines[first]) is { Success: true } found ? found.Groups[1].Value : null;

        if (dash is null)
        {
            return Planned.Refused("it does not begin with a list of one row below the other, to which RegisterAI can add a line");
        }

        // Of two with one id the harness takes the last, so that is the one a change is made of.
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

    /// <summary>The row of the entry asked for, made of the one there is when what was added to that stays.</summary>
    public static JsonObject Row(Request request, JsonObject? own)
    {
        var row = own ?? new JsonObject
        {
            ["insert"] = new JsonArray(new JsonObject { ["id"] = Id(request.Name), ["name"] = Kind, ["config"] = new JsonObject { ["serverName"] = request.Name, ["transport"] = "stdio" } }),
        };
        var config = Config(row);

        config["command"] = request.Command;
        config["args"] = new JsonArray([.. request.Arguments.Select(argument => (JsonNode)argument)]);
        config["env"] = new JsonObject(request.Environment.Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)pair.Value)));

        return Limit(row, request);
    }

    /// <summary>A row with the time limits asked for; one that is not named stays.</summary>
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

    /// <summary>A row with its server switched off.</summary>
    public static JsonObject Off(JsonObject row)
    {
        row["insert"]![0]!["disabled"] = true;

        return row;
    }

    private static JsonObject Config(JsonObject row) => row["insert"]![0]!["config"]!.AsObject();

    /// <summary>RegisterAI's row that begins on a line, and how many lines it is on; or null: indented as the list is, JSON to its end, and holding this one server under RegisterAI's id.</summary>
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
                // Not JSON, a key that is there twice, or half a character, of which no text can be made.
                var more = next == lines.Count ? null : lines[next].Trim(' ', '\r');

                if (more is null || (more.Length > 0 && !lines[next].StartsWith(dash + " ", StringComparison.Ordinal)))
                {
                    break;
                }

                // It may go on below, where an odd number of backslashes at a line's end joins the next to it,
                // an empty line is a line feed, and a blank beside one of those has a backslash.
                text = more.Length is 0 ? text + "\\n"
                    : ((text.Length - text.TrimEnd('\\').Length) % 2 is 1 ? text[..^1] : lines[next - 1].Trim(' ', '\r').Length is 0 ? text : text + " ")
                        + Escape().Replace(lines[next].Trim('\r').TrimStart(' '), found => found.Value is @"\ " ? " " : found.Value);
            }
        }

        return default;
    }

    private static bool Is(JsonNode? node, string text) => node is JsonValue value && value.TryGetValue(out string? held) && held == text;

    /// <summary>Whether a line holds more than blanks, a comment or the mark a document begins with.</summary>
    private static bool IsContent(string line) => line.Trim() is { Length: > 0 } text && text[0] is not '#' && text is not "---";

    [GeneratedRegex(@"\\.", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();

    [GeneratedRegex("^( *)-(?: |\r?$)", RegexOptions.CultureInvariant)]
    private static partial Regex Dash();
}
