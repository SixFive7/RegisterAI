// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RegisterAI.FakeClient;

/// <summary>
/// The Codex model's servers in a config.toml, written the way codex-cli 0.179.0-alpha.5.1
/// writes them, measured 2026-12-21 in scratch homes: each server a table
/// <c>[mcp_servers.&lt;name&gt;]</c> with its keys, and a table of its own for each key whose
/// value is a table, such as <c>env</c>, right after it; a blank line between tables; and
/// every other line of the file as it was. A server written again keeps the place of its
/// first table, a new one goes to the end of the file, and one removed takes its tables
/// with it. A table holding nothing but tables is left implicit, as Codex leaves it.
/// </summary>
/// <remarks>
/// A server's tables are read wherever they stand, so a server whose tables another table
/// stands between reads whole, as it does in Codex. Only values on one line are read:
/// strings, numbers, booleans, arrays and inline tables; a multi-line value in a server's
/// table is refused the way a parse error is.
/// </remarks>
internal static class CodexToml
{
    /// <summary>The servers a file holds, each as a table of its keys.</summary>
    /// <param name="text">The file.</param>
    /// <returns>The servers by name, in the order their first tables stand.</returns>
    /// <exception cref="FormatException">A server's table holds a line this model does not read.</exception>
    public static JsonObject Servers(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var servers = new JsonObject();
        var lines = Lines(text);

        foreach (var section in Sections(lines))
        {
            if (Server(section) is not { } name)
            {
                continue;
            }

            if (servers[name] is not JsonObject table)
            {
                table = [];
                servers[name] = table;
            }

            foreach (var part in section.Key![2..])
            {
                table = Child(table, part);
            }

            for (var index = section.Start + 1; index < section.End; index++)
            {
                var line = lines[index].TrimEnd('\r', '\n');
                var position = Skip(line, 0);

                if (position == line.Length || line[position] is '#')
                {
                    continue;
                }

                var key = new List<string>();

                if (!Key(line, ref position, key) || position >= line.Length || line[position] is not '=')
                {
                    throw new FormatException($"TOML parse error at line {index + 1}: expected a key and '='");
                }

                position = Skip(line, position + 1);
                var value = Value(line, ref position, index + 1);

                position = Skip(line, position);

                if (position < line.Length && line[position] is not '#')
                {
                    throw new FormatException($"TOML parse error at line {index + 1}: expected the end of the line");
                }

                var owner = table;

                foreach (var part in key[..^1])
                {
                    owner = Child(owner, part);
                }

                owner[key[^1]] = value;
            }
        }

        return servers;
    }

    /// <summary>The file with the servers written into it.</summary>
    /// <param name="text">The file as it is.</param>
    /// <param name="servers">The servers it is to hold.</param>
    /// <returns>The file.</returns>
    public static string WithServers(string text, JsonObject servers)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(servers);

        var lines = Lines(text);
        var chunks = new List<(string Text, bool Rendered)>();
        var written = new HashSet<string>(StringComparer.Ordinal);
        var sections = Sections(lines);

        foreach (var section in sections)
        {
            if (Server(section) is { } name)
            {
                if (servers[name] is JsonObject table && written.Add(name))
                {
                    chunks.Add((Render(name, table), true));
                }

                continue;
            }

            chunks.Add((string.Concat(lines.Skip(section.Start).Take(section.End - section.Start)), false));
        }

        foreach (var (name, value) in servers)
        {
            if (value is JsonObject table && written.Add(name))
            {
                chunks.Add((Render(name, table), true));
            }
        }

        var file = new StringBuilder();
        var after = false;

        foreach (var (chunk, rendered) in chunks)
        {
            // A table written here stands between blank lines, as Codex writes it.
            if (file.Length > 0 && (rendered || after))
            {
                if (file[^1] is not '\n')
                {
                    _ = file.Append('\n');
                }

                if (file.Length < 2 || file[^2] is not '\n')
                {
                    _ = file.Append('\n');
                }
            }

            _ = file.Append(chunk);
            after = rendered;
        }

