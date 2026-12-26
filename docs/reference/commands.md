# Commands and options

`registerai help` prints this as text and `registerai describe` as JSON, from the same
table the program reads its command line with. Where this page and `help` differ, `help` is
right.

| Command | What it does | What it writes |
|---|---|---|
| [`status`](#status) | Says, per harness, whether the server is registered and whose entry it is | Nothing |
| [`register`](#register) | Adds the entry, or corrects it so that it names your command | The entry, its approval and its time limits |
| [`unregister`](#unregister) | Removes the entry, only if it is yours | The entry and its approval |
| [`describe`, `help`, `license`, `--version`](#the-other-commands) | Print the contract, the licence or the version | Nothing |

## status

```text
registerai status --name <server> [options] [-- <command> [args...]]
```

Reads the entry of that name in every harness, or in those `--harness` names. Without
`--owned-root` or a command after `--`, RegisterAI cannot tell which entries are yours, so
it calls every entry it finds `foreign`.

```powershell
registerai status --name demo
registerai status --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

## register

```text
registerai register --name <server> --harness <id> [options] -- <command> [args...]
```

Adds the entry, or corrects it so that it names `<command>`. It is safe to repeat: your own
entry that names your command is kept. When its arguments or variables are not those of the
call, the advice `entry-differs` says so, and `--replace` writes them. Somebody else's entry is
refused. [The table of states](rules.md#what-each-command-does-in-each-state) has every case.

It also approves the server's tools, so the harness runs them without asking:
[Tool approval](rules.md#tool-approval) has the rules.

Three calls, each on its own:

```powershell
registerai register --name demo --harness all --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
registerai register --name demo --harness claude-code -- '${LOCALAPPDATA}/Demo/demo-mcp.exe'
registerai register --name demo --harness codex --tool-timeout 600 --env 'DEMO_HOME=C:\Apps\Demo' --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe' --stdio
```

## unregister

```text
registerai unregister --name <server> --harness <id> [options] [-- <command> [args...]]
```

Removes the entry when it is yours: name your folder with `--owned-root`, or give your
command after `--`. The approval `register` wrote goes too. Somebody else's entry is
refused with exit code 3, and an entry that is not there is not an error.

```powershell
registerai unregister --name demo --harness all --owned-root 'C:\Apps\Demo'
```

## The other commands

```powershell
registerai describe            # commands, options, harnesses, words, exit codes and the document's schema, as JSON
registerai help                # the same as text; 'help register' prints one command's part; --help and -h do the same
registerai license             # the licence terms
registerai --version           # the version alone, for example 1.0.0
```

With no arguments at all, RegisterAI prints the help text and exits with code 2.

## Options

`S`, `R` and `U` stand for `status`, `register` and `unregister`. An option may also be
written with an equals sign, `--name=demo`.

| Option | For | Meaning |
|---|---|---|
| `--name <server>` | S R U | The server's name in the harness: letters, digits, `-` and `_`. Required. A name of at most 32 characters, without `__` and without `_` at the end, works fully in every harness. |
| `--harness <id>` | S R U | A harness's [id](../harnesses/README.md), or `all` for every harness RegisterAI knows, also those a later version adds. Repeatable. Required for `register` and `unregister`; `status` asks all of them without it. |
| `--owned-root <folder>` | S R U | An entry that starts a program under this folder is yours. A full path. Repeatable. |
| `--env KEY=VALUE` | R | An environment variable for the server. Repeatable. Its value is kept [out of the output](output.md#values-that-are-kept-out). |
| `--tool-approval <word>` | R | Left out: approve the server's tools when nothing is set. `approve`: also write over a setting of this server that asks, but not over one that refuses. `unset`: take an approval away and write none. Every harness takes these two. A harness's own word, where it has more, is on its page. |
| `--startup-timeout <seconds>` | R | How long the harness waits for the server to start: 1 to 86400, or `unset` for the harness's own limit. Left out, it stays as it is. |
| `--tool-timeout <seconds>` | R | The same for one call of a tool. |
| `--replace` | R | Write your own entry again even when it already matches. |
| `--take-over` | R | Replace somebody else's entry. Only for when a person has just asked for exactly that. |
| `--dry-run` | R U | Say what would happen, and change nothing. |
| `--timeout <seconds>` | S R U | The time for the whole run, 1 to 3600 seconds. The default is 30. [A write starts only while enough of it is left](rules.md#a-write-starts-only-while-there-is-time). |
| `--harness-exe <id>=<path>` | S R U | Use this program for a harness and do not search. A full path. A batch file is refused, unless the harness's page takes it. Repeatable. |

**Some options fit only some harnesses.** The two time limits and a harness's own
approval words are such options; the
[comparison](../harnesses/README.md#side-by-side) says which. When one of the harnesses you
name lacks it, the call is a usage error that says which harness it is, and nothing runs.
With `--harness all` you then make two calls.

## Quoting

Everything after `--` is the server's own command line. It reaches the harness argument by
argument and unchanged, so your shell must not change it first:

- **PowerShell and bash:** single quotes, `'${LOCALAPPDATA}/Demo/demo-mcp.exe'`.
- **Windows PowerShell 5.1** also drops double quotes inside an argument and an empty argument,
  and spoils one that has a blank and ends in a backslash. Use PowerShell 7.3 or later for
  those.
- **cmd.exe** expands `%NAME%` even inside double quotes, and leaves `${NAME}` alone.

`--dry-run` shows exactly what arrived.

## What is a usage error

Exit code 2, one JSON document with the reason in `error`, and nothing is run:

- a command, option or harness id that does not exist, an option of another command, or a
  required one left out;
- an option without its value, one that takes none and has one, or one given twice that is not
  repeatable;
- a `register` without a command after `--`, or a word before `--` that is no option;
- an empty command after `--`, or any `--` after `describe` or `license`;
- a `--name` with another character than letters, digits, `-` and `_`;
- an `--env` without `=`, or whose key is not letters, digits and `_` or starts with a digit, or
  the same key twice;
- an approval word or a time limit that a harness you name lacks;
- an `--owned-root` or `--harness-exe` that is not a full path;
- a `--harness-exe` that names a `.cmd` or `.bat` file, unless the harness's page takes it:
  [why](../how-it-works.md#what-to-leave-as-it-is), or the same harness twice;
- a number of seconds outside its range;
- anything after `--version` or `--help`, and after `help` a second word or one it does not know.
