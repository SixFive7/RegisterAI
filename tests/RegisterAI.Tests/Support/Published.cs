// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Tests.Support;

/// <summary>The NativeAOT executable that build\Publish.ps1 writes, which is the one that is released.</summary>
internal static class Published
{
    public static string Executable { get; } = Path.Combine(RepositoryTree.Root, "artifacts", "publish", "RegisterAI.exe");

    /// <summary>Refuses an executable that is missing or older than a source file, because a test of it says nothing about the code.</summary>
    public static string Require()
    {
        if (!File.Exists(Executable))
        {
            throw new InvalidOperationException(
                $"'{Executable}' does not exist. Run: pwsh build/Publish.ps1");
        }

        var built = File.GetLastWriteTimeUtc(Executable);
        var source = Path.Combine(RepositoryTree.Root, "src", "RegisterAI");
        var newer = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Where(file => Path.GetRelativePath(source, file).Split('\\')[0] is not ("bin" or "obj"))
            .Where(file => File.GetLastWriteTimeUtc(file) > built)
            .ToList();

        return newer.Count is 0
            ? Executable
            : throw new InvalidOperationException(
                $"'{Executable}' is older than {newer.Count} source file(s), the first being '{newer[0]}'. Run: pwsh build/Publish.ps1");
    }
}
