// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Tests.Support;

/// <summary>
/// An app execution alias of this machine: one of the zero-byte files a Store app puts in
/// <c>%LOCALAPPDATA%\Microsoft\WindowsApps</c>, which Windows starts the app through.
/// </summary>
internal static class AppAliases
{
    /// <summary>
    /// Aliases of console programs, which answer a command line they do not know with a
    /// message and an exit code and open nothing. <c>winget</c> comes with Windows 11.
    /// </summary>
    private static readonly string[] Consoles = ["pwsh.exe", "winget.exe"];

    /// <summary>The folder the aliases are in.</summary>
    private static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps");

    /// <summary>The first of them this machine has.</summary>
    /// <returns>Its full path.</returns>
    public static string Require() =>
        Consoles.Select(name => Path.Combine(Folder, name)).FirstOrDefault(IsAlias)
            ?? throw new InvalidOperationException($"'{Folder}' has no app execution alias of {string.Join(" or ", Consoles)}, so the start through an alias cannot be tested here. Install the App Installer from the Microsoft Store.");

    /// <summary>The alias of PowerShell, which runs a script it is given, so it can say what it sees from inside.</summary>
    /// <returns>Its full path.</returns>
    public static string PowerShell()
    {
        var alias = Path.Combine(Folder, "pwsh.exe");

        return IsAlias(alias)
            ? alias
            : throw new InvalidOperationException($"'{Folder}' has no app execution alias of pwsh.exe, so a client started through an alias cannot be asked what it sees. Install PowerShell from the Microsoft Store.");
    }

    /// <summary>An alias is an empty file that is a reparse point.</summary>
    private static bool IsAlias(string file) =>
        new FileInfo(file) is { Exists: true, Length: 0 } alias && alias.Attributes.HasFlag(FileAttributes.ReparsePoint);
}
