// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>One server in what DeepSeek Harness composes: the id of its row, the file that row is from, its name, and its entry, or null when a value in it is of a form that is not read.</summary>
internal sealed record DumpedServer(string Row, string File, string Name, Entry? Entry);

/// <summary>
/// What <c>--dump-config</c> prints: the rows DeepSeek Harness composes from its own packages and
/// the person's files, as YAML, under a line <c># == &lt;file&gt;</c> for each file. There is no
/// other form of it. This reads the one style the harness prints in (yaml 2.9.1 at 80 columns,
/// seen 2026-12-25 at 0.3.0-rc.4 and rc.5) and no other YAML: a line that does not fit makes the
/// whole not known, a value that does not fit its own entry. What a variable is set to can be asked
/// about and not read.
/// </summary>
internal sealed partial class DeepSeekDump
{
    private const string Marks = "[]{}&*!|>%@`#,";
    private static readonly object NotRead = new();
    private readonly List<(string Id, DumpedServer? Server)> _rows = [];
    private readonly string[] _lines;
    private int _at;

    /// <summary>Reads a dump, or throws a <see cref="FormatException"/> whose message names the line and holds none of its text.</summary>
    public DeepSeekDump(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _lines = text.Split('\n');

        for (string? file = null; _at < _lines.Length;)
        {
            if (_lines[_at].StartsWith("# == ", StringComparison.Ordinal))
            {
                // A row of a package is there under the package's name, and an entry in it is from the last file that changes it.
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

    /// <summary>The server the harness starts under a name, or null: a row replaces an earlier one with its id, and of two servers with one name the first that is on starts.</summary>
    public DumpedServer? Server(string name)
    {
        var named = _rows.Where((row, index) => row.Server?.Name == name && !_rows.Skip(index + 1).Any(later => later.Id == row.Id)).Select(row => row.Server!).ToList();

        return named.Find(server => server.Entry is not { Enabled: false }) ?? named.FirstOrDefault();
    }

    /// <summary>Whether a row with this id holds something else than the server of this name.</summary>
    public bool HoldsOther(string id, string name) => _rows.Exists(row => row.Id == id && row.Server?.Name != name);

    private void Add(object node, string file)
    {
        var row = node as Dictionary<string, object> ?? throw Strange();
        var id = Text(row, "id") ?? string.Empty;
        var on = Text(row, "disabled") switch { null or "false" => (bool?)true, "true" => false, _ => null };
        var config = row.GetValueOrDefault("config") as Dictionary<string, object> ?? [];

        // The servers in the list of the harness's own MCP manager, which are all in one row.
        foreach (var (name, value) in config.GetValueOrDefault("servers") as Dictionary<string, object> ?? [])
        {
            var managed = value as Dictionary<string, object> ?? [];
            _rows.Add((id + "." + name, Read(id, file, name, managed, Text(managed, "enabled") is "false" ? false : on)));
        }

        _rows.Add((id, Text(config, "serverName") is { } own ? Read(id, file, own, config, on) : null));

        if (Text(row, "group") is "true" && row.GetValueOrDefault("config") is List<object> members)
        {
            members.ForEach(member => Add(member, file));
        }
    }

    private static DumpedServer Read(string id, string file, string name, Dictionary<string, object> config, bool? on)
    {
        var stdio = Text(config, "transport") is null or "stdio" && !config.ContainsKey("url");
        var entry = config.GetValueOrDefault("args", new List<object>()) is List<object> arguments && arguments.TrueForAll(argument => argument is string)
            && config.GetValueOrDefault("env", new Dictionary<string, object>()) is Dictionary<string, object> variables
            && (Text(config, "command") is not null || !stdio)
            ? new Entry(Text(config, "command"), [.. arguments.Cast<string>()], [.. variables.Keys], stdio)
            {
                Enabled = on,
                File = file,
                Held = Limits(config),

                // A value of a form that is not read is not said to be another one.
                // The last one of a group of rows has lost a blank at its end when it is printed without quotes.
                HasValue = (key, value) => variables.Any(variable => variable.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && (variable.Value is not string held || held == value || held == value.TrimEnd())),
            }
            : null;

        return new(id, file, name, entry);
    }

    /// <summary>What goes with an entry: its two time limits, and the approval every server has.</summary>
    private static Held Limits(Dictionary<string, object> config)
    {
        double? limit(Setting which) => !config.TryGetValue(DeepSeekFile.Key(which), out var value) ? null
            : double.TryParse(value as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var milliseconds) ? milliseconds / 1000 : double.NaN;

        var (startup, tool) = (limit(Setting.StartupTimeout), limit(Setting.ToolTimeout));

        var problem = startup is double.NaN || tool is double.NaN ? "A time limit of the entry in DeepSeek Harness is no number, so RegisterAI cannot tell what its time limits are." : null;

        return new(ApprovalWords.Approve, problem is null ? new(startup, tool) : new(null, null, problem)) { Problem = problem };
    }

    private static string? Text(Dictionary<string, object> map, string key) => map.GetValueOrDefault(key) as string;

    private FormatException Strange() => new(string.Create(CultureInfo.InvariantCulture, $"line {_at + 1} of the configuration it printed is of a form RegisterAI does not read"));

    private bool At(int indent) => _at < _lines.Length && _lines[_at].Length > indent && Indent(_lines[_at]) == indent;

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    private static bool IsItem(string body) => body.StartsWith("- ", StringComparison.Ordinal);

    /// <summary>The list, map or value that begins on this line.</summary>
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
            // An item is what follows its dash, read as if the dash were a blank.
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

    /// <summary>A value that begins on this line and goes on over each line indented by at least as much.</summary>
    private object Value(string text, int indent)
    {
        var read = true;

        for (_at++; _at < _lines.Length && (_lines[_at].Length is 0 || Indent(_lines[_at]) >= indent); _at++)
        {
            // In double quotes an odd number of backslashes at a line's end joins the next to it.
            var joined = text[0] is '"' && (text.Length - text.TrimEnd('\\').Length) % 2 is 1;

            read &= _lines[_at].Length > 0;
            text = (joined ? text[..^1] : text + " ") + _lines[_at].TrimStart(' ');
        }

        return !read ? NotRead : text switch { "[]" => new List<object>(), "{}" => new Dictionary<string, object>(), _ => Bare(text) };
    }

    /// <summary>A key or value without its quotes. An expression, <c>!!js ...</c>, stays as it is printed, because only the harness knows what it gives.</summary>
    private static object Bare(string text)
    {
        if (text[0] is '\'')
        {
            var quoted = text.Length > 1 && text[^1] is '\'' ? text[1..^1].Split("''") : ["'"];

            return Array.Exists(quoted, part => part.Contains('\'', StringComparison.Ordinal)) ? NotRead : string.Join('\'', quoted);
        }

        try
        {
            // Only text with a control character has an escape that JSON does not know.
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
