// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using Microsoft.Win32;

namespace RegisterAI;

/// <summary>What RegisterAI needs of the PC it runs on. A test gives its own folders, registry, clock and runner.</summary>
internal sealed class Machine
{
    public required Func<string, string?> Variable { get; init; }

    /// <summary>The profile folder as Windows knows it for the account: USERPROFILE can say something else.</summary>
    public required string Profile { get; init; }

    public required string LocalAppData { get; init; }

    public required string AppData { get; init; }

    public required string ProgramFiles { get; init; }

    public required string Temporary { get; init; }

    /// <summary>Reads a text from the registry: of the machine when the first argument is true, else of the user.</summary>
    public required Func<bool, string, string, string?> RegistryText { get; init; }

    /// <summary>The folders in which a server's bare command is looked for. A harness itself is looked for on this process's PATH.</summary>
    public required Func<IReadOnlyList<string>> NewProgramPath { get; init; }

    /// <summary>Installed package folders, newest first.</summary>
    public required Func<string, IReadOnlyList<string>> PackageFolders { get; init; }

    public required IRunner Runner { get; init; }

    public required IConverser Converser { get; init; }

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The full path in one spelling, or null when the path is not a full one.</summary>
    public static string? NormalizePath(string path)
    {
        try
        {
            return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : null;
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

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

    private static string? ReadRegistry(bool machine, string key, string value)
    {
        try
        {
            return Registry.GetValue($@"{(machine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER")}\{key}", value, null) as string;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>The PATH of the machine and then of the user, as the registry has them now: this process may have been started before a change.</summary>
    private static IReadOnlyList<string> RegistryPath() =>
    [
        .. new[] { ReadRegistry(true, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment", "Path"), ReadRegistry(false, "Environment", "Path") }
            .OfType<string>()
            .SelectMany(path => path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
    ];
}
