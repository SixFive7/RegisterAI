# Output

`status`, `register`, `unregister` and every usage error write one JSON document to standard output,
in UTF-8. `describe` writes [another one](#what-describe-prints). `help`, `license` and `--version` write
text, and so does a call without arguments. Everything else goes to standard error.

Three whole documents, which the tests hold the program to: a
[`register`](../../tests/RegisterAI.Tests/Golden/register.json), a
[`status`](../../tests/RegisterAI.Tests/Golden/status.json) and an
[`unregister`](../../tests/RegisterAI.Tests/Golden/unregister.json).

## The document

### The run

| Key | What it holds |
|---|---|
| `tool`, `version` | `registerai`, and its version. |
| `schema` | The schema number, `1`. See [Compatibility](#compatibility). |
| `verb` | The command, or null when a usage error named none. |
| `dryRun` | Whether this was a dry run. |
| `exitCode` | The [exit code](#exit-codes). |
| `error` | Why the whole run failed, or null. For a usage error it names options, so it is for you and not for a person who uses your program. |
| `server` | What you asked for: `name`, `command`, `args` and the names in `env`. Null in a usage error. |
| `results` | One result for each harness, always in the same order. Empty when `error` is not null. |

### A result

| Key | What it holds |
|---|---|
| `harness`, `harnessName` | The harness's id, to store, and its name, to show. |
| `harnessPath` | The harness's program, or null when it was not found. |
| `config` | The file the entry is in, or would be in. |
| `error` | What went wrong in this harness, to show to a person, or null. |
| `advice` | What a person has to do or to know. See [Advice](#advice). |

A `status` result has the keys of [the entry](#an-entry) as well. A `register` or `unregister` result
has these:

| Key | What it holds |
|---|---|
| `before`, `after` | [The entry](#an-entry) before the change, and as it was read back. In a dry run `after` is what is expected. |
| `action` | What was done. See [Actions](#actions). |
| `ran` | Every command of the harness that was run, to read or to write: `argv`, `exitCode` and `timedOut`. A command that was not started has no exit code, and `timedOut` is false. |
| `said` | What the harness printed while it wrote, or null. |
| `manual` | The PowerShell line that adds or removes the entry [by hand](../guide.md#do-it-without-registerai), without its approval and time limits. `<value>` stands for the value of a variable. Null for a harness that has no command for it, and for one you left out. |

### An entry

| Key | What it holds |
|---|---|
| `state` | Whose entry it is, and whether its program is right. See [States](#states). |
| `command`, `args` | The command line of the entry. |
| `env` | The names of its variables, never their values. |
| `resolvesTo` | The full path of the program, as the harness would find it, also when that file is gone. Null when it cannot be told: for a bare name that is not on the PATH, or a path that is not full. |
| `enabled` | Whether the entry is switched on. Null where the harness does not say. |
| `toolApproval` | `approve` when the harness runs the server's tools without asking, `none` when nothing is set, or else the harness's own word, such as `ask` or `prompt`. A rule for one tool alone does not show here. |
| `settings` | The time limits in seconds, `startupTimeout` and `toolTimeout`, each null when it is not set. `error` says why they could not be read. Null for a harness in which RegisterAI sets none. |

`toolApproval` and `settings` are null where there is no entry of yours, for `unregister`, and after a
write that failed. `toolApproval` is also null when it could not be read.

## States

| State | Meaning |
|---|---|
| `absent` | There is no entry of that name. |
| `ours` | It is [yours](rules.md#whose-entry-it-is). Its program exists, and is the one you gave if you gave one. |
| `ours-stale` | It is yours, but its program is gone or is another than the one you gave. |
| `foreign` | It is not known to be yours. Without a folder or a command in the call, that is every entry. |
| `unreadable` | The configuration could not be read. RegisterAI assumes nothing, and writes nothing. |
| `unknown` | RegisterAI has to ask the harness, and did not find it. |

**To see whether a harness is on the PC, look at `harnessPath`** and not at the state. Some harnesses are
read from their file, which needs no program: without one the state is `absent`, or that of an entry that
is still in the file.

## Actions

| Action | Meaning |
|---|---|
| `none` | No entry was written or removed: yours was right already or, for `unregister`, there was none. `error` can still name a setting that failed, and an `unregister` still takes out an approval that was left. |
| `added` | The entry was written where there was none. |
| `replaced` | Your entry, or one you took over, was written again. |
| `updated` | The entry was kept, and its approval or a time limit was written. |
| `removed` | The entry was removed. |
| `excepted` | You left this harness out. Its entry was read, and `after` is the same as `before`. `error` is null, whatever is there. |
| `refused-foreign` | The entry is not known to be yours. Nothing was written. |
| `refused-unreadable` | The configuration could not be read. Nothing was written. |
| `harness-not-found` | The harness's program is needed and was not found. Nothing was written. |
| `failed` | The change could not be made or confirmed. `error` says why, and `after` what is there now: the old entry can be gone. |

## Advice

Each item has a `code` for your program and a `text` for a person. The `text`, like the `error` of a
result, names no option and no key of this document, so you can show it as it is. It can quote the
harness. An advice never changes the exit code.

| Code | Meaning |
|---|---|
| `restart-session` | The entry changed. What is open in the harness does not see that yet, and the text says what to start anew. |
| `restart-for-path` | The entry names a command without its path. A harness that was started before its folder was on the PATH has to be started again. |
| `entry-disabled` | Your entry is switched off, so the harness does not start the server. RegisterAI leaves it off. The text says how to switch it on. |
| `entry-differs` | Your entry was kept, and has other arguments or variables than this call. `--replace` writes those of the call. |
| `settings-not-set` | The approval or a time limit is not as you asked, or could not be read. The text says which and why. |
| `approval-overridden` | A rule of an organisation or a project wins over your own settings, or one of their files could not be read. RegisterAI changes neither. |

## Exit codes

| Code | Name | Meaning | What to do |
|---|---|---|---|
| 0 | `done` | Every change was made and read back, or none was needed. | Show the advice. |
| 1 | `failed` | A change could not be made or confirmed, or the document could not be written. | Show `error`, and [`manual` where it fits](../installers.md#read-the-answer). |
| 2 | `usage` | The command line was [not understood](commands.md#what-is-a-usage-error). No harness was run. | Correct the call. |
| 3 | `foreign` | Refused: an entry is not known to be yours. | Ask the person before you pass `--take-over`. |
| 4 | `unreadable` | Refused: a harness's configuration could not be read. | Show `error`. |
| 5 | `harness-not-found` | The harness's program is needed and was not found. | Say so, or pass `--harness-exe`. |
| 6 | `settings-not-set` | The entry is as you asked, but its approval or a time limit is not, or could not be read. After `unregister`, an approval may still be there. | Show `error`. The entry itself is done. |

**One harness can fail while another is done, so look at each result.** The run has one code, the first
of 1, 4, 3, 5, 6 and 0 that a result gives. Some cases need a word more:

- When an `error` says that the time was too short, call again with a longer `--timeout`.
- In a call for every harness, `harness-not-found` counts only when every result has it, or is of a
  harness that you left out and that was not found either. When you name harnesses with `--harness`, each
  one counts.
- `status` never gives 3: a `foreign` entry is its answer.
- A `register` gives 0 also when there is no file at the path you gave. The state is then `ours-stale`.
- Three things give only an advice, and no 6: a rule that a person or an organisation chose and that
  wins, a time limit that RegisterAI does not set in one harness of a call for all, and `unset` as the
  approval in a harness that has no setting for it.
- When nobody reads the document, code 0 becomes 1 and standard error says why. The changes have been
  made by then, and `status` shows them.

## Values that are kept out

The value of a variable can be a secret. `env` has its name alone, `ran` shows `<redacted>` in its place
and `manual` shows `<value>`. `entry-differs` names a variable with another value and shows neither. When
a configuration cannot be read, `error` gives the place in it and not what stands there.

RegisterAI also takes the values of your `--env` out of what a harness prints. That is not certain for a
value of one or two characters, for one that the harness prints in another form, or for two that overlap
in what it prints. And some things are shown as they are:

- the arguments of the server, so give it a secret with `--env` and not as an argument;
- the rest of an `--env` that your shell cut at a space, in a usage error: put quotes around it;
- paths, which can hold a Windows user name.

So read a document before you publish it.

## What describe prints

`registerai describe` prints the whole contract: `tool`, `version`, `schema`, `verb`, `summary`, `verbs`,
`harnesses`, `states`, `actions`, `advice`, `exitCodes`, `exitCodeOrder` and `output`. The last is the JSON
Schema of the document on this page.

## Compatibility

After 1.0.0, a key or a published word is removed or renamed only with a new schema number. New keys, words
and harnesses can come without one, so accept what you do not know.
