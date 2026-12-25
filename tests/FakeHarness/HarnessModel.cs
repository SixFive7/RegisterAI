// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;

namespace RegisterAI.FakeHarness;

/// <summary>What one invocation of a harness printed and exited with.</summary>
/// <param name="ExitCode">The exit code.</param>
/// <param name="Output">What it wrote to stdout.</param>
/// <param name="Error">What it wrote to stderr.</param>
/// <param name="SleepMilliseconds">How long the process waits before exiting, to provoke a timeout.</param>
/// <param name="ReadsInput">Whether the process reads its input to the end before it answers, and exits <see cref="HarnessModel.InputHeldSomething"/> when that held anything.</param>
/// <param name="Latin1">Whether it writes both streams in Latin-1, the way a program that writes in a code page of its own would, so that a letter beyond ASCII is not UTF-8.</param>
/// <param name="OutputBytes">Bytes it writes to stdout as they are, in hex, in place of <paramref name="Output"/>; each <c>|</c> sends what came before it and waits <see cref="HarnessModel.BytesPause"/>.</param>
/// <param name="ErrorBytes">The same for stderr, in place of <paramref name="Error"/>.</param>
internal sealed record ModelOutcome(int ExitCode, string Output, string Error, int SleepMilliseconds = 0, bool ReadsInput = false, bool Latin1 = false, string? OutputBytes = null, string? ErrorBytes = null);

/// <summary>How one harness answers an invocation: its arguments, where it runs, and what reads the environment it runs with.</summary>
internal delegate ModelOutcome Model(IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable);

/// <summary>
/// The harnesses the fake plays, each by a model of its own, close enough to the real one
/// that the tool cannot tell them apart by what it asks. The file name it is started under
/// picks the model, so one build serves them all.
/// </summary>
/// <remarks>
/// Variables steer it. <c>FAKEHARNESS_SCRIPT</c> names a JSON file of rules,
/// <c>{"rules":[{"args":["mcp","list"],"exitCode":1,"stdout":"","stderr":"","sleepMs":0,"readsInput":false,"latin1":false,"stdoutBytes":null,"stderrBytes":null}]}</c>;
/// the first rule whose <c>args</c> begin the argument vector answers in place of the
/// model. <c>FAKEHARNESS_LOOK</c> names a file that gets each process's <see cref="FirstLook"/>,
/// and <c>FAKEHARNESS_STARTS</c> asks for a <see cref="StandIn"/>. A variable that steers one
/// model alone is on that model.
/// </remarks>
internal static class HarnessModel
{
    /// <summary>The variable naming the rules file.</summary>
    public const string ScriptVariable = "FAKEHARNESS_SCRIPT";

    /// <summary>The exit code of a call that was told to read its input and found anything in it.</summary>
    public const int InputHeldSomething = 97;

    /// <summary>The model behind each program's name. The tests install the fake under every one of these names.</summary>
    public static IReadOnlyDictionary<string, Model> Models { get; } = new Dictionary<string, Model>(StringComparer.OrdinalIgnoreCase)
    {
        ["claude.exe"] = ClaudeCodeModel.Run,
        ["codex.exe"] = CodexModel.Run,
        ["node.exe"] = (arguments, _, variable) => DeepSeekModel.Run(app: false, arguments, variable),
        ["DeepSeek Harness.exe"] = (arguments, _, variable) => DeepSeekModel.Run(app: true, arguments, variable),
    };

    /// <summary>How long a <c>|</c> in a rule's bytes waits after sending what came before it, so that a reader gets the bytes in more than one read.</summary>
    public static TimeSpan BytesPause { get; } = TimeSpan.FromMilliseconds(400);

    /// <summary>Answers one invocation.</summary>
    /// <param name="executable">The executable, whose file name picks the model.</param>
    /// <param name="arguments">The argument vector.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="variable">Reads the environment it runs with.</param>
    /// <returns>What it printed and exited with.</returns>
    public static ModelOutcome Run(string executable, IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(variable);

        return Scripted(arguments, variable)
            ?? (Models.TryGetValue(Path.GetFileName(executable), out var model)
                ? model(arguments, workingDirectory, variable)
                : new ModelOutcome(9, string.Empty, $"The fake harness does not know a harness named '{executable}'.\n"));
    }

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
