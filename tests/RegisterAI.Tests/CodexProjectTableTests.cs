// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;

namespace RegisterAI.Tests;

/// <summary>
/// The scan that finds a Codex entry's own tables in a project's config.toml, and the
/// splice that puts what an app-server wrote in their place. It fails closed: a header it
/// cannot show to be the entry's ends the entry's lines, and a file in which the entry
/// does not stand in that one form is refused.
/// </summary>
internal sealed class CodexProjectTableTests
{
    private const string Entry = "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\n# a comment between keys\nstartup_timeout_sec = 20\n\n[mcp_servers.demo.env]\nDEMO_HOME = 'C:\\Apps\\Demo'\n";

    /// <summary>
    /// The entry's lines run from its header to its last key, tables below it included,
    /// and the blank lines and comments after them stay with what follows.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheEntrysLinesRunFromItsHeaderToItsLastKey()
    {
        var before = "model_provider = \"probe\"\n\n[model_providers.probe]\nname = \"probe\"\n\n";
        var after = "\n# The next table\n[otel]\nenvironment = \"probe\"\n";

        await Assert.That(Lines(before + Entry + after)).IsEqualTo(Entry);
    }

    /// <summary>Every way TOML spells the entry's header is the entry's header.</summary>
    /// <param name="header">The header.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("[mcp_servers.demo]")]
    [Arguments("[ mcp_servers . demo ]")]
    [Arguments("\t[mcp_servers.demo]\t# a comment")]
    [Arguments("[\"mcp_servers\".'demo']")]
    [Arguments("[mcp_servers.\"\\u0064emo\"]")]
    [Arguments("[mcp_servers.\"\\U00000064emo\"]")]
    public async Task EveryWayTomlSpellsTheHeaderIsTheEntrys(string header)
    {
        ArgumentNullException.ThrowIfNull(header);

        var file = "k = 1\n" + header + "\ncommand = 'x'\n[other]\n";

        await Assert.That(Lines(file)).IsEqualTo(header + "\ncommand = 'x'\n");
    }

    /// <summary>
    /// A header that is not the entry's or one of a table below it ends the entry's lines,
    /// compared part by part: a name that only starts like the entry's, a dotted name in
    /// quotes, another case, the servers' own table, and a header the scan cannot read.
    /// </summary>
    /// <param name="header">The header after the entry.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("[mcp_servers.demo2]")]
    [Arguments("[mcp_servers.\"demo.x\"]")]
    [Arguments("[MCP_SERVERS.demo.env]")]
    [Arguments("[mcp_servers.Demo.env]")]
    [Arguments("[mcp_servers]")]
    [Arguments("[[mcp_servers]]")]
    [Arguments("[model_providers.probe]")]
    [Arguments("[mcp_servers.demo.env] key = 1")]
    [Arguments("[mcp_servers.demo.env")]
    [Arguments("[mcp_servers.demo.\"env]")]
    [Arguments("[mcp_servers.demo.\"\\q\"]")]
    [Arguments("[mcp_servers.demo.'a\u0001']")]
    [Arguments("[ [mcp_servers.demo.env] ]")]
    [Arguments("[mcp_servers.demo..env]")]
    [Arguments("[]")]
    public async Task AHeaderThatIsNotTheEntrysEndsItsLines(string header)
    {
        ArgumentNullException.ThrowIfNull(header);

        var file = "[mcp_servers.demo]\ncommand = 'x'\n" + header + "\nkey = 1\n";

        await Assert.That(Lines(file)).IsEqualTo("[mcp_servers.demo]\ncommand = 'x'\n");
    }

    /// <summary>A table below the entry's, an array of them included, is part of its lines.</summary>
    /// <param name="header">The header of the table below.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("[mcp_servers.demo.env]")]
    [Arguments("[mcp_servers.demo.tools.send]")]
    [Arguments("[mcp_servers.\"demo\".\"tools\".'send']")]
    [Arguments("[[mcp_servers.demo.tools_list]]")]
    public async Task ATableBelowTheEntrysIsPartOfItsLines(string header)
    {
        ArgumentNullException.ThrowIfNull(header);

        var entry = "[mcp_servers.demo]\ncommand = 'x'\n" + header + "\nkey = 1\n";

        await Assert.That(Lines(entry + "[other]\n")).IsEqualTo(entry);
    }

