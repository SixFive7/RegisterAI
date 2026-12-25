// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.FakeHarness;

namespace RegisterAI.Tests.Support;

/// <summary>The fake harness's build, installed into a scratch folder under the name of every harness it plays.</summary>
/// <param name="Claude">The fake as <c>claude.exe</c>.</param>
/// <param name="Codex">The fake as <c>codex.exe</c>.</param>
internal sealed record FakeHarnesses(string Claude, string Codex)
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

    /// <summary>The <c>--harness-exe</c> arguments that point the tool at both fakes.</summary>
    public string[] Arguments => ["--harness-exe", "claude-code=" + Claude, "--harness-exe", "codex=" + Codex];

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

        return new FakeHarnesses(Path.Combine(target, "claude.exe"), Path.Combine(target, "codex.exe"));
    }
}
