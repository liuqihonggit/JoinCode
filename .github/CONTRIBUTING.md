# Contributing to JoinCode

Thank you for your interest in contributing to JoinCode! This document
describes how to set up your development environment and the conventions we
follow.

Every command below was run against this tree; if it stops being true, fix this
file in the same PR that breaks it — a stale instruction costs more than no
instruction.

## Code of Conduct

By participating, you agree to uphold our [Code of Conduct](CODE_OF_CONDUCT.md).

## Prerequisites

| Requirement | Version / Notes |
|-------------|-----------------|
| .NET SDK | 10.0.301+ (`global.json`, `rollForward: latestFeature`) |
| PowerShell | 7+ (`pwsh`) — build and gate scripts |
| Python | 3.10+ — consistency gates under `non_deliverables_tools/scripts/` |
| Git | 2.30+ |
| OS | Windows is the primary development target; CI runs Ubuntu and Windows |

## Development Setup

```powershell
git clone https://github.com/liuqihonggit/JoinCode.git
cd JoinCode

# Full tree: modules + test/unit + test/mock + test/integration (226 projects)
dotnet build build/sln/JoinCode.slnx -c Debug

# Day-to-day: only what the working tree touched, seconds instead of minutes
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed

# One-time per clone/machine: install repo git hooks (pre-commit line endings,
# commit-msg fix root-cause + test pairing, post-checkout upstream fix)
pwsh non_deliverables_tools/scripts/Install-GitHooks.ps1
```

Git never clones `.git/hooks`, so hooks must always come from the tracked
`non_deliverables_tools/git-hooks/` sources via the installer above. CI also runs
`Verify-LineEndings.py` in `static-gates`, so contributors who forget the hook still
get a red PR instead of silently committing CRLF blobs.

Build output lands in `artifacts/bin/`; the main executable is
`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`.

`build/build.ps1` wraps the same tree with the analyzer presets
(`-Mode Fast` keeps the JCC analyzers and disables the built-in ones,
`-Mode Full` is what we expect before a commit; `-Dev` swaps in the slim
solution, `-Component <Name>` builds one component):

```powershell
pwsh build/build.ps1 -Mode Fast -SkipTests
```

### Solutions

| Solution | Projects | Purpose |
|----------|----------|---------|
| `build/sln/JoinCode.slnx` | 226 | Everything, tests included — the local full build |
| `build/sln/JoinCode.Pack.slnx` | 147 | Shipped app, source-only, no tests — the CI `Build` job |
| `build/sln/JoinCode.Dev.slnx` | 164 | Slim subset (drops mock/bench/aot/integration tooling) for fast iteration |
| `build/sln/Gui.slnx` | 4 | `native_gui` core + host and their tests |
| `build/sln/Stryker.slnx` | 158 | Mutation-testing scope |
| `native_tui/native_tui.slnx` | 10 | The native TUI host — **not** part of `JoinCode.slnx` |

### Repository layout

```
modules/<domain>/          16 functional domains, code and tests colocated (ADR 0137)
modules/<domain>/*_tests/  domain-level unit tests
test/unit|mock|integration cross-domain tests, fakes and harnesses
test/aot|benchmarks        AOT publish checks and benchmarks
resources/                 runtime single-truth YAML (service manifests, vendor presets)
native_tui/ native_gui/    UI hosts outside the module tree
scripts/                   code generators for docs and node tables
non_deliverables_tools/    gates, analyzers and one-off tooling (never shipped)
docs/                      proposed / implemented / archived / reference (see below)
build/sln/                 the solutions listed above
artifacts/                 bin and obj output (gitignored)
```

## Development Workflow

### 1. Create a Branch

Branch off `main` and keep your work branch pointed at `main`:

```powershell
git switch main
git pull --rebase origin main
git switch -c <your-branch>
```

### 2. Make Changes

Follow **progressive development** ([ADR 0007](../docs/implemented/adr/architecture/0007-progressive-development.md)):

- one feature point at a time
- compile after each change
- run the tests that cover it
- commit once both are green

Any interruption should leave the last commit working.

### 3. Build & Test

```powershell
# Single project — fastest
dotnet build modules/llm/core/Llm.csproj -c Debug

# Cross-domain contract change (interface / shared DTO / Directory.Build.*)
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1
# A per-domain green build is a false green: implementers live elsewhere.

# One test class
dotnet test modules/services/hub_tests/Hub.Tests.csproj -c Debug --filter "FullyQualifiedName~AgentHubServerTests"
```

