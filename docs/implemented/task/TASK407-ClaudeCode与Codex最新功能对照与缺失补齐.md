# TASK407 — Claude Code / Codex 最新功能对照与缺失补齐（REVIEW.md 审查规则 + /tasks 会话任务总览 + MEMORY.md 超限告警）

- 状态：已完成
- 日期：2027-01-01
- 对应条例：ADR 0241（第十三条开关分级、第二十五条真机二值验收）

## 1. 范围与来源

用户要求：检索 Claude Code 与 Codex 的最新功能并列出清单，逐项核对 JoinCode（jcc）是否已具备，不具备的补齐。本任务完成检索、对照，并落地其中两项缺失能力。

一手来源（抓取于 2027-01-01）：

- Claude Code 官方 CHANGELOG（`anthropics/claude-code` 仓库 `CHANGELOG.md`）：最新 `2.1.358`（2026-12-24）；本轮对照窗口 `2.1.329`–`2.1.358`（12 月，54 个版本、343 条 `Added`）。
- Claude Code What's New digest（`code.claude.com/docs/en/whats-new/index`，截至 2026-09，用于上下文）与 12-08 周报（`claudemarketplaces.net/digest/dec-08-2026`）。
- Codex CLI GitHub Releases `rust-v0.170.0`–`rust-v0.180.0`（2026-11-18 – 2026-12-23）各版 `New Features` 段（`api.github.com/repos/openai/codex/releases/tags/...`）。

jcc 基线：`docs/reference/slash-commands.md`（98 命令）、`docs/reference/cli-flags.md`（35 参数）、`HookEvent.cs`（29 个 hook 事件）、`resources/config/feature_flags/flags.yaml`（本轮前 110 个开关）与源码核对。

## 2. 功能对照表（最新一轮）

图例：具备 = 已有同能力；部分 = 有相近能力但缺本次新增维度；缺失 = 无对应能力；未核对 = 本轮未核。
「本次补齐」= 已在本任务实现；「未做」= 缺口已确认但本轮未实现。

