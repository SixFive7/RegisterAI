// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Harnesses;

namespace RegisterAI;

/// <summary>
/// Whose an entry is. It is the caller's when its command is the caller's own, or names a file under a
/// folder the caller owns. Links are not followed, because an update can point one somewhere else.
/// </summary>
internal static class Ownership
{
    public static State Classify(Entry? entry, Request request, string? resolvesTo)
    {
        if (entry is null)
        {
            return State.Absent;
        }

        if (!entry.IsStdio || entry.Command is not { Length: > 0 })
        {
            return State.Foreign;
        }

        var namesCommand = NamesCommand(entry, request);
        var underRoot = resolvesTo is not null && request.OwnedRoots.Any(root => IsUnder(resolvesTo, root));

        if (!namesCommand && !underRoot)
        {
            return State.Foreign;
        }

        if (resolvesTo is null || !File.Exists(resolvesTo) || (request.Command is not null && !namesCommand))
        {
            return State.OursStale;
        }

        return State.Ours;
    }

    /// <summary>
    /// Whether an entry names the caller's command: as written, or as the same full path in
    /// another spelling. A command with a variable is compared as written alone, because the
    /// value can hold more folders than the one a <c>..</c> behind it takes away.
    /// </summary>
    public static bool NamesCommand(Entry? entry, Request request) =>
        entry?.Command is { } command
            && request.Command is { } wanted
            && (string.Equals(command, wanted, StringComparison.OrdinalIgnoreCase) || (!HasVariable(command) && !HasVariable(wanted) && SamePath(command, wanted)));

    private static bool HasVariable(string command) => command.Contains("${", StringComparison.Ordinal);

    /// <summary>Whether two full paths are the same in one spelling.</summary>
    private static bool SamePath(string first, string second) =>
        Machine.NormalizePath(first) is { } one && Machine.NormalizePath(second) is { } other && string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>The file the command names: a full path, whether the file is there or not, or a bare name found on PATH.</summary>
    public static string? Resolve(string? command, Harness harness, Machine machine)
    {
        if (command is not { Length: > 0 })
        {
            return null;
        }

        var text = harness.Expand(command, machine.Variable);

        return IsBareName(text) ? Search(text, machine.NewProgramPath()) : Machine.NormalizePath(text);
    }

    public static bool IsBareName(string command) =>
        command.Length > 0 && command.IndexOfAny(['\\', '/', ':']) < 0;

    private static bool IsUnder(string path, string root) =>
        Machine.NormalizePath(root) is { } folder && Machine.NormalizePath(path) is { } file
        && file.StartsWith(folder.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase);

    /// <summary>The first file of the name in the folders. A name without an extension gets <c>.exe</c>, as it does when Windows starts it.</summary>
    private static string? Search(string name, IReadOnlyList<string> folders) =>
        folders
            .Select(folder => Machine.NormalizePath(Path.Combine(folder.Trim().Trim('"'), Path.HasExtension(name) ? name : name + ".exe")))
            .FirstOrDefault(File.Exists);
}
