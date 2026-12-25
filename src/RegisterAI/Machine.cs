// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using Microsoft.Win32;

namespace RegisterAI;

/// <summary>
/// Everything the engine reads from outside itself, in one place, so the decision
/// tests can hand it a scratch profile, a scratch PATH and a fake harness.
/// </summary>
internal sealed class Machine
{
    /// <summary>Reads one of this process's environment variables.</summary>
    public required Func<string, string?> Variable { get; init; }

    /// <summary>The profile folder, from the account's token and not from <c>%USERPROFILE%</c>.</summary>
    public required string Profile { get; init; }

    /// <summary>The local application data folder.</summary>
    public required string LocalAppData { get; init; }

    /// <summary>The roaming application data folder.</summary>
    public required string AppData { get; init; }

    /// <summary>The folder programs are installed in for every user.</summary>
    public required string ProgramFiles { get; init; }

    /// <summary>The folder for files that last no longer than the run.</summary>
    public required string Temporary { get; init; }

    /// <summary>A text in the registry, by its key and its name: of the machine with true, of the user with false; null when there is none or it cannot be read.</summary>
    public required Func<bool, string, string, string?> RegistryText { get; init; }

    /// <summary>
    /// The folders a program started now would search for a bare command: the machine
    /// PATH, then the user PATH, read from the registry and expanded.
    /// </summary>
    public required Func<IReadOnlyList<string>> NewProgramPath { get; init; }

    /// <summary>The folders Windows installed a Store app's packages in for this account, by package family name, the newest version first; none when the app is not installed.</summary>
    public required Func<string, IReadOnlyList<string>> PackageFolders { get; init; }

    /// <summary>Runs a harness.</summary>
    public required IRunner Runner { get; init; }

    /// <summary>Starts a harness that is talked to over its standard input and output.</summary>
    public required IConverser Converser { get; init; }

    /// <summary>Tells how much of the run's budget has gone.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>This machine.</summary>
    /// <returns>The real machine.</returns>
    public static Machine Real() => new()
    {
        Variable = Environment.GetEnvironmentVariable,
        Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify),
        LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolderOption.DoNotVerify),
        Temporary = Path.GetTempPath(),
        RegistryText = ReadRegistry,
        NewProgramPath = RegistryPath,
        PackageFolders = StorePackages.Folders,
        Runner = new ProcessRunner(),
        Converser = new ProcessConverser(),
    };

    /// <summary>A text value, whose key is opened read-only.</summary>
    private static string? ReadRegistry(bool machine, string key, string value)
    {
        try
        {
            using var opened = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(key);

            return opened?.GetValue(value) as string;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>
    /// The PATH a newly started program gets, from the registry and not from this
    /// process, which may be older than a change to it. A key is opened read-only: RegisterAI
    /// writes nothing in the registry.
    /// </summary>
    /// <returns>The folders, machine first.</returns>
    private static List<string> RegistryPath()
    {
        var folders = new List<string>();

        foreach (var (hive, key) in new[]
        {
            (Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"),
            (Registry.CurrentUser, "Environment"),
        })
        {
            try
            {
                using var opened = hive.OpenSubKey(key);

                if (opened?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string text)
                {
                    folders.AddRange(Environment.ExpandEnvironmentVariables(text)
                        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // A hive this account cannot read adds nothing, which is what a program
                // it starts would find too.
            }
        }

        return folders;
    }
}