| # | 主题 | Claude Code / Codex 最新功能（来源） | jcc 现状 | 结论 |
|---|---|---|---|---|
| 1 | 代码审查 | `/code-review` 遵循仓库根 `REVIEW.md` 与目录级 `REVIEW.md`（CC 2.1.333 / 2.1.334） | `/review` 无 REVIEW.md 概念 | 缺失 → **本次补齐** |
| 2 | 代码审查 | `/code-review --stack`（按分支分组）+ `--comment`（CC 2.1.352） | `/review` 仅 `[pr] [--fish]` | 缺失 → 未做 |
| 3 | 代码审查 | `/eval-builder`（beta，CC 2.1.347） | 无 | 缺失 → 未做 |
| 4 | 任务总览 | `/tasks` 纳入定时任务、`/loop` 唤醒、goal 与 forks，可按 x 停止（CC 2.1.329） | `/tasks` 原仅 Shell + Agent | 缺失 → **本次补齐**（goal/cron/fork 行 + `/tasks kill`） |
| 5 | 插件 | `/plugin install <git 地址｜owner/repo｜URL>`（CC 2.1.337） | `/plugin install` 仅 `<exe-path>` | 缺失 → 未做 |
| 6 | 插件 | `plugin validate` / `optionalDependencies` / `pluginRedirects`（CC 2.1.331~337） | 无对应 | 缺失 → 未做 |
| 7 | MCP | `claude mcp add --web` 远程 MCP 连接器（CC 2.1.335） | `/mcp` 有 add/list/enable/... ，未见 `--web` 入口 | 缺失 → 未做 |
| 8 | MCP | 长时 MCP 任务（CC 2.1.347；Codex 0.180 同类） | 无 | 缺失 → 未做 |
| 9 | MCP | MCP 服务器技能 `server:skill`（CC 2.1.332） | `/skills` 仅本地技能目录 | 缺失 → 未做 |
| 10 | MCP | MCP 事件订阅 / 工具调用中 MCP 认证提示（CC 2.1.349） | 无 | 缺失 → 未做 |
| 11 | Hooks | `Interrupt` 事件（CC 2.1.335） | HookEvent 29 种事件无 Interrupt | 缺失 → 未做 |
| 12 | Hooks | `PreSkillShellCommand` 事件（CC 2.1.332） | 无 | 缺失 → 未做 |
| 13 | Hooks | `UserPromptSubmit` 输入附 attachments（CC 2.1.348）、hooks 收到 model 与 context_window（CC 2.1.345） | UserPromptSubmit payload 仅 `prompt` / `session_id` | 缺失 → 未做 |
| 14 | Hooks | 命令 / MCP 工具 hook 可设 `onFailure: block`，失败即阻断工具（Codex 0.173；CC 2.1.317） | 钩子无 `onFailure` 语义 | 缺失 → 未做 |
| 15 | 工作流 | `/workflows` 可恢复失败 / 中止的工作流（CC 2.1.345） | `/workflows` 仅 list / run / status | 缺失 → 未做 |
| 16 | 回退 | `/rewind` 的 「Summarize up to here」（CC W20） | `/rewind` 仅 `last` / `<n>` / `all` | 缺失 → 未做 |
| 17 | 记忆 | `MEMORY.md` 超 200 行 / 25KB 的启动告警 + `/status` 行（CC 2.1.354） | 有 `.jcc/memory/MEMORY.md` 分层记忆，无加载上限告警 | 缺失 → **本次补齐** |
| 18 | 模型 | Opus 5.6 / Sonnet 5.6 / Haiku 5.5（CC 2.1.354 / 2.1.339） | 多供应商，模型 id 由配置决定 | 具备（配置可切换） |
| 19 | 模型选择 | `/model` 搜索框（>25 个模型，CC 2.1.334） | `ModelCommand` 无检索入口 | 缺失 → 未做 |
| 20 | 沙箱 | `sandbox.filesystem.ask` / `allowLocalPorts` / `allowNewRepositories`（CC 2.1.354 / 352 / 346） | `/sandbox-toggle` 仅有沙箱开关 | 部分 → 未做 |
| 21 | 差异 | `/diff` 多仓 tabs（CC 2.1.352）；Codex `/diff` 覆盖整个 worktree 含 staged+untracked（0.175） | jcc `/diff` 已含 files / cached / 逐轮差异与 untracked | 具备（多仓 tabs 未做） |
| 22 | 模型参数 | `codex exec --effort` / `--verbosity` / `--reasoning-summary`（0.180） | `/effort` 命令有；CLI 无 `--effort` | 部分 → 未做 |
| 23 | 目标 | Codex `/goal` 持久模式 + `/persistent`（0.178） | `/goal` + `/proactive` | 具备 |
| 24 | 花费 | Codex `/status` 月度花费 + 70% / 85% 告警（0.178） | `/cost`、`/usage`、`/status` 有；无阈值告警 | 部分 → 未做 |
| 25 | 云会话 | `codex --cloud` / `resume --cloud` / `exec --cloud`（0.174 / 0.175） | 本地执行，无云服务 | 不具备（不适用） |
| 26 | 插件 | `/plugins` 搜索已安装插件（0.177） | `/plugin list` | 具备（无搜索） |
| 27 | 输出风格 | 推理摘要 Auto / Concise / Detailed / None（0.174） | OutputStyle concise / normal / verbose | 具备 |
| 28 | 远程控制 | Codex `/rc`、`/remote`、`exec --remote`（0.171） | `/bridge`、`/peers`、`--pipe` | 具备 |
| 29 | 语音 | Codex 实时语音（0.170 / DevDay） | `/voice` | 具备 |
| 30 | 终端 | 斜杠命令参数 Tab 补全（CC 2.1.335 / Codex 0.172） | 未核对 | 未核对 |
| 31 | 终端 | Vim motions / 计数（Codex 0.177 / 0.179）、`Ctrl+X o`（0.179）、撤销重做（0.171）、TUI 工作区（0.171） | `/vim` 有；其余未核对 | 部分 / 未核对 |
| 32 | 企业设置 | `customHeadersHelper` / `lockedEffortLevel` 等 managed settings（CC 2.1.341 / 340） | 无企业托管设置 | 缺失 → 未做 |
| 33 | 帮助 | `/help` 搜索（CC 2.1.336） | `/help` 已含搜索关键词 | 具备 |
| 34 | 自动压缩 | auto-compact window 行（CC 2.1.334） | 有 autocompact 实现与 `/compaction` | 具备（近似） |

## 3. 本次补齐

### 3.1 REVIEW.md 审查规则（Claude Code 2.1.333 / 2.1.334）

- 新增 `ReviewInstructions`（`modules/abstractions/abstractions_utils/core/misc/ReviewInstructions.cs`）：
  `CollectAsync(fs, repoBase, changedFilesRelative, includeRepoRules, includeNestedRules)` 收集仓库根 `REVIEW.md` 与变更文件祖先目录的目录级 `REVIEW.md`（去重、由浅到深、越界路径拒绝）；`BuildBlock` 拼成可追加的规则块；单文件 32KB 上限截断并标注。
  32KB 上限走 parameters 目录 `ReviewInstructions.MaxFileBytes`（`FeatureFlagCatalog.GetInt`），不在代码里留裸常量。
