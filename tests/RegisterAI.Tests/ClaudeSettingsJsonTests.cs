// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using RegisterAI.Harnesses.ClaudeCode;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The text of Claude Code's settings.json after an edit: the format Claude Code gives the
/// file itself, with every key and value kept in its place, and no write of a file that
/// needs none or that would lose something.
/// </summary>
internal sealed class ClaudeSettingsJsonTests
{
    private const string Rule = "mcp__demo__*";
    private const string Approved = "{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n";

    /// <summary>
    /// Two spaces, line feeds, one at the end, no byte order mark, each element on a line of
    /// its own and an empty object or array closed at once: what Claude Code 2.1.358 made of
    /// the same files on 2026-12-25. What is missing is made after what is there.
    /// </summary>
    /// <param name="before">The file, or null when there is none.</param>
    /// <param name="after">The file with the rule.</param>
    /// <returns>The test.</returns>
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

    /// <summary>
    /// A string is written with the characters it has, and escaped only where JavaScript's
    /// JSON.stringify escapes: a quote, a backslash and what is below a space, as Claude Code
    /// 2.1.358 wrote the same text.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AStringKeepsItsCharacters()
    {
        const string Plain = "e\u00EB \u20AC \U0001F600 \u00A0 \u3000 \u007F \u2028\u2029 \uE000 \u0378 <a href='x'> & + `";

        var written = Registered("{\"zz\":\"" + Plain + "\",\"zzescaped\":\"\\u00eb \\u001b \\u0000 \\b\\f\\n\\r\\t \\\" \\\\ \\/ \\u007f \\ud83d\\ude00 \\u003c \\u0027\",\"zz\u00EB\U0001F600\":1}");

        await Assert.That(written).StartsWith("{\n  \"zz\": \"" + Plain + "\",\n  \"zzescaped\": \"\u00EB \\u001b \\u0000 \\b\\f\\n\\r\\t \\\" \\\\ / \u007F \U0001F600 < '\",\n  \"zz\u00EB\U0001F600\": 1,\n");
    }

    /// <summary>A number keeps its text, where Claude Code's own write makes 1 of 1.0 and rounds a long integer; so does one in a list that is edited.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ANumberKeepsItsText()
    {
        await Assert.That(Registered("{\"zz\":[1.0,1e3,-0,12345678901234567890,0.10,1E+2],\"permissions\":{\"allow\":[1.0,null,\"x\"]}}"))
            .IsEqualTo("{\n  \"zz\": [\n    1.0,\n    1e3,\n    -0,\n    12345678901234567890,\n    0.10,\n    1E+2\n  ],\n  \"permissions\": {\n    \"allow\": [\n      1.0,\n      null,\n      \"x\",\n      \"mcp__demo__*\"\n    ]\n  }\n}\n");
    }

    /// <summary>Every occurrence of the rule goes, and the list stays, also when it is empty then.</summary>
    /// <param name="before">The file.</param>
    /// <param name="after">The file without the rule.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{\"permissions\":{\"allow\":[\"mcp__demo__*\",1,\"x\",\"mcp__demo__*\"]}}", "{\n  \"permissions\": {\n    \"allow\": [\n      1,\n      \"x\"\n    ]\n  }\n}\n")]
    [Arguments("{\"permissions\":{\"allow\":[\"mcp__demo__*\"]}}", "{\n  \"permissions\": {\n    \"allow\": []\n  }\n}\n")]
    public async Task EveryOccurrenceIsTakenOut(string before, string after)
    {
        await Assert.That(Text(ClaudeSettings.Unregister("settings.json", "demo")(Bytes(before)))).IsEqualTo(after);
    }

    /// <summary>A file in which nothing has to change is not written, whatever its format and also when it names a key twice.</summary>
    /// <param name="option">The <c>--tool-approval</c> word, null for none, or <c>unregister</c>.</param>
    /// <param name="file">The file.</param>
    /// <returns>The test.</returns>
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

    /// <summary>
    /// A key named twice reads as its last occurrence, as Claude Code reads it, and a file
    /// with one anywhere is not written, because one of the two would be lost.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="word">How it approves the server.</param>
    /// <returns>The test.</returns>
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

    /// <summary>A file Claude Code does not read, and one whose permissions or a list in it is of another kind, is refused with the file's name and the reason, by every edit.</summary>
    /// <param name="file">The file.</param>
    /// <param name="reason">Words the reason holds.</param>
    /// <returns>The test.</returns>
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

    /// <summary>A file nested more than a thousand deep is refused: written again with its indentation, a few kilobytes of it would be megabytes.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AFileNestedTooDeepIsRefused() =>
        await RefusedAsync(Bytes("{\"zz\":" + new string('[', 5000) + new string(']', 5000) + "}"), "reading stops at line 1, byte ");

    /// <summary>A file that is not UTF-8, in a value, in a name or as a whole, is refused by every edit and nothing is thrown.</summary>
    /// <param name="hex">The file's bytes.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("7B227065726D697373696F6E73223A7B22616C6C6F77223A5B22FF225D7D7D")]
    [Arguments("7B22C328223A317D")]
    [Arguments("FFFE7B007D00")]
    public async Task AFileThatIsNotUtf8IsRefused(string hex) => await RefusedAsync(Convert.FromHexString(hex), "not UTF-8");

    /// <summary>An escaped half of a surrogate pair, which no UTF-8 text can hold, is never written as something else: the file is refused, wherever the half is.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The test.</returns>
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

    /// <summary>
    /// The published executable, which has no reflection to fall back on, writes a file that
    /// has content already, and takes its rule out again. A file nested deeper than the 64
    /// levels .NET reads and the 1,000 it writes unless it is asked for more is edited too.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ThePublishedExecutableEditsAFileWithContent()
    {
        using var scratch = Scratch.Create("settings-json");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var server = Path.Combine(Directory.CreateDirectory(scratch.In("apps")).FullName, "demo-mcp.exe");
        var settings = Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, "settings.json");

        await File.WriteAllTextAsync(server, "a server");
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

    /// <summary>Every edit, and a read, says why nothing is made of the file.</summary>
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
