// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using RegisterAI.Harnesses.ClaudeCode;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>The text of Claude Code's settings.json after an edit.</summary>
internal sealed class ClaudeSettingsJsonTests
{
    private const string Rule = "mcp__demo__*";
    private const string Approved = "{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n";

    /// <summary>Claude Code 2.1.358 gave the same files this format on 2026-12-25.</summary>
    [Test]
    [Arguments(null, Approved)]
    [Arguments("{}", Approved)]
    [Arguments("{\"permissions\":{}}", Approved)]
    [Arguments("{\"permissions\":{\"allow\":[]}}", Approved)]
    [Arguments("{\"zz\": {}, \"model\": \"sonnet\"}", "{\n  \"zz\": {},\n  \"model\": \"sonnet\",\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n")]
    [Arguments(
        "\uFEFF{\r\n\t\"zzUnknown\": {\"keep\": [1, 2, 3], \"empty\": {}, \"none\": []},\r\n\t\"permissions\": {\"allow\": [\"mcp__other__*\"], \"deny\": []},\r\n\t\"model\": \"sonnet\"\r\n}\r\n",
        "{\n  \"zzUnknown\": {\n    \"keep\": [\n      1,\n      2,\n      3\n    ],\n    \"empty\": {},\n    \"none\": []\n  },\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__other__*\",\n      \"mcp__demo__*\"\n    ],\n    \"deny\": []\n  },\n  \"model\": \"sonnet\"\n}\n")]
    public async Task AnEditedFileHasClaudeCodesFormatAndEveryKeyInItsPlace(string? before, string after)
    {
        await Assert.That(Registered(before)).IsEqualTo(after);
    }

    /// <summary>Claude Code 2.1.358 escapes only what JavaScript's JSON.stringify escapes: a quote, a backslash and what is below a space.</summary>
    [Test]
    public async Task AStringKeepsItsCharacters()
    {
        const string Plain = "e\u00EB \u20AC \U0001F600 \u00A0 \u3000 \u007F \u2028\u2029 \uE000 \u0378 <a href='x'> & + `";

        var written = Registered("{\"zz\":\"" + Plain + "\",\"zzescaped\":\"\\u00eb \\u001b \\u0000 \\b\\f\\n\\r\\t \\\" \\\\ \\/ \\u007f \\ud83d\\ude00 \\u003c \\u0027\",\"zz\u00EB\U0001F600\":1}");

        await Assert.That(written).StartsWith("{\n  \"zz\": \"" + Plain + "\",\n  \"zzescaped\": \"\u00EB \\u001b \\u0000 \\b\\f\\n\\r\\t \\\" \\\\ / \u007F \U0001F600 < '\",\n  \"zz\u00EB\U0001F600\": 1,\n");
    }

    /// <summary>Claude Code's own write makes 1 of 1.0 and rounds a long integer.</summary>
    [Test]
    public async Task ANumberKeepsItsText()
    {
        await Assert.That(Registered("{\"zz\":[1.0,1e3,-0,12345678901234567890,0.10,1E+2],\"permissions\":{\"allow\":[1.0,null,\"x\"]}}"))
            .IsEqualTo("{\n  \"zz\": [\n    1.0,\n    1e3,\n    -0,\n    12345678901234567890,\n    0.10,\n    1E+2\n  ],\n  \"permissions\": {\n    \"allow\": [\n      1.0,\n      null,\n      \"x\",\n      \"mcp__demo__*\"\n    ]\n  }\n}\n");
    }

    [Test]
    [Arguments("{\"permissions\":{\"allow\":[\"mcp__demo__*\",1,\"x\",\"mcp__demo__*\"]}}", "{\n  \"permissions\": {\n    \"allow\": [\n      1,\n      \"x\"\n    ]\n  }\n}\n")]
    [Arguments("{\"permissions\":{\"allow\":[\"mcp__demo__*\"]}}", "{\n  \"permissions\": {\n    \"allow\": []\n  }\n}\n")]
    public async Task EveryOccurrenceIsTakenOut(string before, string after)
    {
        await Assert.That(Text(ClaudeSettings.Unregister("settings.json", "demo")(Bytes(before)))).IsEqualTo(after);
    }