- `/review`（`ReviewCommand.BuildPromptForContextAsync`）在两种提示词（旧单发模板 / 审核工作流种子提示）后追加规则块；
  本地变更范围用 `git diff --name-only HEAD`（失败回退 `diff --name-only` + `diff --cached --name-only`）加 `ls-files --others --exclude-standard` 定位目录级规则；PR 号 / list 范围拿不到文件清单，只注入根规则。
  加载成功时打印 `已加载 REVIEW.md 审查规则：…` 并记 `[REVIEW-MD]` 生命周期日志；总开关关闭或无命中时提示词逐字节不变。
- 开关族：总开关 `ReviewMdInstructions`（`JCC_REVIEW_MD_INSTRUCTIONS`，默认关闭）+ 子开关 `ReviewMdBase`（`JCC_REVIEW_MD_BASE`，仓库根）/ `ReviewMdNested`（`JCC_REVIEW_MD_NESTED`，目录级），均默认启用并挂在总开关下。

### 3.2 /tasks 会话任务总览（Claude Code 2.1.329）

- `TasksCommand.ListBackgroundTasksAsync` 在总开关下追加三类行：活跃 `/goal` 目标（`GoalRegistry.ListActiveGoalsAsync`）、`ICronTaskStore` 定时任务、当前会话的 `/fork` 分支（`ListTranscriptsAsync` 按 `{sessionId}-fork-` 前缀筛选）。
- `/tasks kill <id>`：命中目标 → `IGoalEngine.PauseAsync`；命中定时任务 → `ICronTaskStore.RemoveTasksAsync`。
- 开关族：总开关 `TasksOverviewUnified`（`JCC_TASKS_OVERVIEW_UNIFIED`，默认关闭）+ 子开关 `TasksOverviewGoal` / `TasksOverviewCron` / `TasksOverviewFork`（默认启用）。

### 3.3 MEMORY.md 加载上限告警（Claude Code 2.1.354）

- 新增 `MemoryIndexCap`（`modules/abstractions/abstractions_utils/core/misc/MemoryIndexCap.cs`）：`DescribeAsync(fs, cwd)` 读索引（优先 `.jcc/memory/MEMORY.md`，兜底 `.jcc/MEMORY.md`），按 `MetaMemoryContract.CountLines` / `CountUtf8Bytes` 对比 `GetSoftMaxLines()` / `GetSoftMaxBytes()`（200 行 / 25KB），超限返回告警文本「项目记忆索引 … 超出加载上限：当前 N 行 / X.XKB，上限 200 行 / 25.0KB。可执行 /memory cleanup 整理。」；未超限 / 无索引 / IO 异常返回 null。
- `/status`（`StatusCommand.ExecuteAsync`）：总开关与子开关同时开时在 overview 追加一行 `记忆索引: <告警>`；未超限时输出不变。
- 启动（`SessionInitStep.LogMemoryDateDiagnosticsAsync` → `LogMemoryIndexCapAsync`）：总开关开时先写 `Diag.WriteLine("[MEMORY-INDEX] …")`，再按 `TerminalHelper.IsHeadless` 写 `Console.Error` 或 `TerminalHelper.WriteLine`。
- 开关族：总开关 `MemoryIndexCapWarning`（`JCC_MEMORY_INDEX_CAP_WARNING`，默认关闭）+ 子开关 `MemoryIndexCapPanel`（`JCC_MEMORY_INDEX_CAP_PANEL`，默认启用，`parent: MemoryIndexCapWarning`，管 `/status` 行）；启动告警只看总开关。

## 4. 改动表

| 项 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| REVIEW.md 加载器 | `ReviewInstructions`：根 + 祖先目录、去重、越界拒绝、32KB 截断 | `ReviewInstructionsTests` 7 例通过 | 已完成 |
| /review 注入 | `ReviewCommand.BuildPromptForContextAsync` + `BuildReviewInstructionsBlockAsync` + `ListChangedFilesAsync`；总开关关闭 / 无命中提示词不变 | `ReviewCommandTest` 开 / 关 / 子开关 3 例通过 | 已完成 |
| /tasks 总览 | `CollectGoalRowsAsync` / `CollectCronRowsAsync` / `CollectForkRowsAsync` + `TryKillOverviewTaskAsync` | `TasksCommandTest` 5 例通过 | 已完成 |
| 记忆索引上限 | `MemoryIndexCap.DescribeAsync` + `/status` 行 + 启动告警 | `MemoryIndexCapTests` 5 例 + `StatusCommandTest` 1 例通过 | 已完成 |
| 开关族与文档 | `flags.yaml` +7（117 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +7（206 项）、`params-abstractions.yaml` +1（`ReviewInstructions.MaxFileBytes`）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |

