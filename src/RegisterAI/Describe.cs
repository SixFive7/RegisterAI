// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using RegisterAI.Harnesses;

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
              "description": "One per harness, in the order of harnesses in describe. status writes statusResult, register and unregister write changeResult. Empty in a usage error.",
              "items": { "oneOf": [{ "$ref": "#/$defs/statusResult" }, { "$ref": "#/$defs/changeResult" }] }
            }
          },
          "$defs": {
            "entry": {
              "type": "object",
              "required": ["state", "command", "args", "env", "resolvesTo", "enabled", "toolApproval", "settings"],
              "properties": {
                "state": { "enum": "@STATES@" },
                "command": { "type": ["string", "null"] },
                "args": { "type": "array", "items": { "type": "string" } },
                "env": { "type": "array", "items": { "type": "string" }, "description": "Variable names only." },
                "resolvesTo": { "type": ["string", "null"], "description": "The file the command names after the harness's own expansion and a PATH search for a bare name." },
                "enabled": { "type": ["boolean", "null"], "description": "Whether the harness has the entry switched on. null where there is no entry and where the harness does not say." },
                "toolApproval": { "$ref": "#/$defs/toolApproval" },
                "settings": { "$ref": "#/$defs/settings" }
              }
            },
            "toolApproval": {
              "type": ["string", "null"],
              "description": "Whether the harness runs the server's tools without asking, in one word for every harness: approve, none when nothing is set, or another word the harness has for it, such as ask, deny or one that --tool-approval takes for that harness alone. null for a foreign entry, where there is no entry, for unregister, after a write that failed, and when it could not be read."
            },
            "settings": {
              "description": "The time limits of the caller's own entry, read by status and register. null for a harness that has none, for a foreign entry, where there is no entry, for unregister, and after a write that failed.",
              "oneOf": [
                { "type": "null" },
                {
                  "type": "object",
                  "required": ["startupTimeout", "toolTimeout", "error"],
                  "properties": {
                    "startupTimeout": { "type": ["number", "null"], "description": "How long the harness waits for the server to start, in seconds, or null when it is not set." },
                    "toolTimeout": { "type": ["number", "null"], "description": "How long the harness waits for one call of a tool, in seconds, or null when it is not set." },
                    "error": { "type": ["string", "null"], "description": "Why they could not be read; both are then null and mean not known." }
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
              "required": ["state", "command", "args", "env", "resolvesTo", "enabled", "toolApproval", "settings", "advice", "error"],
              "properties": {
                "state": { "enum": "@STATES@" },
                "command": { "type": ["string", "null"] },
                "args": { "type": "array", "items": { "type": "string" } },
                "env": { "type": "array", "items": { "type": "string" } },
                "resolvesTo": { "type": ["string", "null"] },
                "enabled": { "type": ["boolean", "null"] },
                "toolApproval": { "$ref": "#/$defs/toolApproval" },
                "settings": { "$ref": "#/$defs/settings" },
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
            .Replace("\"@HARNESSES@\"", Array(HarnessList.All.Select(harness => harness.Info.Id)), StringComparison.Ordinal);

    /// <summary>The describe document.</summary>
    /// <returns>Its bytes.</returns>
    public static byte[] Document() =>
        Json.Document(writer =>
        {
            writer.WriteStartObject();
            writer.WriteHeader("describe");
            writer.WriteString("summary", string.Join(' ', HelpText.Summary));

            writer.WriteStartArray("verbs");
            foreach (var verb in CommandLine.Verbs)
            {
                WriteVerb(writer, verb);
            }

            writer.WriteEndArray();

            writer.WriteStartArray("harnesses");
            foreach (var harness in HarnessList.All.Select(harness => harness.Info))
            {
                writer.WriteStartObject();
                writer.WriteString("id", harness.Id);
                writer.WriteString("name", harness.Name);
                writer.WriteString("executable", harness.Executable);
                writer.WriteStrings("scopes", ["user"]);
                writer.WriteString("writes", Way(harness.WritesFile));
                writer.WriteString("reads", Way(harness.ReadsFile));
                writer.WriteStrings("expandsVariables", harness.ExpandsVariables);
                writer.WriteStartObject("config");
                writer.WriteString("user", harness.ConfigText);
                writer.WriteEndObject();
                writer.WriteStrings("search", ["PATH", @"%USERPROFILE%\.local\bin", .. harness.SearchText]);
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

    /// <summary>The published word for how a harness's entry is read or written.</summary>
    private static string Way(bool file) => file ? "file" : "harness-command";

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
