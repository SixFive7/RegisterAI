# RegisterAI: working instructions

RegisterAI is one NativeAOT executable for Windows x64 that registers a local MCP
server with coding harnesses, by running each harness's own command where it has one.
Keep it small: one product project, one test project, one fake harness.

## Rules a mechanism enforces

| Rule | Mechanism |
|---|---|
| Two-line SPDX header, `LicenseRef-RegisterAI-FSL-1.1-MIT-5yr`, on every source file | `HouseRuleTests.EverySourceFileCarriesTheTwoLineSpdxHeader` |
| Warnings are errors; no build file suppresses one | `Directory.Build.props`, `HouseRuleTests.WarningsAreErrorsAndNoBuildFileSuppressesOne` |
| Banned calls: process lookup by name, tree kill, recursive delete, the timed wait alone, a start that cannot hide its window, console reads | `build/BannedSymbols.txt` through BannedApiAnalyzers, every project |
| Only `Terminal` writes to stdout or stderr in the product | `src/RegisterAI/BannedSymbols.txt` bans `System.Console` there |
| The product starts a harness in `HarnessProcess` and nowhere else | `src/RegisterAI/BannedSymbols.txt` bans `ProcessStartInfo` there; `HouseRuleTests.EveryProcessLaunchHidesItsWindowAndReadsUtf8` |
| Every process start hides its window with `CreateNoWindow`, and reads output as UTF-8 | `HouseRuleTests.EveryProcessLaunchHidesItsWindowAndReadsUtf8` |
| General code names no harness: in `src/` a harness's folder, name, id and program stand in its own folder in `Harnesses/` and in `HarnessList.cs` alone, comments included | `HouseRuleTests.GeneralCodeNamesNoHarness` |
| Every folder in `Harnesses/` is a harness in `HarnessList.All`, and every harness there has a page in `docs/harnesses` with its name as the title | `HouseRuleTests.EveryHarnessHasItsFolderItsLineAndItsPage` |
| The `error` of a result and the `text` of an advice are for a person: no option of RegisterAI, no key of the document, no word for the caller | `PersonText`, for every result a test gets from the engine or from the published executable |
| No test is switched off; one that needs a real harness skips itself where that is not installed | `HouseRuleTests.NoTestIsSkipped` |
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
- General pages, general code and general comments say "harness". A product's name is only on that
  harness's own page, in its own folder, in the lists of harnesses and the changelog, and where a
  value holds it.
- Every page in `docs/harnesses` has the ten headings of `docs/harnesses/README.md`, in that order.
  A fact about a harness goes in its table "What RegisterAI relies on", with the version and the day.
- A call without `--harness` is the one every page, example and help text shows, but for the
  advanced parts of the guide, the switches on the page for installers and what only one harness has.
  `--startup-timeout`, `--tool-timeout`, `--harness`, `--except-harness` and `--harness-exe` stand last,
  as seldom needed. A caller must never have to know a harness.
- `docs/reference` is the contract. A change to an option, a key, a word or an exit code changes it in
  the same commit.
- Changelog entries go under `[Unreleased]` as the work lands. The release commit moves
  them under `## [x.y.z] - <date>`, dated the day of that commit, and leaves
  `[Unreleased]` empty; `build/New-Release.ps1` refuses a release with entries left
  there.
- Tests never write a real harness configuration, and one check alone reads it: at its end,
  a real-harness test looks for its own scratch folder's name in the person's files
  (`RealHarnesses.RealFilesHoldingAsync`), and answers with file names only. The published
  executable also reads what an organisation set for a harness on the machine it runs on.
- Every test that starts a harness or the published executable takes its variables from
  `Tool.Sandbox`, which points `USERPROFILE`, `HOME`, the folders for temporary files and
  application data and each harness's own variable (`HarnessInfo.Home`) into scratch folders.
- Publish before testing: `pwsh build/Publish.ps1`, then `dotnet test`.
- Release with `pwsh build/New-Release.ps1 -Version x.y.z` from a clean tree whose HEAD
  is pushed. It tags, publishes, runs the suite with `REGISTERAI_RELEASE_RUN=1`, scans the
  executable, writes `SHA256SUMS` and creates the GitHub release.
- Scratch files go in `.work\` at the repository root, which is ignored.