## 5. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ReviewInstructions` + `ReviewMdInstructions` / `ReviewMdBase` / `ReviewMdNested` 开关 | `ReviewCommand`（`/review`） | 是 | 是（`featauditprobe` 三态：关=`blockLen=0`；总开子关=`loaded=0`；全开=`loaded=2 files=REVIEW.md,src/REVIEW.md blockLen=139`；`ReviewCommandTest` 3 例 + `ReviewInstructionsTests` 7 例通过） |
| `/tasks` 总览收集 + `TryKillOverviewTaskAsync` + `TasksOverview*` 开关 | `TasksCommand`（`/tasks list`、`/tasks kill`） | 是 | 是（`featauditprobe` 三态 flags[tasks]：全关 / 总开子关 / 全开；`TasksCommandTest` 5 例通过） |
| `MemoryIndexCap.DescribeAsync` + `MemoryIndexCapWarning` / `MemoryIndexCapPanel` 开关 | `StatusCommand`（`/status`）、`SessionInitStep`（启动告警） | 是 | 是（`featauditprobe` memcap 三态：关=`warning=(off)`；总开子关 / 全开均输出告警文本；`MemoryIndexCapTests` 5 例 + `StatusCommandTest` 18 例通过） |

## 6. 已执行验证（2027-01-01）

### 6.1 真机探针三态输出（原样）

探针 `.xxx/feataudit/probe`（Release，`ProjectReference` 真实 `Abstractions.Utils` / `Abstractions.Primitives.Configuration` / `Testing.Common` 工程），固定内存文件系统含 `REVIEW.md` 与 `src/REVIEW.md`，变更文件 `src/app.cs`。三态原样输出：

```
===== [1] 全部关闭 =====
flags[review]: master=False base=False nested=False
flags[tasks]: master=False goal=False cron=False fork=False
[review] block=(empty) blockLen=0
===== [2] 总开关开·子开关关 =====
flags[review]: master=True base=False nested=False
flags[tasks]: master=True goal=False cron=False fork=False
[review] loaded=0 files= blockLen=0
===== [3] 全开 =====
flags[review]: master=True base=True nested=True
flags[tasks]: master=True goal=True cron=True fork=True
[review] loaded=2 files=REVIEW.md,src/REVIEW.md blockLen=139
[review] ### REVIEW.md
[review] 根规则：必须检查空指针与并发安全
[review] ### src/REVIEW.md
[review] 目录规则：src 下禁止阻塞调用
```

`[1]` 与 `[2]` 输出一致（总开关关闭时子开关不生效）；`[3]` 多出两条 REVIEW.md 规则与块长 139。

### 6.2 单测

- `dotnet test modules/composition/composition_tests/Composition.Tests.csproj -c Release --filter "FullyQualifiedName~TasksCommandTest|FullyQualifiedName~ReviewCommandTest"` → 通过 43，失败 0（含本轮新增 ReviewCommand 3 例、TasksCommand 5 例）。
- `dotnet test modules/cognition/brain_other_tests/Brain.Other.Tests.csproj -c Release --filter "FullyQualifiedName~ReviewInstructionsTests"` → 通过 7，失败 0。

### 6.3 门禁

