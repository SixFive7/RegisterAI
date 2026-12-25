// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI;

/// <summary>
/// The contract as JSON, for a program or an agent: the verbs and options from the
/// table the parser reads, the harnesses, the published words, the exit codes and the
/// schema of every other document.
/// </summary>
internal static class Describe
{
    /// <summary>
    /// The JSON Schema of the documents status, register and unregister write, and of a
    /// usage error. The quoted placeholders are replaced with the published words, so the
    /// schema cannot list a word the tool does not use.
    /// </summary>
    private const string OutputSchema =
        """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "title": "RegisterAI status, register and unregister documents, and usage errors",
          "type": "object",
          "required": ["tool", "version", "schema", "verb", "dryRun", "exitCode", "error", "server", "results"],
          "properties": {
            "tool": { "const": "registerai" },
            "version": { "type": "string" },
            "schema": { "const": 2 },
            "verb": { "type": ["string", "null"], "description": "null when a usage error named no verb." },
            "dryRun": { "type": "boolean" },
            "exitCode": { "enum": "@EXITCODES@" },
            "error": { "type": ["string", "null"], "description": "Why the whole run failed, or null." },
            "server": {
              "oneOf": [
                { "type": "null" },
                {
                  "type": "object",
                  "required": ["name", "command", "args", "env"],
                  "properties": {
                    "name": { "type": "string" },
                    "command": { "type": ["string", "null"], "description": "The command after --, exactly as it arrived." },
                    "args": { "type": "array", "items": { "type": "string" } },
                    "env": { "type": "array", "items": { "type": "string" }, "description": "The names given with --env. Values are never echoed." }
                  }
                }
              ]
            },
            "results": {
              "type": "array",
              "description": "One per harness, claude-code first. status writes statusResult, register and unregister write changeResult. Empty in a usage error.",
              "items": { "oneOf": [{ "$ref": "#/$defs/statusResult" }, { "$ref": "#/$defs/changeResult" }] }
            }
          },
          "$defs": {
            "entry": {
              "type": "object",
              "required": ["state", "command", "args", "env", "resolvesTo", "enabled", "toolApproval", "codex"],
              "properties": {
                "state": { "enum": "@STATES@" },
                "command": { "type": ["string", "null"] },
                "args": { "type": "array", "items": { "type": "string" } },
                "env": { "type": "array", "items": { "type": "string" }, "description": "Variable names only." },
                "resolvesTo": { "type": ["string", "null"], "description": "The file the command names after the harness's own expansion and a PATH search for a bare name." },
                "enabled": { "type": ["boolean", "null"], "description": "Whether the harness has the entry switched on, read from codex mcp list. null for Claude Code, where there is no entry, and where Codex does not say." },
                "toolApproval": { "$ref": "#/$defs/toolApproval" },
                "codex": { "$ref": "#/$defs/settings" }
              }
            },
            "toolApproval": {
              "type": ["string", "null"],
              "description": "Whether the harness runs the server's tools without asking, in one word for every harness: approve, none when the entry says nothing, or another word the harness has for it: Codex's prompt, writes or auto, or Claude Code's ask or deny when a rule of that kind in the user's settings.json covers the server. For Claude Code it is read from that file. null for a foreign entry, where there is no entry, for unregister, after a write that failed, and when it could not be read."
            },
            "settings": {
              "description": "The settings of the caller's own Codex entry, read with codex mcp get by status and register. null for Claude Code, for a foreign entry, where there is no entry, for unregister, and after a write that failed.",
              "oneOf": [
                { "type": "null" },
                {
                  "type": "object",
                  "required": ["toolApproval", "startupTimeout", "toolTimeout", "error"],
                  "properties": {
                    "toolApproval": { "type": ["string", "null"], "description": "default_tools_approval_mode: auto, prompt, writes or approve, or null when it is not set. A word a newer Codex adds is passed on as it is." },
                    "startupTimeout": { "type": ["number", "null"], "description": "startup_timeout_sec in seconds, or null when it is not set." },
                    "toolTimeout": { "type": ["number", "null"], "description": "tool_timeout_sec in seconds, or null when it is not set." },
                    "error": { "type": ["string", "null"], "description": "Why the settings could not be read; the three values are then null and mean not known." }
                  }
                }
              ]
            },
            "advice": {
              "type": "object",
              "required": ["code", "text", "command"],
              "properties": {
                "code": { "enum": "@ADVICE@" },
                "text": { "type": "string" },
                "command": { "type": ["string", "null"], "description": "A command a person can run about it, or null." }
              }
            },
            "ran": {
              "type": "object",
              "required": ["argv", "exitCode", "timedOut"],
              "properties": {
                "argv": { "type": "array", "items": { "type": "string" }, "description": "The harness and its arguments, with --env values replaced by <redacted>." },
                "exitCode": { "type": ["integer", "null"] },
                "timedOut": { "type": "boolean" }
              }
            },
            "place": {
              "type": "object",
              "required": ["harness", "scope", "harnessPath", "config"],
              "properties": {
                "harness": { "enum": "@HARNESSES@" },
                "scope": { "const": "user" },
                "harnessPath": { "type": ["string", "null"], "description": "The harness executable used, or null when none was found." },
                "config": { "type": ["string", "null"], "description": "The file the entry lives in." }
              }
            },
            "statusResult": {
              "allOf": [{ "$ref": "#/$defs/place" }],
              "type": "object",
              "required": ["state", "command", "args", "env", "resolvesTo", "enabled", "toolApproval", "codex", "advice", "error"],
              "properties": {
                "state": { "enum": "@STATES@" },
                "command": { "type": ["string", "null"] },
                "args": { "type": "array", "items": { "type": "string" } },
                "env": { "type": "array", "items": { "type": "string" } },
                "resolvesTo": { "type": ["string", "null"] },
                "enabled": { "type": ["boolean", "null"] },
                "toolApproval": { "$ref": "#/$defs/toolApproval" },
                "codex": { "$ref": "#/$defs/settings" },
                "advice": { "type": "array", "items": { "$ref": "#/$defs/advice" } },
                "error": { "type": ["string", "null"], "description": "Why this is not all that was asked for, or null." }
              }
            },
            "changeResult": {
              "allOf": [{ "$ref": "#/$defs/place" }],
              "type": "object",
              "required": ["before", "action", "after", "ran", "said", "advice", "manual", "error"],
              "properties": {
                "before": { "$ref": "#/$defs/entry" },
                "action": { "enum": "@ACTIONS@" },
                "after": { "$ref": "#/$defs/entry", "description": "Read back after a write; predicted in a dry run." },
                "ran": { "type": "array", "items": { "$ref": "#/$defs/ran" } },
                "said": { "type": ["string", "null"], "description": "What the harness printed while writing, with --env values and what it repeats of a file redacted." },
                "advice": { "type": "array", "items": { "$ref": "#/$defs/advice" } },
                "manual": { "type": ["string", "null"], "description": "The PowerShell line that makes the same change by hand, with --env values as <value>." },
                "error": { "type": ["string", "null"], "description": "Why this is not all that was asked for, or null." }
              }
            }
          }
        }
        """;

