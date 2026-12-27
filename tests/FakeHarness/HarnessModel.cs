// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;

namespace RegisterAI.FakeHarness;

/// <summary>
/// What one call printed and exited with. It sleeps after it has printed. With ReadsInput it first reads its input to the
/// end, and exits with InputHeldSomething when there was any. Latin1 is for both streams. OutputBytes and ErrorBytes are
/// hex, sent in place of the text, with a pause at each '|'.
/// </summary>
internal sealed record ModelOutcome(int ExitCode, string Output, string Error, int SleepMilliseconds = 0, bool ReadsInput = false, bool Latin1 = false, string? OutputBytes = null, string? ErrorBytes = null);

/// <summary>How one harness answers a call. The last argument reads the environment of that call.</summary>
internal delegate ModelOutcome Model(IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable);

/// <summary>
/// Picks the model by the file name the fake is started under, so that one build plays every harness. FAKEHARNESS_SCRIPT
/// names a JSON file with rules, and the first rule whose args begin the command line answers in place of the model:
/// {"rules":[{"args":["mcp","list"],"exitCode":1,"stdout":"","stderr":"","sleepMs":0,"readsInput":false,"latin1":false,"stdoutBytes":null,"stderrBytes":null}]}
/// </summary>
internal static class HarnessModel
{
    public const string ScriptVariable = "FAKEHARNESS_SCRIPT";

    public const int InputHeldSomething = 97;

    /// <summary>The tests install the fake under each of these names.</summary>
    public static IReadOnlyDictionary<string, Model> Models { get; } = new Dictionary<string, Model>(StringComparer.OrdinalIgnoreCase)
    {
        ["claude.exe"] = ClaudeCodeModel.Run,
        ["codex.exe"] = CodexModel.Run,
        ["node.exe"] = (arguments, _, variable) => DeepSeekModel.Run(app: false, arguments, variable),
        ["DeepSeek Harness.exe"] = (arguments, _, variable) => DeepSeekModel.Run(app: true, arguments, variable),
    };

    /// <summary>How long a '|' in a rule's bytes waits, so that a reader gets the bytes in more than one read.</summary>
    public static TimeSpan BytesPause { get; } = TimeSpan.FromMilliseconds(400);

    public static ModelOutcome Run(string executable, IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable) =>
        Scripted(arguments, variable)
            ?? (Models.TryGetValue(Path.GetFileName(executable), out var model)
                ? model(arguments, workingDirectory, variable)
                : new ModelOutcome(9, string.Empty, $"The fake harness does not know a harness named '{executable}'.\n"));

    private static ModelOutcome? Scripted(IReadOnlyList<string> arguments, Func<string, string?> variable)
    {
        if (variable(ScriptVariable) is not { Length: > 0 } script || !File.Exists(script))
        {
            return null;
        }

        var rules = JsonNode.Parse(File.ReadAllText(script))!["rules"]!.AsArray();

        foreach (var rule in rules)
        {
            var prefix = rule!["args"]!.AsArray().Select(part => part!.GetValue<string>()).ToList();

            if (prefix.Count <= arguments.Count && prefix.SequenceEqual(arguments.Take(prefix.Count)))
            {
                return new ModelOutcome(
                    rule["exitCode"]?.GetValue<int>() ?? 0,
                    rule["stdout"]?.GetValue<string>() ?? string.Empty,
                    rule["stderr"]?.GetValue<string>() ?? string.Empty,
                    rule["sleepMs"]?.GetValue<int>() ?? 0,
                    rule["readsInput"]?.GetValue<bool>() ?? false,
                    rule["latin1"]?.GetValue<bool>() ?? false,
                    rule["stdoutBytes"]?.GetValue<string>(),
                    rule["stderrBytes"]?.GetValue<string>());
            }
        }

        return null;
    }
}