    [Test]
    [Arguments(null, "\uFEFF{\r\n\t\"permissions\": {\"allow\": [\"mcp__demo__*\"]},\r\n\t\"zz\": 1.0}")]
    [Arguments(null, "{\"permissions\":{\"ask\":[\"mcp__demo\"]}}")]
    [Arguments("approve", "\uFEFF{\r\n\t\"permissions\": {\"allow\": [\"mcp__demo__*\"]},\r\n\t\"zz\": 1.0}")]
    [Arguments("approve", "{\"zz\":1,\"zz\":2,\"permissions\":{\"allow\":[\"mcp__demo\"]}}")]
    [Arguments("unset", "\uFEFF{\r\n\t\"permissions\": {\"allow\": [\"mcp__other__*\"]},\r\n\t\"zz\": 1.0}")]
    [Arguments("unset", "{\"zz\":1}")]
    [Arguments("unregister", "\uFEFF{\r\n\t\"permissions\": {\"allow\": [\"mcp__demo\"]},\r\n\t\"zz\": 1.0}")]
    [Arguments("unregister", "{}")]
    public async Task AFileWithNothingToChangeIsNotWritten(string? option, string file)
    {
        var plan = option is "unregister" ? ClaudeSettings.Unregister("settings.json", "demo") : ClaudeSettings.Register(option, "settings.json", "demo");

        await Assert.That(plan(Bytes(file))).IsEqualTo(Planned.Unchanged);
    }