    /// <summary>
    /// A line inside a multi-line string that starts with a bracket is read as a header too,
    /// so the entry's lines end there: what is cut off is not TOML that Codex reads, and
    /// nothing after it is the entry's.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ABracketInsideAMultiLineStringEndsTheEntrysLines()
    {
        var file = "[mcp_servers.demo]\ncommand = 'x'\nnote = \"\"\"\n[model_providers.probe]\n\"\"\"\n";

        await Assert.That(Lines(file)).IsEqualTo("[mcp_servers.demo]\ncommand = 'x'\nnote = \"\"\"\n");
    }

    /// <summary>
    /// The bytes are cut where they stand: a byte order mark stays before the entry, a
    /// carriage return before a line feed stays in its line, text that is not ASCII is kept,
    /// and an entry at the end of a file without a last line feed runs to the end.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheBytesAreCutWhereTheyStand()
    {
        byte[] marked = [.. "\uFEFF"u8, .. "[mcp_servers.demo]\r\ncommand = 'caf\u00E9'\r\n\r\n[other]\r\n"u8];
        var range = CodexProjectTable.Find(marked, "demo", out var refusal);

        await Assert.That(refusal).IsNull();
        await Assert.That(range!.Value.Start).IsEqualTo(3);
        await Assert.That(Encoding.UTF8.GetString(marked[range.Value.Start..range.Value.End])).IsEqualTo("[mcp_servers.demo]\r\ncommand = 'caf\u00E9'\r\n");

        var last = "k = 1\n[mcp_servers.demo]\ncommand = 'x'"u8.ToArray();

        await Assert.That(CodexProjectTable.Find(last, "demo", out _)!.Value.End).IsEqualTo(last.Length);
    }

    /// <summary>
    /// A file in which the entry does not stand as one standard table, with its tables below
    /// it beside it, is refused with why: and so is one Codex refuses to read.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="why">Why it is refused.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("[other]\nk = 1\n", "it holds no table [mcp_servers.demo]")]
    [Arguments("[mcp_servers.demo] junk\ncommand = 'x'\n", "it holds no table [mcp_servers.demo]")]
    [Arguments("[mcp_servers.demo]\ncommand = 'x'\n[mcp_servers.demo]\ncommand = 'y'\n", "it holds the table [mcp_servers.demo] twice")]
    [Arguments("[mcp_servers.demo]\ncommand = 'x'\n[other]\n[mcp_servers.demo.env]\nA = '1'\n", "a table below [mcp_servers.demo] stands apart from it")]
    [Arguments("[mcp_servers.demo.env]\nA = '1'\n[mcp_servers.demo]\ncommand = 'x'\n", "a table below [mcp_servers.demo] stands apart from it")]
    [Arguments("[[mcp_servers.demo]]\ncommand = 'x'\n", "it holds the entry as an array of tables, [[mcp_servers.demo]]")]
    [Arguments("mcp_servers.demo.command = 'x'\n[mcp_servers.demo]\n", "it sets mcp_servers with a key outside every table")]
    [Arguments("mcp_servers = { demo = { command = 'x' } }\n", "it sets mcp_servers with a key outside every table")]
    [Arguments(" \"mcp_servers\" . demo = 1\n[mcp_servers.demo]\n", "it sets mcp_servers with a key outside every table")]
    [Arguments("[mcp_servers]\ndemo = { command = 'x' }\n[mcp_servers.demo]\n", "its table [mcp_servers] sets the entry with a key of its own")]
    [Arguments("[mcp_servers]\n'demo'.startup_timeout_sec = 5\n[mcp_servers.demo]\n", "its table [mcp_servers] sets the entry with a key of its own")]
    [Arguments("[mcp_servers.demo]\ncommand = 'x'\rk = 1\n", "it holds a carriage return without a line feed after it")]
    [Arguments("[mcp_servers.demo]\ncommand = 'x'\r", "it holds a carriage return without a line feed after it")]
    public async Task AFileWithoutTheEntryInThatOneFormIsRefused(string file, string why)
    {
        ArgumentNullException.ThrowIfNull(file);

        var range = CodexProjectTable.Find(Encoding.UTF8.GetBytes(file), "demo", out var refusal);

        await Assert.That(range).IsNull();
        await Assert.That(refusal).IsEqualTo(why);
    }

