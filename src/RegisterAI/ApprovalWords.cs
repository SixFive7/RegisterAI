// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>
/// Whether a harness runs a server's tools without asking, in the words every harness
/// shares: what <c>--tool-approval</c> takes, and what an entry's <c>toolApproval</c> says
/// beside a word the harness itself has for it.
/// </summary>
internal static class ApprovalWords
{
    /// <summary>The register option that approves for every harness, or takes the approval away.</summary>
    public const string Option = "--tool-approval";

    /// <summary>The tools run without asking. The default where an entry says nothing.</summary>
    public const string Approve = "approve";

    /// <summary>Take an approval away, and write none in this run.</summary>
    public const string Unset = "unset";

    /// <summary>The entry says nothing about it, so the harness decides.</summary>
    public const string None = "none";
}
