// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RegisterAI.FakeHarness;

/// <summary>
/// DeepSeek Harness's --dump-config, as node.exe with the script of the npm package and as the program of the desktop app.
/// Of YAML it knows what RegisterAI meets in a patch file: rows written as JSON, on one line or more, and rows a person
/// wrote below "- insert:", which it prints as they are. Unlike the real one it breaks no long line. Below the harness's
/// own rows it printed the same bytes as 0.3.0-rc.4 did on 2026-12-25.
/// </summary>
internal static partial class DeepSeekModel
{
    /// <summary>Stands for the window that the real app opens when ELECTRON_RUN_AS_NODE is not 1.</summary>
    public const int WindowOpened = 98;

    public static ModelOutcome Run(bool app, IReadOnlyList<string> arguments, Func<string, string?> variable)
    {
        if (app && variable("ELECTRON_RUN_AS_NODE") is not "1")
        {
            return new ModelOutcome(WindowOpened, string.Empty, "The app opened its window.\n");
        }

        if (arguments.Skip(app ? 2 : 1).ToList() is not ["--profile", "web", .. var patches, "--dump-config"] || variable("DSH_HOME") is not { Length: > 0 } home)
        {
            return new ModelOutcome(1, string.Empty, "error: the model knows one call, with DSH_HOME set\n");
        }

        // The real one makes the files of its profile on the first call.
        var profile = Directory.CreateDirectory(Path.Combine(home, "profiles", "web")).FullName;
        File.WriteAllText(Path.Combine(profile, "cordis.patch.yml"), "[]\n");

        var printed = new StringBuilder("# == @deepseek-ai/dsh-base\n- id: hmr\n  name: '@deepseek-ai/dsh-hmr'\n  disabled: !!js \"!ctx.get('profileContext')\"\n  config:\n    root: []\n");

        foreach (var file in patches.Where((_, index) => index % 2 is 1))
        {
            var rows = new StringBuilder();

            if (Read(file, rows) is { } refusal)
            {
                return new ModelOutcome(1, string.Empty, string.Create(CultureInfo.InvariantCulture, $"file:///X:/dsh-app-boot/lib/index.js:5234\n\t\tthrow new Error(`${{binName}}`);\n\t\t      ^\n\nError: dsh: {string.Format(CultureInfo.InvariantCulture, refusal, file)}\n    at parsePatchList (file:///X:/dsh-app-boot/lib/index.js:5234:9)\n\nNode.js v26.12.1\n"));
            }

            _ = rows.Length > 0 ? printed.Append("# == ").Append(file).Append('\n').Append(rows) : printed;
        }

        return new ModelOutcome(0, printed.ToString(), string.Empty);
    }