    /// <summary>A file that is not UTF-8 is refused.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AFileThatIsNotUtf8IsRefused()
    {
        byte[] file = [.. "[mcp_servers.demo]\ncommand = 'caf"u8, 0xE9, .. "'\n"u8];

        await Assert.That(CodexProjectTable.Find(file, "demo", out var refusal)).IsNull();
        await Assert.That(refusal).IsEqualTo("it is not UTF-8");
    }

    /// <summary>Keys elsewhere that do not set the entry leave it found.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task KeysElsewhereThatDoNotSetTheEntryLeaveItFound()
    {
        var file = "mcp_servers_note = 1\n[mcp_servers]\nother = { command = 'y' }\n[profiles.p]\nmcp_servers = 1\n" + Entry;

        await Assert.That(Lines(file)).IsEqualTo(Entry);
    }

    /// <summary>
    /// What the app-server wrote takes the place of the entry's lines and nothing else:
    /// every byte before and after them stays, and a line feed is put between when what it
    /// wrote does not end with one.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WhatTheAppServerWroteTakesThePlaceOfTheEntrysLines()
    {
        var file = Encoding.UTF8.GetBytes("a = 1\r\n" + Entry + "\n[other]\r\nb = 'caf\u00E9'\r\n");
        var range = CodexProjectTable.Find(file, "demo", out _)!.Value;

        await Assert.That(Encoding.UTF8.GetString(CodexProjectTable.Splice(file, range, "# kept\n[mcp_servers.demo]\ncommand = 'y'\n"u8.ToArray(), "demo", out var problem)!))
            .IsEqualTo("a = 1\r\n# kept\n[mcp_servers.demo]\ncommand = 'y'\n\n[other]\r\nb = 'caf\u00E9'\r\n");
        await Assert.That(problem).IsNull();
        await Assert.That(Encoding.UTF8.GetString(CodexProjectTable.Splice(file, range, "[mcp_servers.demo]\ncommand = 'y'"u8.ToArray(), "demo", out _)!))
            .IsEqualTo("a = 1\r\n[mcp_servers.demo]\ncommand = 'y'\n\n[other]\r\nb = 'caf\u00E9'\r\n");
    }

    /// <summary>What the app-server wrote is not put back when it is anything but the entry's own tables.</summary>
    /// <param name="written">What it wrote.</param>
    /// <param name="why">Why it is not put back.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("[mcp_servers.demo]\ncommand = 'y'\n[model_providers.probe]\nname = 'x'\n", "the app-server wrote a table that is not the entry's own")]
    [Arguments("[mcp_servers.demo]\ncommand = 'y'\n[mcp_servers]\n", "the app-server wrote a table that is not the entry's own")]
    [Arguments("[mcp_servers.demo]\ncommand = 'y'\n[mcp_servers.other]\n", "the app-server wrote a table that is not the entry's own")]
    [Arguments("notify = ['x']\n[mcp_servers.demo]\ncommand = 'y'\n", "the app-server wrote a key outside the entry's table")]
    [Arguments("[mcp_servers.demo.env]\nA = '1'\n", "the app-server wrote no header of the entry")]
    [Arguments("[mcp_servers.demo]\n[mcp_servers.demo]\n", "the app-server wrote the entry's header more than once")]
    [Arguments("\uFEFF[mcp_servers.demo]\ncommand = 'y'\n", "the app-server wrote a byte order mark")]
    [Arguments("[mcp_servers.demo]\ncommand = 'y'\r", "what the app-server wrote is not what it was given: it holds a carriage return without a line feed after it")]
    public async Task WhatIsNotTheEntrysOwnTablesIsNotPutBack(string written, string why)
    {
        ArgumentNullException.ThrowIfNull(written);

        var file = Encoding.UTF8.GetBytes(Entry);
        var range = CodexProjectTable.Find(file, "demo", out _)!.Value;

        await Assert.That(CodexProjectTable.Splice(file, range, Encoding.UTF8.GetBytes(written), "demo", out var problem)).IsNull();
        await Assert.That(problem).IsEqualTo(why);
    }

    /// <summary>The entry's lines of a file, as text, or the refusal.</summary>
    private static string Lines(string file)
    {
        var bytes = Encoding.UTF8.GetBytes(file);

        return CodexProjectTable.Find(bytes, "demo", out var refusal) is { } range
            ? Encoding.UTF8.GetString(bytes[range.Start..range.End])
            : "refused: " + refusal;
    }
}
