// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.FakeHarness;
using RegisterAI.Harnesses;

namespace RegisterAI.Tests.Support;

/// <summary>The fake harness in a scratch folder, under the name of every harness it plays.</summary>
internal sealed record FakeHarnesses(IReadOnlyDictionary<Harness, string> Programs)
{
    private static string Build => AppContext.BaseDirectory;

    public static string Executable { get; } = Path.Combine(Build, "FakeHarness.exe");

    public string Claude => Programs[Bench.Claude];

    public string Codex => Programs[Bench.Codex];

    /// <summary>
    /// Points RegisterAI at every fake. A call that names no harness needs them all: the published executable takes the profile
    /// folder from the account, so its search would find what is installed on this machine.
    /// </summary>
    public string[] Arguments => [.. Programs.SelectMany(program => new[] { "--harness-exe", program.Key.Info.Id + "=" + program.Value })];

    public static FakeHarnesses Install(Scratch scratch)
    {
        var target = Directory.CreateDirectory(scratch.In("harnesses")).FullName;

        foreach (var file in new[] { "FakeHarness.dll", "FakeHarness.runtimeconfig.json", "FakeHarness.deps.json" })
        {
            File.Copy(Path.Combine(Build, file), Path.Combine(target, file));
        }

        foreach (var name in HarnessModel.Models.Keys)
        {
            File.Copy(Executable, Path.Combine(target, name));
        }

        LayOutDeepSeek(target);

        return new FakeHarnesses(HarnessList.All.ToDictionary(harness => harness, harness => Path.Combine(target, harness.Info.Executable)));
    }

    /// <summary>Adds the other files of an npm install of DeepSeek Harness: the batch file it is found by, and the script that is started.</summary>
    public static void LayOutDeepSeek(string folder)
    {
        var script = Path.Combine(folder, "node_modules", "@deepseek-ai", "dsh", "lib", "bin.js");

        _ = Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(script, "// the model answers for it");
        File.WriteAllText(Path.Combine(folder, "dsh.cmd"), "@rem read, and never started\r\n@exit /b 99\r\n");
    }
}
