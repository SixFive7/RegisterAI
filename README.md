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

RegisterAI is a small Windows program that adds your MCP server to the AI coding programs on
your PC, and takes it out again. These pages call such a program a **harness**.

An **MCP server** gives the AI model in a harness extra tools. Every harness keeps its own
list of servers, with one entry for each, and has its own way to change it. RegisterAI does
that work for you:

- **One command for every harness.** One call works on all of them, and you get a result for each.
- **Only your own entries.** One that somebody else wrote is left alone, unless you say
  otherwise.
- **Every change is checked.** RegisterAI reads it back before it counts.
- **Made for installers.** It asks nothing and answers in JSON.

It is one file of about 4 MB for Windows x64. It needs no runtime and no administrator
rights.

## Supported harnesses

| Harness | Asks before it runs the server's tools |
|---|---|
| [**Claude Code**](docs/harnesses/claude-code.md) | Only if you want it to |
| [**Codex**](docs/harnesses/codex.md) | Only if you want it to |
| [**DeepSeek Harness**](docs/harnesses/deepseek-harness.md) (preview) | No: it runs them without asking |

Do you use DeepSeek's models in another harness of this list? Then the entry in that harness counts:
each keeps its own list of servers.

Is yours not here? [Ask for it, or add it](docs/adding-a-harness.md).

## Quick start

**1. Download it.** Paste this in PowerShell. It puts two files in the folder you are in, and
prints `True` when the program is the one the release lists.

```powershell
$release = 'https://github.com/SixFive7/RegisterAI/releases/latest/download'
Invoke-WebRequest "$release/RegisterAI.exe" -OutFile RegisterAI.exe
Invoke-WebRequest "$release/SHA256SUMS" -OutFile SHA256SUMS
(Get-FileHash RegisterAI.exe).Hash -eq (Get-Content SHA256SUMS).Split(' ')[0]
```

**2. Register your server.** Put your own name, folder and program in place of `demo`,
`C:\Apps\Demo` and `demo-mcp.exe`. `--owned-root` names the folder whose programs are yours.
What follows the `--` that stands alone is the command that starts your server. Your server is
registered in every supported harness on your PC. Run the same line again after you install
another one.

> [!IMPORTANT]
> After this your harnesses run the server's tools without asking you. If you do not want
> that, add `--tool-approval unset` before the `--` that stands alone, every time you run
> `register`. The harness then goes by its own settings; one that does not ask stays that way.

```powershell
.\RegisterAI.exe register --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

It answers with a JSON document. Add `--dry-run` before the `--` that stands alone to see what
would happen, without a change.

**3. Look at the result**, as a table. To use the server, start a new session in your harness.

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

`ours` means that the entry is yours and right, and `absent` that there is none. A harness that
is not on this PC says `absent` too, or `unknown`. `approve` means that the harness runs the
server's tools without asking.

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

You may use, change and share RegisterAI for any purpose except a competing commercial
product or service. Five years after a version came out it is also under the MIT licence.
The [LICENSE](LICENSE) file is what counts: it is the Functional Source License 1.1 with
five years in place of two.
