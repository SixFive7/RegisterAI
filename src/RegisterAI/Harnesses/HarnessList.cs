// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Harnesses;

/// <summary>Every harness this version supports. A new one is a folder here and a line in this list.</summary>
internal static class HarnessList
{
    /// <summary>The harnesses, in the order every report lists them.</summary>
    public static IReadOnlyList<Harness> All { get; } =
    [
        new ClaudeCode.ClaudeCodeHarness(),
        new Codex.CodexHarness(),
        new DeepSeek.DeepSeekHarness(),
    ];
}
