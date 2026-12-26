# RegisterAI: working instructions

RegisterAI is one NativeAOT executable for Windows x64 that registers a local MCP
server with coding harnesses, by running each harness's own command where it has one.
Keep it small: one product project, one test project, one fake harness.

## Rules a mechanism enforces

| Rule | Mechanism |
|---|---|
| Every source file opens with the two lines of the licence | `HouseRuleTests` |
| A warning is an error, and no build file switches one off | `Directory.Build.props`, `HouseRuleTests` |
| No text file has a character that nobody types: a long dash, an ellipsis, a curly quote, a no-break or zero-width space, a byte order mark | `HouseRuleTests` |
| `HarnessProcess` starts every harness, and `Child` every program in a test: without a window, and with its output read as UTF-8 | `build/BannedSymbols.txt` |
| No process is found by its name, no process tree is ended, no folder is deleted with all that is in it, and nothing reads the console | `build/BannedSymbols.txt` |
| No test is switched off. One that needs a real harness skips itself where that is not installed | `build/BannedSymbols.txt` |
| The product writes to stdout and stderr through `Terminal` alone, and nothing in the registry | `src/RegisterAI/BannedSymbols.txt` |
| General code names no harness. In `src/`, comments included, a harness is named in its own folder in `Harnesses/` and in `HarnessList.cs` | `HouseRuleTests` |
| A harness has a folder in `Harnesses/`, a line in `HarnessList.All` and a page in `docs/harnesses` named after its id | `HouseRuleTests` |
| The `error` of a result and the `text` of an advice are for a person: no option, no key of the document, no word for the caller | `PersonText`, for every result a test gets |
| No tracked file, commit or published executable names this machine or its user: no user or machine name, profile path, account SID, foreign e-mail address or path outside `C:\Apps\`, `C:\Tools\`, `C:\src\`, `D:\Other\`, `C:\Users\<you>\` and `X:\` | `build/Find-MachineDetails.ps1`, run by `MachineDetailsTests` and by `build/hooks/pre-commit` |
| `CHANGELOG.md` has the shape that `build/New-ReleaseNotes.ps1` makes a release page of: Keep a Changelog's groups, and entries that open with an icon of the legend and a bold headline of one sentence | `ChangelogTests` |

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