    /// <summary>Claude Code reads the last one too. A write would lose the other.</summary>
    [Test]
    [Arguments("{\"permissions\":{\"allow\":[\"mcp__demo__*\"]},\"permissions\":{\"allow\":[]}}", "none")]
    [Arguments("{\"permissions\":{\"allow\":[\"mcp__demo__*\"],\"allow\":[]}}", "none")]
    [Arguments("{\"env\":{\"A\":\"1\",\"\\u0041\":\"2\"}}", "none")]
    [Arguments("{\"permissions\":{\"ask\":[]},\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "ask")]
    public async Task OfAKeyNamedTwiceTheLastCountsAndTheFileIsNotWritten(string file, string word)
    {
        await Assert.That(ClaudeSettings.Of(Bytes(file), "settings.json", "demo").Word).IsEqualTo(word);

        var planned = ClaudeSettings.Register("approve", "settings.json", "demo")(Bytes(file));

        await Assert.That(planned.Bytes).IsNull();
        await Assert.That(planned.Problem!).StartsWith("'settings.json' ");
        await Assert.That(planned.Problem!).Contains("Duplicate");
    }

    [Test]
    [Arguments("{\n  // a comment\n  \"model\": \"opus\"\n}\n", "reading stops at line 2, byte 3")]
    [Arguments("{\n  \"model\": \"opus\",\n}\n", "reading stops at line 3, byte 1")]
    [Arguments("[\"mcp__demo__*\"]", "does not hold a JSON object")]
    [Arguments("null", "does not hold a JSON object")]
    [Arguments("", "it is empty")]
    [Arguments(" \r\n", "it is empty")]
    [Arguments("{} {}", "reading stops at line 1, byte 4")]
    [Arguments("{\"permissions\": \"all\"}", "'permissions' is not an object")]
    [Arguments("{\"permissions\": null}", "'permissions' is not an object")]
    [Arguments("{\"permissions\": {\"allow\": {}}}", "'permissions.allow' is not an array")]
    [Arguments("{\"permissions\": {\"allow\": [\"mcp__demo__*\"], \"ask\": \"x\"}}", "'permissions.ask' is not an array")]
    public async Task AFileOfAnotherKindIsRefused(string file, string reason) => await RefusedAsync(Bytes(file), reason);

    /// <summary>Written again with its indentation, a few kilobytes of such a file would be megabytes.</summary>
    [Test]
    public async Task AFileNestedTooDeepIsRefused() =>
        await RefusedAsync(Bytes("{\"zz\":" + new string('[', 5000) + new string(']', 5000) + "}"), "reading stops at line 1, byte ");

    /// <summary>What is not UTF-8 is in a value, in a name, and in the whole file, which is UTF-16.</summary>
    [Test]
    [Arguments("7B227065726D697373696F6E73223A7B22616C6C6F77223A5B22FF225D7D7D")]
    [Arguments("7B22C328223A317D")]
    [Arguments("FFFE7B007D00")]
    public async Task AFileThatIsNotUtf8IsRefused(string hex) => await RefusedAsync(Convert.FromHexString(hex), "not UTF-8");

    /// <summary>UTF-8 cannot hold an escaped half of a surrogate pair, so a file with one is refused.</summary>
    [Test]
    [Arguments("{\"permissions\":{\"allow\":[\"\\ud800\"]}}")]
    [Arguments("{\"zz\":{\"deep\":[\"a\\udc00b\"]}}")]
    [Arguments("{\"\\ud800\":1}")]
    [Arguments("{\"zz\":{\"a long name with \\ud800 in it\":1}}")]
    public async Task HalfASurrogatePairIsNeverWrittenAsSomethingElse(string file)
    {
        var planned = ClaudeSettings.Register(null, "settings.json", "demo")(Bytes(file));

        await Assert.That(planned.Bytes).IsNull();
        await Assert.That(planned.Problem!).StartsWith("'settings.json' ");
    }

    /// <summary>The published executable has no reflection to fall back on. .NET reads 64 levels deep unless it is asked for more, and the second file has 900.</summary>
    [Test]
    public async Task ThePublishedExecutableEditsAFileWithContent()
    {
        using var scratch = Scratch.Create("settings-json");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var server = Scratch.Write(scratch.In("apps", "demo-mcp.exe"));
        var settings = Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, "settings.json");

        await File.WriteAllTextAsync(settings, "{\"zz\":[1.0,true,null,\"\u00EB \U0001F600\"],\"permissions\":{\"allow\":[\"x\"],\"ask\":[\"mcp__demo\"]}}");

        string[] approve = ["register", "--name", "demo", "--harness", "claude-code", "--tool-approval", "approve", .. fakes.Arguments, "--", server];
        var register = await Tool.RunAsync(sandbox, approve);
        var registered = await File.ReadAllTextAsync(settings);
        var unregister = await Tool.RunAsync(sandbox, ["unregister", "--name", "demo", "--harness", "claude-code", "--owned-root", scratch.In("apps"), .. fakes.Arguments]);

        const string Start = "{\n  \"zz\": [\n    1.0,\n    true,\n    null,\n    \"\u00EB \U0001F600\"\n  ],\n  \"permissions\": {\n    \"allow\": [\n      \"x\"";
        const string End = "\n    ],\n    \"ask\": []\n  }\n}\n";

        await Assert.That(register.ExitCode).IsEqualTo(0);
        await Assert.That(registered).IsEqualTo(Start + ",\n      \"" + Rule + "\"" + End);
        await Assert.That(unregister.ExitCode).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo(Start + End);

        var deep = new string('[', 900) + new string(']', 900);

        await File.WriteAllTextAsync(settings, "{\"zz\":" + deep + "}");

        await Assert.That((await Tool.RunAsync(sandbox, approve)).ExitCode).IsEqualTo(0);
        await Assert.That(string.Concat((await File.ReadAllTextAsync(settings)).Split(' ', '\n'))).IsEqualTo("{\"zz\":" + deep + ",\"permissions\":{\"allow\":[\"" + Rule + "\"]}}");
    }

    /// <summary>Every edit and a read give the file's name and this reason.</summary>
    private static async Task RefusedAsync(byte[] bytes, string reason)
    {
        Planned[] edits =
        [
            ClaudeSettings.Register(null, "settings.json", "demo")(bytes),
            ClaudeSettings.Register("approve", "settings.json", "demo")(bytes),
            ClaudeSettings.Register("unset", "settings.json", "demo")(bytes),
            ClaudeSettings.Unregister("settings.json", "demo")(bytes),
        ];

        foreach (var problem in edits.Select(edit => edit.Bytes is null ? edit.Problem : "written").Append(ClaudeSettings.Of(bytes, "settings.json", "demo").Problem))
        {
            await Assert.That(problem!).StartsWith("'settings.json' ");
            await Assert.That(problem!).Contains(reason);
        }
    }

    private static string Registered(string? before) => Text(ClaudeSettings.Register(null, "settings.json", "demo")(before is null ? null : Bytes(before)));

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(Planned planned) => planned.Bytes is { } bytes ? Encoding.UTF8.GetString(bytes) : throw new InvalidOperationException(planned.Problem ?? "nothing changed");
}
