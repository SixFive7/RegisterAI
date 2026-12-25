// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text;

namespace RegisterAI;

/// <summary>Where one Codex entry's own tables stand in a config.toml, as byte offsets.</summary>
/// <param name="Start">The first byte of the line of the entry's header.</param>
/// <param name="End">The byte after the line feed of the last line of its tables that is neither blank nor a comment.</param>
internal readonly record struct TableRange(int Start, int End);

/// <summary>
/// The lines of a Codex project's <c>config.toml</c> that are one entry's own tables and
/// nothing else, so that an app-server started on them reads no other key of the file, and
/// the file with those lines replaced by what the app-server wrote in their place.
/// </summary>
/// <remarks>
/// <para>
/// Codex reads the <c>config.toml</c> of the home it is started in as the person's own
/// configuration and acts on every key of it. From a project's file it strips the keys a
/// repository may not set, among them a model provider whose credential comes from a
/// command and a command run after every turn: <c>PROJECT_LOCAL_CONFIG_DENYLIST</c> and
/// <c>sanitize_project_config</c> in <c>codex-rs/config/src/loader/mod.rs</c> at
/// rust-v0.179.0-alpha.5.1. A scratch home holding a copy of the whole file would undo
/// that, and an app-server started in one ran such a command at its start, measured
/// 2026-12-21 at codex-cli 0.179.0-alpha.5.1. No list of keys to leave out is kept here,
/// because it would let through the next key Codex learns.
/// </para>
/// <para>
/// So the scan fails closed. TOML starts a table only at a header, a line whose first
/// character other than a space or a tab is <c>[</c>, and a key line sets keys of the
/// table whose header stands above it, a dotted key included. Every such line is read as a
/// header here, one inside a multi-line string as well. The run starts at the line of the
/// entry's own header and ends before the first header that this scan cannot show to be
/// that header or one of a table below it, compared part by part, ordinally, once the
/// quotes of each part are read. What the run holds can only set keys of the entry. A
/// header the scan cannot read ends the run, and a run cut short that way is not TOML that
/// Codex reads, so the app-server refuses it and writes nothing. Lines are cut at line feeds
/// only, the space and the tab are the only blanks, as in TOML, and the bytes outside the
/// run are never decoded into what is put back.
/// </para>
/// <para>
/// The entry has to stand in the file in that one form. A file that does not hold it as a
/// standard table, holds that table twice, holds a table below it apart from it, or sets
/// it with keys of the root or of a <c>[mcp_servers]</c> table, is refused, and so is one
/// that is not UTF-8 or holds a carriage return without a line feed, which Codex refuses too.
/// </para>
/// </remarks>
internal static class CodexProjectTable
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private enum Kind
    {
        /// <summary>A blank line or a comment.</summary>
        Blank,

        /// <summary>A line that is neither blank nor a header: a key line, or a line of a multi-line value.</summary>
        Content,

        /// <summary>The entry's own header, <c>[mcp_servers.&lt;name&gt;]</c>.</summary>
        Own,

        /// <summary>The header of a table below the entry's.</summary>
        Below,

        /// <summary>The entry as an array of tables, <c>[[mcp_servers.&lt;name&gt;]]</c>.</summary>
        OwnArray,

        /// <summary>The header <c>[mcp_servers]</c>.</summary>
        Servers,

        /// <summary>Any other header, and one the scan cannot read.</summary>
        Other,
    }

    /// <summary>Finds an entry's own tables.</summary>
    /// <param name="file">The bytes of the <c>config.toml</c>.</param>
    /// <param name="name">The entry's name.</param>
    /// <param name="refusal">Why its tables cannot be told apart from the rest of the file, as a clause, or null.</param>
    /// <returns>Where they stand, or null.</returns>
    public static TableRange? Find(byte[] file, string name, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(name);

        if (Scan(file, name, out refusal) is not { } lines)
        {
            return null;
        }

        var own = $"[mcp_servers.{name}]";
        int? start = null;
        var end = 0;
        var inside = false;
        var section = Kind.Blank;

        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case Kind.Own when start is not null:
                    refusal = $"it holds the table {own} twice";
                    return null;
                case Kind.Own:
                    start = line.Start;
                    end = line.Next;
                    inside = true;
                    section = Kind.Own;
                    break;
                case Kind.Below when !inside:
                    refusal = $"a table below {own} stands apart from it";
                    return null;
                case Kind.Below:
                    end = line.Next;
                    section = Kind.Below;
                    break;
                case Kind.OwnArray:
                    refusal = $"it holds the entry as an array of tables, [{own}]";
                    return null;
                case Kind.Servers or Kind.Other:
                    inside = false;
                    section = line.Kind;
                    break;
                case Kind.Content when section is Kind.Blank && line.FirstKey is "mcp_servers":
                    refusal = "it sets mcp_servers with a key outside every table";
                    return null;
                case Kind.Content when section is Kind.Servers && line.FirstKey == name:
                    refusal = "its table [mcp_servers] sets the entry with a key of its own";
                    return null;
                case Kind.Content when inside:
                    end = line.Next;
                    break;
                default:
                    break;
            }
        }

        if (start is not { } first)
        {
            refusal = $"it holds no table {own}";
            return null;
        }

        refusal = null;
        return new TableRange(first, end);
    }

    /// <summary>
    /// The file with an entry's tables replaced by what an app-server wrote in their place,
    /// when that is the entry's own header, the tables below it and nothing else.
    /// </summary>
    /// <param name="file">The bytes of the <c>config.toml</c> the tables were found in.</param>
    /// <param name="range">Where they stand in it.</param>
    /// <param name="written">What the app-server wrote in their place.</param>
    /// <param name="name">The entry's name.</param>
    /// <param name="problem">Why it is not put in their place, as a clause, or null.</param>
    /// <returns>The new bytes of the file, or null.</returns>
    public static byte[]? Splice(byte[] file, TableRange range, byte[] written, string name, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(name);

        if (written.AsSpan().StartsWith("\uFEFF"u8))
        {
            problem = "the app-server wrote a byte order mark";
            return null;
        }

        if (Scan(written, name, out var unread) is not { } lines)
        {
            problem = "what the app-server wrote is not what it was given: " + unread;
            return null;
        }

        var owns = 0;
        var section = Kind.Blank;

        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case Kind.Own:
                    owns++;
                    section = Kind.Own;
                    break;
                case Kind.Below:
                    section = Kind.Below;
                    break;
                case Kind.OwnArray or Kind.Servers or Kind.Other:
                    problem = "the app-server wrote a table that is not the entry's own";
                    return null;
                case Kind.Content when section is Kind.Blank:
                    problem = "the app-server wrote a key outside the entry's table";
                    return null;
                default:
                    break;
            }
        }

        if (owns is not 1)
        {
            problem = owns is 0 ? "the app-server wrote no header of the entry" : "the app-server wrote the entry's header more than once";
            return null;
        }

        problem = null;

        // What stands after the tables starts a line, so it gets a line feed before it.
        var feed = written.Length > 0 && written[^1] is not (byte)'\n' && range.End < file.Length ? "\n"u8 : [];

        return [.. file.AsSpan(0, range.Start), .. written, .. feed, .. file.AsSpan(range.End)];
    }

    /// <summary>The file's lines, each with what it is, or null with why when the file is not one that can be cut safely.</summary>
    private static List<Line>? Scan(byte[] file, string name, out string? problem)
    {
        try
        {
            _ = Strict.GetCharCount(file);
        }
        catch (DecoderFallbackException)
        {
            problem = "it is not UTF-8";
            return null;
        }

        var lines = new List<Line>();
        var start = 0;

        while (start < file.Length)
        {
            var feed = Array.IndexOf(file, (byte)'\n', start);
            var next = feed < 0 ? file.Length : feed + 1;
            var end = feed < 0 ? file.Length : feed > start && file[feed - 1] is (byte)'\r' ? feed - 1 : feed;

            // TOML ends a line only at a line feed, and refuses a carriage return anywhere
            // but before one.
            if (Array.IndexOf(file, (byte)'\r', start, end - start) >= 0)
            {
                problem = "it holds a carriage return without a line feed after it";
                return null;
            }

            // The byte order mark is not part of the first line, as TOML reads it, and it
            // stays before the line.
            var begins = start is 0 && file.AsSpan().StartsWith("\uFEFF"u8) ? 3 : start;
            var first = begins;

            while (first < end && file[first] is (byte)' ' or (byte)'\t')
            {
                first++;
            }

            var kind = Kind.Blank;
            string? key = null;

            if (first < end && file[first] is (byte)'[')
            {
                kind = Classify(Strict.GetString(file, first, end - first), name);
            }
            else if (first < end && file[first] is not (byte)'#')
            {
                kind = Kind.Content;
                key = FirstKey(Strict.GetString(file, first, end - first));
            }

            lines.Add(new Line(begins, next, kind, key));
            start = next;
        }

        problem = null;
        return lines;
    }

    /// <summary>What a header names, read as TOML reads it.</summary>
    private static Kind Classify(string text, string name)
    {
        var array = text.StartsWith("[[", StringComparison.Ordinal);
        var position = array ? 2 : 1;

        if (Key(text, ref position) is not { } key)
        {
            return Kind.Other;
        }

        foreach (var close in array ? "]]" : "]")
        {
            if (position >= text.Length || text[position] != close)
            {
                return Kind.Other;
            }

            position++;
        }

        position = Blanks(text, position);

        if (position < text.Length && text[position] is not '#')
        {
            return Kind.Other;
        }

        if (key.Count >= 2 && key[0] == "mcp_servers" && key[1] == name)
        {
            return key.Count > 2 ? Kind.Below : array ? Kind.OwnArray : Kind.Own;
        }

        return key is ["mcp_servers"] && !array ? Kind.Servers : Kind.Other;
    }

    /// <summary>The first part of the key a key line sets, or null when the line is not one this reads.</summary>
    private static string? FirstKey(string text)
    {
        var position = 0;

        return Key(text, ref position) is [var first, ..] && position < text.Length && text[position] is '=' ? first : null;
    }

    /// <summary>
    /// Reads a key, dotted or not, with the blanks around its parts, and leaves the position
    /// after them; null when it is not a key TOML reads.
    /// </summary>
    private static List<string>? Key(string text, ref int position)
    {
        var parts = new List<string>();

        while (true)
        {
            position = Blanks(text, position);

            var part = position >= text.Length
                ? null
                : text[position] switch
                {
                    '"' => Basic(text, ref position),
                    '\'' => Literal(text, ref position),
                    _ => Bare(text, ref position),
                };

            if (part is null)
            {
                return null;
            }

            parts.Add(part);
            position = Blanks(text, position);

            if (position < text.Length && text[position] is '.')
            {
                position++;
                continue;
            }

            return parts;
        }
    }

    private static string? Bare(string text, ref int position)
    {
        var start = position;

        while (position < text.Length && (char.IsAsciiLetterOrDigit(text[position]) || text[position] is '_' or '-'))
        {
            position++;
        }

        return position > start ? text[start..position] : null;
    }

    private static string? Literal(string text, ref int position)
    {
        var start = position + 1;
        var end = text.IndexOf('\'', start);

        if (end < 0 || text.AsSpan(start, end - start).ContainsAnyInRange('\0', '\u0008') || text.AsSpan(start, end - start).ContainsAnyInRange('\u000A', '\u001F') || text.AsSpan(start, end - start).Contains('\u007F'))
        {
            return null;
        }

        position = end + 1;
        return text[start..end];
    }

    private static string? Basic(string text, ref int position)
    {
        var value = new StringBuilder();

        for (var index = position + 1; index < text.Length; index++)
        {
            var character = text[index];

            if (character is '"')
            {
                position = index + 1;
                return value.ToString();
            }

            if (character is (< ' ' and not '\t') or '\u007F')
            {
                return null;
            }

            if (character is not '\\')
            {
                _ = value.Append(character);
                continue;
            }

            if (++index >= text.Length)
            {
                return null;
            }

            var digits = text[index] switch
            {
                'u' => 4,
                'U' => 8,
                'x' => 2,
                _ => 0,
            };

            if (digits > 0)
            {
                if (index + digits >= text.Length
                    || !int.TryParse(text.AsSpan(index + 1, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)
                    || code is < 0 or > 0x10FFFF
                    || code is >= 0xD800 and <= 0xDFFF)
                {
                    return null;
                }

                _ = value.Append(char.ConvertFromUtf32(code));
                index += digits;
                continue;
            }

            char? escaped = text[index] switch
            {
                'b' => '\b',
                't' => '\t',
                'n' => '\n',
                'f' => '\f',
                'r' => '\r',
                'e' => '\u001B',
                '"' => '"',
                '\\' => '\\',
                _ => null,
            };

            if (escaped is not { } known)
            {
                return null;
            }

            _ = value.Append(known);
        }

        return null;
    }

    private static int Blanks(string text, int position)
    {
        while (position < text.Length && text[position] is ' ' or '\t')
        {
            position++;
        }

        return position;
    }

    /// <summary>One line of a file.</summary>
    /// <param name="Start">Its first byte.</param>
    /// <param name="Next">The first byte of the next line, after this one's line feed.</param>
    /// <param name="Kind">What it is.</param>
    /// <param name="FirstKey">For a key line, the first part of its key; else null.</param>
    private readonly record struct Line(int Start, int Next, Kind Kind, string? FirstKey);
}
