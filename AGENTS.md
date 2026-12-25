# RegisterAI: working instructions

RegisterAI is one NativeAOT executable for Windows x64 that registers a local MCP
server with coding agents by running each agent's own command. Keep it small: one
product project, one test project, one fake client.

## Rules a mechanism enforces

| Rule | Mechanism |
|---|---|
| Two-line SPDX header, `LicenseRef-RegisterAI-FSL-1.1-MIT-5yr`, on every source file | `HouseRuleTests.EverySourceFileCarriesTheTwoLineSpdxHeader` |
| Warnings are errors; no build file suppresses one | `Directory.Build.props`, `HouseRuleTests.WarningsAreErrorsAndNoBuildFileSuppressesOne` |
| Banned calls: process lookup by name, tree kill, recursive delete, the timed wait alone, a start that cannot hide its window, console reads | `build/BannedSymbols.txt` through BannedApiAnalyzers, every project |
| Only `Terminal` writes to stdout or stderr in the product | `src/RegisterAI/BannedSymbols.txt` bans `System.Console` there |
| The product starts a client in `ClientProcess` and nowhere else: with `CreateProcessW`, `CREATE_NO_WINDOW`, the job list and the handle list | `src/RegisterAI/BannedSymbols.txt` bans `Process` and `ProcessStartInfo` there; `HouseRuleTests.EveryProcessLaunchHidesItsWindowAndReadsUtf8` finds one `CreateProcess` call in the tree, in `ClientProcess`, and reads its flag, both lists and its UTF-8 readers |
| Every process start hides its window and reads output as UTF-8: `CreateNoWindow` for a `ProcessStartInfo`, `CREATE_NO_WINDOW` for `CreateProcessW` | `HouseRuleTests.EveryProcessLaunchHidesItsWindowAndReadsUtf8` |
| Every `Process.Start` in the suite is made inside `lock (ClientProcess.InheritableEnds)`: it hands its program every handle the test host may hand on, and a client's start holds that lock from the making of the client's ends of its pipes to the start's end | `HouseRuleTests.EveryStartInTheSuiteWaitsWhileAClientsPipesCanBeInherited`, a text scan of `tests/RegisterAI.Tests`; `ClientStartTests.AProgramStartedBesideAClientsStartHoldsNoneOfItsPipes` starts a program inside that moment |
| No skipped test | `HouseRuleTests.NoTestIsSkipped` |
| No en or em dash, ellipsis character, curly quote, no-break space, zero-width space or byte order mark in any text file | `HouseRuleTests.NoTextFileCarriesACharacterAPersonDoesNotType` |
| No user name, machine name, profile path, account SID, foreign e-mail address or drive path outside `C:\Apps\`, `C:\Tools\`, `C:\src\`, `D:\Other\`, `C:\Users\<you>\` and `X:\` in any tracked file, commit or published executable | `build/Find-MachineDetails.ps1`, run by `MachineDetailsTests` and by `build/hooks/pre-commit` |
| The product writes nothing in the registry: no managed member that writes a key or a value or opens one for writing, no user or machine variable set, no native registry writer | `src/RegisterAI/BannedSymbols.txt` bans the managed members there; `HouseRuleTests.TheProductWritesNothingInTheRegistry` holds that list and reads the product for a native writer |
| Every `CHANGELOG.md` entry opens with one icon from the legend and a bold headline of one sentence and at most 100 characters; the legend is a table of the twelve icons; the first heading is `[Unreleased]` and every other one `[x.y.z] - <date>`; every released section opens with a paragraph; groups are Keep a Changelog's, in order, once each | `ChangelogTests` |
| A release page is built from the version's `CHANGELOG.md` section, one line per entry linked to its lines in the tagged file, and never from a changelog that differs from the tag | `build/New-ReleaseNotes.ps1`, run by `build/New-Release.ps1`; `ChangelogTests` runs it against a changelog in scratch |

## Rules a person keeps

- Write plainly: no announcing, no summary of what was just said, a number where a
  number exists.
- RegisterAI stands on its own. No file, test or example names a program that calls
  it, and no new commit message does either; examples use the fictional `demo` server
  in `C:\Apps\Demo`.
- Changelog entries go under `[Unreleased]` as the work lands. The release commit moves
  them under `## [x.y.z] - <date>`, dated the day of that commit, and leaves
  `[Unreleased]` empty; `build/New-Release.ps1` refuses a release with entries left
  there.
- Tests never write a real client configuration, and one check alone reads it: at its end,
  a real-client test looks for its own scratch folder's name in the person's files
  (`RealClients.RealFilesHoldingAsync`), and answers with file names only. The published
  executable also reads an organisation's Claude Code settings on the machine it runs on. Every test that
  starts `claude` or `codex` sets `CLAUDE_CONFIG_DIR`, `CODEX_HOME`, `USERPROFILE` and
  `HOME` to scratch folders first.
- Publish before testing: `pwsh build/Publish.ps1`, then `dotnet test`.
- Release with `pwsh build/New-Release.ps1 -Version x.y.z` from a clean tree whose HEAD
  is pushed. It tags, publishes, runs the suite with `REGISTERAI_RELEASE_RUN=1`, scans the
  executable, writes `SHA256SUMS` and creates the GitHub release.
- Scratch files go in `.work\` at the repository root, which is ignored.
