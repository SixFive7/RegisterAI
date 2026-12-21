// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;

namespace RegisterAI.Tests;

/// <summary>
/// One string element added to a JSON array or taken out of it, as text: every other byte
/// stays, the objects on the way are made in the file's own style, and a file Claude Code
/// would not read is refused.
/// </summary>
internal sealed class JsonTextTests
{
    private static readonly string[] Allow = ["permissions", "allow"];
    private static readonly string[] Enabled = ["enabledMcpjsonServers"];

    /// <summary>
    /// The element goes after the last one, on a line of its own like it, and the byte
    /// order mark, the line ends, the indentation, the order and the members this tool
    /// does not know stay as they were.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnElementIsAddedAndEveryOtherByteStays()
    {
        var before = Bytes("{\r\n    \"zzUnknown\": {\"keep\": [1, 2, 3]},\r\n    \"permissions\": {\r\n        \"allow\": [\r\n            \"mcp__other__*\"\r\n        ],\r\n        \"futureKey\": true\r\n    },\r\n    \"model\": \"sonnet\"\r\n}\r\n", bom: true);

        await Assert.That(Added(before)).IsEqualTo(Text(Bytes("{\r\n    \"zzUnknown\": {\"keep\": [1, 2, 3]},\r\n    \"permissions\": {\r\n        \"allow\": [\r\n            \"mcp__other__*\",\r\n            \"mcp__demo__*\"\r\n        ],\r\n        \"futureKey\": true\r\n    },\r\n    \"model\": \"sonnet\"\r\n}\r\n", bom: true)));
    }

    /// <summary>The objects and the array on the way are made where they are missing, indented like the file around them.</summary>
    /// <param name="before">The file.</param>
    /// <param name="after">The file with the element.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{}\n", "{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n")]
    [Arguments("{\n  \"model\": \"opus\"\n}\n", "{\n  \"model\": \"opus\",\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n")]
    [Arguments("{\n    \"permissions\": {}\n}\n", "{\n    \"permissions\": {\n        \"allow\": [\n            \"mcp__demo__*\"\n        ]\n    }\n}\n")]
    [Arguments("{\n  \"permissions\": {\n    \"deny\": []\n  }\n}\n", "{\n  \"permissions\": {\n    \"deny\": [],\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n")]
    [Arguments("{\n  \"permissions\": {\n    \"allow\": []\n  }\n}\n", "{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n")]
    [Arguments("{\n\t\"model\": \"opus\"\n}\n", "{\n\t\"model\": \"opus\",\n\t\"permissions\": {\n\t\t\"allow\": [\n\t\t\t\"mcp__demo__*\"\n\t\t]\n\t}\n}\n")]
    [Arguments("{\n  \"permissions\": {\"allow\": [\"a\"]}\n}\n", "{\n  \"permissions\": {\"allow\": [\"a\", \"mcp__demo__*\"]}\n}\n")]
    [Arguments("{\"model\":\"opus\"}", "{\"model\":\"opus\",\"permissions\":{\"allow\":[\"mcp__demo__*\"]}}")]
    [Arguments("{}", "{\"permissions\": {\"allow\": [\"mcp__demo__*\"]}}")]
    public async Task WhatIsMissingIsMadeInTheFilesOwnStyle(string before, string after)
    {
        await Assert.That(Added(Bytes(before))).IsEqualTo(after);
    }

    /// <summary>An element the array holds already leaves the very same bytes, and a member named twice is read and written as its last occurrence.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnElementThereAlreadyChangesNothingAndTheLastOfTwoMembersCounts()
    {
        var there = Bytes("{\n  \"permissions\": {\n    \"allow\": [\"mcp__demo__*\"]\n  }\n}\n");
        var text = JsonText.Parse(there, out _)!;

        await Assert.That(ReferenceEquals(text.Add(Allow, "mcp__demo__*", out _), there)).IsTrue();

        var twice = Bytes("{\"permissions\": {\"allow\": []}, \"permissions\": {\"allow\": [\"x\"]}}");
        var read = JsonText.Parse(twice, out _)!;

        await Assert.That(string.Join(' ', read.Strings(Allow, out _)!)).IsEqualTo("x");
        await Assert.That(Added(twice)).IsEqualTo("{\"permissions\": {\"allow\": []}, \"permissions\": {\"allow\": [\"x\", \"mcp__demo__*\"]}}");
    }

