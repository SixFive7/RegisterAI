// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using RegisterAI.Harnesses;

namespace RegisterAI.Tests.Support;

/// <summary>
/// This machine's real harnesses. Claude Code and Codex are copied into the repository's
/// scratch folder and run from there, never from where they are installed. DeepSeek Harness is
/// a whole folder of hundreds of megabytes, and is run where it is, as Node.js without a window.
/// </summary>
/// <remarks>
/// <para>
/// Every run of a real harness goes through <see cref="Tool.Sandbox"/>, so each harness's own
/// variable, <c>USERPROFILE</c>, <c>HOME</c> and the folders for temporary files and application
/// data point into the test's scratch folder and Claude Code's own updater is off. The
/// person's real configuration is read once at the end of each test, only to show that this
/// run's folder is not in it.
/// </para>
/// <para>
/// A machine without one of the harnesses skips these tests, loudly, and this is the one
/// place in the suite allowed to skip at run time. With <c>REGISTERAI_RELEASE_RUN=1</c>
/// a missing harness fails instead, so no release is cut without them.
/// </para>
/// </remarks>
internal static class RealHarnesses
{
    /// <summary>The variable that turns a missing harness from a skip into a failure.</summary>
    public const string ReleaseVariable = "REGISTERAI_RELEASE_RUN";

    private static readonly SemaphoreSlim CopyGate = new(1, 1);

    /// <summary>The real Claude Code and Codex, copied into scratch, or a skip when this machine lacks one.</summary>
    /// <returns>The copies.</returns>
    public static async Task<FakeHarnesses> RequireAsync()
    {
        var claude = Installed(Bench.Claude);
        var codex = Installed(Bench.Codex);

        await CopyGate.WaitAsync();

        try
        {
            return new FakeHarnesses(new Dictionary<Harness, string> { [Bench.Claude] = Copy(claude), [Bench.Codex] = Copy(codex) });
        }
        finally
        {
            _ = CopyGate.Release();
        }
    }

    /// <summary>The real harness as RegisterAI's own search finds it, where it is installed, or a skip when this machine lacks it.</summary>
    /// <param name="harness">The harness.</param>
    /// <returns>Its program.</returns>
    public static string Installed(Harness harness)
    {
        ArgumentNullException.ThrowIfNull(harness);

        if (Finder.Locate(harness, new Request { Verb = Verb.Status }, Machine.Real()) is { } program)
        {
            return program;
        }

        var missing = $"This machine has no {harness.Info.Name} where RegisterAI looks, so the tests with the real one cannot run.";

        if (Environment.GetEnvironmentVariable(ReleaseVariable) is "1")
        {
            throw new InvalidOperationException(missing + " A release run needs every harness.");
        }

        Skip.Test(missing);

        return string.Empty;
    }

