# JoinCode

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![NativeAOT](https://img.shields.io/badge/NativeAOT-Enabled-00A4EF?style=flat-square)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![C#](https://img.shields.io/badge/C%23-13-68217A?style=flat-square)](https://docs.microsoft.com/dotnet/csharp/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green?style=flat-square)](LICENSE)
[![Code of Conduct](https://img.shields.io/badge/CoC-Microsoft-blue?style=flat-square)](.github/CODE_OF_CONDUCT.md)

> 🌐 **Language:** English only — no translated README exists yet (in-user strings are bilingual, ADR 0028).

**JoinCode** is a general-purpose open-source AI programming agent written in pure C# that runs in your terminal.
It understands your codebase and helps you code faster through natural language —
executing everyday tasks, explaining complex code, and handling Git workflows,
all in a single command.

It compiles to a native single-file executable `jcc.exe` with zero runtime
dependencies and peak performance on launch.

> 📖 **Engineering rules:** [AGENTS.md](AGENTS.md) (Chinese) · [ADR](docs/README.md)
> 🇨🇳 **用户手册:** [docs/manual.md](docs/manual.md) — 3 屏上手：装 → `/login` → 说人话

---

## Table of Contents

- [Why JoinCode?](#why-joincode)
- [Quick Start](#quick-start)
- [CLI Reference](#cli-reference)
- [Core Features](#core-features)
- [Architecture](#architecture)
- [Configuration](#configuration)
- [Detailed Documentation](#detailed-documentation)
- [Contributing](#contributing)
- [License](#license)

---

## Why JoinCode?

- **🚀 Native performance** — NativeAOT compiles to a single-file native binary.
  No JIT, no GC pauses, no runtime dependencies, millisecond cold start.
- **🧠 Multi-provider** — DeepSeek / OpenAI / Anthropic / Azure / SenseNova /
  Agnes / Zhipu out of the box. Supports OpenAI Chat Completions, Anthropic Messages,
  and OpenAI Responses protocols.
- **🔧 Rich built-in tools** — Shell execution, file operations, web requests,
  code indexing (TreeSitter AST), browser automation, skill system.
- **🔌 MCP protocol** — Full Model Context Protocol client (version
  `2025-11-25` Streamable HTTP). Two-phase tool loading for infinite extensibility.
- **🛡️ Production-grade resilience** — LLM fault tolerance (JSON repair,
  parameter normalization, tool-name canonicalization), three-tier loop
  intervention, prefix-cache optimization, tool-inertia error correction.
- **⚖️ Structured reasoning** — `/falv` adversarial three-branch engine
  (Prosecution → Defense → Judge) with DAG evidence chains and dual budgets.
- **🎯 Multi-agent collaboration** — `/goal` task-graph engine with hot-spot
  detection replacing file locks.
- **🖥️ Multi-mode UI** — CLI interactive REPL + non-interactive script + TUI
  full-screen interface + desktop GUI (WebView2 window, docked in the system tray).
- **📦 Zero Microsoft AI dependency** — Rejects all AOT-incompatible Microsoft
  AI SDKs; builds LLM adapters from the protocol layer.

---

## Quick Start

### Prerequisites

- **.NET 10 SDK** (10.0.301+)
- **Windows / Linux / macOS** (NativeAOT cross-platform)

### Install from a GitHub Release (Windows x64, no SDK needed)

Download `JoinCode-<version>-win-x64.zip` from the latest GitHub Release, extract it to any folder,
and double-click either exe. The zip carries the whole runtime payload (exes + the native libraries
they load — keep all files together); the standalone exes and the update `manifest.json` on the
Release page are the same files for scripted downloads and the self-update manifest:

| File | What it is |
|------|------------|
| `jcc.exe` | TUI / CLI — **double-click it** to open the full-screen TUI in a console window (runs with zero runtime dependencies; `jcchub.exe` is started automatically) |
| `jcc-gui.exe` | Desktop app — opens the JoinCode window (WebView2); an icon stays in the system tray (bottom-right). Closing the window hides it to the tray; left-click the tray icon to bring the window back, right-click → 退出 JoinCode to quit. A second launch re-activates the already running window |
| `jcchub.exe` | Local multi-agent Hub, auto-started by `jcc` / `jcc-gui` |
| `jccperception.exe` | Background perception daemon |
| `jcc-update.exe` | Self-updater — spawned by `/upgrade apply` (or by a downloaded pending update on the next start); waits for the host to exit, verifies the zip bundle, replaces the whole install folder and restarts the host |
| `manifest.json` | Self-update manifest (a separate Release asset) read by `/upgrade` and the startup update check |

Login is shared by both entries (`~/.jcc/auth.yml`): run `/login` in the TUI once, or use the GUI settings.
`jcc-gui.exe` needs the Microsoft Edge WebView2 Runtime (bundled with Windows 10/11; the window shows an
install hint if it is missing). `jcc-gui.exe --version` prints its version, `jcc-gui.exe --dsh-smoke` is a
window-less self check.

### Build

```powershell
git clone <repo-url>
cd JoinCode

# Build entire solution (Release enables NativeAOT)
dotnet build build/sln/JoinCode.slnx -c Release --no-incremental

# Or use the build script
.\build.ps1 -Mode Fast -SkipTests -Configuration Release
```

Output: `artifacts/bin/JoinCode/Release/net10.0/jcc.exe`

### Release

The single source of truth for the release version is `version.props` (`VersionPrefix`), imported
by both the root `Directory.Build.props` and `native_tui/Directory.Build.props`. Bump that one
value, merge to `main`, then run the **Release** workflow (`workflow_dispatch`; leave `tag` empty
to auto-generate `vX.Y.Z` from `VersionPrefix`). Alternatively push a matching `vX.Y.Z` tag on a
`main` commit yourself — the preflight gate fails the release if the tag does not equal
`version.props`' `VersionPrefix`.

The workflow (`release.yml`) runs preflight (version gate + tag must be a `main` ancestor) →
build (calls `.github/workflows/aot-publish.yml`, the same AOT build + verification used by
`daily-aot-publish`; both `jcc --version` and `jcc-gui --version` must equal the tag) → publish.
NativeAOT `jcc.exe` + `jcc-gui.exe` (desktop client) + `jcchub.exe`, `jccperception.exe`, the
`JoinCode-<version>-win-x64.zip` bundle and an update `manifest.json` are attached to a GitHub
Release; build failures never produce a release.

```powershell
# after editing version.props:
git tag v1.2.3 && git push origin v1.2.3   # optional manual path; must equal VersionPrefix
```

On startup, `jcc` and `jcc-gui` check `releases/latest/download/manifest.json` in the background
once per 24h by default (`update.checkIntervalHours: 0` = every start). When a newer version is
published they only notice you to run `/upgrade`; `/upgrade apply` downloads the verified
`JoinCode-<version>-win-x64.zip` bundle, starts `jcc-update.exe`, exits the host, and the updater
replaces the whole install folder and restarts it. With `update.autoUpdate: true` the bundle is
downloaded in the background and applied on the next start through the same updater.
`JCC_UPDATE_CHECK=0` or `update.checkOnStartup: false` turns the startup check off.

### Configure — 3 steps, no file editing

`jcc` starts a local multi-agent Hub (`jcchub.exe`, `http://localhost:3457`) on first run and
creates `~/.jcc/` with commented templates. Both processes read the **same** `~/.jcc/auth.yml`,
so one login is enough — no restart, no YAML editing.

```text
$ jcc                      # 1. start (Hub auto-launches on first run)
/login                     # 2. pick a provider, paste the API key  →  登录成功
say hi                     # 3. talk — the model is selected for you
```

Not sure which provider? Bare `/login` lists them and marks which ones ship a built-in endpoint
(only an API key needed). After a successful login the model is picked automatically — no restart,
no `/model` step. If anything is misconfigured, the error message tells you the exact next step.

That is the whole setup; the Chinese walkthrough is [docs/manual.md](docs/manual.md). Everything below is optional.

Provider credentials — `/login <provider>` writes them to `~/.jcc/auth.yml`; each variable below
is accepted as an alternative to `/login`:

| Provider | API key variable | Built-in endpoint |
|----------|------------------|-------------------|
| `openai` | `OPENAI_API_KEY` | `https://api.openai.com/v1` |
| `anthropic` | `ANTHROPIC_API_KEY` | `https://api.anthropic.com` |
| `deepseek` | `DEEPSEEK_API_KEY` | `https://api.deepseek.com` |
| `zhipu` | `ZHIPUAI_API_KEY` | `https://open.bigmodel.cn/api/paas/v4` |
| `azure` | `AZURE_OPENAI_API_KEY` | none — set `JCC_ENDPOINT` |
| `agnes` / `sensenova` | `AGNES_API_KEY` / `SENSENOVA_API_KEY` | none — set `JCC_ENDPOINT` |

Endpoints come from [resources/guard/vendor_inferences.yml](resources/guard/vendor_inferences.yml)
(ADR 0197) — add a provider there, not in code.

Switch provider or model later: `/vendor <provider>`, `/model` (picker), `/model <id>`, `/model info`.

### Run

```powershell
jcc                          # TUI (bare `jcc` IS the TUI — ADR 0149)
jcc -p "Explain this codebase"   # non-interactive, for scripts
jcc -m gpt-4o                    # pick the model for this run
jcc --bypass -p "batch refactor" # skip permission checks (== --permission-mode bypass)
jcc --debuglog -p "hello"        # wire/step diagnostics
```

Environment overrides for scripting (all optional):

| Variable | Effect |
|----------|--------|
| `JCC_VENDOR` | Provider for this run (`--vendor`) |
| `JCC_MODEL_ID` | Model for this run (`-m`) |
| `JCC_ENDPOINT` | Endpoint — **also bypasses the Hub**, your explicit choice wins |
| `JCC_ALLOW_DIRECT_FALLBACK` | `1` = call the provider directly instead of via Hub (CI/E2E) |

---

## CLI Reference

Complete, source-generated listings (regenerate: `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py`):

- [docs/reference/cli-flags.md](docs/reference/cli-flags.md) — all 35 flags, and which short forms `jcc` actually parses
- [docs/reference/slash-commands.md](docs/reference/slash-commands.md) — all 96 commands by category
- [docs/reference/env-vars.md](docs/reference/env-vars.md) — all 104 environment variables really read in code
- [docs/reference/config-files.md](docs/reference/config-files.md) — `~/.jcc` layout, file names, overrides

You only need these flags day to day:

| Flag | Description |
|------|-------------|
| `--prompt <text>` / `-p` | One-shot non-interactive prompt |
| `--model <id>` / `-m` | Model ID or alias |
| `--continue` / `-c` | Continue the most recent session |
| `--resume <id>` / `-r` | Resume a specific session (id or title keyword) |
| `--permission-mode <mode>` | `plan` / `auto` / `ask` / `bypass` |
| `--json` | Structured JSON output (subcommands and non-interactive mode) |
| `--debuglog` / `-d` | Debug logging (equivalent to `JCC_DEBUGLOG=1`) |
| `--help` / `-h` | Show help |

Automation extras: `--yes` / `-y` and `--no-confirm` skip confirmations, `--allowed-tools` / `--disallowed-tools`
scope the toolset, `--dry-run` shows operations without executing, `--force` skips permission checks
(**no `-f` short form** — the parser does not register one).

### Slash Commands

| Command | Description |
|---------|-------------|
| `/help` | List commands |
| `/model <name>` | Switch model |
| `/login <provider>` | Store the API key in `~/.jcc/auth.yml` (the Hub reads the same file) |
| `/status` | Version, model, account, API status |
| `/clear` | Clear chat history (aliases: `reset`, `new`, `cls`) |
| `/compact` | Compact context to save tokens (alias: `comp`) |
| `/resume` | Resume a previous session (alias: `continue`) |
| `/rewind` | Restore code/conversation to a previous state (alias: `checkpoint`) |
| `/plan` | Plan mode management |
| `/doctor` | Diagnose environment (alias: `dr`) |
| `/exit` | Exit (alias: `x`) |

> 96 slash commands registered (`/help` lists the 82 user-facing ones; 14 are hidden aliases/diagnostics).

---

## Core Features

### Code Understanding & Generation

- Query and edit large codebases — 3,313 files AST-parsed in ~2.7s
- TreeSitter-driven code indexing with incremental AST (no persistence needed)
- Debug and troubleshoot with natural language

### Automation & Integration

- Automate ops tasks — query PRs, handle complex rebases, batch refactor
- Connect MCP servers for custom tools, skills, and workflows
- Integrate `jcc -p "..."` into CI/CD scripts

### Production-Grade Resilience

- **LLM fault tolerance:** JSON format repair, parameter name normalization,
  type auto-conversion, tool-name canonicalization
- **Three-tier loop intervention:** Soft prompt → hard truncation + cooldown
  retry → context compaction + unattended recovery
- **Prefix-cache optimization:** System prompt partitioning + message history
  prefix preservation + DeepSeek cache statistics
- **Smart progress discount:** Lower intervention level when real progress is
  detected

### Perception & Background Awareness

- **One perception factory** — environment, workflow, watchdog and background-task sources are assembled through a single YAML-driven factory and projected as one bounded `<perception>` block per ReAct turn; slow or failed sources degrade without blocking the task.
- **Active + passive awareness** — running background handles carry inspect hints (`tool_task_list` / `tool_task_output`, shell/build/agent equivalents); AI can choose inspect / wait / continue / ignore / decline, and decisions/executions are recorded in an append-only ledger.
- **Layered by speed** — synchronous instant snapshots → per-query perception session → dedicated real-time process `jccperception.exe` (auto-launched by `jcc` under the `PerceptionDaemon` switch); AI deposits read-only watch tasks with `jcc perception watch add|list|remove` and triggered events flow back through the same perception factory.
- **Switchable & verified** — every perception behavior sits under the `Perception` switch hierarchy; changes require same-input off→on real-machine acceptance plus static catalog/flag gates.

> 📖 [Perception capabilities & switches (Chinese)](docs/perception.md)

### Structured Reasoning (`/falv`)

- **Three-branch adversarial:** Prosecution (collect evidence) → Defense
  (rebut) → Judge (rule)
- **DAG evidence chain** + dual budget control (rounds + tokens, whichever
  runs out first stops)
- **Three proof standards:** Murder (beyond reasonable doubt) / Panda
  (circumstantial) / Divorce (preponderance of evidence)
- `/falv --continue` to extend reasoning

### Multi-Agent Collaboration (`/goal`)

- **Task-graph engine** based on PRD v2.1, reusing team MCP shared components
- **Hot-spot detection replaces file locks:** `HotFileDetector` +
  `IntentCollector` + `HotSpotTracker` + `HotSpotResolutionPolicy`
- **Contract change broadcast:** `ContractChangeBroadcaster` +
  `ContractChangeNotificationRouter`
- **Captain dispatch + merge queue:** `CaptainDispatchGuard` +
  `MergeQueueService` + `DeferredMailService`
- 22 new components + 4 integration tasks + 7 breakpoint fixes, 3300+ tests
  zero breakage

### Multi-Model Chat Room (fair round-robin)

Open the TUI and type `/room` — that is the whole entry point:

```
/room init          # generate .jcc/meeting.json template
/room new           # bootstrap the meeting and enter it
/room               # advance one turn (asks whoever is up next)
/room who           # members, quotas, spend, pool
```

- **One room, many models** — every member carries its own `model` / `endpoint` /
  `api_key_env`, so reverse proxies and different ports (`:8001`, `:8002`) work side by side.
- **Fair round-robin** — each member gets exactly one chance per round; **silence is
  first-class** (`SPEAK:` / `PASS` / `YIELD:`). The waterline only decides whether speaking
  is worth it, never who is next.
- **Double-layer budget ledger** — per-member quota + meeting pool (default 200 USD), settled
  by real token usage. Exhausted or failing members are **frozen, not kicked**; `/room rejoin`
  brings them back with history intact.
- **Config-driven** — one `meeting.json`; the same engine is reachable from slash commands
  (human) and MCP tools (automation), sharing one implementation.

> 📖 [聊天室 / 多模型会议使用手册](docs/manual-chat-room.md) — 3 分钟上手、额度与复会、故障排查

### Native Performance

- NativeAOT single-file native binary, zero runtime dependencies
- Source generators eliminate runtime reflection
- Seven-layer slnx isolation, strict dependency-ordered builds, zero circular
  dependencies
- 14 middleware pipelines (Chat/Permission/Shell/Web/Skill…), onion model with
  explicit manual registration

---

## Architecture

> ✅ **Architecture migration complete** — [ADR 0103](docs/implemented/adr/architecture/0103-folder-restructure-semantic-grouping-flat.md) dropped the numeric prefixes (`00_generators/`~`09_app_*`) and the `src/`+`tests/` double layer; [ADR 0137](docs/implemented/adr/data_core_selection/0137-colocation-module-isolation.md) then colocated each domain's code and tests under `modules/<domain>/`. See [DSG004](docs/proposed/design/DSG004-flatten-restructure-plan.md) for the flatten plan. Paths below reflect the current structure.

### Design Philosophy

Three principles shape how this codebase is organised and validated — they exist because
this project is **built and maintained by AI agents and humans together**
([ADR 0199](docs/implemented/adr/architecture/0199-design-philosophy-ai-friendly-parts-yaml-jit-debug-real-machine-first.md)):

1. **Code is parts; YAML is the default assembly** — parts are declared and wired in
   `resources/composition/**` YAML instead of scattered DI registrations, so any agent
   reading a file sees the **assembly chain and neighbouring parts at a single glance**
   (AI-friendly). Small or special-case wiring may use direct DI or LINQ chains as a
   deliberate, limited exception ([0180](docs/implemented/adr/component_strategy/0180-service-manifest-yaml-single-truth.md)).
2. **AOT ships, JIT-first debugging** — the release artifact is NativeAOT, but the dev loop
   keeps Debug (CoreCLR) builds fast to launch and fully debuggable (attach, dump, counters).
   Dev-loop startup speed is a first-class budget, not an afterthought
   ([0186](docs/implemented/adr/engineering_ci_test/0186-dev-loop-startup-budget.md)).
3. **Real-machine verification around the goal first** — validate goals by running the real
   executable; it surfaces DI wiring gaps, deadlocks and cross-process issues that unit tests
   cannot see. Unit tests are written afterwards for non-obvious failures and regression
   protection ([0194](docs/implemented/adr/engineering_ci_test/0194-test-only-key-points-policy.md)).

JoinCode is organised as **16 functional domains colocated under `modules/`**
(ADR 0137); the old `gen/ lib/ kit/ server/ app/` names from
[ADR 0103](docs/implemented/adr/architecture/0103-folder-restructure-semantic-grouping-flat.md)
survive only as *solution folders* inside `build/sln/*.slnx`, not as directories:

```
modules/abstractions/    契约与基元（primitives / interfaces / models / configuration …）
modules/guard/           配置、权限、安全、钩子
modules/cognition/       工具执行（hands / brain 上下文 / prompts）
modules/llm/             模型协议与查询服务
modules/composition/     命令装配（slash 命令、流水线）
modules/services/        独立进程与外部服务（hub / mcp / bridge / dream / eyes）
modules/apps/            宿主（cli / engine app / native_tui_host）
modules/tools/ modules/async_primitives/ modules/collections/ modules/perception/ …
test/unit|mock|integration|aot|benchmarks/  跨域测试
native_tui/ native_gui/  UI 宿主（不在 JoinCode.slnx 内）
resources/               运行期唯一真相 YAML（composition 服务表、供应商预设）
```

Dependency direction is enforced by the analyzers and by
`non_deliverables_tools/architecture/ArchitectureGate.ps1`, not by folder depth.

### Key Design Decisions

| Decision | ADR |
|----------|-----|
| Design philosophy: parts + YAML, JIT-fast debug, real-machine-first | [0199](docs/implemented/adr/architecture/0199-design-philosophy-ai-friendly-parts-yaml-jit-debug-real-machine-first.md) |
| 16 domains colocated, code next to tests | [0137](docs/implemented/adr/data_core_selection/0137-colocation-module-isolation.md) |
| NativeAOT, no Microsoft AI packages | [0002](docs/implemented/adr/architecture/0002-nativeaot-no-microsoft-ai-packages.md) |
| Rebase over merge | [0003](docs/implemented/adr/interaction/0003-rebase-over-merge.md) |
| Config over code for modalities | [0004](docs/implemented/adr/architecture/0004-config-over-code-modalities.md) |
| File-driven UI | [0005](docs/implemented/adr/architecture/0005-file-driven-ui.md) |
| Tests guard key points only | [0194](docs/implemented/adr/engineering_ci_test/0194-test-only-key-points-policy.md) |
| Progressive development | [0007](docs/implemented/adr/architecture/0007-progressive-development.md) |
| Archive to `.xxx/`, never delete | [0008](docs/implemented/adr/architecture/0008-archive-to-xxx-not-delete.md) |
| Defense-in-depth L1–L10 | [0036](docs/implemented/adr/platform_transport/0036-defense-in-depth-l1-l10.md) |

See [docs/README.md](docs/README.md) for the full ADR index.

### Source Generators

| Generator | Purpose |
|-----------|---------|
| `AotSafety.Generator` | AOT safety analysis + code org rules (JCC5002, JCC9006) |
| `EnumMetadata.Generator` | `[EnumValue]` → `XxxEnumConstants` + `XxxExtensions` |
| `McpToolDispatch.Generator` | MCP tool handler registration + `[Register]` DI |
| `PromptSection.Generator` | Prompt section generation |
| `ToolPrompt.Generator` | Tool prompt generation |
| `CliOption.Generator` | CLI option binding |
| `AppModule.Generator` | App module registration |
| `CodeFixes` | JCC code fixes |

### Middleware Pipelines

中间件管道（洋葱模型）的唯一目录见 [docs/reference/pipelines.md](docs/reference/pipelines.md)：由 `resources/profiles/base/*.yaml` 生成，CI 通过 `Sync-OrgReferenceDocs.py --check` 校验是否过期；`/profile` 切换会重建 Query / Task / Stream / Preprocess 管道。

### Test Architecture

Test projects across 7 solution layers + cross-layer test center:

| Kind | Location |
|------|----------|
| Domain-local (ADR 0137 colocation) | `modules/<domain>/*_tests/` — e.g. `modules/cognition/brain_context_tests/` |
| Cross-layer unit | `test/unit/` — `abs.*.tests`, `host.tests`, `infra.tests`, `mcp.tests`, … |
| Integration | `test/integration/` |
| Mock-server E2E | `test/mock/` (fixture git repos only — real agents spawn branches in the main repo) |
| AOT / benchmarks | `test/aot/`, `test/benchmarks/` |
| Domain docs | `modules/<domain>/docs/` |

### CI Pipeline

CI is split into reusable workflows under `.github/workflows/` (PR → `main`):

| Workflow | Description |
|----------|-------------|
| `ci.yml` | Main entry — calls sub-workflows |
| `ci-build.yml` | Affected-component detection + source-only build of `build/sln/JoinCode.Pack.slnx` (tests excluded by design) + component packages |
| `ci-unit-tests.yml` | Each csproj = 1 independent matrix job, `--filter "Category!=Integration&Category!=Benchmark"` |
| `ci-integration.yml` | `test/integration/integration.tests` + `test/mock/mock_server.e2e.tests` |
| `ci-e2e.yml` | MockServer.E2E.Tests + Sync.Integration.Tests + CodeIndex.E2E.Tests + smoke tests |
| `ci-architecture.yml` | Architecture gate + generated `docs/reference/` check + full-solution compile when contracts change |
| `mutation-testing.yml` | Stryker.NET, scheduled daily |

---

## Configuration

### Provider Configuration

You do not hand-edit config. `/login <provider>` writes the key, then jcc fetches that provider's model
list. Where things live (ADR 0176 tree layout, full table in
[docs/reference/config-files.md](docs/reference/config-files.md)):

```text
~/.jcc/
├── settings.yml                      # active profile + global switches
├── auth.yml                          # API keys written by /login — the Hub reads the same file
└── providers_llm/<provider>/
    ├── config.yml                    # protocol / endpoint / model / apiKeyEnvVar
    └── models.yml                    # model list written back after a successful fetch
```

Built-in presets (protocol, key env var, endpoint) come from
`resources/guard/vendor_inferences.yml` per [ADR 0197](docs/implemented/adr/architecture/0197-builtin-vendor-presets-with-settings-override.md) —
`openai` / `anthropic` / `deepseek` / `zhipu` ship with endpoints; `azure` / `agnes` / `sensenova`
require you to set an endpoint. A fresh install carries **no model list**; models appear after `/login`
when the provider's `/models` endpoint answers.

Pick a model interactively with `/model` (no argument = list) or by id:

```
/model                      # list what this provider offers
/model <model-id>           # switch to one of the listed ids
```

`/status` shows the provider, model and API connectivity currently in use.

### Project-Level Configuration

Team defaults go in the project's own config tree, not an env file:

| File | Scope | Loader |
|------|-------|--------|
| `<repo>/.jcc/settings.yml` | shared project settings (committed) | `SettingsLoader.LoadProjectSettingsAsync` |
| `<repo>/.jcc/settings.local.yml` | personal overrides (gitignore this) | `SettingsLoader.LoadLocalSettingsAsync` |
| `--settings <file\|inline json>` | per-invocation, higher than the two above | `SettingsLoader.LoadFlagSettingsAsync` |
| `managed/managed-settings.yml` | policy, wins over everything | `RemoteManagedSettingsService` |

Layer order (low → high): user → project → local → flag → policy → env var → provider env var
(`ConfigLoader.cs:42`). `.env/api.json` is **not** read — an earlier version of this README claimed it was.

### API Key Priority

Resolution is per provider, from low to high (`AgentHubServer.ResolveApiKey` / `ResolveApiKeyForEntry`):

1. `~/.jcc/auth.yml` entry for that provider — written by `/login <provider>`
2. The provider's own env var (`DEEPSEEK_API_KEY`, `OPENAI_API_KEY`, …) — name comes from
   `resources/guard/vendor_inferences.yml` (`api_key_env_var`) or your `config.yml` `apiKeyEnvVar`
3. `profile.apiKeyEnvVar` override when you set a custom variable name

There is **no cross-provider fallback** — a missing DeepSeek key is never satisfied by `OPENAI_API_KEY`.
The Hub and the CLI read the same `auth.yml`, so one `/login` covers both (TASK185 A8).

---

## Detailed Documentation

| Document | Description |
|----------|-------------|
| [Chat room / meeting manual](docs/manual-chat-room.md) | 聊天室与多模型会议：上手、轮盘规则、额度/掉线/复会、排查（中文） |
| [Slash commands](docs/reference/slash-commands.md) | All 96 commands with arguments, aliases, hidden flags (generated) |
| [CLI flags](docs/reference/cli-flags.md) | All 35 flags and the tokens `jcc` actually parses (generated) |
| [Environment variables](docs/reference/env-vars.md) | All 104 variables read in code (generated) |
| [Config files](docs/reference/config-files.md) | `~/.jcc` layout, file names, per-slot env overrides (generated) |
| [Technical Details](docs/archived/design/DSG002-technical-details.md) | Fault tolerance / prefix caching / loop intervention / parallel load / serial build |
| [Architecture Index](docs/archived/design/DSG001-architecture-index.md) | Component dependency graph / detail table / internal structure / middleware pipelines / build commands |
| [Architecture Decision Records](docs/README.md) | ADRs: *why* choice A over B |

---

## Contributing

We welcome contributions! Please read [CONTRIBUTING.md](.github/CONTRIBUTING.md) for
development setup, coding conventions, and the PR workflow.

Key points:

- Build the affected project only; use `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed` for the fast path
- Use [Conventional Commits](https://www.conventionalcommits.org/) format
- `TreatWarningsAsErrors` is enabled — zero warnings allowed
- Write ADRs for architecturally significant decisions
- See [AGENTS.md](AGENTS.md) for detailed engineering rules (Chinese)

### Testing

```powershell
# Full repo build (cross-domain contract changes must use this, not a single csproj)
# Default = Fast: one temporary solution + parallel MSBuild, no generated-file dump (warm ~20s)
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1
# Pre-commit / release: all analyzers + generated files dumped to obj for inspection
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Full

# Single component test (fast loop, verified)
dotnet test test/unit/host.tests/Host.Tests.csproj --filter "FullyQualifiedName~SdkModelSwitchApplier"

# Gate scripts
python non_deliverables_tools/scripts/Verify-SlashCommandPolicies.py
python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py --check
```

CI shard topology lives in `.github/workflows/ci-*.yml`; test placement rules are in
[ADR 0194](docs/implemented/adr/engineering_ci_test/0194-test-only-key-points-policy.md).

---

## License

This project is licensed under the [MIT License](LICENSE).

## Acknowledgements

- **ByteDance TraeCN** and **Huawei Cloud CodeArts** — for foundational
  tooling and inspiration
- The open-source community for TreeSitter, Terminal.Gui, and all
  dependencies listed in our NuGet references

## Contact

- **Email:** [superhong@foxmail.com](mailto:superhong@foxmail.com)
- **Issues:** [GitHub Issues](https://github.com/JoinCode/JoinCode/issues)
- **Security:** See [SECURITY.md](.github/SECURITY.md) — do not use public issues for
  security reports
