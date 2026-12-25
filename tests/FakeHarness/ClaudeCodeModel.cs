// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.Json.Nodes;

namespace RegisterAI.FakeHarness;

/// <summary>
/// A model of Claude Code's MCP commands: <c>mcp add</c> and <c>mcp remove</c> edit the same
/// JSON file the real one edits.
/// </summary>
internal static class ClaudeCodeModel
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Answers one call.</summary>
    /// <param name="arguments">The argument vector.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="variable">Reads the environment it runs with.</param>
    /// <returns>What it printed and exited with.</returns>
    public static ModelOutcome Run(IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(variable);

        if (arguments is ["--version"])
        {
            return new ModelOutcome(0, "2.1.999 (Claude Code)\n", string.Empty);
        }

        if (arguments.Count < 3 || arguments[0] != "mcp" || arguments[1] is not ("add" or "remove"))
        {
            return new ModelOutcome(1, string.Empty, "error: unknown command\n");
        }

        // claude mcp add [options] <name> <command> [args...], where -e takes every
        // value up to the next option: a name written after -e is read as a value.
        var scope = "local";
        var environment = new JsonObject();
        var positional = new List<string>();

        for (var index = 2; index < arguments.Count; index++)
        {
            var argument = arguments[index];

            if (argument is "--")
            {
                positional.AddRange(arguments.Skip(index + 1));
                break;
            }

            if (argument is "-s" or "--scope")
            {
                scope = index + 1 < arguments.Count ? arguments[++index] : scope;
                continue;
            }

            if (argument is "-e" or "--env")
            {
                while (index + 1 < arguments.Count && !arguments[index + 1].StartsWith('-'))
                {
                    var pair = arguments[++index];
                    var equals = pair.IndexOf('=', StringComparison.Ordinal);

                    if (equals <= 0)
                    {
                        return new ModelOutcome(1, string.Empty, $"Invalid environment variable format: {pair}, environment variables should be added as: -e KEY1=value1 -e KEY2=value2\n");
                    }

                    environment[pair[..equals]] = pair[(equals + 1)..];
                }

                continue;
            }

            positional.Add(argument);
        }

        if (scope is not "user")
        {
            return new ModelOutcome(1, string.Empty, $"The fake harness models user scope only, not '{scope}'.\n");
        }

        var file = Path.Combine(variable("CLAUDE_CONFIG_DIR") ?? variable("USERPROFILE") ?? workingDirectory, ".claude.json");

        if (positional.Count is 0)
        {
            return new ModelOutcome(1, string.Empty, "error: missing required argument 'name'\n");
        }

        var name = positional[0];
        var root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file))!.AsObject() : [];
        var servers = root["mcpServers"] as JsonObject;

        if (arguments[1] is "remove")
        {
            if (servers is null || !servers.Remove(name))
            {
                return new ModelOutcome(1, string.Empty, $"No MCP server named \"{name}\" in {scope} scope\n");
            }

            File.WriteAllText(file, root.ToJsonString(Indented) + "\n");

            return new ModelOutcome(0, $"Removed MCP server {name} from {scope} config\nFile modified: {file}\n", string.Empty);
        }

        if (positional.Count < 2)
        {
            return new ModelOutcome(1, string.Empty, "error: missing required argument 'commandOrUrl'\n");
        }

        if (servers is not null && servers.ContainsKey(name))
        {
            return new ModelOutcome(1, string.Empty, $"MCP server {name} already exists in {scope} config\n");
        }

        if (servers is null)
        {
            servers = [];
            root["mcpServers"] = servers;
        }

        servers[name] = new JsonObject
        {
            ["type"] = "stdio",
            ["command"] = positional[1],
            ["args"] = new JsonArray([.. positional.Skip(2).Select(argument => (JsonNode)argument)]),
            ["env"] = environment,
        };

        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, root.ToJsonString(Indented) + "\n");

        return new ModelOutcome(
            0,
            $"Added stdio MCP server {name} with command: {positional[1]} {string.Join(' ', positional.Skip(2))} to {scope} config\nFile modified: {file}\n",
            string.Empty);
    }
}
