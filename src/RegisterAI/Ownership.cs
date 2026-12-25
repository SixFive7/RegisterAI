// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Harnesses;

namespace RegisterAI;

/// <summary>
/// Whose an entry is. One rule for every harness, because two rules are two answers to
/// "may this be deleted", and the cost of their disagreeing is somebody else's entry.
/// </summary>
/// <remarks>
/// <para>
/// An entry is the caller's own when it names the caller's command, or when its
/// command resolves to a file under one of the caller's owned roots. Every other entry
/// is foreign, and no verb changes it. With neither a command nor an owned root every
/// entry is foreign, which is the reading that touches nothing.
/// </para>
/// <para>
/// Naming the command allows for spelling: two full paths name the same command when
/// they are the same path once separators, case, doubled separators, <c>.</c> and
/// <c>..</c> and 8.3 short names are set aside. A needless rewrite is not harmless: it
/// drops the arguments and variables a person added. A link or a junction that reaches
/// the same file today is not the same path, because it can be pointed elsewhere tomorrow: an install that moves a link to
/// a new version folder would leave an entry on the old one. A bare name and a command
/// with a variable are compared as written, case aside.
/// </para>
/// <para>
/// What a harness expands in a command is its own (<see cref="Harness.Expand"/>). A bare
/// file name is looked up on the PATH a newly started program gets.
/// </para>
/// </remarks>
internal static class Ownership
{
    /// <summary>Judges an entry against what the caller asked about.</summary>
    /// <param name="entry">The entry, or null when there is none.</param>
    /// <param name="request">The caller's command and owned roots.</param>
    /// <param name="resolvesTo">The file the entry's command resolves to, or null.</param>
    /// <returns>Absent, ours, ours-stale or foreign.</returns>
    public static State Classify(Entry? entry, Request request, string? resolvesTo)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (entry is null)
        {
            return State.Absent;
        }

        if (!entry.IsStdio || entry.Command is not { Length: > 0 } command)
        {
            return State.Foreign;
        }

        var namesCommand = NamesCommand(entry, request);
        var underRoot = resolvesTo is not null && request.OwnedRoots.Any(root => IsUnder(resolvesTo, root));

        if (!namesCommand && !underRoot)
        {
            return State.Foreign;
        }

        // Own, and it names a file that is gone, or a file other than the one asked
        // for: an older install's path, or another file of the same product.
        if (resolvesTo is null || !File.Exists(resolvesTo) || (request.Command is not null && !namesCommand))
        {
            return State.OursStale;
        }

        return State.Ours;
    }

    /// <summary>Whether an entry names the caller's command: as written, case aside, or as the same full path spelled another way.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="request">The request.</param>
    /// <returns>Whether it does.</returns>
    public static bool NamesCommand(Entry? entry, Request request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return entry?.Command is { } command
            && request.Command is { } wanted
            && (string.Equals(command, wanted, StringComparison.OrdinalIgnoreCase) || SamePath(command, wanted));
    }

    /// <summary>
    /// Whether two full paths are the same path once spelling is set aside: separators,
    /// case, doubled separators, <c>.</c> and <c>..</c>, and 8.3 short names. A path that
    /// is not fully qualified is the same as nothing.
    /// </summary>
    /// <param name="first">One path.</param>
    /// <param name="second">The other.</param>
    /// <returns>Whether they are the same path.</returns>
    public static bool SamePath(string first, string second) =>
        Spelled(first) is { } one && Spelled(second) is { } other && string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A full path in one spelling, or null when it is not fully qualified.
    /// <see cref="Path.GetFullPath(string)"/> sets aside separators, doubled separators,
    /// <c>.</c> and <c>..</c>, and puts the long name in place of each 8.3 short name of a
    /// path that exists; case is set aside by the comparison.
    /// </summary>
    /// <remarks>
    /// The long names are .NET's doing: GetFullPath expands the short names of a full path
    /// with a <c>~</c> in it, read in PathHelper.Normalize on the release/10.0 branch of
    /// dotnet/runtime. Measured 2026-12-15 on .NET 10: the tests of the 8.3 spelling pass
    /// with GetFullPath alone, as they did with GetLongPathNameW called after it.
    /// </remarks>
    private static string? Spelled(string path)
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

    /// <summary>The file a harness would start for a command.</summary>
    /// <param name="command">The command, as the entry spells it.</param>
    /// <param name="harness">The harness, which may expand something in it.</param>
    /// <param name="machine">Where variables and the PATH are read.</param>
    /// <returns>A full path, or null when the command names no file this tool can find.</returns>
    public static string? Resolve(string? command, Harness harness, Machine machine)
    {
        ArgumentNullException.ThrowIfNull(harness);
        ArgumentNullException.ThrowIfNull(machine);

        if (command is not { Length: > 0 })
        {
            return null;
        }

        var text = harness.Expand(command, machine.Variable);

        if (IsBareName(text))
        {
            return Search(text, machine.NewProgramPath());
        }

        try
        {
            return Path.IsPathFullyQualified(text) ? Path.GetFullPath(text) : null;
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Whether a command is a file name with no folder, which a harness finds through PATH.</summary>
    /// <param name="command">The command.</param>
    /// <returns>Whether it names no folder.</returns>
    public static bool IsBareName(string command) =>
        command.Length > 0 && command.IndexOfAny(['\\', '/', ':']) < 0;

    /// <summary>Whether a path is inside a root folder.</summary>
    /// <param name="path">A full path.</param>
    /// <param name="root">A full path to a folder.</param>
    /// <returns>Whether the path is under it.</returns>
    public static bool IsUnder(string path, string root)
    {
        try
        {
            var prefix = Path.GetFullPath(root).TrimEnd('\\', '/') + '\\';

            return Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// The first folder holding the name, or the name with <c>.exe</c> when it has no
    /// extension, which is what starting it would add.
    /// </summary>
    private static string? Search(string name, IReadOnlyList<string> folders)
    {
        string[] names = Path.HasExtension(name) ? [name] : [name, name + ".exe"];

        foreach (var folder in folders)
        {
            foreach (var candidate in names)
            {
                try
                {
                    var path = Path.Combine(folder.Trim().Trim('"'), candidate);

                    if (Path.IsPathFullyQualified(path) && File.Exists(path))
                    {
                        return Path.GetFullPath(path);
                    }
                }
                catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // A PATH entry that is not a path holds nothing.
                }
            }
        }

        return null;
    }
}
