// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Harnesses.DeepSeek;

namespace RegisterAI.Tests;

/// <summary>The texts are what DeepSeek Harness 0.3.0-rc.4 printed on 2026-12-25 for rows with these values, with other paths.</summary>
internal sealed class DeepSeekDumpTests
{
    private const string Head = "# == @deepseek-ai/dsh-base\n- id: hmr\n  name: '@deepseek-ai/dsh-hmr'\n  disabled: !!js \"!ctx.get('profileContext')\"\n  config:\n    root: []\n";

    [Test]
    public async Task EveryValueComesBackAsItWasAndAVariableByItsNameAlone()
    {
        const string Rows = """
            # == X:\home\cordis.patch.yml
            - id: mcp-server-demo
              name: '@deepseek-ai/dsh-mcp-client'
              config:
                serverName: demo
                transport: stdio
                command: C:\Apps\Demo Folder With A Long Name\Another Folder With A Long
                  Name\And One More Of Them\demo mcp.exe
                args:
                  - say "hi" and it's fine
                  - ''
                  - ' lead'
                  - '%PATH%'
                  - 'it''s: "x"'
                  - "C:\\Apps\\O'Brien\\a #1\\x.exe"
                  - "it's: ab ab ab ab ab ab ab ab ab ab ab ab ab ab ab ab ab ab ab ab ab ab ab
                    - ab\\ ab"
                  - "it's:xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx: \
                    y"
                  - '!!js x'
                  - 42
                env:
                  A B: '1'
                  'x: y': ''
                  LONG_NNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNN:
                    'hidden: value'
                  MULTI: |
                    l1
                      l2: x

                    l3
                toolCallTimeoutMs: 1500
            """;
        var server = new DeepSeekDump(Head + Rows.Replace("demo mcp", "d\u00e9mo\u2028mcp", StringComparison.Ordinal)).Server("demo")!;

        await Assert.That(server.Entry!.Command).IsEqualTo("C:\\Apps\\Demo Folder With A Long Name\\Another Folder With A Long Name\\And One More Of Them\\d\u00e9mo\u2028mcp.exe");
        await Assert.That(server.Entry.Arguments).IsEquivalentTo((string[])[
            "say \"hi\" and it's fine", "", " lead", "%PATH%", "it's: \"x\"", "C:\\Apps\\O'Brien\\a #1\\x.exe",
            "it's:" + string.Concat(Enumerable.Repeat(" ab", 23)) + " - ab\\ ab", "it's:" + new string('x', 67) + ": y", "!!js x", "42"]);
        await Assert.That(server.Entry.EnvironmentNames).IsEquivalentTo((string[])["A B", "x: y", "LONG_" + new string('N', 70), "MULTI"]);
        await Assert.That(server.Entry is { IsStdio: true, Enabled: true }).IsTrue();
        await Assert.That((server.Row, server.File, server.Entry.Held)).IsEqualTo(("mcp-server-demo", @"X:\home\cordis.patch.yml", new Held("approve", new EntrySettings(null, 1.5))));
        await Assert.That(server.ToString()).DoesNotContain("hidden");

        // MULTI has a form that is not read, so nobody can say that its value is another one.
        await Assert.That(string.Join(' ', new[] { ("A B", "1"), ("a b", "1"), ("A B", "2"), ("a b", "2"), ("x: y", string.Empty), ("MULTI", "2") }.Select(asked => server.Entry.HasValue!(asked.Item1, asked.Item2)))).IsEqualTo("True True False False True True");
    }

    /// <summary>
    /// Of two rows with one id the later counts, and of two servers with one name the first that is on. A row here is its id,
    /// the server's name, the command and whether it is on.
    /// </summary>
    [Test]
    [Arguments("a demo first true;b demo second true", "first")]
    [Arguments("a demo first false;b demo second true", "second")]
    [Arguments("a demo first false", "first")]
    [Arguments("a demo first true;a demo second true", "second")]
    [Arguments("a demo first true;a other second true", null)]
    [Arguments("a other first true", null)]
    public async Task TheServerThatStartsIsTheOneRead(string rows, string? command)
    {
        var text = string.Concat(rows.Split(';').Select(row => row.Split(' ')).Select(row => $"- id: {row[0]}\n  name: x\n{(row[3] is "true" ? "" : "  disabled: true\n")}  config:\n    serverName: {row[1]}\n    command: {row[2]}\n"));

        await Assert.That(new DeepSeekDump(Head + text.TrimEnd()).Server("demo")?.Entry!.Command).IsEqualTo(command);
    }

