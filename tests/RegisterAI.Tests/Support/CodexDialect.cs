// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.Harnesses.Codex;

namespace RegisterAI.Tests.Support;

/// <summary>
/// What a Codex answers to the commands register uses for an entry's settings, as one
/// line, so that the fake and the real harness can be held to the same line.
/// </summary>
internal static class CodexDialect
{
    /// <summary>
    /// The line, as codex-cli 0.178.0-alpha.5 answered it on 2026-12-15: every write
    /// taken, the three refusals with code -32600, an exit of 0 when its input ends, no
    /// plugin sync started with the arguments RegisterAI starts it with, the settings
    /// printed back after the entry's <c>env</c> line, the override refused for a name
    /// with no entry, and the settings gone after the add.
    /// </summary>
    public const string Expected = "add 0 | app-server ok ok ok ok ok -32600/bad-word -32600/no-server -32600/no-method exit 0 | plugin-sync not-started | get 0 approve 60 700 after-env | get-absent 1 invalid-transport | plain-get-absent 1 no-server | re-add 0 | get 0 - - -";

    /// <summary>
    /// Adds an entry, writes its three settings through <c>codex app-server</c>, started
    /// with RegisterAI's arguments, over its pipes with a bad word, a server that does not
    /// exist and a method that does not exist beside them, looks for the plugin sync's
    /// folder in the home, reads the settings with <c>codex mcp get</c>, and adds the entry
    /// again.
    /// </summary>
    /// <param name="codex">The harness.</param>
    /// <param name="scratch">A scratch folder of its own, which becomes its home.</param>
    /// <returns>The line.</returns>
    public static async Task<string> SettingsHeardAsync(string codex, Scratch scratch)
    {
        ArgumentNullException.ThrowIfNull(scratch);

        var sandbox = Tool.Sandbox(scratch);
        var environment = sandbox.Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);

        async Task<string> say(params string[] arguments)
        {
            var run = await Child.RunAsync(codex, arguments, TimeSpan.FromSeconds(60), scratch.Folder, sandbox);

            return run.ExitCode + " " + (run.Output + run.Error).Trim();
        }

        var added = await say("mcp", "add", "demo", "--", @"C:\Apps\Demo\demo-mcp.exe");
        var answers = new List<string>();
        var outcome = await new ProcessConverser().ConverseAsync(
            codex,
            CodexAppServer.Arguments,
            scratch.Folder,
            environment,
            TimeSpan.FromSeconds(60),
            async (conversation, token) =>
            {
                async Task<string> ask(int id, string method, string parameters)
                {
                    if (!await conversation.SendAsync($"{{\"id\":{id},\"method\":\"{method}\",\"params\":{parameters}}}", token))
                    {
                        return "input-closed";
                    }

                    while (await conversation.ReceiveAsync(token) is { } line)
                    {
                        var message = JsonNode.Parse(line)!;

                        if (message["method"] is null && message["id"]?.GetValue<int>() == id)
                        {
                            return message["error"] is { } error ? Refusal(error) : "ok";
                        }
                    }

                    return "output-closed";
                }

                static string write(string keyPath, string value) =>
                    $"{{\"keyPath\":\"{keyPath}\",\"value\":{value},\"mergeStrategy\":\"replace\"}}";

                answers.Add(await ask(0, "initialize", "{\"clientInfo\":{\"name\":\"registerai-tests\",\"title\":null,\"version\":\"0.0.0\"}}"));
                _ = await conversation.SendAsync("{\"method\":\"initialized\"}", token);
                answers.Add(await ask(1, "config/value/write", write("mcp_servers.demo.default_tools_approval_mode", "\"approve\"")));
                answers.Add(await ask(2, "config/value/write", write("mcp_servers.demo.startup_timeout_sec", "60")));
                answers.Add(await ask(3, "config/value/write", write("mcp_servers.demo.startup_timeout_ms", "null")));
                answers.Add(await ask(4, "config/value/write", write("mcp_servers.demo.tool_timeout_sec", "700")));
                answers.Add(await ask(5, "config/value/write", write("mcp_servers.demo.default_tools_approval_mode", "\"bogus\"")));
                answers.Add(await ask(6, "config/value/write", write("mcp_servers.missing.tool_timeout_sec", "700")));
                answers.Add(await ask(7, "config/nonexistent", "{}"));
            });

        // The plugin sync takes a lock under .tmp in the home before it starts git.
        var synced = Directory.Exists(Path.Combine(environment["CODEX_HOME"], ".tmp"));
        var got = await say("-c", "mcp_servers.demo.enabled=true", "mcp", "get", "demo");
        var gotAbsent = await say("-c", "mcp_servers.absent.enabled=true", "mcp", "get", "absent");
        var plainAbsent = await say("mcp", "get", "absent");
        var readded = await say("mcp", "add", "demo", "--", @"C:\Apps\Demo\demo-mcp.exe");
        var gotAgain = await say("-c", "mcp_servers.demo.enabled=true", "mcp", "get", "demo");

        return string.Join(
            " | ",
            "add " + added[..1],
            "app-server " + string.Join(' ', answers) + " exit " + (outcome.TimedOut ? "timed-out" : outcome.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"),
            "plugin-sync " + (synced ? "started" : "not-started"),
            "get " + got[..1] + " " + Settings(got) + " " + Placement(got),
            "get-absent " + gotAbsent[..1] + (gotAbsent.Contains("invalid transport", StringComparison.Ordinal) ? " invalid-transport" : " ?"),
            "plain-get-absent " + plainAbsent[..1] + (plainAbsent.Contains("No MCP server named 'absent' found", StringComparison.Ordinal) ? " no-server" : " ?"),
            "re-add " + readded[..1],
            "get " + gotAgain[..1] + " " + Settings(gotAgain));
    }

    /// <summary>The three settings as RegisterAI reads them from what <c>codex mcp get</c> printed.</summary>
    private static string Settings(string said)
    {
        var settings = CodexSettings.FromGet(said[2..], "demo");

        return settings.Problem is { } problem ? "unread: " + problem : string.Join(' ', CodexSetting.All.Select(setting => setting.In(settings) ?? "-"));
    }

    /// <summary>
    /// Where the settings stand in what <c>codex mcp get</c> printed. After the
    /// <c>env</c> line, an argument holding a line break comes before them, which is why
    /// RegisterAI reads each key only below that line.
    /// </summary>
    private static string Placement(string said)
    {
        var lines = said.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var env = lines.FindIndex(line => line.StartsWith("  env:", StringComparison.Ordinal));
        var settings = lines
            .Select((line, index) => (line, index))
            .Where(each => CodexSetting.All.Any(setting => each.line.StartsWith("  " + setting.Key + ":", StringComparison.Ordinal)))
            .Select(each => each.index)
            .ToList();

        return settings.Count == 0 ? "no-settings" : env >= 0 && settings.TrueForAll(index => index > env) ? "after-env" : "before-env";
    }

    /// <summary>A refusal as its code and the words that say which refusal it is.</summary>
    private static string Refusal(JsonNode error)
    {
        var message = error["message"]?.GetValue<string>() ?? string.Empty;
        var kind = message switch
        {
            _ when message.Contains("unknown variant `bogus`", StringComparison.Ordinal) => "bad-word",
            _ when message.Contains("invalid transport", StringComparison.Ordinal) => "no-server",
            _ when message.Contains("unknown variant `config/nonexistent`", StringComparison.Ordinal) => "no-method",
            _ => "?",
        };

        return error["code"]?.ToJsonString() + "/" + kind;
    }
}
