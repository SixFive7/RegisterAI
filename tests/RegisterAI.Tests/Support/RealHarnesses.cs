// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using RegisterAI.Harnesses;

namespace RegisterAI.Tests.Support;

/// <summary>
/// The harnesses that are installed on this machine, run with the variables of Tool.Sandbox alone. Claude Code and
/// Codex run as copies, and DeepSeek Harness, a folder of hundreds of megabytes, runs where it is.
/// </summary>
internal static class RealHarnesses
{
    /// <summary>With 1, a harness that is not installed is a failure and not a skip, so that no release goes out without these tests.</summary>
    public const string ReleaseVariable = "REGISTERAI_RELEASE_RUN";

    private static readonly SemaphoreSlim CopyGate = new(1, 1);

    /// <summary>Claude Code and Codex, or only the one named, as copies. A skip when one is not installed.</summary>
    public static async Task<FakeHarnesses> RequireAsync(params Harness[] needed)
    {
        var programs = (needed is [] ? [Bench.Claude, Bench.Codex] : needed).ToDictionary(harness => harness, Installed);

        await CopyGate.WaitAsync();

        try
        {
            return new FakeHarnesses(programs.ToDictionary(each => each.Key, each => Copy(each.Value)));
        }
        finally
        {
            _ = CopyGate.Release();
        }
    }

    /// <summary>The program that RegisterAI's own search finds, or a skip when the harness is not installed.</summary>
    public static string Installed(Harness harness)
    {
        if (Finder.Locate(harness, new Request { Verb = Verb.Status }, Machine.Real()).Program is { } program)
        {
            return program;
        }

        var missing = $"This machine has no {harness.Info.Name} where RegisterAI looks, so the tests with the real one cannot run.";

        if (Environment.GetEnvironmentVariable(ReleaseVariable) is "1")
        {
            throw new InvalidOperationException(missing + " A release run needs every harness.");
        }

#pragma warning disable RS0030 // The one test that may be skipped: its harness is not installed.
        Skip.Test(missing);
#pragma warning restore RS0030

        return string.Empty;
    }

    /// <summary>Without this file, a first run takes the folder for a new installation that has to be set up.</summary>
    public static void SeedClaude(IReadOnlyDictionary<string, string?> sandbox)
    {
        File.WriteAllText(
            Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".claude.json"),
            "{\"hasCompletedOnboarding\":true,\"autoUpdates\":false,\"bypassPermissionsModeAccepted\":false}");
    }

    /// <summary>
    /// Which of the person's real files a test left a mark in. It gives their names alone, so that a failed test
    /// prints nothing of what is in them.
    /// </summary>
    public static Task<string> RealFilesHoldingAsync(Scratch scratch) =>
        FilesHoldingAsync(
            scratch,
            RealFiles(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"), Environment.GetEnvironmentVariable("CODEX_HOME"), Environment.GetEnvironmentVariable("DSH_HOME")));

    /// <summary>The person's files that a test could leave a mark in. Claude Code's settings.json is one, because register writes the approval there.</summary>
    public static string[] RealFiles(string profile, string? claudeConfig, string? codexHome, string? deepSeekHome)
    {
        string[] claude = string.IsNullOrEmpty(claudeConfig) ? [] : [Path.Combine(claudeConfig, ".config.json"), Path.Combine(claudeConfig, ".claude.json"), Path.Combine(claudeConfig, "settings.json")];
        string[] codex = string.IsNullOrEmpty(codexHome) ? [] : [Path.Combine(codexHome, "config.toml")];
        string[] deepSeek = string.IsNullOrEmpty(deepSeekHome) ? [] : [Path.Combine(deepSeekHome, "cordis.patch.yml")];

        return
        [
            .. new[] { Path.Combine(profile, ".claude", ".config.json"), Path.Combine(profile, ".claude.json"), Path.Combine(profile, ".claude", "settings.json") }
                .Concat(claude)
                .Append(Path.Combine(profile, ".codex", "config.toml"))
                .Concat(codex)
                .Append(Path.Combine(profile, ".dsh", "cordis.patch.yml"))
                .Concat(deepSeek)
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>The name of the scratch folder, so that the rule for this server in Claude Code's settings.json is a mark as well.</summary>
    public static string ServerName(Scratch scratch) => Path.GetFileName(scratch.Folder);

    /// <summary>Looks for the name of the folder and not for its path, because JSON writes a path with every backslash doubled.</summary>
    public static async Task<string> FilesHoldingAsync(Scratch scratch, params string[] files)
    {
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

    /// <summary>Copies each installed build once, told apart by its size and time.</summary>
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
