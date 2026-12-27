// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Harnesses;

/// <summary>Every harness, in the order of a report. A new one gets its line here.</summary>
internal static class HarnessList
{
    public static IReadOnlyList<Harness> All { get; } =
    [
        new ClaudeCode.ClaudeCodeHarness(),
        new Codex.CodexHarness(),
        new DeepSeek.DeepSeekHarness(),
    ];
}
