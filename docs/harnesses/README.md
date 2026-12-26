# Supported harnesses

| Harness | Id | Newest version tried | Page |
|---|---|---|---|
| **Claude Code** | `claude-code` | 2.1.358, on 2026-12-26 | [Claude Code](claude-code.md) |
| **Codex** | `codex` | codex-cli 0.180.0-alpha.5.1, on 2026-12-25 | [Codex](codex.md) |
| **DeepSeek Harness**, a preview | `deepseek-harness` | 0.3.0-rc.5, on 2026-12-26 | [DeepSeek Harness](deepseek-harness.md) |

Every command works on all of them, and with a later version also on those it adds. The id is in
every result, beside the name. You need it yourself only for `--harness`, `--except-harness` and
`--harness-exe`, which are seldom needed.

## Side by side

| | Claude Code | Codex | DeepSeek Harness |
|---|---|---|---|
| The entry is written with | `claude mcp add` and `claude mcp remove` | `codex mcp add`, `codex mcp remove` and `codex app-server` | One line that RegisterAI writes |
| The entry lives in | `%USERPROFILE%\.claude.json` | `%USERPROFILE%\.codex\config.toml` | `%USERPROFILE%\.dsh\cordis.patch.yml` |
| A variable that moves it | `CLAUDE_CONFIG_DIR` | `CODEX_HOME` | `DSH_HOME` |
| Files RegisterAI writes itself | `settings.json`, one rule in it | None | `cordis.patch.yml`, one line in it |
| Replaces variables in a command | Yes: `${NAME}` and `${NAME:-default}` | No | No |
| The approval is | One rule in the user's `settings.json` | A key of the entry | Not needed: it runs tools without asking |
| Own words for `--tool-approval` | None | `auto`, `prompt`, `writes` | None |
| `--startup-timeout`, `--tool-timeout` | No | Yes | Yes |
| Says when an entry is switched off | No: it keeps that per project | Yes | Yes |
| A change is seen by | A new session; the approval after your next message in an open one | A new thread | A new session at the latest |

## What every harness page holds

The pages have the same headings in the same order, so an answer is in the same place in each:

1. **At a glance**: the id, the program and the files.
2. **Where RegisterAI looks for it**: every place, in order, and what is passed over.
3. **How an entry is written**: the commands, and what a project's own entry does.
4. **Tool approval**: where it is kept, what each option writes and what wins over it.
5. **Time limits**: what they are when you set none.
6. **What a person does next**: how a change becomes visible.
7. **When something fails**: what only this harness does then.
8. **By hand**: the same without RegisterAI.
9. **What RegisterAI relies on**: the facts about the harness, with the version and the day
   they were seen.
10. **Not covered**: what RegisterAI does not look at, or nobody has tried.

[Adding a harness](../adding-a-harness.md) says how to write one.
