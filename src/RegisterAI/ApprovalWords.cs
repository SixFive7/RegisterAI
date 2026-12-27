// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>The words of --tool-approval and of the toolApproval field that every harness shares.</summary>
internal static class ApprovalWords
{
    public const string Option = "--tool-approval";

    public const string Approve = "approve";

    /// <summary>Takes an approval away and writes none in this run.</summary>
    public const string Unset = "unset";

    /// <summary>Nothing is set, so the harness decides.</summary>
    public const string None = "none";
}