### 4. Commit

We follow [Conventional Commits](https://www.conventionalcommits.org/):

```
<type>: <description> | 决策: [optional decision note]
```

**Types:** `feat`, `fix`, `refactor`, `docs`, `test`, `chore`

```powershell
git add <paths>
git commit -m "feat: add tool search capability" -m "决策: query MCP memory first, then internet"
```

**Commit rules:**

- Do not include branch names in the message
- Do not include PR/Issue numbers (GitHub auto-links them)
- No `$`, backticks, or triple quotes in commit messages
- Tests must pass and real-machine acceptance must be done before committing
- Never `--no-verify`; a failing hook means the underlying issue needs a fix
- `fix:` commits must carry `| 根因: <mechanism>` and touch a test file. If no logic
  changed, either use `docs:` or add `| 无测试: <reason>`. See
  [ADR 0233](../docs/implemented/adr/engineering_ci_test/0233-blocking-must-guide.md).

### 5. Create a Pull Request

See [ADR 0026](../docs/implemented/adr/interaction/0026-pr-two-stage-pipeline.md)
for the two-stage pipeline and fill in [.github/PULL_REQUEST_TEMPLATE.md](PULL_REQUEST_TEMPLATE.md):

```powershell
git push -u origin <your-branch>
jcc gh pr create "feat: ..." --base main --head <your-branch> --body "..." --auto_merge
# or upstream gh:
# gh pr create --base main --head <your-branch> --title "feat: ..." --body "..."
# gh pr merge <number> --auto --squash
```

Plain `gh` works identically; `jcc gh` is the in-repo wrapper.

PRs trigger build + unit tests + integration + E2E + AOT. Watch them and fix
the root cause locally — CI is not a debugger:

```powershell
jcc gh pr checks <number> --refresh
```

After the PR is squash-merged, reset your branch onto the new `main` rather than
merging `main` back in (the branch is meant to sit on the trunk point):

```powershell
git switch <your-branch>
git fetch origin main
git reset --hard origin/main
git push -f origin <your-branch>
```

`main` itself is never force-pushed.

## Coding Conventions

### C# Style

- **`GlobalUsings.cs`:** All `using` directives go in `GlobalUsings.cs`, never
  in individual `.cs` files
- **Nullable reference types:** Enabled globally
- **`TreatWarningsAsErrors`:** Enabled — zero warnings allowed
- **XML doc comments:** Required on all public members; never delete them
- **No comments in code** unless they explain a non-obvious constraint
- **Async:** `await ... .ConfigureAwait(false)`; no fire-and-forget after an
  `AsyncOperation`
- **NativeAOT:** no `dynamic`, no reflection emit, no hand-parsed JSON. Use the
  `JsonContext` source generators and `RelaxedJsonSerializer`
- **Globalization:** `InvariantGlobalization=true` in Release — do not rely on
  culture-sensitive formatting

### Naming

- PascalCase for public members, types, and namespaces
- camelCase for local variables and parameters
- `_camelCase` for private fields

### Architecture Rules

| Rule | Reference |
|------|-----------|
| 16 domains colocated, code next to tests | [ADR 0137](../docs/implemented/adr/data_core_selection/0137-colocation-module-isolation.md) |
| NativeAOT, no Microsoft AI packages | [ADR 0002](../docs/implemented/adr/architecture/0002-nativeaot-no-microsoft-ai-packages.md) |
| Rebase over merge | [ADR 0003](../docs/implemented/adr/interaction/0003-rebase-over-merge.md) |
| Archive to `.xxx/`, never delete | [ADR 0008](../docs/implemented/adr/architecture/0008-archive-to-xxx-not-delete.md) |
| Pass interfaces, not properties | [ADR 0016](../docs/implemented/adr/component_strategy/0016-pass-interface-not-property.md) |
| Treat warnings as errors | [ADR 0027](../docs/implemented/adr/engineering_ci_test/0027-treat-warnings-as-errors.md) |
| Service wiring lives in `resources/composition/services/*.yaml` | [ADR 0180](../docs/implemented/adr/component_strategy/0180-service-manifest-yaml-single-truth.md) |
| Tests guard key points only | [ADR 0194](../docs/implemented/adr/engineering_ci_test/0194-test-only-key-points-policy.md) |

### Data Container Selection

| Scenario | Use |
|----------|-----|
| Lookup (unordered) | `Dictionary<K,V>` / `HashSet<T>` |
| Hardcoded ordered (e.g., enum map) | `SortedList<K,V>` |
| High-frequency insert + ordered | `SortedDictionary<K,V>` |
| AOT immutable lookup | `FrozenSet<T>` / `FrozenDictionary<K,V>` |
| **Never** for lookup | `List<T>` / `T[]` (`.Contains()` is O(n)) |

### Enum + `[EnumValue]`

Finite string constants must be enums with `[EnumValue]` attributes. Source
generators produce `XxxConstants` and `XxxExtensions` automatically. See
[ADR 0019](../docs/implemented/adr/component_strategy/0019-enum-enumvalue-source-generator.md).

After adding or changing a generator attribute, rebuild with
`dotnet build --no-incremental`; an incremental build will not rescan.

## Testing

Write tests for three things only ([ADR 0194](../docs/implemented/adr/engineering_ci_test/0194-test-only-key-points-policy.md)):

1. core business rules — money, permissions, billing, routing decisions
2. outward contracts — API shapes, DB schema, generated files
3. places that have already broken once

Do not add getter/setter, DTO or pure-delegation tests for coverage. Take the
expected value from the requirement or a fixture, never from the code you just
wrote. Verification beats assertion count: run the real binary and report the
actual output ([ADR 0080](../docs/implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md)).

```powershell
# Domain tests
dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj -c Debug

# Cross-domain host tests
dotnet test test/unit/host.tests/Host.Tests.csproj -c Debug

# Skip the slow categories in any project
dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj -c Debug --filter "Category!=Integration&Category!=Benchmark"
```

Keep the inner loop cheap ([ADR 0186](../docs/implemented/adr/engineering_ci_test/0186-dev-loop-startup-budget.md)):
a single case should cold-start in ≤ 2s. No full DI graph and no reflection
scanning inside a hot test.

Gate scripts must finish in `timeout 30` and must not depend on build output:

```powershell
python non_deliverables_tools/scripts/Verify-SlashCommandPolicies.py
python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py --check
python non_deliverables_tools/scripts/Verify-NoLockPrimitives.py
```

## Adding or Changing a Slash Command

The user-facing tables are generated, so a hand-edit will be reverted by CI:

1. Declare the command with `[ChatCommand]` / `[ChatCommandArg]` on the command class
2. `python scripts/generate_slash_cli_node.py` — refreshes `help.txt`, the node
   YAML and the slash policy
3. `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` — regenerates
   `docs/reference/*`
4. `python non_deliverables_tools/scripts/Verify-SlashCommandPolicies.py` — the gate CI runs

## Adding a New MCP Tool

1. Add the tool to an existing `ToolCategory` enum value (or add a new one
   with justification)
2. Use the `[McpTool]` attribute + source generator pattern
3. Update `ToolCategory` `[EnumValue]` and rebuild with `--no-incremental`
4. See [ADR 0014](../docs/implemented/adr/component_strategy/0014-mcp-tool-coverage-principle.md)

## Documentation and ADRs

`docs/` has four states — `proposed/`, `implemented/`, `archived/`, `reference/`
— and [docs/README.md](../docs/README.md) is the index and landing rulebook.
Pick the basket by asking *will anyone violate this in the future?*

| Kind | Path |
|------|------|
| Architecture decision | `docs/proposed/adr/<theme>/NNNN-kebab-title.md` → `docs/implemented/adr/<theme>/` |
| Design write-up | `docs/proposed/design/` → `docs/implemented/design/` |
| One-off execution plan | `docs/proposed/task/` → `docs/implemented/task/` |
| Bug fix report | `docs/implemented/fix/` |
| Generated user reference | `docs/reference/` (script output, never hand-edited) |

An ADR filename is `NNNN-slug`; the theme directory carries meaning and numbers
have historical duplicates, so the unique key is **directory + filename** —
never resolve an ADR by number alone. Write the ADR before the code, set status
`proposed`, and switch it to `accepted` once verified.

## Getting Help

- Read [AGENTS.md](../AGENTS.md) for the engineering rules enforced in every
  session (Chinese)
- [docs/README.md](../docs/README.md) maps the ADR tree; `README.md` is the
  user-facing quick start and links `docs/reference/` for full tables
- See [SUPPORT.md](SUPPORT.md) for support channels
- Check existing [issues](https://github.com/liuqihonggit/JoinCode/issues) and
  [discussions](https://github.com/liuqihonggit/JoinCode/discussions)

## Recognition

Contributors are recognized in release notes and the GitHub Contributors page.
Significant contributions may be acknowledged in the README.
