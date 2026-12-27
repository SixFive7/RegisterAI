# Claude Code

## At a glance

| Id | `claude-code` |
|---|---|
| Program | `claude.exe` |
| The entry is in | `%USERPROFILE%\.claude.json` |
| The approval is in | `%USERPROFILE%\.claude\settings.json`, the only file RegisterAI writes itself |

When `CLAUDE_CONFIG_DIR` names a folder, both files are in that folder. When the configuration folder has a
`.config.json`, the entry is in that file.

## Where RegisterAI looks for it

1. `claude.exe` in each folder on the PATH, then in `%USERPROFILE%\.local\bin`.
2. A global npm install: the package `@anthropic-ai\claude-code` beside each `claude.cmd` on the PATH, then in
   `%APPDATA%\npm`.
3. The VS Code extension in `%USERPROFILE%\.vscode\extensions`: the version that VS Code lists as installed, or
   else the highest one it has not marked for removal.

**A file that is found has to say that it is Claude Code.** Its version information must name the product
`Claude Code`, or the search goes on. The Claude desktop app has a `claude.exe` too, which opens a window, and npm can
leave a script under that name. `--harness-exe claude-code=<path>` takes the file you name without this check.

`claude.cmd` is a batch file and is [never started](../how-it-works.md#what-to-leave-as-it-is).

## How an entry is written

| Step | How |
|---|---|
| Read it | From the file |
| Add it | `claude mcp add <name> --scope user --env KEY=VALUE -- <command> <args>` |
| Remove it | `claude mcp remove <name> --scope user` |
| Write it again | The remove, then the add |

Claude Code replaces `${NAME}` and `${NAME:-default}` in a command when it starts the server. RegisterAI does the same
when it works out whose entry it is.

**An entry that is written again is a new one.** What a person added to it, such as a `timeout`, is gone. That happens
when your entry starts another program than the call, with `--replace` and with `--take-over`.

**A project's own entry**, in its `.mcp.json`, takes the place of yours in that project once the person has trusted the
folder and approved that entry. A `claude -p` run uses it also when the person did neither. One that was added in that
project with `--scope local` takes the place of both. Entries are never merged.

- **`claude mcp get` and `claude mcp list` can show another entry than a `claude -p` run uses**, because they go by the
  trust and the approval.
- **To keep a project's entry out of every `claude -p` run**, put `"disabledMcpjsonServers": ["demo"]` in your own
  `settings.json`. Yours is then used in every project, unless one has an entry at local scope.
- **An organisation can hand out servers of its own**, which take the place of yours, or allow no others.

## Tool approval

Claude Code has no command that approves a server's tools. RegisterAI adds one rule, `mcp__<name>__*`, to
`permissions.allow` in your own `settings.json`.

| | What `register` does with the file |
|---|---|
| `--tool-approval` left out | Adds the rule where the file says nothing about the server |
| `--tool-approval approve` | Adds the rule, and takes out the rules that ask for this server alone |
| `--tool-approval unset` | Takes out the rules that approve the whole server |

`toolApproval` in the output is `approve`, `ask`, `deny` or `none`: what your file and an organisation's settings on this
PC say together. A rule that refuses wins over one that asks, and one that asks over one that approves. It is null when
your file cannot be read.

- **The rule names the server and not its program.** It holds for every server of that name, also one that a project
  defines. A `claude -p` run starts that one without a question, also in a folder that nobody trusted, and the rule then
  lets its tools run. Without a rule they are refused.
- **Other names can use the same rule.** `demo.x` has the rule of `demo_x`, because Claude Code writes both as `demo_x`,
  and the rule of `demo` also covers `demo__x`.
- **`unregister` takes the rule out**, unless another entry in your configuration has the same rule. It does not know the
  entries in the `.mcp.json` of a project.
- **For a name that has `__` in it or ends in `_`, RegisterAI writes no rule and takes none out**, because Claude Code
  would read it as a rule for another server as well. A rule that is there already counts. The exit code is 6 when the
  approval is then not as you asked.

**To be asked after every later `register` as well**, put `mcp__<name>__*` under `permissions.ask` in that file.
RegisterAI leaves it there, unless you pass `--tool-approval approve`.

**What can win over it.** A rule that asks or refuses wins in every file Claude Code reads. An organisation can let only its
own rules count: then your rules have no effect, also one that refuses. For your own entry RegisterAI also reads an
organisation's settings on this PC, in the registry and in `%ProgramFiles%\ClaudeCode`, and the settings of each project on
a fixed drive that Claude Code lists. When something there changes the answer, the advice `approval-overridden` names it
and its file. It also names what it could not read: a damaged file of the organisation, a project's file that it could not
open, that is only online or that has more than a megabyte, or a project there was no time for. A project's file that is
not valid JSON has no rules, for Claude Code as well, and is not named. RegisterAI never writes in those files.

**How the file is written.** Only when a rule changes, in one step, with Claude Code's own lock, and in the layout Claude
Code itself writes. Every key and value stays, in its order. A file is left as it is, and `error` says so, when a write
would lose something: one with a comment, one that is not UTF-8, one that names a key twice, or one whose `permissions`
are of the wrong kind.

## Time limits

RegisterAI sets none here, and the advice `settings-not-set` says so. By its documentation, Claude Code gives a server 30
seconds to start, which the variable `MCP_TIMEOUT` changes. It ends a call after 30 minutes without an answer or
progress, which `CLAUDE_CODE_MCP_TOOL_IDLE_TIMEOUT` changes. Both are in milliseconds. For one server a person can put
`"timeout"` in its entry, also in milliseconds: the most that one call may take.

## What a person does next

Start a new session. One that is open does not see a new or changed server. An approval alone reaches an open session
after your next message.

## When something fails

- **`settings.json` cannot be read or written.** The entry is registered, the exit code is 6, and `error` says why.
- **Another program holds the lock on `settings.json`, or the file itself while it is replaced.** RegisterAI tries for
  about 2 seconds. It then writes without the lock, as Claude Code does, or leaves the file as it was.
- **`claude mcp add` or `claude mcp remove` was cut off.** Claude Code can leave its lock, `.claude.json.lock`. The next
  change then takes 8 to 14 seconds, so do not set `--timeout` below 30.

## By hand

```powershell
claude mcp add demo --scope user --env 'DEMO_HOME=<value>' '--' 'C:\Apps\Demo\demo-mcp.exe' --stdio
claude mcp remove demo --scope user
```

Keep the quotes around `--`: when the command came with npm, PowerShell takes a bare one away. When PowerShell does not
know the command, write `&` and the path in `harnessPath` in its place.

The approval goes in your `settings.json`:

```json
{
  "permissions": {
    "allow": ["mcp__demo__*"]
  }
}
```

## What RegisterAI relies on

Seen on Windows 11 x64. "Test" means that a test of RegisterAI runs the real program for it.

| Fact | Version | Day |
|---|---|---|
| `mcp add` keeps the command, the arguments and the variables, values included, exactly as given | 2.1.358, test | 2026-12-25 |
| The entry is in `.claude.json`, or in `.config.json` where that exists | 2.1.358, test | 2026-12-25 |
| `claude mcp get` shows a `timeout` that a person put in an entry; `mcp remove` and `mcp add` leave none | 2.1.358 | 2026-12-26 |
| `mcp add` and `mcp remove` take 0.5 to 1.75 seconds on a PC in normal use | 2.1.353 | 2026-12-21 |
| An add that was cut off left the lock in 3 of 13 tries | Version not noted | 2026-12-15 |
| A remove that was stopped right after its write left the lock in 3 of 3 tries. The next `register` took 13 seconds in two of them, and 2 seconds in the one where the lock was deleted first. In two later tries with the lock it took 8 and 11 seconds | 2.1.358 | 2026-12-27 |
| The rule in `permissions.allow` lets the server's tools run, except one the server marks with `anthropic/requiresUserInteraction`, and a rule that asks or refuses wins over it | 2.1.353 | 2026-12-21 |
| A rule `mcp__a__b__*` approves the server `a__b`, and also the tools of a server `a` whose names begin with `b__` | 2.1.353 | 2026-12-21 |
| An open session reads a changed rule before its next answer | 2.1.353 | 2026-12-21 |
| `*` in a rule stands for any text, and is the only character that does | 2.1.358 | 2026-12-25 |
| A rule that asks or refuses, in `.claude\settings.json` or `settings.local.json` of the folder a `claude -p` run starts in, counts, trusted or not | 2.1.358 | 2026-12-25 |
| Its own write makes the folder `settings.json.lock`, takes over one of 12 seconds old and not one of 8, and replaces the file through a temporary one | 2.1.353 | 2026-12-21 |
| Its own write gives `settings.json` two spaces, line feeds and no byte order mark, whatever it had, and refuses a file with a comment | 2.1.358 | 2026-12-25 |
| A `settings.json` whose `permissions` are of the wrong kind is ignored as a whole | 2.1.358 | 2026-12-25 |
| `claude mcp get` and `claude mcp list` show a project's entry in place of the person's once the folder is trusted and the entry approved; an approval in the person's own `settings.json` counts without the trust | 2.1.358 | 2026-12-26 |
| A `claude -p` run uses a project's entry in place of the person's, trusted and approved or not, also when its program is missing; not with `--setting-sources user`, and neither one when the server is switched off in `/mcp` | 2.1.358 | 2026-12-26 |
| A `claude -p` run uses the person's entry when `disabledMcpjsonServers` names the project's, in the person's `settings.json`, in `.claude\settings.json` or `settings.local.json` of the folder it starts in, or in what `.claude.json` has for that folder | 2.1.358 | 2026-12-26 |
| An entry at local scope wins over the project's and the person's, in a `claude -p` run and in `claude mcp get` | 2.1.358 | 2026-12-26 |
| A `claude -p` run runs the tools of the server it uses when a rule in the person's `settings.json` approves them, and refuses them without one, trusted and approved or not | 2.1.358 | 2026-12-26 |
| The product name is `Claude Code` in the native, npm and VS Code files, and `Claude` in the desktop app's | 2.1.347 | 2026-12-15 |
| npm leaves a script as `bin\claude.exe` when the package's install script did not run | npm 11.20.0 | 2026-12-15 |
| VS Code names the installed version in `extensions.json` and the replaced ones in `.obsolete` | VS Code 1.150.0 | 2026-12-15 |
| Where an organisation's settings are and which of them count, what servers it can hand out, and the time limits | Read in its documentation, not tried | 2026-12-27 |

## Not covered

- An entry in a project's `.mcp.json`, at local scope or from an organisation. `status` shows yours, also where Claude Code
  uses another.
- Which entry a session with a screen uses. Only `claude mcp get`, `claude mcp list` and `claude -p` were tried.
- A rule for one tool: `toolApproval` can be `approve` while such a rule asks or refuses.
- Other settings in `settings.json`. When one of them is wrong in a way that makes Claude Code ignore the file,
  `toolApproval` can still be `approve`.
- Rules in a folder that Claude Code does not list, settings that an organisation sends from Anthropic's server, lists of
  allowed and denied servers, and hooks.
- Whether an entry is switched off: Claude Code keeps that per project, and `enabled` is null here.
- An extension folder in another place, other editors, other package managers than npm, and Windows on Arm.
