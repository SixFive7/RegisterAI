// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.FakeHarness;
using RegisterAI.Harnesses;

namespace RegisterAI.Tests.Support;

/// <summary>The fake harness's build, installed into a scratch folder under the name of every harness it plays.</summary>
/// <param name="Programs">Each harness's program there.</param>
internal sealed record FakeHarnesses(IReadOnlyDictionary<Harness, string> Programs)
{
    /// <summary>
    /// The fake's build folder. bin\&lt;configuration&gt;\&lt;framework&gt;\ of the test host
    /// names the configuration the fake was built in, because the test project builds it first.
    /// </summary>
    public static string Build { get; } = Path.Combine(
        RepositoryTree.Root,
        "tests",
        "FakeHarness",
        "bin",
        new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,
        new DirectoryInfo(AppContext.BaseDirectory).Name);

    /// <summary>The fake's executable in its build folder.</summary>
    public static string Executable { get; } = Path.Combine(Build, "FakeHarness.exe");

    /// <summary>The fake as Claude Code.</summary>
    public string Claude => Programs[Bench.Claude];

    /// <summary>The fake as Codex.</summary>
    public string Codex => Programs[Bench.Codex];

    /// <summary>
    /// The <c>--harness-exe</c> arguments that point the tool at every fake. A run of the
    /// published executable that names no harness needs them all: it takes the profile
    /// folder from the account, so its search would find what is installed on this machine.
    /// </summary>
    public string[] Arguments => [.. Programs.SelectMany(program => new[] { "--harness-exe", program.Key.Info.Id + "=" + program.Value })];

    /// <summary>Copies the fake's build into a scratch folder under every name it plays.</summary>
    /// <param name="scratch">The test's scratch folder.</param>
    /// <returns>The executables.</returns>
    public static FakeHarnesses Install(Scratch scratch)
    {
        ArgumentNullException.ThrowIfNull(scratch);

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

    /// <summary>Puts what an npm install of DeepSeek Harness has beside its <c>node.exe</c>: the batch file it is found by, and the script that is started.</summary>
    /// <param name="folder">The folder of <c>node.exe</c>.</param>
    public static void LayOutDeepSeek(string folder)
    {
        var script = Path.Combine(folder, "node_modules", "@deepseek-ai", "dsh", "lib", "bin.js");

        _ = Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(script, "// the model answers for it");
        File.WriteAllText(Path.Combine(folder, "dsh.cmd"), "@rem read, and never started\r\n@exit /b 99\r\n");
    }
}