    /// <summary>A file Claude Code does not read, or one whose members on the way are of another kind, is refused with the reason, and nothing is made of it.</summary>
    /// <param name="before">The file.</param>
    /// <param name="reason">Words the reason holds.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{\n  // a comment\n  \"model\": \"opus\"\n}\n", "not JSON Claude Code reads")]
    [Arguments("{\n  \"model\": \"opus\",\n}\n", "not JSON Claude Code reads")]
    [Arguments("[\"mcp__demo__*\"]", "does not hold a JSON object")]
    [Arguments("", "empty")]
    [Arguments(" \r\n", "empty")]
    [Arguments("{\"permissions\": \"all\"}", "'permissions' is not an object")]
    [Arguments("{\"permissions\": {\"allow\": {}}}", "'permissions.allow' is not an array")]
    [Arguments("{} {}", "not JSON Claude Code reads")]
    public async Task AFileOfAnotherKindIsRefused(string before, string reason)
    {
        var bytes = Bytes(before);
        var text = JsonText.Parse(bytes, out var problem);
        var added = text?.Add(Allow, "mcp__demo__*", out problem);

        await Assert.That(added).IsNull();
        await Assert.That(problem!).Contains(reason);
    }

    /// <summary>
    /// A file that is not UTF-8, in a value, in a name or as a whole, and one holding an
    /// escaped half of a surrogate pair, which no UTF-8 text can hold, are refused with the
    /// reason, for a read, an addition and a removal alike, and nothing is thrown.
    /// </summary>
    /// <param name="hex">The file's bytes.</param>
    /// <param name="reason">Words the reason holds.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("7B227065726D697373696F6E73223A7B22616C6C6F77223A5B22FF225D7D7D", "not UTF-8")]
    [Arguments("7B22C328223A317D", "not UTF-8")]
    [Arguments("FFFE7B007D00", "not UTF-8")]
    [Arguments("7B227065726D697373696F6E73223A7B22616C6C6F77223A5B225C7564383030225D7D7D", "cannot be read as text")]
    [Arguments("7B225C7564383030223A317D", "cannot be read as text")]
    public async Task AFileThatIsNotUtf8TextIsRefusedAndNothingIsThrown(string hex, string reason)
    {
        var bytes = Convert.FromHexString(hex);
        var text = JsonText.Parse(bytes, out var parsed);
        var removed = JsonText.RemoveAll(bytes, Allow, _ => true, out var removing);

        await Assert.That(text).IsNull();
        await Assert.That(parsed!).Contains(reason);
        await Assert.That(removed).IsNull();
        await Assert.That(removing!).Contains(reason);
        await Assert.That(ClaudeSettings.Of(bytes, "settings.json", "demo").Problem!).Contains(reason);
        await Assert.That(ClaudeSettings.ServerOf(bytes, "settings.local.json", "demo").Problem!).Contains(reason);
        await Assert.That(ClaudeSettings.Register(null, "settings.json", "demo")(bytes).Bytes).IsNull();
        await Assert.That(ClaudeSettings.ApproveServer("settings.local.json", "demo")(bytes).Bytes).IsNull();
    }

    /// <summary>
    /// An element is taken out with the separator on one side of it, so the lines around
    /// it keep their shape; the only one leaves an empty array; every occurrence goes; and a
    /// path that does not exist leaves the very same bytes.
    /// </summary>
    /// <param name="before">The file.</param>
    /// <param name="after">The file without the element.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{\n  \"permissions\": {\n    \"allow\": [\n      \"a\",\n      \"mcp__demo__*\",\n      \"c\"\n    ]\n  }\n}\n", "{\n  \"permissions\": {\n    \"allow\": [\n      \"a\",\n      \"c\"\n    ]\n  }\n}\n")]
    [Arguments("{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\",\n      \"b\"\n    ]\n  }\n}\n", "{\n  \"permissions\": {\n    \"allow\": [\n      \"b\"\n    ]\n  }\n}\n")]
    [Arguments("{\n  \"permissions\": {\n    \"allow\": [\n      \"a\",\n      \"mcp__demo__*\"\n    ]\n  }\n}\n", "{\n  \"permissions\": {\n    \"allow\": [\n      \"a\"\n    ]\n  }\n}\n")]
    [Arguments("{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n", "{\n  \"permissions\": {\n    \"allow\": []\n  }\n}\n")]
    [Arguments("{\"permissions\": {\"allow\": [\"mcp__demo__*\", \"x\", \"mcp__demo__*\"]}}", "{\"permissions\": {\"allow\": [\"x\"]}}")]
    [Arguments("{\"model\": \"opus\"}", "{\"model\": \"opus\"}")]
    public async Task AnElementIsTakenOutWithItsSeparator(string before, string after)
    {
        var bytes = Bytes(before);
        var removed = JsonText.RemoveAll(bytes, Allow, value => value is "mcp__demo__*", out var problem);

        await Assert.That(problem).IsNull();
        await Assert.That(Text(removed!)).IsEqualTo(after);
    }