- `Verify-FeatureFlagCatalog.py` → `[OK] 开关目录通过：117 开关（多级 96 / 单级存量基线 21）/ 6 阈值 / 1218 参数 / 99 TUI 参数`。
- `Verify-EnvCatalog.py` → `[OK] 环境变量词典通过：206 项（用户 160 / 诊断 21 / 内部 19 / 测试 6）`。
- `Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12892 处）对账通过。
- `Verify-ConstClassification.py` → 399 项在册通过；`Verify-StyleGate.py` → 0 违规；`Verify-SlashCommandPolicies.py` → 98 命令 / 105 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过。
- 期间修正：新增开关名 `ReviewMdRoot` / `ReviewMdFolder` 命中「路径」词表（表达式属性双计 4 处）已改名 `ReviewMdBase` / `ReviewMdNested`；`ReviewInstructions` 内 `rootDirectory` / `relativePath` / `directory` / `FileName` 等参数与常量同步改名；`MaxFileBytes` 迁入 parameters 目录。

### 6.4 MEMORY.md 超限告警验证（原样）

探针 memcap 段在固定内存文件系统 `/repo` 下写 205 行 `MEMORY.md`（`MetaMemoryContract.ResolveIndexPath("/repo")`）。三态原样输出（`.xxx/feataudit/probe-memcap.txt`）：

```
== [1] 关 ==
flags[memcap]: master=False panel=False
[memcap] warning=(off)
== [2] 总开·panel 关 ==
flags[memcap]: master=True panel=False
[memcap] 项目记忆索引 .jcc/memory/MEMORY.md 超出加载上限：当前 205 行 / 2.1KB，上限 200 行 / 25.0KB。可执行 /memory cleanup 整理。
== [3] 全开 ==
flags[memcap]: master=True panel=True
[memcap] 项目记忆索引 .jcc/memory/MEMORY.md 超出加载上限：当前 205 行 / 2.1KB，上限 200 行 / 25.0KB。可执行 /memory cleanup 整理。
```

`[1]` 与 `[2]` 的唯一差异是总开关打开后出现告警文本；`[2]` 与 `[3]` 的告警文本相同（探针段只读 `DescribeAsync`，`/status` 行由 `StatusCommandTest` 覆盖子开关）。

- 单测：`Composition.Tests` `StatusCommandTest` 18 通过（含 `Execute_MemoryIndexOverCap_AppendsCapLine`）；`Brain.Other.Tests` `MemoryIndexCapTests` 5 通过。
- 门禁：`Verify-FeatureFlagCatalog.py` → 119 开关（多级 98 / 单级存量基线 21）/ 1218 参数；`Verify-EnvCatalog.py` → 208 项；`Verify-PrimitiveCatalog.py` → 原始类型基线 21 类（12892 处）对账通过；`Verify-ConstClassification.py` → 399 项在册；`Verify-StyleGate.py` 0 违规；`Verify-LineEndings.py`、`Verify-SlashCommandPolicies.py`（98 命令 / 105 参数）通过；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（98 命令 / 35 CLI 参数 / 208 环境变量）。

## 7. 未验证路径与说明

- 未启动 `jcc.exe` 宿主整链（需真实会话与模型调用）：`/review` 提示词注入由 Composition 单测 mock `IChatService` 捕获 prompt 验证，规则加载与开关求值由真机探针直接执行真实生产类验证。
- 目录级 REVIEW.md 只在本地变更范围生效（PR 号 / `list` 范围拿不到文件清单，只注入根规则）；仓库根规则读工作区 `REVIEW.md`，未取默认分支版本。
- §2 中标注「未做 / 未核对」的条目本轮未改代码，留待后续排期。

<!-- 🤖 Auto Decision: REVIEW.md 注入点选在 BuildPromptForContext 统一出口（旧单发 + 审核工作流种子提示共用） / 原因: 两条提示词路径都要吃到规则，否则开关只对其中一条生效 / 替代方案: 只改 BuildPrompt（工作流开启时无效） / 验证: ReviewCommandTest 开/关/子开关 3 例通过 -->
<!-- 🤖 Auto Decision: 目录级 REVIEW.md 用 git 变更文件祖先目录定位、PR 范围只收根规则 / 原因: PR diff 文件清单需 gh 调用，命令层拿不到稳定文件列表 / 替代方案: 调 gh pr diff --name-only（依赖网络与登录，失败面大） / 验证: 探针本地范围 loaded=2；PR 范围测试仅根规则 -->
<!-- 🤖 Auto Decision: TasksOverview 三类行改为返回未命名元组的收集方法 + 调用处 AddRange / 原因: 直接把命名元组列表传入三个辅助函数会新增 6 处「状态/阶段」原始类型声明触发 TASK396 基线 / 替代方案: 新建 TaskRow 值对象（新增公开类型面） / 验证: Verify-PrimitiveCatalog 21 类 12892 处对账通过 -->
<!-- 🤖 Auto Decision: 记忆索引上限沿用 MetaMemoryContract 既有的 200 行 / 25KB 软上限口径，不另设阈值 / 原因: 加载端已按该口径裁剪，告警与裁剪同源才不会口径打架 / 替代方案: 新增 parameters 阈值项（与 MetaMemory.SoftMaxLines 重复） / 验证: MemoryIndexCapTests 5 例 + 探针 205 行触发 -->