    /// <summary>
    /// Seeds a scratch Claude Code configuration folder with what Claude Code's own
    /// throwaway configurations hold, so a first run never takes the folder for a new
    /// installation that has to be set up.
    /// </summary>
    /// <param name="sandbox">The sandbox from <see cref="Tool.Sandbox"/>.</param>
    public static void SeedClaude(IReadOnlyDictionary<string, string?> sandbox)
    {
        ArgumentNullException.ThrowIfNull(sandbox);

        File.WriteAllText(
            Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".claude.json"),
            "{\"hasCompletedOnboarding\":true,\"autoUpdates\":false,\"bypassPermissionsModeAccepted\":false}");
    }

    /// <summary>
    /// Which of the person's real configuration files of the harnesses hold a test's scratch
    /// folder. The files are read and never written, and the answer is their names
    /// alone, so a failed test cannot print what is in them.
    /// </summary>
    /// <param name="scratch">The test's scratch folder.</param>
    /// <returns>The names of the files that hold it, empty when none does.</returns>
    public static Task<string> RealFilesHoldingAsync(Scratch scratch) =>
        FilesHoldingAsync(
            scratch,
            RealFiles(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"), Environment.GetEnvironmentVariable("CODEX_HOME"), Environment.GetEnvironmentVariable("DSH_HOME")));

    /// <summary>
    /// The person's files a test could leave a mark in: Claude Code's user file and its
    /// settings.json, where register writes the approval of a server's tools, in the profile
    /// and in the folder CLAUDE_CONFIG_DIR names; Codex's user configuration, in the profile and
    /// in the folder CODEX_HOME names; and DeepSeek Harness's, in the profile and in the folder
    /// DSH_HOME names.
    /// </summary>
    /// <param name="profile">The person's profile folder.</param>
    /// <param name="claudeConfig">The folder CLAUDE_CONFIG_DIR names, or null.</param>
    /// <param name="codexHome">The folder CODEX_HOME names, or null.</param>
    /// <param name="deepSeekHome">The folder DSH_HOME names, or null.</param>
    /// <returns>The files, each once.</returns>
    public static string[] RealFiles(string profile, string? claudeConfig, string? codexHome, string? deepSeekHome)
    {
        string[] claude = string.IsNullOrEmpty(claudeConfig) ? [] : [Path.Combine(claudeConfig, ".claude.json"), Path.Combine(claudeConfig, "settings.json")];
        string[] codex = string.IsNullOrEmpty(codexHome) ? [] : [Path.Combine(codexHome, "config.toml")];
        string[] deepSeek = string.IsNullOrEmpty(deepSeekHome) ? [] : [Path.Combine(deepSeekHome, "cordis.patch.yml")];

        return
        [
            .. new[] { Path.Combine(profile, ".claude.json"), Path.Combine(profile, ".claude", "settings.json") }
                .Concat(claude)
                .Append(Path.Combine(profile, ".codex", "config.toml"))
                .Concat(codex)
                .Append(Path.Combine(profile, ".dsh", "cordis.patch.yml"))
                .Concat(deepSeek)
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>
    /// A server name that carries the test's scratch folder name, so that the rule register
    /// writes for it in Claude Code's settings.json is a mark <see cref="RealFilesHoldingAsync"/>
    /// finds there.
    /// </summary>
    /// <param name="scratch">The test's scratch folder.</param>
    /// <returns>The name.</returns>
    public static string ServerName(Scratch scratch)
    {
        ArgumentNullException.ThrowIfNull(scratch);

        return Path.GetFileName(scratch.Folder);
    }

    /// <summary>Which of some files hold a test's scratch folder, by name alone.</summary>
    /// <param name="scratch">The test's scratch folder.</param>
    /// <param name="files">The files; one that does not exist holds nothing.</param>
    /// <returns>The names of the files that hold it, in the order given, empty when none does.</returns>
    /// <remarks>
    /// The folder is looked for by its own name, which no other folder has. Its path is
    /// spelled differently in each file: JSON doubles every backslash.
    /// </remarks>
    public static async Task<string> FilesHoldingAsync(Scratch scratch, params string[] files)
    {
        ArgumentNullException.ThrowIfNull(scratch);
        ArgumentNullException.ThrowIfNull(files);

        var needle = Path.GetFileName(scratch.Folder);
        var holding = new List<string>();

        foreach (var file in files.Where(File.Exists))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);

            if ((await reader.ReadToEndAsync()).Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                holding.Add(Path.GetFileName(file));
            }
        }

        return string.Join(' ', holding);
    }

    /// <summary>Copies a harness into scratch once per installed build, keyed by its size and time.</summary>
    private static string Copy(string source)
    {
        var info = new FileInfo(source);
        var folder = Path.Combine(
            RepositoryTree.Root,
            ".work",
            "real-harnesses",
            string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileNameWithoutExtension(source)}-{info.Length}-{info.LastWriteTimeUtc.Ticks}"));
        var copy = Path.Combine(folder, info.Name);

        if (!File.Exists(copy) || new FileInfo(copy).Length != info.Length)
        {
            _ = Directory.CreateDirectory(folder);
            File.Copy(source, copy + ".partial", overwrite: true);
            File.Move(copy + ".partial", copy, overwrite: true);
        }

        return copy;
    }
}