    /// <summary>Taking out of a member of another kind is refused with the reason.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TakingOutOfAMemberOfAnotherKindIsRefused()
    {
        var removed = JsonText.RemoveAll(Bytes("{\"permissions\": {\"allow\": \"mcp__demo__*\"}}"), Allow, value => value is "mcp__demo__*", out var problem);

        await Assert.That(removed).IsNull();
        await Assert.That(problem!).Contains("'permissions.allow' is not an array");
    }

    /// <summary>
    /// An array that is a member of the root, as Claude Code's list of approved project
    /// servers is, is made, added to and taken out of in the file's own style.
    /// </summary>
    /// <param name="before">The file.</param>
    /// <param name="added">The file with the element.</param>
    /// <param name="removed">That file with the element taken out again.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{}\n", "{\n  \"enabledMcpjsonServers\": [\n    \"demo\"\n  ]\n}\n", "{\n  \"enabledMcpjsonServers\": []\n}\n")]
    [Arguments("{\n  \"enabledPlugins\": {\n    \"x@y\": true\n  }\n}\n", "{\n  \"enabledPlugins\": {\n    \"x@y\": true\n  },\n  \"enabledMcpjsonServers\": [\n    \"demo\"\n  ]\n}\n", "{\n  \"enabledPlugins\": {\n    \"x@y\": true\n  },\n  \"enabledMcpjsonServers\": []\n}\n")]
    [Arguments("{\n  \"enabledMcpjsonServers\": [\n    \"other\"\n  ]\n}\n", "{\n  \"enabledMcpjsonServers\": [\n    \"other\",\n    \"demo\"\n  ]\n}\n", "{\n  \"enabledMcpjsonServers\": [\n    \"other\"\n  ]\n}\n")]
    [Arguments("{\"enabledMcpjsonServers\":[]}", "{\"enabledMcpjsonServers\":[\"demo\"]}", "{\"enabledMcpjsonServers\":[]}")]
    public async Task AnArrayAtTheRootIsMadeAddedToAndTakenOutOfInTheFilesOwnStyle(string before, string added, string removed)
    {
        var text = JsonText.Parse(Bytes(before), out var problem) ?? throw new InvalidOperationException(problem);
        var with = text.Add(Enabled, "demo", out problem) ?? throw new InvalidOperationException(problem);

        await Assert.That(Text(with)).IsEqualTo(added);
        await Assert.That(JsonText.Parse(with, out _)!.Strings(Enabled, out _)!).Contains("demo");
        await Assert.That(Text(JsonText.RemoveAll(with, Enabled, value => value is "demo", out _)!)).IsEqualTo(removed);
    }

    /// <summary>Only the literal true at a path is true: not false, a string, a number or a missing member, and of two members the last counts.</summary>
    /// <param name="file">The file.</param>
    /// <param name="expected">Whether it is true.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{\"enableAllProjectMcpServers\": true}", true)]
    [Arguments("{\"enableAllProjectMcpServers\": false}", false)]
    [Arguments("{\"enableAllProjectMcpServers\": \"true\"}", false)]
    [Arguments("{\"enableAllProjectMcpServers\": 1}", false)]
    [Arguments("{}", false)]
    [Arguments("{\"enableAllProjectMcpServers\": false, \"enableAllProjectMcpServers\": true}", true)]
    public async Task OnlyTheLiteralTrueIsTrue(string file, bool expected)
    {
        await Assert.That(JsonText.Parse(Bytes(file), out _)!.IsTrue(["enableAllProjectMcpServers"])).IsEqualTo(expected);
    }

    private static string Added(byte[] before)
    {
        var text = JsonText.Parse(before, out var problem) ?? throw new InvalidOperationException(problem);
        var added = text.Add(Allow, "mcp__demo__*", out problem) ?? throw new InvalidOperationException(problem);

        return Text(added);
    }

    private static byte[] Bytes(string text, bool bom = false) =>
        bom ? [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)] : Encoding.UTF8.GetBytes(text);

    /// <summary>The bytes as text, with a byte order mark spelled out so a comparison shows it.</summary>
    private static string Text(byte[] bytes) =>
        bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? "<bom>" + Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3) : Encoding.UTF8.GetString(bytes);
}
