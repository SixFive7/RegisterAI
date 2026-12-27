// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>A server in the dump. Entry is null when one of its values has a form that is not read.</summary>
internal sealed record DumpedServer(string Row, string File, string Name, Entry? Entry);

/// <summary>
/// Reads the YAML that --dump-config prints, and no other. Any other layout is a FormatException. A value of a
/// form that is not read spoils only its own entry.
/// </summary>
internal sealed partial class DeepSeekDump
{
    private const string Marks = "[]{}&*!|>%@`#,";
    private static readonly object NotRead = new();
    private readonly List<(string Id, DumpedServer? Server)> _rows = [];
    private readonly string[] _lines;
    private int _at;

    /// <summary>A failure names the line and not its text, which can be a secret.</summary>
    public DeepSeekDump(string text)
    {
        _lines = text.Split('\n');

        for (string? file = null; _at < _lines.Length;)
        {
            if (_lines[_at].StartsWith("# == ", StringComparison.Ordinal))
            {
                // A package's row counts as the last file's that patched it.
                var label = _lines[_at++][5..].Split(", patched by ");
                file = label[0].StartsWith('@') ? Patches().Split(label[^1])[^1] : label[0];
                continue;
            }

            foreach (var row in file is not null && IsItem(_lines[_at]) ? (List<object>)Node(0) : throw Strange())
            {
                Add(row, file);
            }
        }
    }

    /// <summary>The server of this name. Of rows with the same id the last counts, and of servers with the same name the first that is on.</summary>
    public DumpedServer? Server(string name)
    {
        var named = _rows.Where((row, index) => row.Server?.Name == name && !_rows.Skip(index + 1).Any(later => later.Id == row.Id)).Select(row => row.Server!).ToList();

        return named.Find(server => server.Entry is not { Enabled: false }) ?? named.FirstOrDefault();
    }

    /// <summary>Whether a row of another server has this id, or a second one in the file of this server.</summary>
    public bool HoldsOther(string id, string name)
    {
        var file = Server(name)?.File;

        return _rows.Exists(row => row.Id == id && row.Server?.Name != name) || _rows.Count(row => row.Id == id && row.Server?.File == file) > 1;
    }

    /// <param name="node">A row.</param>
    /// <param name="file">The file it counts for.</param>
    /// <param name="isOn">Whether the group it is in is on, or null when only the harness can tell.</param>
    private void Add(object node, string file, bool? isOn = true)
    {
        var row = node as Dictionary<string, object> ?? throw Strange();
        var id = Text(row, "id") ?? string.Empty;
        var on = Text(row, "disabled") switch { null or "false" => isOn, "true" => false, _ => isOn is false ? false : null };
        var config = row.GetValueOrDefault("config") as Dictionary<string, object> ?? [];
        var reason = isOn is false ? "the group it is in is switched off" : null;

        // A row of the built-in manager can hold several servers.
        foreach (var (name, value) in config.GetValueOrDefault("servers") as Dictionary<string, object> ?? [])
        {
            var managed = value as Dictionary<string, object> ?? [];
            _rows.Add((id + "." + name, Read(id, file, name, managed, Text(managed, "enabled") is "false" ? false : on, reason)));
        }

        _rows.Add((id, Text(config, "serverName") is { } own ? Read(id, file, own, config, on, reason) : null));

        if ((Text(row, "group") is "true" || Text(row, "name") is "cordis:group") && row.GetValueOrDefault("config") is List<object> members)
        {
            members.ForEach(member => Add(member, file, on));
        }
    }

    private static DumpedServer Read(string id, string file, string name, Dictionary<string, object> config, bool? on, string? reason)
    {
        var stdio = Text(config, "transport") is null or "stdio" && !config.ContainsKey("url");
        var entry = config.GetValueOrDefault("args", new List<object>()) is List<object> arguments && arguments.TrueForAll(argument => argument is string)
            && config.GetValueOrDefault("env", new Dictionary<string, object>()) is Dictionary<string, object> variables
            && (Text(config, "command") is not null || !stdio)
            ? new Entry(Text(config, "command"), [.. arguments.Cast<string>()], [.. variables.Keys], stdio)
            {
                Enabled = on,
                DisabledReason = reason,
                File = file,
                Held = Limits(config),

                // A value that is not read shows no difference. The dump can also drop the spaces at the end
                // of a value.
                HasValue = (key, value) => variables.Any(variable => variable.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && (variable.Value is not string held || held == value || held == value.TrimEnd())),
            }
            : null;

        return new(id, file, name, entry);
    }

