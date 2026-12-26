# Claude Code

[At a glance](#at-a-glance) | [Where RegisterAI looks for it](#where-registerai-looks-for-it) |
[How an entry is written](#how-an-entry-is-written) | [Tool approval](#tool-approval) |
[Time limits](#time-limits) | [What a person does next](#what-a-person-does-next) |
[When something fails](#when-something-fails) | [By hand](#by-hand) |
[What RegisterAI relies on](#what-registerai-relies-on) | [Not covered](#not-covered)

## At a glance

| Id | `claude-code` |
|---|---|
| Program | `claude.exe` |
| The entry lives in | `.claude.json` in your profile folder, or in the folder `CLAUDE_CONFIG_DIR` names |
| Files RegisterAI writes itself | `settings.json`, one rule in it |

When Claude Code's configuration folder holds a `.config.json`, the entry lives in that file.
The folder is `%USERPROFILE%\.claude`, or the one `CLAUDE_CONFIG_DIR` names.

## Where RegisterAI looks for it

In this order, unless `--harness-exe claude-code=<path>` names the file:

1. `claude.exe` in each folder on the PATH.
2. `%USERPROFILE%\.local\bin`.
3. A global npm install: the package `@anthropic-ai\claude-code` beside each `claude.cmd` on
   the PATH, then in `%APPDATA%\npm`.
4. The VS Code extension, in `%USERPROFILE%\.vscode\extensions`: the version VS Code says is
   installed, or else the highest one it has not marked for removal.

**A file has to say that it is Claude Code.** Its version information must name the product
`Claude Code`, or it is passed over and the search goes on. The Claude desktop app has a
`claude.exe` too, which opens a window, and npm can leave a script under that name.
`--harness-exe` takes the file you name without this check.

`claude.cmd` is a batch file and is [never started](../how-it-works.md#what-to-leave-as-it-is).

## How an entry is written

| Step | How |
|---|---|
| Read it | From the file |
| Add it | `claude mcp add <name> --scope user --env KEY=VALUE -- <command> <args>` |
| Remove it | `claude mcp remove <name> --scope user` |
| Write it again | The remove, then the add |

Claude Code keeps a command as it is given and replaces `${NAME}` and `${NAME:-default}`
when it starts the server. RegisterAI does the same when it works out whose entry it is.

**An entry that is written again is a new one.** What a person added to it, such as a `timeout`, is
then gone. That happens when your entry names another program than the call, with `--replace` and
with `--take-over`. A `register` that finds your entry right leaves all of it.

**A project's own entry**, in its `.mcp.json`, takes the place of yours in that project once
the person has trusted the folder and approved that entry. A `claude -p` run uses it in place of
yours also when the person did neither, unless they refused it or switched it off, or the run
leaves the project out with `--setting-sources`. The two are never merged. An entry added in that
project with `--scope local` takes the place of both.

- **`claude mcp get` and `claude mcp list` can show another entry than a `claude -p` run uses.** They
  go by the trust and the approval: where nobody approved the project's entry they show yours, and
  the run uses the project's.
- **To keep a project's entry out of every `claude -p` run**, put
  `"disabledMcpjsonServers": ["demo"]` in your own `settings.json`. That refuses the entry of that name
  in every project, and yours is used, unless the project has one at local scope.

## Tool approval

Claude Code has no command that approves a server's tools. RegisterAI adds one rule,
`mcp__<name>__*`, to `permissions.allow` in your own `settings.json`: in
`%USERPROFILE%\.claude`, or in the folder `CLAUDE_CONFIG_DIR` names.

| | What `register` does with the file |
|---|---|
| `--tool-approval` left out | Adds the rule where the file says nothing about the server |
| `--tool-approval approve` | Adds the rule, and takes out the rules that ask for this server alone |
| `--tool-approval unset` | Takes out the rules that approve the whole server |

`toolApproval` in the output is `approve`, `ask`, `deny` or `none`: what your file and an
organisation's settings on this PC say together, or null when your file cannot be read. A rule
that refuses wins over one that asks, and one that asks wins over one that approves.

- **The rule names the server and not its program.** It holds for every server of that name,
  one that a project defines included. A `claude -p` run starts a project's server in place of
  yours without a question, also in a folder nobody trusted, unless the person refused it. The
  rule then lets its tools run; without a rule they are refused.
- **`unregister` takes the rule out**, unless Claude Code still has another entry that needs
  it.
- **A name that holds `__` or ends in `_` gets no rule**, because Claude Code would read it as
  a rule for another server as well. Its tools keep asking, and the exit code is 6 unless you
  pass `--tool-approval unset`.

**To be asked after every later `register` as well**, put `mcp__<name>__*` under
`permissions.ask` in that file yourself. RegisterAI leaves it there, unless you pass
`--tool-approval approve`.

**What can win over it.** A rule that asks or refuses wins in every file Claude Code reads. For
your own entry RegisterAI also reads an organisation's settings on this PC, in the registry and
in `%ProgramFiles%\ClaudeCode`, and the settings of each project on a fixed drive that Claude
Code lists. When a rule there wins, the advice `approval-overridden` names it and its file. It
also names what it did not read there: a file that could not be read or is only online, one of
a project with more than a megabyte, or a project there was no time for. RegisterAI never
writes in those files.

**How the file is written.** Only when a rule changes. Every key and value stays, in its
order, and the layout becomes the one Claude Code itself writes: two spaces, a line for each
item. RegisterAI takes Claude Code's own lock, replaces the file in one step and reads it
back.

A file is left as it is, and the advice says so, when it cannot be read or a write would lose
something: one with a comment, one that is not UTF-8, one that names a key twice, or one whose
`permissions` are of the wrong kind.

## Time limits

None that RegisterAI sets. In a call for every harness, `--startup-timeout` and `--tool-timeout`
change nothing here, and the advice `settings-not-set` says so. With `--harness claude-code` they are
usage errors. By its documentation, read on 2026-12-26, Claude Code gives a server 30 seconds to
start (`MCP_TIMEOUT` changes that) and ends a call after 30 minutes without an answer or progress
(`CLAUDE_CODE_MCP_TOOL_IDLE_TIMEOUT`). Both are environment variables, in milliseconds. For one
server a person can put `"timeout"` in its entry, also in milliseconds: the most one call may take.

## What a person does next

Start a new session. One that is open does not see a new or changed server. An approval
alone reaches an open session after your next message.

## When something fails

- **`settings.json` cannot be read or written.** The entry is registered, the exit code is 6,
  and `error` says why. A rule in it that wins gives no 6: `toolApproval` shows it, and with
  `--tool-approval approve` an advice says that it wins.
- **A file is held by another program.** RegisterAI tries for about 2 seconds, and then
  leaves the file as it was. When it is only Claude Code's lock on `settings.json` that is held
  that long, RegisterAI writes without it, as Claude Code itself does.
- **`claude mcp add` was cut off.** Claude Code can keep its lock, `.claude.json.lock`. The
  next add then takes 10 to 13 seconds, so do not set `--timeout` below 30.

## By hand

```powershell
claude mcp add demo --scope user --env 'DEMO_HOME=<value>' '--' 'C:\Apps\Demo\demo-mcp.exe' --stdio
claude mcp remove demo --scope user
```

Keep the quotes around `--`: when the command came with npm, PowerShell takes a bare one away.
When PowerShell does not know the command, write `&` and the path in `harnessPath` in its place.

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
| The entry lives in `.claude.json`, or in `.config.json` where that exists | 2.1.358, test | 2026-12-25 |
| `claude mcp get` shows a `timeout` that a person put in an entry; `mcp remove` and `mcp add` leave none | 2.1.358 | 2026-12-26 |
| `mcp add` and `mcp remove` take 0.5 to 1.75 seconds on a PC in normal use | 2.1.353 | 2026-12-21 |
| An add that was cut off left the lock in 3 of 13 tries | Version not noted | 2026-12-15 |
| The rule in `permissions.allow` lets the server's tools run, except one the server marks with `anthropic/requiresUserInteraction`, and a rule that asks or refuses wins over it | 2.1.353 | 2026-12-21 |
| A rule `mcp__a__b__*` approves the server `a__b`, and also the tools of a server `a` whose names begin with `b__` | 2.1.353 | 2026-12-21 |
| An open session reads a changed rule before its next answer | 2.1.353 | 2026-12-21 |
| `*` in a rule stands for any text, and is the only character that does | 2.1.358 | 2026-12-25 |
| A rule that asks or refuses, in `.claude\settings.json` or `settings.local.json` of the folder a `claude -p` run starts in, counts, trusted or not | 2.1.358 | 2026-12-25 |
| Its own write makes the folder `settings.json.lock`, takes over one of 12 seconds old and not one of 8, and replaces the file through a temporary one | 2.1.353 | 2026-12-21 |
| Its own write gives `settings.json` two spaces, line feeds and no byte order mark, whatever it had, and refuses a file with a comment | 2.1.358 | 2026-12-25 |
| A `settings.json` whose `permissions` are of the wrong kind is ignored as a whole | 2.1.358 | 2026-12-25 |
| `claude mcp get` and `claude mcp list` show a project's entry in place of the person's once the folder is trusted and the entry approved, whole and not merged; an approval in the person's own `settings.json` counts without the trust | 2.1.358 | 2026-12-26 |
| A `claude -p` run uses a project's entry in place of the person's, whole and not merged, whether or not the folder is trusted and the entry approved, also when its program is missing; not with `--setting-sources user`, and neither one when the server is switched off in `/mcp` | 2.1.358 | 2026-12-26 |
| A `claude -p` run uses the person's entry when `disabledMcpjsonServers` names the project's, in the person's `settings.json`, in `.claude\settings.json` or `settings.local.json` of the folder it starts in, or in what `.claude.json` holds for that folder | 2.1.358 | 2026-12-26 |
| An entry at local scope wins over the project's and the person's, in a `claude -p` run and in `claude mcp get` | 2.1.358 | 2026-12-26 |
| A `claude -p` run runs the tools of the server it uses when a rule in the person's `settings.json` approves them, and refuses them without one, whether or not the folder is trusted and the entry approved | 2.1.358 | 2026-12-26 |
| The product name is `Claude Code` in the native, npm and VS Code files, and `Claude` in the desktop app's | 2.1.347 | 2026-12-15 |
| npm leaves a script as `bin\claude.exe` when the package's install script did not run | npm 11.20.0 | 2026-12-15 |
| VS Code names the installed version in `extensions.json` and the replaced ones in `.obsolete` | VS Code 1.150.0 | 2026-12-15 |
| Where an organisation's settings are, and which of them count | Read in its documentation, not tried | 2026-12-25 |

## Not covered

- An entry in a project's `.mcp.json`, or one at local scope. `status` shows yours, also where
  Claude Code uses the other.
- Which entry a session with a screen uses. Only `claude mcp get`, `claude mcp list` and `claude -p`
  were asked.
- A rule for one tool: `toolApproval` can be `approve` while such a rule still asks or refuses.
- Rules in a folder Claude Code does not list, settings an organisation sends from
  Anthropic's server, lists of allowed and denied servers, and hooks.
- Whether an entry is switched off: Claude Code keeps that per project, and `enabled` is
  null here.
- An extension folder in another place, other editors, other package managers than npm, and
  Windows on Arm.