    private static string? Read(string file, StringBuilder rows)
    {
        try
        {
            // Opened as Node.js opens a file, which another program may have open for writing.
            using var text = new StreamReader(File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

            return Compose(text.ReadToEnd().Split('\n'), rows);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return "failed to read overlay {0}: Error: EBUSY: resource busy or locked, open";
        }
    }

    /// <summary>Prints the rows of a patch file, or gives the refusal, with {0} for the file.</summary>
    private static string? Compose(string[] lines, StringBuilder rows)
    {
        var content = Enumerable.Range(0, lines.Length).Where(index => lines[index].Trim() is { Length: > 0 } text && text[0] is not '#' && text is not "---").ToList();

        if (content.Count is 0 || (!lines[content[0]].TrimStart().StartsWith("- ", StringComparison.Ordinal) && lines[content[0]].TrimEnd() is not "[]"))
        {
            return "overlay {0} must be a top-level YAML array of loader patch entries";
        }

        var dash = Indent(lines[content[0]]);
        var inserting = false;
        var next = 0;

        foreach (var index in content.Where(index => index >= next && lines[index].TrimEnd() is not "[]"))
        {
            var line = lines[index].TrimEnd('\r');
            var item = line.Length > dash + 1 && Indent(line) == dash && line[dash..].StartsWith("- ", StringComparison.Ordinal);

            next = index + 1;
            var row = item && line[dash + 2] is '{' ? Json(lines, dash, ref next) : null;

            if (Indent(line) < dash || (Indent(line) == dash && !item) || lines[content[0]].TrimEnd() is "[]" || (item && line[dash + 2] is '{' && row is null))
            {
                // The real message shows the line before and the line itself, whatever they hold.
                return string.Create(CultureInfo.InvariantCulture, $"failed to parse overlay {{0}}: YAMLParseError: Unexpected seq-item-ind at node end at line {index + 1}, column {Indent(line) + 1}:\n\n{Escaped(lines[Math.Max(index - 1, 0)])}\n{Escaped(line)}\n^\n");
            }

            if (row is not null)
            {
                Print(row["insert"], 0, rows);
            }

            inserting = item ? line[(dash + 2)..] is "insert:" : inserting;
            _ = !item && inserting ? rows.Append(line, dash + 4, line.Length - dash - 4).Append('\n') : rows;
        }

        return null;
    }

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    private static string Escaped(string line) => line.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    /// <summary>The JSON of the row that starts on the line before next. When it goes on over more lines, next moves behind them.</summary>
    private static JsonNode? Json(string[] lines, int dash, ref int next)
    {
        for (var text = lines[next - 1][(dash + 2)..]; ; next++)
        {
            try
            {
                return JsonNode.Parse(text);
            }
            catch (JsonException) when (next < lines.Length && lines[next].Length > 0 && Indent(lines[next]) > dash)
            {
                text = (text.EndsWith('\\') ? text[..^1] : text + " ") + lines[next].TrimStart(' ');
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    /// <summary>Prints a list or a map as the harness's YAML library does.</summary>
    private static void Print(JsonNode? node, int indent, StringBuilder to)
    {
        var blanks = new string(' ', indent);

        if (node is JsonArray list)
        {
            foreach (var item in list)
            {
                var inner = new StringBuilder();

                Print(item, indent + 2, inner);
                _ = Simple(item) is { } value ? to.Append(blanks).Append("- ").Append(value).Append('\n') : to.Append(blanks).Append("- ").Append(inner, indent + 2, inner.Length - indent - 2);
            }
        }
        else if (node is JsonObject map)
        {
            foreach (var (key, value) in map)
            {
                _ = to.Append(blanks).Append(Text(key)).Append(':').Append(Simple(value) is { } simple ? " " + simple : string.Empty).Append('\n');

                if (Simple(value) is null)
                {
                    Print(value, indent + 2, to);
                }
            }
        }
    }

    /// <summary>What fits beside a dash or a colon, or null for a list or map that goes below it.</summary>
    private static string? Simple(JsonNode? node) => node switch
    {
        null => "null",
        JsonArray { Count: 0 } => "[]",
        JsonObject { Count: 0 } => "{}",
        JsonArray or JsonObject => null,
        _ => node.GetValueKind() is JsonValueKind.String ? Text(node.GetValue<string>()) : node.ToJsonString(),
    };

    private static string Text(string value) =>
        value.Length > 0 && !NeedsQuotes().IsMatch(value) ? value
        : value.Contains('\'', StringComparison.Ordinal) && !value.Contains('"', StringComparison.Ordinal) ? "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal) + "\""
        : "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>What the library puts in quotes: a mark at the start, what looks like a comment, a key, a number or a word with a meaning, and a blank or a colon at the end.</summary>
    [GeneratedRegex(@"^[\t ,\[\]{}#&*!|>'""%@`]|^[?-]$|^[?-][ \t]|:[ \t]|[\t ]#|[\t :]$|^(?:~|null|Null|NULL|true|True|TRUE|false|False|FALSE)$|^[-+]?(?:[0-9]+|\.[0-9]+|[0-9]+\.[0-9]*)(?:[eE][-+]?[0-9]+)?$|^0(?:o[0-7]+|x[0-9a-fA-F]+)$|^[-+]?\.(?:inf|nan)$", RegexOptions.CultureInvariant)]
    private static partial Regex NeedsQuotes();
}
