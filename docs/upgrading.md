# Upgrading

From version 0.4.0 to 1.0.0. The servers you have registered stay as they are. The options, some
keys and words of the answer and some of the behaviour are different, so a script or a program that
runs RegisterAI has to change with it. This page holds what such a caller has to know; the
[changelog](../CHANGELOG.md) has every change.

- [In short](#in-short)
- [What only 0.4.0 takes out](#what-only-040-takes-out)
- [Options](#options)
- [The answer](#the-answer)
- [What behaves differently](#what-behaves-differently)
- [What describe prints](#what-describe-prints)

## In short

```powershell
# 0.4.0
registerai register --name demo --client all --scope user --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'

# 1.0.0
registerai register --name demo --harness all --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

1. Rename the [options](#options), and take `--scope user` out of every call.
2. Rename the [keys and words](#the-answer) you read. `schema` is 1 in both versions, so look at
   `version` to tell them apart.
3. Accept [exit code 6](reference/output.md#exit-codes), from `unregister` and `status` too: the
   entry is as you asked, or gone, and its approval or a time limit is not right or could not be
   read.
4. Decide about the approval. `register` now approves the server's tools in `claude-code` too. Pass
   `--tool-approval unset` on every `register` when the harness should decide whether it asks.
5. Decide whether you want `all`. It takes in `deepseek-harness` now, and later every harness
   RegisterAI learns. `deepseek-harness` runs tools without asking, and `unset` does not change that.

## What only 0.4.0 takes out

Version 1.0.0 neither shows nor removes two things that 0.4.0 could write. Both keep working when you
leave them. To take one out, run 0.4.0, which stays on the
[releases page](https://github.com/SixFive7/RegisterAI/releases/tag/v0.4.0).

```powershell
# an entry of one project, in its .mcp.json or .codex\config.toml
registerai unregister --name demo --client all --scope project --project 'C:\src\repo' --owned-root 'C:\Apps\Demo'

# a folder that 'path add' put on your PATH; leave it while an entry names a program without a folder
registerai path remove 'C:\Apps\Demo'
```

An entry that stays in a project can be used there
[in place of the one for all projects](reference/rules.md#where-an-entry-counts).

## Options

An old name is a usage error: exit code 2, and nothing runs.

| 0.4.0 | 1.0.0 |
|---|---|
| `--client <id>` | `--harness <id>` |
| `--client-exe <id>=<path>` | `--harness-exe <id>=<path>`. A batch file is a usage error, unless the harness's page takes it: name the program it runs. |
| `--codex-tool-approval <mode>` | `--tool-approval <mode>`, which takes `auto`, `prompt` and `writes` beside `approve` and `unset`. A call that had both options becomes two calls. |
| `--codex-tool-approval unset` | `--tool-approval unset`, which takes away `approve` alone. To take out `prompt`, name `codex` alone and call with `approve` first and with `unset` after that. |
| `--codex-startup-timeout <seconds>` | `--startup-timeout <seconds>` |
| `--codex-tool-timeout <seconds>` | `--tool-timeout <seconds>` |
| `--scope user` | Gone. Every entry is the user's, for all projects. |
| `--scope project`, `--project <dir>` | Gone |
| `path add`, `path remove`, `--path-folder <dir>` | Gone. RegisterAI changes no PATH. |

**A time limit, `auto`, `prompt` or `writes` fits only a harness that has it.** With `--client all`,
0.4.0 used such an option for `codex` and passed over `claude-code`. Now that call is a usage error
that names the harness without it, so make [two calls](reference/commands.md#options). A call that
names its harnesses, and not `all`, gives exit code 5 when one of them is not on the PC, also when
the others are done.

**`--tool-approval` works in `claude-code` too**, where it changed nothing before. `approve` also
takes out a rule of the user that asks before this server's tools run, and `unset` takes out the rule
that approves them.

## The answer

| Where | 0.4.0 | 1.0.0 |
|---|---|---|
| The document | `path` | Gone |
| A result | `client`, `clientPath` | `harness`, `harnessPath` |
| | `scope`, `project` | Gone |
| An entry | `codex`, with `startupTimeout`, `toolTimeout` and `error` | `settings`, with the same three |
| | `codex.toolApproval`, null when not set | `toolApproval` of the entry itself, `none` when not set |
| | `toolApproval` is null for `claude-code` | It says `approve`, `ask`, `deny` or `none` there |
| | | New: `enabled`, false when the entry is switched off, and null when that is not known |
| `action` | `client-not-found` | `harness-not-found` |
| `advice`, its codes | `claude-restart-session`, `codex-new-thread` | `restart-session` |
| | `codex-restart-for-path` | `restart-for-path` |
| | `codex-settings-not-set` | `settings-not-set` |
| | `claude-approve-project`, `codex-trust-project` | Gone |
| | `path-missing` | Gone. `resolvesTo` is null when a program without a folder is not on the PATH. |
| | | New: `approval-overridden`, `entry-differs`, `entry-disabled` |
| `advice`, its keys | `command` | Gone |
| Exit code | 0 when the approval or a time limit did not take | 6, and the result's `error` says why. Still 0 when a rule that a person or an organisation chose wins: `toolApproval` or an advice shows it. |
| | A dry run gives no 1 | It gives 1 or 6 when it finds that a real run would |

Every other key and word is as it was. [Output](reference/output.md) explains them all.

## What behaves differently

- **There is a third result**, for `deepseek-harness`, with `--harness all` and with a `status`
  without `--harness`. When that harness is not on the PC, `register` says `harness-not-found` with
  an `error`, and the exit code is that of the others. Its `manual` is always null.
- **A kept entry that is not as you asked says so.** `register` still keeps your entry when it names
  your command, with the arguments and variables it has. The new advice `entry-differs` names what
  differs, and `--replace` writes what you asked.
- **Your own `codex` entry is changed in place**, so what a person added to it stays. When the
  harness does not take the change, the run fails and the entry is as it was.
- **Some names do not work fully in every harness.** One with `__` or with `_` at the end gets no
  approval in `claude-code`, which gives exit code 6 unless you pass `--tool-approval unset`. One of
  more than 32 characters fails in `deepseek-harness`, with exit code 1.
- **A `claude.exe` on the PATH has to say that it is the harness.** 0.4.0 took any file of that name.
  Now its [version information](harnesses/claude-code.md#where-registerai-looks-for-it) counts. If
  you use another program of that name on purpose, name it with `--harness-exe`.
- **A `--timeout` of a few seconds can fail where it did not before**, because
  [a write starts only while there is time](reference/rules.md#a-write-starts-only-while-there-is-time).
- **An answer that cannot be written is a failure**, with exit code 1 where it was 0.

## What describe prints

| 0.4.0 | 1.0.0 |
|---|---|
| `clients` | `harnesses` |
| `client-command`, in `writes` and `reads` | `harness-command`. `writes` is `file` for a harness that has no command for it. |
| `config`, with `user` and `project` | `config`, one text |
| `$defs.codexSettings` in `output` | `$defs.settings` |
| `$defs.userPath` and `$defs.deadEntry` in `output` | Gone |
| `scopes`, `requiredWhen`, a command's `argument` | Gone |
| `client-not-found`, the name of exit code 5 | `harness-not-found` |
| | New: `settings-not-set`, the name of exit code 6 |
