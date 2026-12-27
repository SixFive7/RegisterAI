// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI;

/// <summary>Writes the document of a run or of a usage error. A result of status has the entry's fields beside its own.</summary>
internal static class Report
{
    public static byte[] Stopped(int exitCode, string error, string? verb, Request? request = null) =>
        Write(verb, request, exitCode, error, []);

    public static byte[] Document(Request request, EngineResult result) =>
        Write(Name(request.Verb), request, result.ExitCode, null, result.Results);

    private static byte[] Write(string? verb, Request? request, int exitCode, string? error, IReadOnlyList<HarnessResult> results) =>
        Json.Document(writer =>
        {
            writer.WriteStartObject();
            writer.WriteHeader(verb);
            writer.WriteBoolean("dryRun", request is { DryRun: true });
            writer.WriteNumber("exitCode", exitCode);
            writer.WriteString("error", error);

            if (request is null)
            {
                writer.WriteNull("server");
            }
            else
            {
                WriteServer(writer, request);
            }

            writer.WriteStartArray("results");

            foreach (var item in results)
            {
                WriteResult(writer, item, request?.Verb is Verb.Status);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        });

    private static void WriteResult(Utf8JsonWriter writer, HarnessResult item, bool status)
    {
        writer.WriteStartObject();
        writer.WriteString("harness", item.Harness.Info.Id);
        writer.WriteString("harnessName", item.Harness.Info.Name);
        writer.WriteString("harnessPath", item.HarnessPath);
        writer.WriteString("config", item.Config);

        if (status)
        {
            WriteEntryFields(writer, item.Before);
        }
        else
        {
            writer.WriteStartObject("before");
            WriteEntryFields(writer, item.Before);
            writer.WriteEndObject();
            writer.WriteString("action", item.Action.Word());
            writer.WriteStartObject("after");
            WriteEntryFields(writer, item.After);
            writer.WriteEndObject();
            writer.WriteStartArray("ran");

            foreach (var ran in item.Ran)
            {
                writer.WriteStartObject();
                writer.WriteStrings("argv", ran.Argv);

                if (ran.ExitCode is { } code)
                {
                    writer.WriteNumber("exitCode", code);
                }
                else
                {
                    writer.WriteNull("exitCode");
                }

                writer.WriteBoolean("timedOut", ran.TimedOut);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteString("said", item.Said);
        }

        writer.WriteStartArray("advice");

        foreach (var advice in item.Advice)
        {
            writer.WriteStartObject();
            writer.WriteString("code", advice.Code);
            writer.WriteString("text", advice.Text);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        if (!status)
        {
            writer.WriteString("manual", item.Manual);
        }

        writer.WriteString("error", item.Error);
        writer.WriteEndObject();
    }

    /// <summary>The names of the variables, never their values.</summary>
    private static void WriteServer(Utf8JsonWriter writer, Request request)
    {
        writer.WriteStartObject("server");
        writer.WriteString("name", request.Name);
        writer.WriteString("command", request.Command);
        writer.WriteStrings("args", request.Arguments);
        writer.WriteStrings("env", request.Environment.Select(pair => pair.Key));
        writer.WriteEndObject();
    }

    private static void WriteEntryFields(Utf8JsonWriter writer, EntryView entry)
    {
        writer.WriteString("state", entry.State.Word());
        writer.WriteString("command", entry.Entry?.Command);
        writer.WriteStrings("args", entry.Entry?.Arguments ?? []);
        writer.WriteStrings("env", entry.Entry?.EnvironmentNames ?? []);
        writer.WriteString("resolvesTo", entry.ResolvesTo);

        if (entry.Entry?.Enabled is { } enabled)
        {
            writer.WriteBoolean("enabled", enabled);
        }
        else
        {
            writer.WriteNull("enabled");
        }

        writer.WriteString("toolApproval", entry.Held.ToolApproval);
        WriteSettings(writer, entry.Held.Settings);
    }

    /// <summary>Null where the time limits were not read. Where reading them failed, an object that says why.</summary>
    private static void WriteSettings(Utf8JsonWriter writer, EntrySettings? settings)
    {
        if (settings is null)
        {
            writer.WriteNull("settings");
            return;
        }

        writer.WriteStartObject("settings");

        foreach (var (member, limit) in new[] { ("startupTimeout", Setting.StartupTimeout), ("toolTimeout", Setting.ToolTimeout) })
        {
            if (settings[limit] is { } seconds)
            {
                writer.WriteNumber(member, seconds);
            }
            else
            {
                writer.WriteNull(member);
            }
        }

        writer.WriteString("error", settings.Error);
        writer.WriteEndObject();
    }

    public static string Name(Verb verb) => CommandLine.Verbs.Single(spec => spec.Verb == verb).Name;
}
