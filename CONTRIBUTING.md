# Contributing

Thank you for looking. A good report of a problem, or a fact you tried out in a harness, helps
as much as code.

- **Something does not work:** see [Troubleshooting](docs/troubleshooting.md), then
  [open an issue](https://github.com/SixFive7/RegisterAI/issues/new/choose).
- **A harness is missing:** [Adding a harness](docs/adding-a-harness.md).
- **A security problem:** [privately](SECURITY.md), not in an issue.
- **A change of your own:** open an issue first when it is more than a small fix, so that no
  work is wasted.

By opening a pull request you agree that your change is under the same [licence](LICENSE) as
the rest.

## Build and test

You need Windows x64, the .NET 11 SDK (11.0.101 or later), the Visual Studio C++ build tools,
PowerShell 7.2 or later, and Git.

```powershell
git clone https://github.com/SixFive7/RegisterAI.git
cd RegisterAI
git config core.hooksPath build/hooks    # refuses a commit that carries details of your PC
pwsh build/Publish.ps1                   # writes artifacts\publish\RegisterAI.exe
dotnet test                              # runs that file, so publish first
```

The tests run the program against a fake harness that plays every supported one. Where the real
harnesses are installed, some tests also run them, as copies where that is possible, with their
configuration and your profile pointed into scratch. No test writes a configuration of yours.
One check reads those files afterwards, to show that nothing was left in them, and the program
itself also reads the settings an organisation put on your PC.

## Where things are

| Folder | What it holds |
|---|---|
| `src/RegisterAI` | The program. [How it works](docs/how-it-works.md#where-it-is-in-the-code) says which file does what |
| `tests/RegisterAI.Tests` | The tests |
| `tests/FakeHarness` | The fake harness |
| `build` | Publishing, the scan for details of a PC, and the release |
| `docs` | The documentation, with [an index](docs/README.md) |

## Rules for a change

[AGENTS.md](AGENTS.md) has them all, and names the test where one holds it. The ones you meet first:

- Warnings are errors, and no test is switched off. One that needs a real harness skips itself
  where that is not installed.
- Every source file opens with the two-line licence header.
- No characters that a keyboard does not have, such as long dashes and curly quotes.
- No user name, PC name or profile path in any file or commit. Examples use the server `demo` in
  `C:\Apps\Demo`.
- A test that starts a real harness points its configuration folders and the profile into
  scratch first.
- General pages and general code say "harness". A product's name is only on that harness's own
  page, in its own folder in the code, in the lists of harnesses and the changelog, and where a
  value holds it.
- A fact about a harness has its version and its day.
- A change a user can notice gets an entry under `[Unreleased]` in the
  [changelog](CHANGELOG.md). It opens with an icon from the legend and a bold headline: one
  sentence with a full stop, of at most 100 characters. The text after it does not repeat it.

## Making a release

For the maintainer: move the entries under `## [x.y.z] - <date>`, open that section with a
paragraph on what the release is, commit and push. Then run
`pwsh build/New-Release.ps1 -Version <x.y.z>` from a clean tree. It tags the commit, publishes,
runs every test with the real harnesses, scans the program for details of the PC, and creates
the GitHub release from the changelog.