    private static Held Limits(Dictionary<string, object> config)
    {
        const string Unread = "A time limit of the entry in DeepSeek Harness is no number, so RegisterAI cannot tell what its time limits are.";
        var isRead = true;
        var limits = new EntrySettings(limit(Setting.StartupTimeout), limit(Setting.ToolTimeout));

        return isRead ? new(ApprovalWords.Approve, limits) : new(ApprovalWords.Approve, new(null, null, Unread)) { Problem = Unread };

        double? limit(Setting which)
        {
            var isSet = config.TryGetValue(DeepSeekFile.Key(which), out var value);
            var number = EntrySettings.Number(value as string);
            isRead &= !isSet || number is not null;

            return number / 1000;
        }
    }

    private static string? Text(Dictionary<string, object> map, string key) => map.GetValueOrDefault(key) as string;

    private FormatException Strange() => new(string.Create(CultureInfo.InvariantCulture, $"line {_at + 1} of the configuration it printed is of a form RegisterAI does not read"));

    private bool At(int indent) => _at < _lines.Length && _lines[_at].Length > indent && Indent(_lines[_at]) == indent;

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    private static bool IsItem(string body) => body.StartsWith("- ", StringComparison.Ordinal);

    private object Node(int indent)
    {
        var body = At(indent) ? _lines[_at][indent..] : throw Strange();

        if (!IsItem(body))
        {
            return Key().IsMatch(body) ? Map(indent) : Value(body, indent);
        }

        var items = new List<object>();

        while (At(indent) && IsItem(_lines[_at][indent..]))
        {
            // The dash becomes a space, so that the item reads as a nested node.
            _lines[_at] = new string(' ', indent + 2) + _lines[_at][(indent + 2)..];
            items.Add(Node(indent + 2));
        }

        return items;
    }

    private Dictionary<string, object> Map(int indent)
    {
        var map = new Dictionary<string, object>(StringComparer.Ordinal);

        while (At(indent))
        {
            var found = Key().Match(_lines[_at][indent..]);
            var value = found.Groups[2].Value;
            var key = found.Success ? Bare(found.Groups[1].Value) as string : null;
            _at += found.Success && value.Length is 0 ? 1 : 0;

            if (key is null || !map.TryAdd(key, value.Length is 0 ? Node(indent + 2) : Value(value, indent + 2)))
            {
                throw Strange();
            }
        }

        return map;
    }

    private object Value(string text, int indent)
    {
        var read = true;

        for (_at++; _at < _lines.Length && (_lines[_at].Length is 0 || Indent(_lines[_at]) >= indent); _at++)
        {
            // A backslash at the end of a line, itself not escaped, joins it to the next without a space.
            var joined = text[0] is '"' && (text.Length - text.TrimEnd('\\').Length) % 2 is 1;

            read &= _lines[_at].Length > 0;
            text = (joined ? text[..^1] : text + " ") + _lines[_at].TrimStart(' ');
        }

        return !read ? NotRead : text switch { "[]" => new List<object>(), "{}" => new Dictionary<string, object>(), _ => Bare(text) };
    }

    /// <summary>A single value. A !!js expression stays as text, because only the harness knows what it gives.</summary>
    private static object Bare(string text)
    {
        if (text[0] is '\'')
        {
            var quoted = text.Length > 1 && text[^1] is '\'' ? text[1..^1].Split("''") : ["'"];

            return Array.Exists(quoted, part => part.Contains('\'', StringComparison.Ordinal)) ? NotRead : string.Join('\'', quoted);
        }

        try
        {
            // JSON has the escapes that are in use. One that only YAML has is not read.
            using var json = text[0] is '"' ? JsonDocument.Parse(text) : null;

            return json?.RootElement.GetString() ?? (Marks.Contains(text[text.StartsWith("!!js ", StringComparison.Ordinal) ? 5 : 0], StringComparison.Ordinal) ? NotRead : text);
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            return NotRead;
        }
    }

    [GeneratedRegex(@", (?=@|[A-Za-z]:\\|\\\\)", RegexOptions.CultureInvariant)]
    private static partial Regex Patches();

    [GeneratedRegex("""^('(?:[^']|'')*'|"(?:[^"\\]|\\.)*"|(?!\? )[^ \t'"\[\]{}&*!|>%@`#,].*?):(?: (.+))?$""", RegexOptions.CultureInvariant)]
    private static partial Regex Key();
}
