<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/banner-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="docs/images/banner-light.svg">
    <img alt="RegisterAI: one command adds your MCP server to your harnesses" src="docs/images/banner-light.svg" width="580">
  </picture>
</h1>

<p align="center">
  <a href="#quick-start">Quick start</a> |
  <a href="#supported-harnesses">Harnesses</a> |
  <a href="docs/README.md">Documentation</a> |
  <a href="https://github.com/SixFive7/RegisterAI/releases/latest">Download</a> |
  <a href="CHANGELOG.md">Changelog</a>
</p>

RegisterAI is a small Windows program that adds your MCP server to the AI coding programs on your
PC, and takes it out again. These pages call such a program a **harness**.

An **MCP server** gives the AI model in a harness extra tools. Every harness keeps its own list of
servers and has its own way to change it. RegisterAI does that work for you:

- **One command for every harness.** One call works on all of them, and tells you what became of each.
- **Only your own entries.** An entry that starts another program is left alone, unless you say
  otherwise.
- **Every change is checked.** RegisterAI reads it back before it counts.
- **Made for installers.** It asks nothing and answers in JSON.

It is one file of about 4 MB for Windows x64. It needs no runtime and no administrator rights.

## Supported harnesses

| Harness | Can ask before it runs your server's tools |
|---|---|
| [**Claude Code**](docs/harnesses/claude-code.md) | Yes, if you want it to |
| [**Codex**](docs/harnesses/codex.md) | Yes, if you want it to |
| [**DeepSeek Harness**](docs/harnesses/deepseek-harness.md) (preview) | No, it has no setting for that |

It is the harness that counts, and not whose model you use in it. Is yours not here?
[Ask for it, or add it](docs/adding-a-harness.md).

## Quick start

**1. Download it.** Paste this in PowerShell. It puts two files in the folder you are in, and prints
`True` when the program is the one that the release lists. Do not go on when it does not.

```powershell
$release = 'https://github.com/SixFive7/RegisterAI/releases/latest/download'
Invoke-WebRequest "$release/RegisterAI.exe" -OutFile RegisterAI.exe
Invoke-WebRequest "$release/SHA256SUMS" -OutFile SHA256SUMS
(Get-FileHash RegisterAI.exe).Hash -eq (Get-Content SHA256SUMS).Split(' ')[0]
```

**2. Register your server.** Put your own name, folder and program in place of `demo`, `C:\Apps\Demo`
and `demo-mcp.exe`. What follows the `--` that stands alone is the command that starts your server.

> [!IMPORTANT]
> After this, your harnesses run the tools of this server without asking you. If you do not want that,
> add `--tool-approval unset` before the `--` that stands alone, every time you run `register`. A harness
> goes by the server's name, so [a project can use the approval too](SECURITY.md#what-to-know-about-the-approval).

```powershell
.\RegisterAI.exe register --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

Name a folder that only your server uses. An entry named `demo` that starts any program in it counts as
yours, and can be replaced.

The answer is a JSON document. `"exitCode": 0` near its top means that nothing failed. With another
number, an `error` says what went wrong. Read the `advice` of your harness too.

**3. Look at the result.** To use the server, start a new session in your harness.

```powershell
(.\RegisterAI.exe status --name demo --owned-root 'C:\Apps\Demo' | ConvertFrom-Json).results |
    Format-Table harnessName, state, command, toolApproval
```

```text
harnessName      state  command                   toolApproval
-----------      -----  -------                   ------------
Claude Code      ours   C:\Apps\Demo\demo-mcp.exe approve
Codex            ours   C:\Apps\Demo\demo-mcp.exe approve
DeepSeek Harness absent
```

`ours` means that your entry is there and its program exists. `ours-stale` means that the program is not
there: run step 2 again with the right path. `absent` means that there is no entry, and `unknown` that the
harness was not found. When you install a harness later, run step 2 again.

**4. Take it out again**, whenever you want:

```powershell
.\RegisterAI.exe unregister --name demo --owned-root 'C:\Apps\Demo'
```

## Where to go next

| You want to | Read |
|---|---|
| Do more by hand | [Guide](docs/guide.md) |
| Let your installer register your server | [For installers](docs/installers.md) |
| Find out why something did not work | [Troubleshooting](docs/troubleshooting.md) |
| Know exactly what it changes on your PC | [Rules](docs/reference/rules.md#what-it-changes-and-what-it-never-touches) |
| Look up something else | [All pages](docs/README.md) |
| Help, or change the code | [Contributing](CONTRIBUTING.md) |

## Licence

You may use, change and share RegisterAI for any purpose except a competing commercial product or
service. Five years after a version came out, it is also under the MIT licence. The [LICENSE](LICENSE)
file is what counts: the Functional Source License 1.1, with five years in place of two.
