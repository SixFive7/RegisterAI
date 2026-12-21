// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// The fake Codex writes config.toml the way codex-cli 0.179.0-alpha.5.1 wrote it in
/// scratch homes on 2026-12-21: each text below is what the real one left after the same
/// commands and messages, byte for byte.
/// </summary>
internal sealed class FakeCodexTomlTests
{
    private const string Command = @"C:\Apps\Demo\demo.exe";

    /// <summary>
    /// An add appends the server's table after the file's other lines, with its variables
    /// in a table of their own; an add of the same name writes a new table in the old one's
    /// place; a remove takes the tables out and leaves every other line.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AddAndRemoveWriteTheTablesAsTheRealCodexDoes()
    {
        using var scratch = Scratch.Create("faketoml-add");
        var home = Directory.CreateDirectory(scratch.In("home")).FullName;
        var file = Path.Combine(home, ClientModel.CodexStateFile);

        await File.WriteAllTextAsync(file, "model = \"x\"\n\n[other]\nk = 1\n");

        async Task<string> run(params string[] arguments)
        {
            var outcome = ClientModel.Run("codex.exe", arguments, home, name => name is "CODEX_HOME" ? home : null);

            await Assert.That(outcome.ExitCode).IsEqualTo(0).Because(outcome.Error);

            return await File.ReadAllTextAsync(file);
        }

        await Assert.That(await run("mcp", "add", "demo", "--env", "A=1", "--env", "B=2", "--", Command, "--stdio"))
            .IsEqualTo("model = \"x\"\n\n[other]\nk = 1\n\n[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\nargs = [\"--stdio\"]\n\n[mcp_servers.demo.env]\nA = \"1\"\nB = \"2\"\n");
        await Assert.That(await run("mcp", "add", "second", "--", Command))
            .IsEqualTo("model = \"x\"\n\n[other]\nk = 1\n\n[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\nargs = [\"--stdio\"]\n\n[mcp_servers.demo.env]\nA = \"1\"\nB = \"2\"\n\n[mcp_servers.second]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\n");
        await Assert.That(await run("mcp", "add", "demo", "--", Command))
            .IsEqualTo("model = \"x\"\n\n[other]\nk = 1\n\n[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\n\n[mcp_servers.second]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\n");
        await Assert.That(await run("mcp", "remove", "demo"))
            .IsEqualTo("model = \"x\"\n\n[other]\nk = 1\n\n[mcp_servers.second]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\n");
    }

    /// <summary>
    /// The app-server writes a key into the server's table where it stands, puts a new
    /// table of the server right after the server's own, before any other table, and takes
    /// out a table it is told to remove.
    /// </summary>
    /// <param name="before">The file before the conversation.</param>
    /// <param name="edits">The writes, in order: a batch when it starts with <c>batch</c>.</param>
    /// <param name="after">What the real one left.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\n",
        "approve 700",
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\ndefault_tools_approval_mode = \"approve\"\ntool_timeout_sec = 700\n")]
    [Arguments(
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\nargs = []\nenabled = false\n\n[mcp_servers.demo.env]\nOLD = \"1\"\n\n[mcp_servers.demo.tools.send]\napproval_mode = \"prompt\"\n",
        "batch C:\\Apps\\Demo\\demo2.exe --stdio NEW=2,B=3",
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo2.exe'\nargs = [\"--stdio\"]\nenabled = false\n\n[mcp_servers.demo.env]\nNEW = \"2\"\nB = \"3\"\n\n[mcp_servers.demo.tools.send]\napproval_mode = \"prompt\"\n")]
    [Arguments(
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\n\n[mcp_servers.demo.env]\nOLD = \"1\"\n",
        "batch C:\\Apps\\Demo\\demo.exe - -",
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\nargs = []\n")]
    [Arguments(
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\n",
        "batch C:\\Apps\\Demo\\demo.exe a NEW=2",
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\nargs = [\"a\"]\n\n[mcp_servers.demo.env]\nNEW = \"2\"\n")]
    [Arguments(
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\n\n[other]\nk = 1\n",
        "batch C:\\Apps\\Demo\\demo.exe - NEW=2|approve",
        "[mcp_servers.demo]\ncommand = 'C:\\Apps\\Demo\\demo.exe'\nargs = []\ndefault_tools_approval_mode = \"approve\"\n\n[mcp_servers.demo.env]\nNEW = \"2\"\n\n[other]\nk = 1\n")]
    public async Task TheAppServerWritesTheTablesAsTheRealCodexDoes(string before, string edits, string after)
    {
        ArgumentNullException.ThrowIfNull(edits);

        using var scratch = Scratch.Create("faketoml-talk");
        var home = Directory.CreateDirectory(scratch.In("home")).FullName;
        var file = Path.Combine(home, ClientModel.CodexStateFile);

        await File.WriteAllTextAsync(file, before);

        var server = AppServerModel.Start("codex.exe", ["-c", "features.plugins=false", "app-server"], home, name => name is "CODEX_HOME" ? home : null, out var refused);

        await Assert.That(refused).IsNull();
        await Assert.That(server!.Answer("{\"id\":0,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"RegisterAI\",\"title\":null,\"version\":\"0.0.0\"}}}").Count).IsEqualTo(2);

        var id = 1;

        foreach (var part in edits.Split('|'))
        {
            var words = part.Split(' ');
            JsonObject message;

            if (words[0] is "batch")
            {
                JsonNode? environment = words[3] is "-" ? null : new JsonObject([.. words[3].Split(',').Select(pair => KeyValuePair.Create(pair.Split('=')[0], (JsonNode?)pair.Split('=')[1]))]);
                JsonArray arguments = words[2] is "-" ? [] : [words[2]];

                message = Message(id++, "config/batchWrite", new JsonObject
                {
                    ["edits"] = new JsonArray(
                        Edit("mcp_servers.demo.command", words[1]),
                        Edit("mcp_servers.demo.args", arguments),
                        Edit("mcp_servers.demo.env", environment)),
                });
            }
            else
            {
                message = Message(id++, "config/value/write", Edit("mcp_servers.demo.default_tools_approval_mode", words[0]));

                if (words.Length > 1)
                {
                    await Assert.That(server.Answer(message.ToJsonString()).Single()).DoesNotContain("\"error\"");
                    message = Message(id++, "config/value/write", Edit("mcp_servers.demo.tool_timeout_sec", int.Parse(words[1], System.Globalization.CultureInfo.InvariantCulture)));
                }
            }

            await Assert.That(server.Answer(message.ToJsonString()).Single()).DoesNotContain("\"error\"");
        }

        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(after);
    }

    private static JsonObject Edit(string keyPath, JsonNode? value) => new()
    {
        ["keyPath"] = keyPath,
        ["value"] = value,
        ["mergeStrategy"] = "replace",
    };

    private static JsonObject Message(int id, string method, JsonObject parameters) => new()
    {
        ["id"] = id,
        ["method"] = method,
        ["params"] = parameters,
    };
}
