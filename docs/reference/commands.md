# Commands and options

`registerai help` prints this as text and `registerai describe` as JSON, from the table that the
program itself uses. The examples write `registerai`. When its folder is not on your PATH, write
`.\RegisterAI.exe` in that folder.

## status

```text
registerai status --name <server> [options] [-- <command> [args...]]
```

Reports the entry of that name in every harness. It only reads. Give your folder or your command, or
even your own entry is `foreign`: RegisterAI cannot know that it is [yours](rules.md#whose-entry-it-is).

```powershell
registerai status --name demo
registerai status --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

## register

```text
registerai register --name <server> [options] -- <command> [args...]
```

Adds the entry in every harness, or corrects yours so that it starts `<command>`. It also
[approves the server's tools](rules.md#tool-approval), so the harness runs them without asking.

It is safe to repeat. An entry that already starts your program is kept with its arguments and
variables, unless you pass `--replace`. Somebody else's entry is refused.
[This table](rules.md#what-each-command-does-in-each-state) has every case.

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
registerai register --name demo --owned-root 'C:\Apps\Demo' --replace --env 'DEMO_HOME=C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe' --stdio
```

## unregister

```text
registerai unregister --name <server> [options] [-- <command> [args...]]
```

Removes your entry from every harness, with its approval. Give your folder or your command, as for
`status`. An entry that is not there is not an error. Somebody else's stays, with exit code 3.

```powershell
registerai unregister --name demo --owned-root 'C:\Apps\Demo'
```

## The other commands

| Command | What it prints |
|---|---|
| `registerai describe` | [The contract as JSON](output.md#what-describe-prints), with the schema of the output |
| `registerai help` | The help text, as `--help` and `-h` do. With no arguments at all it prints too, with exit code 2 |
| `registerai help register` | The help of one command, as `registerai register --help` does |
| `registerai license` | The licence terms |
| `registerai --version` | The version alone, for example `1.0.0` |

## Options

S, R and U stand for `status`, `register` and `unregister`. You can also write an option as
`--name=demo`, which you need when its value begins with `--`.

| Option | For | Meaning |
|---|---|---|
| `--name <server>` | S R U | Required. The server's name in the harness: ASCII letters, digits, `-` and `_`. A name of at most 32 characters that begins with a letter or a digit, without `__` and without `_` at the end, works in every harness. |
| `--owned-root <folder>` | S R U | The full path of your server's folder. An entry that starts a program in it is yours. Repeatable. |
| `--env KEY=VALUE` | R | An environment variable for the server. The key has ASCII letters, digits and `_`, and does not begin with a digit. Its value is [kept out of the output](output.md#values-that-are-kept-out). Repeatable. |
| `--tool-approval <word>` | R | Left out: approve the tools where nothing is set. `approve`: also where a setting for this server asks. `unset`: take an approval away and write none. [Every case](rules.md#tool-approval) |
| `--replace` | R | Write your entry again, with exactly the arguments and variables of this call. |
| `--take-over` | R | Replace somebody else's entry. Only for when a person has just asked for that. |
| `--dry-run` | R U | Say what would happen, and change nothing. |
| `--timeout <seconds>` | S R U | The time for the whole run, 1 to 3600 seconds. The default is 30. [Why a write can be refused for it](rules.md#a-write-starts-only-while-there-is-time) |

### Seldom needed

A call without these is for every harness, and right for nearly everybody.

| Option | For | Meaning |
|---|---|---|
| `--startup-timeout <seconds>` | R | How long the harness waits for the server to start: 1 to 86400 seconds, or `unset` for the harness's own limit. Left out, it stays as it is. |
| `--tool-timeout <seconds>` | R | The same for one call of a tool. |
| `--harness <id>` | S R U | Only this [harness](../harnesses/README.md). Repeatable. `all` is the same as leaving it out. |
| `--except-harness <id>` | R | Every harness but this one. Its entry is read and not written, so one that is there [stays until `unregister` takes it out](../installers.md#let-the-person-choose-per-harness). Repeatable. Not together with `--harness`. |
| `--harness-exe <id>=<path>` | S R U | The full path of this harness's program, in place of the search. Repeatable, once for each harness. |

**A time limit** goes to every harness that RegisterAI can set it in. For any other the advice
`settings-not-set` says so, unless you gave `unset`, and the exit code stays as it is. It is a usage
error only when you name such a harness with `--harness`.

**Some harnesses have more words for `--tool-approval`.** Such a word fits that harness alone, so name
it with `--harness`. The [comparison](../harnesses/README.md#side-by-side) shows who has which.

## Quoting

What stands after `--` reaches the harness argument by argument and unchanged, so your shell must not
change it first. `--dry-run` shows what arrived.

- **PowerShell and bash:** use single quotes, `'C:\Apps\Demo\demo-mcp.exe'`, so that a `$` stays as it is.
  Give a full path: not every harness replaces a variable such as `${LOCALAPPDATA}`.
- **Windows PowerShell 5.1** drops double quotes inside an argument, drops an empty argument, and spoils
  one that has a space and ends in a backslash. Use PowerShell 7.3 or later for those.
- **cmd.exe** expands `%NAME%` even inside double quotes, and leaves `${NAME}` alone.

## What is a usage error

Exit code 2, with the reason in `error`. No harness was run. Besides a wrong word, a missing value or a
number outside its range, these are usage errors:

- a `register` without a command after `--`, an empty command, or a word before `--` that is no option;
- an option of another command, or one that is given twice and is not repeatable;
- the same variable twice in `--env`, whatever its case;
- an approval word that one of the harnesses of the call does not have, and a time limit that a harness
  you name cannot take;
- `--except-harness` together with `--harness`, or with the word `all`;
- an `--owned-root` or `--harness-exe` that is not a full path;
- a `.cmd` or `.bat` file as `--harness-exe`, [unless that harness has one](../how-it-works.md#what-to-leave-as-it-is);
- anything after a `--version` or `--help` that stands first, and more than one command after `help`.
