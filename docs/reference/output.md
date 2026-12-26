# Output

`status`, `register`, `unregister`, `describe` and every usage error write exactly one JSON
document to standard output, in UTF-8. `help`, `license` and `--version` write plain text, and
so does a call without any argument. Diagnostics go to standard error. When standard output
does not take the document, because nobody reads it for example, exit code 0 becomes 1, any
other stays, and standard error says why. What the run did is done by then: `status` shows it.
`registerai describe` prints the document's JSON Schema.

- [The document](#the-document): [the run](#the-run), [a result](#a-result),
  [an entry](#an-entry)
- [States](#states), [actions](#actions), [advice](#advice), [exit codes](#exit-codes)
- [Values that are kept out](#values-that-are-kept-out)
- [What describe prints](#what-describe-prints)
- [Compatibility](#compatibility)
- [A whole document](#a-whole-document)

## The document

### The run

| Key | What it holds |
|---|---|
| `tool` | Always `registerai`. |
| `version` | The version of RegisterAI. |
| `schema` | The schema number, `1`. See [Compatibility](#compatibility). |
| `verb` | The command, or null when a usage error named none. |
| `dryRun` | Whether this was a dry run. |
| `exitCode` | The [exit code](#exit-codes). |
| `error` | Why the whole run failed, or null. For a usage error it names options: that text is for you, and not for a person. |
| `server` | What you asked for: `name`, `command`, `args` and the names in `env`. Null in a usage error. |
| `results` | One result for each harness, in a fixed order. Empty in a usage error, and when RegisterAI stopped on an error of its own: exit code 1, with the reason in the `error` above. |

### A result

| Key | In | What it holds |
|---|---|---|
| `harness` | all | The harness's id, for a program. |
| `harnessName` | all | Its name, to show a person. |
| `harnessPath` | all | The harness's program that was used, or null when none was found. |
| `config` | all | The file the entry lives in, or would. |
| `advice` | all | What a person still has to do or know. See [advice](#advice). |
| `error` | all | What went wrong in this harness, as a text to show a person, or null. |
| `before`, `after` | `register`, `unregister` | [The entry](#an-entry) before the change, and as it was read back after it. In a dry run `after` is what is expected. |
| `action` | `register`, `unregister` | What was done. See [actions](#actions). |
| `ran` | `register`, `unregister` | Every harness command that was run: `argv`, `exitCode` and `timedOut`. One that was not started because too little time was left has no exit code. |
| `said` | `register`, `unregister` | What the harness printed while it wrote. When the last command that adds or removes the entry fails, `error` has the first 300 characters of what it printed. |
| `manual` | `register`, `unregister` | The PowerShell line that writes or removes the entry by hand, without its approval and time limits. When an entry of that name is still there, remove it before you add one. `<value>` stands for each variable's value. Null for a harness that has no command for it, and for one you left out. |

A `status` result carries the entry's keys itself, in place of `before` and `after`.

### An entry

| Key | What it holds |
|---|---|
| `state` | Whose entry it is and whether it is right. See [states](#states). |
| `command`, `args` | The command line in the entry. |
| `env` | The names of its variables, never their values. |
| `resolvesTo` | The full path the command names, as the harness would find it, also when that file is gone. Null for a file name that is not found on the PATH, for a path that is not full, and where `command` is null. |
| `enabled` | Whether the entry is switched on, true or false. Null where the harness has no such switch or does not say, and where there is no entry. |
| `toolApproval` | Whether the harness runs the server's tools without asking: `approve` when it does, `none` when the entry says nothing, or the harness's own word, which its page explains. A rule for one tool is not looked at. |
| `settings` | The entry's time limits in seconds, `startupTimeout` and `toolTimeout`, each null when it is not set, and `error`, which says why they could not be read. Null for a harness in which RegisterAI sets no time limits. |

`toolApproval` and `settings` are also null for an entry that is not yours, where there is
no entry, for `unregister`, and after a write that failed. `toolApproval` is null as well
where it could not be read.

## States

| State | Meaning |
|---|---|
| `absent` | No entry of that name. |
| `ours` | Your own entry, naming a file that exists, and your command when you gave one. |
| `ours-stale` | Your own entry, naming a file that is gone or something other than your command. |
| `foreign` | An entry you did not write. |
| `unreadable` | The configuration could not be read. RegisterAI assumes nothing and writes nothing. |
| `unknown` | The harness was not found, so nothing is known. |

[Whose entry it is](rules.md#whose-entry-it-is) says how that is decided. Where RegisterAI
reads an entry from the harness's file, it needs no program for that: a harness that is not on
the PC is then `absent` and not `unknown`, and `harnessPath` is null.

## Actions

| Action | Meaning |
|---|---|
| `none` | The entry was not written: it named your command already or, for `unregister`, was not there. `unregister` can then still take out an approval that was left behind. Also when only a time limit or the approval was wrong and could not be set; the exit code is then 6. |
| `added` | The entry was written where there was none. |
| `replaced` | Your entry, or one you took over, was written again. |
| `updated` | The entry was kept, and its approval or a time limit was written and reads back. |
| `removed` | The entry was removed. |
| `excepted` | You left this harness out with `--except-harness`. Its entry was read, and nothing was written. `after` is the same as `before`, and `error` and `manual` are null whatever is there. |
| `refused-foreign` | The entry belongs to somebody else. Nothing was written. |
| `refused-unreadable` | The configuration could not be read. Nothing was written. |
| `harness-not-found` | The harness's program was not found. Nothing was run. |
| `failed` | A harness command failed or ran out of time, or a change could not be made or confirmed. `error` says which. |

## Advice

Each item in `advice` has a `code` to match on and a `text` to show a person. An advice alone
does not change the exit code.

In a `text`, and in the `error` of a result, RegisterAI's own words name no option of RegisterAI
and no key of this document, so a program can show each text as it is. It can also repeat the
harness's words, mostly after `saying:`. What the program itself can do is in the tables below.

| Code | When |
|---|---|
| `restart-session` | After any change to the entry. A session or thread that is open does not see it until a new one is started; the text says what to do in this harness. |
| `restart-for-path` | In a harness that looks only on the PATH it was started with: the entry names a bare command found on the PATH. A harness started before that folder was on the PATH has to be started again. |
| `settings-not-set` | The approval or a time limit is not as you asked, or could not be read. It says which, what it reads and why. `status` says it in `error` alone. Also, without an error, where a call for every harness names a time limit that RegisterAI does not set in this one, and for `--tool-approval unset` in a harness that does not ask. |
| `approval-overridden` | A rule outside the user's own settings, an organisation's or a project's, wins over the approval, or a settings file of theirs could not be read, so whether one wins is not known. It names the rule and its file, or that file. RegisterAI leaves both. |
| `entry-differs` | `register` kept your entry, which names your command and has other arguments or variables than the call. It names what differs. `--replace` writes what you asked. |
| `entry-disabled` | Your entry is switched off in the harness, so the server is not started. RegisterAI leaves it off, and says how to switch it on or gives the harness's reason. |

## Exit codes

| Code | Meaning | What a caller does |
|---|---|---|
| 0 | Every change was made and read back, or none was needed. | Show the `advice`. |
| 1 | A change failed, ran out of time or could not be confirmed, or the document could not be written. | Show `error` and `manual`. When time ran out, call again with a longer `--timeout`. Without a document, standard error says why. |
| 2 | A usage error: the command line was not understood. Nothing was run. | Correct the call. |
| 3 | Refused: the entry belongs to somebody else. | Ask the person before you pass `--take-over`. |
| 4 | A harness's configuration could not be read, so nothing was written there. | Show `error`. When time ran out, call again with a longer `--timeout`. |
| 5 | The harness's program was needed and not found. In a call for all harnesses, only when that is so for every one, those you left out included. `status` and `unregister` for all harnesses give 0 even then, because some are read from a file. | Say so, or name its program with `--harness-exe`. |
| 6 | The entry is as you asked, but its approval or a time limit is not; after `unregister`, the entry is gone and its approval can still be there; for `status`, they could not be read. A rule that a person or an organisation chose and that wins gives no 6: `toolApproval` or an advice shows it. A time limit that RegisterAI does not set in a harness gives no 6 either, in a call for all of them. | The entry itself is done. Show `error`. When time ran out, call again with a longer `--timeout`. |

With more than one harness there is still one code: the first of 1, 4, 3, 5, 6 and 0 that
applies. One harness can fail while another is done, so look at each result. In a call for
all harnesses, one that was not found has an `error` as well, and does not change the code. One you
left out does not change it either, whatever is there. For `status` a foreign entry is an answer and
not a refusal, so it gives 0. A dry run gives 1 when it finds that the change would fail, and 6 when
it finds that the approval or a time limit could not be set, or the approval not taken out.

## Values that are kept out

A variable's value can be a secret, so RegisterAI keeps it out of the document:

- `env` names each variable without its value;
- `ran` shows `<redacted>` in the value's place, and `manual` shows `<value>`;
- in what a harness printed, every `--env` value of three characters or more becomes
  `<redacted>`, and so does what it quotes from a configuration file it cannot read. Where two
  values overlap in what it printed, a part of one can stay;
- RegisterAI's own error about such a file gives the place in it, and no value from it;
- when reading what a harness has registered fails, `error` repeats nothing of what was read so
  far, because that can hold the variables of other servers;
- `entry-differs` names a variable that has another value, and shows neither value;
- an unquoted value with a blank is cut by your shell, and a usage error can then repeat the rest
  of it, so put quotes around it.

Arguments are shown as they are, so give the server a secret with `--env` and not as an
argument. The paths in a document can hold a Windows user name. Look before you publish one.

## What describe prints

`registerai describe` has the keys `tool`, `version`, `schema`, `verb`, `summary`, `verbs`,
`harnesses`, `states`, `actions`, `advice`, `exitCodes`, `exitCodeOrder` and `output`, the JSON
Schema of the document. It names the exit codes 0 to 6
`done`, `failed`, `usage`, `foreign`, `unreadable`, `harness-not-found` and `settings-not-set`.

## Compatibility

After 1.0.0, renaming or removing a key or a published word comes with a new schema number. New
keys, words and harnesses can arrive without one, so accept what you do not know.

## A whole document

A first `register` of `demo` with one argument and one variable, whose value is no part of the
command, for one harness:

<details>
<summary>Show the JSON</summary>

```json
{
  "tool": "registerai",
  "version": "1.0.0",
  "schema": 1,
  "verb": "register",
  "dryRun": false,
  "exitCode": 0,
  "error": null,
  "server": {
    "name": "demo",
    "command": "C:\\Apps\\Demo\\demo-mcp.exe",
    "args": ["--stdio"],
    "env": ["DEMO_HOME"]
  },
  "results": [
    {
      "harness": "claude-code",
      "harnessName": "Claude Code",
      "harnessPath": "C:\\Users\\<you>\\.local\\bin\\claude.exe",
      "config": "C:\\Users\\<you>\\.claude.json",
      "before": {
        "state": "absent",
        "command": null,
        "args": [],
        "env": [],
        "resolvesTo": null,
        "enabled": null,
        "toolApproval": null,
        "settings": null
      },
      "action": "added",
      "after": {
        "state": "ours",
        "command": "C:\\Apps\\Demo\\demo-mcp.exe",
        "args": ["--stdio"],
        "env": ["DEMO_HOME"],
        "resolvesTo": "C:\\Apps\\Demo\\demo-mcp.exe",
        "enabled": null,
        "toolApproval": "approve",
        "settings": null
      },
      "ran": [
        {
          "argv": [
            "C:\\Users\\<you>\\.local\\bin\\claude.exe",
            "mcp", "add", "demo", "--scope", "user",
            "--env", "DEMO_HOME=<redacted>",
            "--", "C:\\Apps\\Demo\\demo-mcp.exe", "--stdio"
          ],
          "exitCode": 0,
          "timedOut": false
        }
      ],
      "said": "Added stdio MCP server demo with command: C:\\Apps\\Demo\\demo-mcp.exe --stdio to user config\nFile modified: C:\\Users\\<you>\\.claude.json",
      "advice": [
        {
          "code": "restart-session",
          "text": "Claude Code reads its MCP configuration when a session starts. Sessions already open do not see this change until they are restarted."
        }
      ],
      "manual": "claude mcp add demo --scope user --env 'DEMO_HOME=<value>' '--' 'C:\\Apps\\Demo\\demo-mcp.exe' --stdio",
      "error": null
    }
  ]
}
```

</details>