        return file.ToString();
    }

    /// <summary>The name of the server a table belongs to, or null.</summary>
    private static string? Server(Section section) =>
        section is { Array: false, Key: ["mcp_servers", var name, ..] } ? name : null;

    /// <summary>A server's tables as text, the server's own first.</summary>
    private static string Render(string name, JsonObject table)
    {
        var text = new StringBuilder();

        Render(text, ["mcp_servers", name], table, top: true);
        return text.ToString();
    }

    private static void Render(StringBuilder text, List<string> path, JsonObject table, bool top)
    {
        var values = table.Where(pair => pair.Value is not null and not JsonObject).ToList();
        var tables = table.Where(pair => pair.Value is JsonObject).ToList();

        if (top || values.Count > 0 || tables.Count is 0)
        {
            if (text.Length > 0)
            {
                _ = text.Append('\n');
            }

            _ = text.Append('[').Append(string.Join('.', path.Select(KeyText))).Append("]\n");

            foreach (var (key, value) in values)
            {
                _ = text.Append(KeyText(key)).Append(" = ").Append(ValueText(value!)).Append('\n');
            }
        }

        foreach (var (key, value) in tables)
        {
            Render(text, [.. path, key], (JsonObject)value!, top: false);
        }
    }

    private static string KeyText(string key) =>
        key.Length > 0 && key.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-') ? key : Basic(key);

    private static string ValueText(JsonNode value) => value switch
    {
        JsonArray array => "[" + string.Join(", ", array.Select(item => item is null ? "\"\"" : ValueText(item))) + "]",
        JsonObject inline => "{ " + string.Join(", ", inline.Where(pair => pair.Value is not null).Select(pair => KeyText(pair.Key) + " = " + ValueText(pair.Value!))) + " }",
        _ => value.GetValueKind() switch
        {
            JsonValueKind.String => StringText(value.GetValue<string>()),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => value.ToJsonString(),
        },
    };

    /// <summary>A string as Codex writes it: literal when it holds a backslash and nothing a literal string cannot hold, else basic.</summary>
    private static string StringText(string value) =>
        value.Contains('\\', StringComparison.Ordinal) && !value.Contains('\'', StringComparison.Ordinal) && !value.Any(char.IsControl)
            ? "'" + value + "'"
            : Basic(value);

    private static string Basic(string value)
    {
        var text = new StringBuilder("\"");

        foreach (var letter in value)
        {
            _ = letter switch
            {
                '"' => text.Append("\\\""),
                '\\' => text.Append("\\\\"),
                '\n' => text.Append("\\n"),
                '\t' => text.Append("\\t"),
                '\r' => text.Append("\\r"),
                _ when char.IsControl(letter) => text.Append(CultureInfo.InvariantCulture, $"\\u{(int)letter:X4}"),
                _ => text.Append(letter),
            };
        }

        return text.Append('"').ToString();
    }

    private static JsonObject Child(JsonObject table, string key)
    {
        if (table[key] is JsonObject child)
        {
            return child;
        }

        child = [];
        table[key] = child;
        return child;
    }

    /// <summary>The file's lines, each with its line end.</summary>
    private static List<string> Lines(string text)
    {
        var lines = new List<string>();
        var start = 0;

        while (start < text.Length)
        {
            var end = text.IndexOf('\n', start);
            var next = end < 0 ? text.Length : end + 1;

            lines.Add(text[start..next]);
            start = next;
        }

        return lines;
    }

    /// <summary>The file cut at each table header: what stands before the first, then each table with the lines below it.</summary>
    private static List<Section> Sections(List<string> lines)
    {
        var sections = new List<Section>();
        var start = 0;
        List<string>? key = null;
        var array = false;

        for (var index = 0; index < lines.Count; index++)
        {
            if (Header(lines[index], out var found, out var isArray))
            {
                if (index > start || key is not null)
                {
                    sections.Add(new Section(start, index, key, array));
                }

                start = index;
                key = found;
                array = isArray;
            }
        }

        if (lines.Count > start || key is not null)
        {
            sections.Add(new Section(start, lines.Count, key, array));
        }

        return sections;
    }

    private static bool Header(string line, out List<string> key, out bool array)
    {
        key = [];
        array = false;

        var text = line.TrimEnd('\r', '\n');
        var position = Skip(text, 0);

        if (position >= text.Length || text[position] is not '[')
        {
            return false;
        }

        array = position + 1 < text.Length && text[position + 1] is '[';
        position = Skip(text, position + (array ? 2 : 1));

        if (!Key(text, ref position, key))
        {
            return false;
        }

        foreach (var close in array ? "]]" : "]")
        {
            if (position >= text.Length || text[position] != close)
            {
                return false;
            }

            position++;
        }

        position = Skip(text, position);

        return position == text.Length || text[position] is '#';
    }

    /// <summary>Reads a key, dotted or not, and the blanks after it.</summary>
    private static bool Key(string text, ref int position, List<string> parts)
    {
        while (true)
        {
            position = Skip(text, position);

            if (position >= text.Length)
            {
                return false;
            }

            string part;

            if (text[position] is '"' or '\'')
            {
                if (Quoted(text, ref position) is not { } quoted)
                {
                    return false;
                }

                part = quoted;
            }
            else
            {
                var start = position;

                while (position < text.Length && (char.IsAsciiLetterOrDigit(text[position]) || text[position] is '_' or '-'))
                {
                    position++;
                }

                if (position == start)
                {
                    return false;
                }

                part = text[start..position];
            }

            parts.Add(part);
            position = Skip(text, position);

            if (position < text.Length && text[position] is '.')
            {
                position++;
                continue;
            }

            return true;
        }
    }

    private static JsonNode Value(string text, ref int position, int line)
    {
        if (position >= text.Length)
        {
            throw new FormatException($"TOML parse error at line {line}: expected a value");
        }

        if (text.AsSpan(position).StartsWith("\"\"\"") || text.AsSpan(position).StartsWith("'''"))
        {
            throw new FormatException($"TOML parse error at line {line}: a multi-line string is not modelled");
        }

        switch (text[position])
        {
            case '"' or '\'':
                return Quoted(text, ref position) is { } quoted ? JsonValue.Create(quoted) : throw new FormatException($"TOML parse error at line {line}: an unterminated string");

            case '[':
            {
                var array = new JsonArray();

                position = Skip(text, position + 1);

                while (position < text.Length && text[position] is not ']')
                {
                    array.Add(Value(text, ref position, line));
                    position = Skip(text, position);

                    if (position < text.Length && text[position] is ',')
                    {
                        position = Skip(text, position + 1);
                    }
                }

                if (position >= text.Length)
                {
                    throw new FormatException($"TOML parse error at line {line}: an unterminated array");
                }

                position++;
                return array;
            }

            case '{':
            {
                var table = new JsonObject();

                position = Skip(text, position + 1);

                while (position < text.Length && text[position] is not '}')
                {
                    var key = new List<string>();

                    if (!Key(text, ref position, key) || position >= text.Length || text[position] is not '=')
                    {
                        throw new FormatException($"TOML parse error at line {line}: expected a key in an inline table");
                    }

                    position = Skip(text, position + 1);

                    var owner = table;

                    foreach (var part in key[..^1])
                    {
                        owner = Child(owner, part);
                    }

                    owner[key[^1]] = Value(text, ref position, line);
                    position = Skip(text, position);

                    if (position < text.Length && text[position] is ',')
                    {
                        position = Skip(text, position + 1);
                    }
                }

                if (position >= text.Length)
                {
                    throw new FormatException($"TOML parse error at line {line}: an unterminated inline table");
                }

                position++;
                return table;
            }
        }

        var start = position;

        while (position < text.Length && text[position] is not (',' or ']' or '}' or ' ' or '\t' or '#'))
        {
            position++;
        }

        var word = text[start..position];

        return word switch
        {
            "true" => JsonValue.Create(true),
            "false" => JsonValue.Create(false),
            _ when Number(word) is { } number => JsonNode.Parse(number)!,
            _ => throw new FormatException($"TOML parse error at line {line}: '{word}' is not a value"),
        };
    }

    /// <summary>A basic or literal string on one line, or null when it does not end there.</summary>
    private static string? Quoted(string text, ref int position)
    {
        var quote = text[position];
        var value = new StringBuilder();

        position++;

        while (position < text.Length)
        {
            var letter = text[position++];

            if (letter == quote)
            {
                return value.ToString();
            }

            if (quote is '\'' || letter is not '\\')
            {
                _ = value.Append(letter);
                continue;
            }

            if (position >= text.Length)
            {
                return null;
            }

            var escape = text[position++];
            var simple = escape switch
            {
                'b' => "\b",
                't' => "\t",
                'n' => "\n",
                'f' => "\f",
                'r' => "\r",
                'e' => "\u001B",
                '"' => "\"",
                '\\' => "\\",
                _ => null,
            };

            if (simple is not null)
            {
                _ = value.Append(simple);
                continue;
            }

            var digits = escape switch
            {
                'u' => 4,
                'U' => 8,
                _ => 0,
            };

            if (digits is 0 || position + digits > text.Length || !int.TryParse(text.AsSpan(position, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
            {
                return null;
            }

            _ = value.Append(char.ConvertFromUtf32(code));
            position += digits;
        }

        return null;
    }

    /// <summary>A decimal integer or float as JSON, or null for anything else.</summary>
    private static string? Number(string word)
    {
        var plain = word.Replace("_", string.Empty, StringComparison.Ordinal).TrimStart('+');
        var position = plain.StartsWith('-') ? 1 : 0;
        var digits = position;

        while (position < plain.Length && char.IsAsciiDigit(plain[position]))
        {
            position++;
        }

        if (position == digits)
        {
            return null;
        }

        if (position < plain.Length && plain[position] is '.')
        {
            var fraction = ++position;

            while (position < plain.Length && char.IsAsciiDigit(plain[position]))
            {
                position++;
            }

            if (position == fraction)
            {
                return null;
            }
        }

        if (position < plain.Length && plain[position] is 'e' or 'E')
        {
            position++;

            if (position < plain.Length && plain[position] is '+' or '-')
            {
                position++;
            }

            var exponent = position;

            while (position < plain.Length && char.IsAsciiDigit(plain[position]))
            {
                position++;
            }

            if (position == exponent)
            {
                return null;
            }
        }

        return position == plain.Length ? plain : null;
    }

    private static int Skip(string text, int position)
    {
        while (position < text.Length && text[position] is ' ' or '\t')
        {
            position++;
        }

        return position;
    }

    /// <summary>A part of the file: lines <paramref name="Start"/> up to <paramref name="End"/>, under a table header or before the first.</summary>
    private sealed record Section(int Start, int End, List<string>? Key, bool Array);
}