    /// <summary>The schema with the published words in place.</summary>
    /// <returns>The JSON text.</returns>
    public static string Schema() =>
        OutputSchema
            .Replace("\"@EXITCODES@\"", "[" + string.Join(", ", Vocabulary.ExitCodes.Select(code => code.Code)) + "]", StringComparison.Ordinal)
            .Replace("\"@STATES@\"", Array(Vocabulary.States.Select(state => state.Word)), StringComparison.Ordinal)
            .Replace("\"@ACTIONS@\"", Array(Vocabulary.Actions.Select(action => action.Word)), StringComparison.Ordinal)
            .Replace("\"@ADVICE@\"", Array(Vocabulary.Advice.Select(advice => advice.Code)), StringComparison.Ordinal)
            .Replace("\"@HARNESSES@\"", Array(HarnessList.All.Select(harness => harness.Word)), StringComparison.Ordinal);

    /// <summary>The describe document.</summary>
    /// <returns>Its bytes.</returns>
    public static byte[] Document() =>
        Json.Document(writer =>
        {
            writer.WriteStartObject();
            writer.WriteHeader("describe");
            writer.WriteString("summary", "Registers a local MCP server with coding harnesses by running each harness's own command. It writes every entry through the agent's own command, never prompts, and never reads stdin. Every entry is the user's own and holds in every project. Claude Code has no command that approves a server or its tools, so RegisterAI adds one rule to the user's settings.json itself and keeps every other key and value in it. A Codex entry's settings are written through Codex's own app-server and read back. It writes nothing in the registry.");

            writer.WriteStartArray("verbs");
            foreach (var verb in CommandLine.Verbs)
            {
                WriteVerb(writer, verb);
            }

            writer.WriteEndArray();

            writer.WriteStartArray("harnesses");
            foreach (var harness in HarnessList.All)
            {
                writer.WriteStartObject();
                writer.WriteString("id", harness.Word);
                writer.WriteString("name", harness.Name);
                writer.WriteString("executable", harness.Executable);
                writer.WriteStrings("scopes", ["user"]);
                writer.WriteString("writes", HarnessList.Writes);
                writer.WriteString("reads", harness.Reads);
                writer.WriteStrings("expandsVariables", harness.ExpandsVariables);
                writer.WriteStartObject("config");
                writer.WriteString("user", harness.UserConfig);
                writer.WriteEndObject();
                writer.WriteStrings("search", harness.Search);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            WriteWords(writer, "states", Vocabulary.States.Select(state => (state.Word, state.Meaning)));
            WriteWords(writer, "actions", Vocabulary.Actions.Select(action => (action.Word, action.Meaning)));
            WriteWords(writer, "advice", Vocabulary.Advice.Select(advice => (advice.Code, advice.Meaning)));

            writer.WriteStartArray("exitCodes");
            foreach (var (code, name, meaning) in Vocabulary.ExitCodes)
            {
                writer.WriteStartObject();
                writer.WriteNumber("code", code);
                writer.WriteString("name", name);
                writer.WriteString("meaning", meaning);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("exitCodeOrder");
            foreach (var code in Vocabulary.ExitCodeOrder)
            {
                writer.WriteNumberValue(code);
            }

            writer.WriteEndArray();

            writer.WritePropertyName("output");
            using (var schema = JsonDocument.Parse(Schema()))
            {
                schema.RootElement.WriteTo(writer);
            }

            writer.WriteEndObject();
        });

    private static void WriteVerb(Utf8JsonWriter writer, VerbSpec verb)
    {
        writer.WriteStartObject();
        writer.WriteString("name", verb.Name);
        writer.WriteBoolean("writes", verb.Writes);
        writer.WriteString("summary", verb.Summary);
        writer.WriteString("usage", ("registerai " + verb.Name + " " + verb.Usage).TrimEnd());

        writer.WriteStartArray("options");
        foreach (var option in CommandLine.Options.Where(option => verb.Required.Contains(option.Name) || verb.Optional.Contains(option.Name)))
        {
            writer.WriteStartObject();
            writer.WriteString("name", option.Name);
            writer.WriteNullableString("value", option.Value);
            writer.WriteBoolean("required", verb.Required.Contains(option.Name));
            writer.WriteBoolean("repeatable", option.Repeatable);

            if (option.Values is { } values)
            {
                writer.WriteStrings("values", values);
            }
            else
            {
                writer.WriteNull("values");
            }

            writer.WriteString("summary", option.Summary);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        writer.WriteString("tail", verb.Tail switch
        {
            Tail.Required => "required",
            Tail.Optional => "optional",
            _ => "none",
        });

        writer.WriteStartArray("examples");
        foreach (var example in verb.Examples)
        {
            writer.WriteStartArray();
            foreach (var argument in example)
            {
                writer.WriteStringValue(argument);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteWords(Utf8JsonWriter writer, string name, IEnumerable<(string Word, string Meaning)> words)
    {
        writer.WriteStartArray(name);

        foreach (var (word, meaning) in words)
        {
            writer.WriteStartObject();
            writer.WriteString("name", word);
            writer.WriteString("meaning", meaning);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    // The published words are lower-case letters, digits and hyphens, so quoting them
    // needs no escaping.
    private static string Array(IEnumerable<string> words) =>
        "[" + string.Join(", ", words.Select(word => "\"" + word + "\"")) + "]";
}