    /// <summary>A time limit that only the harness can work out leaves both limits of that server not known.</summary>
    [Test]
    public async Task AServerInAGroupAndOneOfTheMcpManagerAreFound()
    {
        const string Rows = """
            # == @deepseek-ai/dsh-web-app, patched by X:\home\profiles\desktop\cordis.patch.yml
            - id: mcp-manager
              name: '@deepseek-ai/dsh-mcp-manager'
              config:
                servers:
                  managed:
                    transport: stdio
                    command: npx
                    enabled: false
                  remote:
                    transport: streamable-http
                    url: https://mcp.example.com/mcp
                  unsaid:
                    command: npx
                    url: https://mcp.example.com/mcp
            - id: g
              name: cordis:group
              group: true
              config:
                - id: inner
                  name: '@deepseek-ai/dsh-mcp-manager/server'
                  disabled: !!js "!x"
                  config:
                    serverName: grouped
                    transport: stdio
                    command: !!js process.env.X
                    startupTimeoutMs: !!js process.env.Y
                    toolCallTimeoutMs: 1000
            """;
        var dump = new DeepSeekDump(Head + Rows);

        await Assert.That(dump.Server("managed")!.Entry is { Command: "npx", Enabled: false }).IsTrue();
        await Assert.That(dump.Server("managed")!.File).IsEqualTo(@"X:\home\profiles\desktop\cordis.patch.yml");
        await Assert.That(new DeepSeekDump(Head + Rows.Replace(@"by X:\home", @"by @deepseek-ai/dsh-other, \\server\share", StringComparison.Ordinal)).Server("managed")!.File).IsEqualTo(@"\\server\share\profiles\desktop\cordis.patch.yml");
        await Assert.That(dump.Server("remote")!.Entry is { Command: null, IsStdio: false }).IsTrue();
        await Assert.That(dump.Server("unsaid")!.Entry is { Command: "npx", IsStdio: false }).IsTrue();
        await Assert.That(dump.Server("grouped")!.Entry is { Command: "!!js process.env.X", Enabled: null }).IsTrue();
        await Assert.That(dump.Server("grouped")!.Entry!.Held is { ToolApproval: "approve", Settings: { StartupTimeout: null, ToolTimeout: null, Error: not null }, Problem: not null }).IsTrue();
        await Assert.That(dump.HoldsOther("g", "demo")).IsTrue();
        await Assert.That(dump.HoldsOther("inner", "grouped")).IsFalse();
    }

    /// <summary>The harness takes a list under either of the two for a group, and starts nothing in a group that is switched off.</summary>
    [Test]
    [Arguments("group: true", true)]
    [Arguments("name: cordis:group", true)]
    [Arguments("name: cordis:group\n  disabled: true", false)]
    [Arguments("name: '@deepseek-ai/dsh-mcp-client'", null)]
    public async Task ARowOfAGroupIsRead(string group, bool? on)
    {
        var dump = new DeepSeekDump($"{Head}- id: g\n  {group}\n  config:\n    - id: inner\n      disabled: false\n      config:\n        serverName: demo\n        command: x");

        await Assert.That(dump.Server("demo")?.Entry?.Enabled).IsEqualTo(on);
    }

    /// <summary>The harness cuts the blanks off the end of a group of rows, so a last value without quotes is not called another one for a blank at its end.</summary>
    [Test]
    [Arguments("abc", "True True")]
    [Arguments("\"abc\\r\\n\"", "False False")]
    [Arguments("'abc '", "False False")]
    public async Task ABlankAtTheEndOfAValueCountsWhereItIsPrinted(string printed, string same)
    {
        var entry = new DeepSeekDump($"{Head}- id: a\n  config:\n    serverName: demo\n    command: x\n    env:\n      TOKEN: {printed}").Server("demo")!.Entry!;

        await Assert.That($"{entry.HasValue!("TOKEN", "abc\u00a0")} {entry.HasValue("TOKEN", "abc")}").IsEqualTo(same);
    }

    [Test]
    [Arguments("|-\n      one\n      two")]
    [Arguments("\"a\\x01b\"")]
    [Arguments("\"a\n\n      b\"")]
    [Arguments("[a, b]")]
    [Arguments("*alias")]
    [Arguments("'open")]
    public async Task AValueOfAnotherFormMakesItsEntryNotKnown(string value)
    {
        var dump = new DeepSeekDump($"{Head}- id: a\n  config:\n    serverName: demo\n    command: {value}\n- id: b\n  config:\n    serverName: other\n    command: x");

        await Assert.That(dump.Server("demo") is { Entry: null }).IsTrue();
        await Assert.That(dump.Server("other")!.Entry!.Command).IsEqualTo("x");
    }

    /// <summary>The message names the line and none of its text, which can be a secret.</summary>
    [Test]
    [Arguments("", 1)]
    [Arguments("{\"rows\":[{\"secret\":1}]}", 1)]
    [Arguments("- id: secret", 1)]
    [Arguments("# == x\n- id: a\n  config:\n   secret: 1", 4)]
    [Arguments("# == x\n- id: a\n  ? secret\n  : b", 3)]
    [Arguments("# == x\n- id: a\n  id: secret", 4)]
    [Arguments("# == x\nrows:\n  - id: secret", 2)]
    [Arguments("# == x\n- secret", 3)]
    public async Task ALineOfAnotherFormMakesAllOfItNotKnown(string text, int line)
    {
        var failure = await Assert.That(() => new DeepSeekDump(text)).Throws<FormatException>();

        await Assert.That(failure!.Message).IsEqualTo($"line {line} of the configuration it printed is of a form RegisterAI does not read");
    }
}
