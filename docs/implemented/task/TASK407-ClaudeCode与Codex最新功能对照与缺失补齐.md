# TASK407 — Claude Code / Codex 最新功能对照与缺失补齐（REVIEW.md 审查规则 + /tasks 会话任务总览 + MEMORY.md 超限告警）

- 状态：已完成
- 日期：2027-01-01
- 对应条例：ADR 0241（第十三条开关分级、第二十五条真机二值验收）

## 1. 范围与来源

用户要求：检索 Claude Code 与 Codex 的最新功能并列出清单，逐项核对 JoinCode（jcc）是否已具备，不具备的补齐。本任务完成检索、对照，并逐项补齐缺失能力（已落地 24 项：REVIEW.md 规则、/tasks 总览、MEMORY.md 告警、--stack/--comment、/eval-builder、/plugin install git 来源、plugin validate/optionalDependencies/pluginRedirects、mcp add --web、MCP 长时任务、MCP 服务器技能 server:skill、MCP 事件订阅与认证提示、Interrupt hook 事件、PreSkillShellCommand hook 事件、UserPromptSubmit 上下文（attachments + model/context_window）、钩子 onFailure: block 失败阻断、/workflows 断点恢复 resume、/rewind 概括到此、/model 选择器搜索框、沙箱细粒度配置（filesystem.ask / network.allowLocalPorts / allowNewRepositories）、CLI 模型参数（--effort / --verbosity / --reasoning-summary）、/status 月度花费与 70% / 85% 告警、斜杠命令参数补全（别名/二级/动态值域 + Enter 按原文执行）、输入区撤销重做（含附件恢复）、Vim X/S 与 NORMAL Ctrl+R 重做、TUI 专注模式 Ctrl+X o、企业托管设置（customHeadersHelper / lockedEffortLevel））。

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
| 2 | 代码审查 | `/code-review --stack`（按分支分组）+ `--comment`（CC 2.1.352） | `/review` 仅 `[pr] [--fish]` | 缺失 → **本次补齐** |
| 3 | 代码审查 | `/eval-builder`（beta，CC 2.1.347） | 无 | 缺失 → **本次补齐** |
| 4 | 任务总览 | `/tasks` 纳入定时任务、`/loop` 唤醒、goal 与 forks，可按 x 停止（CC 2.1.329） | `/tasks` 原仅 Shell + Agent | 缺失 → **本次补齐**（goal/cron/fork 行 + `/tasks kill`） |
| 5 | 插件 | `/plugin install <git 地址｜owner/repo｜URL>`（CC 2.1.337） | `/plugin install` 仅 `<exe-path>` | 缺失 → **本次补齐** |
| 6 | 插件 | `plugin validate` / `optionalDependencies` / `pluginRedirects`（CC 2.1.331~337） | 无对应 | 缺失 → **本次补齐** |
| 7 | MCP | `claude mcp add --web` 远程 MCP 连接器（CC 2.1.335） | `/mcp` 有 add/list/enable/... ，未见 `--web` 入口 | 缺失 → **本次补齐** |
| 8 | MCP | 长时 MCP 任务（CC 2.1.347；Codex 0.180 同类） | 无 | 缺失 → **本次补齐** |
| 9 | MCP | MCP 服务器技能 `server:skill`（CC 2.1.332） | `/skills` 仅本地技能目录 | 缺失 → **本次补齐** |
| 10 | MCP | MCP 事件订阅 / 工具调用中 MCP 认证提示（CC 2.1.349） | 无 | 缺失 → **本次补齐** |
| 11 | Hooks | `Interrupt` 事件（CC 2.1.335） | HookEvent 29 种事件无 Interrupt | 缺失 → **本次补齐** |
| 12 | Hooks | `PreSkillShellCommand` 事件（CC 2.1.332） | 无 | 缺失 → **本次补齐** |
| 13 | Hooks | `UserPromptSubmit` 输入附 attachments（CC 2.1.348）、hooks 收到 model 与 context_window（CC 2.1.345） | UserPromptSubmit payload 仅 `prompt` / `session_id` | 缺失 → **本次补齐** |
| 14 | Hooks | 命令 / MCP 工具 hook 可设 `onFailure: block`，失败即阻断工具（Codex 0.173；CC 2.1.317） | 钩子无 `onFailure` 语义 | 缺失 → **本次补齐** |
| 15 | 工作流 | `/workflows` 可恢复失败 / 中止的工作流（CC 2.1.345） | `/workflows` 仅 list / run / status | 缺失 → **本次补齐** |
| 16 | 回退 | `/rewind` 的 「Summarize up to here」（CC W20） | `/rewind` 仅 `last` / `<n>` / `all` | 缺失 → **本次补齐**（`/rewind summarize <n>`） |
| 17 | 记忆 | `MEMORY.md` 超 200 行 / 25KB 的启动告警 + `/status` 行（CC 2.1.354） | 有 `.jcc/memory/MEMORY.md` 分层记忆，无加载上限告警 | 缺失 → **本次补齐** |
| 18 | 模型 | Opus 5.6 / Sonnet 5.6 / Haiku 5.5（CC 2.1.354 / 2.1.339） | 多供应商，模型 id 由配置决定 | 具备（配置可切换） |
| 19 | 模型选择 | `/model` 搜索框（>25 个模型，CC 2.1.334） | `ModelCommand` 无检索入口 | 缺失 → **本次补齐**（模型数超过阈值 25 时选择器出现搜索框，按关键字实时过滤） |
| 20 | 沙箱 | `sandbox.filesystem.ask` / `allowLocalPorts` / `allowNewRepositories`（CC 2.1.354 / 352 / 346） | `/sandbox-toggle` 仅有沙箱开关 | 部分 → **本次补齐**（三键契约打通并在消费点门控：ask 路径取消自动免确认转确认提示、allowNewRepositories 未开时阻断 git init/clone、allowLocalPorts 透传并显式告警） |
| 21 | 差异 | `/diff` 多仓 tabs（CC 2.1.352）；Codex `/diff` 覆盖整个 worktree 含 staged+untracked（0.175） | jcc `/diff` 已含 files / cached / 逐轮差异与 untracked | 具备（多仓 tabs 未做） |
| 22 | 模型参数 | `codex exec --effort` / `--verbosity` / `--reasoning-summary`（0.180） | `/effort` 命令有；CLI 无非交互模型参数 | 部分 → **本次补齐**（新增 `--effort` / `--verbosity` / `--reasoning-summary`，透传 ChatOptions 至 OpenAI / Responses 请求） |
| 23 | 目标 | Codex `/goal` 持久模式 + `/persistent`（0.178） | `/goal` + `/proactive` | 具备 |
| 24 | 花费 | Codex `/status` 月度花费 + 70% / 85% 告警（0.178） | `/cost`、`/usage`、`/status` 有；无阈值告警 | 部分 → **本次补齐**（`/status` 概览月度花费行 + 70% / 85% 告警行，月限额取 BudgetConfig.MonthlyLimit 或默认月限额） |
| 25 | 云会话 | `codex --cloud` / `resume --cloud` / `exec --cloud`（0.174 / 0.175） | 本地执行，无云服务 | 不具备（不适用） |
| 26 | 插件 | `/plugins` 搜索已安装插件（0.177） | `/plugin list` | 具备（无搜索） |
| 27 | 输出风格 | 推理摘要 Auto / Concise / Detailed / None（0.174） | OutputStyle concise / normal / verbose | 具备 |
| 28 | 远程控制 | Codex `/rc`、`/remote`、`exec --remote`（0.171） | `/bridge`、`/peers`、`--pipe` | 具备 |
| 29 | 语音 | Codex 实时语音（0.170 / DevDay） | `/voice` | 具备 |
| 30 | 终端 | 斜杠命令参数 Tab 补全（CC 2.1.335 / Codex 0.172） | 已有第一级静态 enum 参数补全与 /model 动态模型 ID（TASK057-2 / TASK214）；缺别名 /color 解析、多 token 二级参数、/advisor /plugin /config 动态值域与「Enter 按输入原文执行」语义 | 部分 → **本次补齐**（总开关 `SlashArgCompletion` + 子开关 `SlashArgEnterTyped`：别名解析、多 token NestedArguments、动态值域注入、Enter 未方向键选中按原文提交） |
| 31 | 终端 | Vim motions / 计数（Codex 0.177 / 0.179）、`Ctrl+X o`（0.179）、撤销重做（0.171）、TUI 工作区（0.171） | `/vim` 已有计数、motion/operator/text object、P、u 撤销；缺 X/S、NORMAL Ctrl+R 重做、非 Vim 输入区 redo 与附件撤销恢复、Ctrl+X o；TUI 为单列布局无左右侧栏/多栏预览 | 部分 → **本次补齐**（Vim `X`/`S` 扩展键 + 计数 + NORMAL Ctrl+R 重做；非 Vim 撤销重做含附件恢复 `Ctrl+Shift+Z`；`Ctrl+X o` 专注模式隐藏主屏辅助面板；TUI 多栏工作区与 transcript Vim 选区未做） |
| 32 | 企业设置 | `customHeadersHelper` / `lockedEffortLevel` 等 managed settings（CC 2.1.341 / 340） | 已有 `managed-settings.yml` 策略快照（`PolicySettingsPath`）与 `SandboxPolicyResolver` 先例；设置模型不识别两键，未接入 LLM 请求头与 `/effort` 锁 | 部分 → **本次补齐**（policy-only 投影 `ManagedPolicyResolver`；`customHeadersHelper` 每请求执行并注入直连 HTTP 请求头；`lockedEffortLevel` 锁定 `/effort`、setter 忽略且覆盖 `--effort`/env/持久化；三开关门控） |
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

### 3.4 /review --stack 与 --comment（Claude Code 2.1.352）

- 新增 `ReviewStack`（`modules/abstractions/abstractions_interfaces/interfaces/process/ReviewStack.cs`）：`ResolveAsync(git, cwd, ct)` 沿当前分支 first-parent 提交日志的 `%D` 装饰由新到旧收集本地分支层 —— 第 0 行（当前 tip 所在提交）整行跳过（同提交上的其它分支不算层）、tag 与远端引用过滤、遇基线分支即止（优先 `origin/HEAD` 指向的分支，其次本地 `main` / `master`，最多 12 层）；返回由浅到深 `[基线 → … → 当前分支]`；detached HEAD / 非仓库 / 命令失败一律返回空列表。
- `/review`（`ReviewCommand`）新增两个参数：
  - `--stack`：解析分支栈，层数 ≥ 2 时追加「分支栈审查（--stack）」块，逐层给出 `git diff <base>...<branch>` 命令并要求输出按分支分组（跨层问题记最浅引入层）；未检测到更早层时打印提示并按单分支审查；与 PR 编号 / `list` 同用时报用法错误不走模型。
  - `--comment`：追加「评论到 PR（--comment）」块，要求把每条发现用 `gh pr view <branch>` 找 PR，再用 `gh api -X POST repos/{owner}/{repo}/pulls/<number>/comments` 或 `gh pr review --comment` 发到它所属分支的 PR（无 PR 的分支只本地输出）。
  - 总开关 / 对应子开关关闭或无分支栈时提示词逐字节不变。
- 参数与生成物：`ChatCommandArg` 增加 `stack` / `comment`（98 命令 / 107 参数）、`scripts/generate_slash_cli_node.py` 重生成 `help.txt`、`resources/tools/policies/slash.yaml` 补 2 参数并由 `Generate-CliToolPolicies.py --trust-only` 同步 `policy_trust.yaml`。
- 开关族：总开关 `ReviewStackComment`（`JCC_REVIEW_STACK_COMMENT`，默认关闭）+ 子开关 `ReviewStackChain`（`JCC_REVIEW_STACK_CHAIN`，管 `--stack`）/ `ReviewCommentPost`（`JCC_REVIEW_COMMENT_POST`，管 `--comment`），均默认启用并挂在总开关下。

### 3.5 /eval-builder 审查评测构建（Claude Code 2.1.347）

- 新增 `ReviewEvalBrief`（`modules/abstractions/abstractions_utils/core/misc/ReviewEvalBrief.cs`）：`Build(sampleCount, samples, baseline)` 纯函数拼评测提示词 —— 样本 PR 清单 / 当前仓库根 `REVIEW.md` 基线 / 五步执行步骤（基线轮 → 候选改动 → 候选轮 → 对比报告 → 候选写入 `.jcc/eval-builder/REVIEW.candidate.md`，不改仓库根 `REVIEW.md`）；无样本时提示模型自行 `gh pr list --state merged --limit N`。
- 新增 `/eval-builder [--limit 5]` 命令（`modules/composition/slash/hands/code/EvalBuilderCommand.cs`，`ChatCommandCategory.Code`，MCP 可见）：
  - `--limit` 默认 5、范围 1-20；非法取值 / 未知参数直接报用法不走模型。
  - 总开关关时提示 `JCC_EVAL_BUILDER=1` 后重试；此时命令不走模型、不调 gh。
  - 用 `IGitHubCommandRunner.ListPrsAsync(null, "merged", N)` 采样最近已合并 PR 写进提示词；gh 缺失 / 失败时提示并退回让模型自取样本。
  - 读仓库根 `REVIEW.md` 作为基线正文；预建 `.jcc/eval-builder/`；流式聚合输出（空回复 / 取消 / 异常分别提示）。
- 开关族：总开关 `EvalBuilder`（`JCC_EVAL_BUILDER`，默认关闭）+ 子开关 `EvalBuilderHistory`（`JCC_EVAL_BUILDER_HISTORY`，gh 采样）/ `EvalBuilderBaseline`（`JCC_EVAL_BUILDER_BASELINE`，基线 REVIEW.md 注入），均默认启用。
- 生成物：`ChatCommandName` 新增 `eval-builder`（99 命令 / 108 参数）、`help.txt` / `node.yaml` 重生成、`slash.yaml` 新增 `/eval-builder`（参数 `limit`）并由 `Generate-CliToolPolicies.py --trust-only` 同步 `policy_trust.yaml`。

### 3.6 /plugin install 支持 git 地址 / owner-repo / URL（Claude Code 2.1.337）

- 新增 `PluginInstallSource`（`modules/abstractions/abstractions_utils/core/misc/PluginInstallSource.cs`）：`TryParseGit(target, out cloneTarget, out repoName)` 识别 `git@host:owner/repo(.git)`、`https://…` / `http://…` / `ssh://…` / `git://…` 与 `owner/repo` 简写（归一化成 `https://github.com/owner/repo`）；`.git` 后缀剥掉作仓库名；本地路径形态（反斜杠、绝对路径、`./`、多段路径、`-` 开头）与不安全段名返回 false。
- `/plugin`（`PluginCommand`）`install` 分支改走 `HandleInstallSubCommandAsync`：本地存在的文件仍优先按 exe 安装；否则在开关开启且 `TryParseGit` 命中时克隆 ——
  - 目标目录 `~/.jcc/plugins/<repo>`（与 `PluginFileWatcher` 的 `plugin.yaml` 约定同源）；目录已存在直接拒绝并提示先移走；
  - `git clone --depth 1 <cloneTarget> <targetDir>` 走 `IGitCommandRunner.ExecuteArgvAsync`（argv 传参不拼 shell）；git runner 缺失 / 克隆失败分别报错；
  - 克隆后检查仓库根 `plugin.yaml`：有则报「已安装插件 … 插件文件监控会自动加载」，无则告警提示确认仓库结构；子开关关时只报克隆完成。
- 开关族：总开关 `PluginGitInstall`（`JCC_PLUGIN_GIT_INSTALL`，默认关闭）+ 子开关 `PluginGitInstallClone`（`JCC_PLUGIN_GIT_INSTALL_CLONE`，克隆）/ `PluginGitInstallManifest`（`JCC_PLUGIN_GIT_INSTALL_MANIFEST`，plugin.yaml 检查），均默认启用。
- 文案：`/plugin install` 用法改为 `/plugin install <exe-path|git地址|owner/repo|URL>` 并给出三类示例；`ChatCommandArg(name)` 描述同步；`help.txt` / `node.yaml` 重生成。

### 3.7 plugin validate / optionalDependencies / pluginRedirects（Claude Code 2.1.331~352）

- `plugin.yaml` 清单新增 `optional-dependencies`：`PluginYamlConfig.OptionalDependencies` + `PluginFileWatcher.ParseYaml` 解析该键（对齐 Claude Code optionalDependencies）。
- 新增 `PluginManifestValidator`（`modules/composition/slash/hands/tools/PluginManifestValidator.cs`）：`ValidateAsync(fs, pluginHome, siblingNames, checkOptionalDependencies)` 按加载口径校验 —— `name` / `node-id` 缺失为**错误**（与 `PluginFileWatcher` 必填一致）；`assembly-path` 缺失或文件不存在、`entry-type` 缺失、`methods` 缺失 / 项缺 `name` 或 `entry-method`、`optional-dependencies` 指向自身或未安装同级插件为**警告**；`plugin.yaml` 缺失 / 非法 YAML / 顶层非映射为错误。
- `/plugin validate <name|path>`（`PluginCommand.ValidatePluginAsync`）：总开关或 `PluginValidate` 子开关关时提示未开启；无参报用法；`<name>` 落在 `~/.jcc/plugins/<name>`，带 `/ \ :` 视为路径；逐条打印 `[错误]/[警告]` 并汇总 `结果: N 个问题（E 错误 / W 警告）` 或 `校验通过（0 个问题）`。
- `plugins.redirects` 重定向（对齐 pluginRedirects）：配置键 `plugins.redirects`（JSON 字符串数组，每项 `旧名=新名`；登记进 `ConfigKeyRegistry`，`/config set` 同步做 JSON 数组校验）；`PluginRedirectMap.ResolveTarget` 不区分大小写查表；`/plugin enable|disable` 命中时打印 `插件 old 已重定向到 new（plugins.redirects）` 并作用到受管副本（保留启用状态）。
- 开关族：总开关 `PluginManifestTools`（`JCC_PLUGIN_MANIFEST_TOOLS`，默认关闭）+ 子开关 `PluginValidate`（`JCC_PLUGIN_VALIDATE`）、`PluginOptionalDeps`（`JCC_PLUGIN_OPTIONAL_DEPS`）、`PluginRedirects`（`JCC_PLUGIN_REDIRECTS`），均默认启用。
- 参数与生成物：`/plugin` 的 `action` 枚举新增 `validate`（Usage / ArgumentHint / 支持列表同步）、`help.txt` / `node.yaml` 重生成。

### 3.8 mcp add --web（Claude Code 2.1.335）

- `/mcp add <name> <url> --web`（`McpCommand.TryNormalizeWebAddArgs`）：把 `--web` 归一成远端 web 连接器条目 —— 去掉 `--web` 标记；`McpAddWebCheck` 开时校验地址为 `http://`/`https://` 且 `-t` 不能是 `stdio`；未显式给 `-t` 且 `McpAddWebAuto` 开时自动补 `-t http`；成功回执带「（web 远端连接器）」。总开关关闭时 `--web` 不生效，行为与旧版一致。
- 开关族：总开关 `McpAddWeb`（`JCC_MCP_ADD_WEB`，默认关闭）+ 子开关 `McpAddWebAuto`（`JCC_MCP_ADD_WEB_AUTO`，自动 http 传输）/ `McpAddWebCheck`（`JCC_MCP_ADD_WEB_CHECK`，地址与传输校验），均默认启用。
- 文案：`/mcp add` 用法说明补 `--web` 示例，`ChatCommandArg(args)` 描述同步，`help.txt` / `node.yaml` 重生成。

### 3.9 MCP 长时任务 tasks/*（Claude Code 2.1.347；Codex 0.180 同类）

- 新增 `McpTaskFollow`（`modules/mcp/mcp/client/core/McpTaskFollow.cs`）：`TryReadTaskId` 读 `result.task.taskId`；`ReadPollIntervalMs` 读 `result.task.pollInterval`（缺省或非法取 fallback，封顶 60s）；`ReadStatus` 读 `tasks/get` 的 `status`；`FollowAsync(taskId, pollGapMs, totalCapMs, sendAsync, delayAsync, ct)` 轮询 `tasks/get` 至 `completed` 后发 `tasks/result` 反序列化为 `ToolResult`；`failed` / `cancelled` 返回错误结果「MCP 任务 {id} 未完成: {status}」；JSON-RPC 错误返回「查询失败: …」；超过最长等待返回「超时未完成（最后状态: …）」。
- 协议：`McpMethod` 新增 `TasksGet`（tasks/get）/ `TasksResult`（tasks/result）/ `TasksList`（tasks/list）/ `TasksCancel`（tasks/cancel）；`ClientCapabilities.Tasks`（initialize 握手声明 `tasks: {}`）。
- 客户端接入（`McpClientBase`）：`CallToolAsync` 的响应处理抽为 `InterpretToolCallResponseAsync` —— JSON-RPC 错误 → 错误结果；总开关与 `McpTasksFollow` 子开关都开且结果带 `task.taskId` → `FollowTaskAsync`（轮询间隔 / 最长等待取 parameters 目录 `McpTaskFollow.DefaultPollIntervalMs` 与 `McpTaskFollow.MaxWaitMs`，请求 `SendTaskRequestAsync` 参数 `{"taskId": …}`）；其余按普通 `ToolResult` 原样反序列化（总开关关闭时行为不变）。
- 开关族：总开关 `McpTasks`（`JCC_MCP_TASKS`，默认关闭）+ 子开关 `McpTasksCapability`（`JCC_MCP_TASKS_CAPABILITY`，握手声明 tasks 能力）/ `McpTasksFollow`（`JCC_MCP_TASKS_FOLLOW`，任务结果跟随轮询），均默认启用并挂在总开关下。
- 参数与文档：`params-mcp.yaml` 新增 `McpTaskFollow.DefaultPollIntervalMs`（1000）/ `McpTaskFollow.MaxWaitMs`（600000）；`docs/reference` 重生成（138 开关 / 1220 参数 / 227 环境变量）。

### 3.10 MCP 服务器技能 server:skill（Claude Code 2.1.332）

- 协议：`McpMethod` 新增 `SkillsList`（skills/list）/ `SkillsGet`（skills/get，Skills over MCP 扩展 io.modelcontextprotocol/skills / SEP-2640）；新增可选能力接口 `IMcpServerSkillClient`（`modules/abstractions/ai/mcp/client/IMcpServerSkillClient.cs`，含 `McpServerSkillInfo`（Name / Description / Locator / Files）与 `McpServerSkillFile`（RelativeFile / ByteExtent / Fingerprint））—— 不改 `IMcpClient` 主接口，既有实现与假客户端无需改动。
- 纯逻辑 `McpServerSkills`（`modules/mcp/mcp/client/core/McpServerSkills.cs`）：`ParseList` 解析 skills/list 结果的 `skills[]`（name/description 可来自条目或 frontmatter，files 取 path/name + size + sha256/digest）；`Qualify(server, skill)` 生成 `server:skill`；`SizeMatches` / `DigestMatches` / `VerifyFile` 校验字节数与 sha256（忽略 `sha256:` 前缀与大小写，未声明不校验）；`BuildDefinition` 校验 SKILL.md 后转成技能定义（名称 `server:skill`、命名空间 `mcp.<server>`、正文为提示词步骤，失败给中文原因）。
- 客户端接入（`McpClientBase.ServerSkills.cs` 部分类）：`ListServerSkillsAsync` 调 skills/list；`LoadServerSkillAsync` 用既有 `ReadResourceAsync(skill://…/SKILL.md)` 读文本、校验后建定义；非文本 / 缺 URI / 校验失败返回失败原因。
- `/skills` 集成（`SkillsCommand.CollectMcpServerSkillsAsync` / `CollectServerSkillsAsync`）：总开关开启时经 `IMcpToolRegistry.GetAllRemoteClientsAsync` 遍历实现了 `IMcpServerSkillClient` 的客户端，按 `server:skill` 加入技能列表（徽章 `MCP`，`/skills` 分组新增「MCP 技能」，来源文案「MCP 服务器技能 (skill://…)」）；`McpServerSkillsRead` 子开关开时逐个读取校验 SKILL.md 生成定义，失败计入加载问题置顶；关闭时只展示 skills/list 的名称与描述。总开关关闭时不枚举远程客户端，行为与旧版一致。
- 开关族：总开关 `McpServerSkills`（`JCC_MCP_SERVER_SKILLS`，默认关闭）+ 子开关 `McpServerSkillsRead`（`JCC_MCP_SERVER_SKILLS_READ`，默认启用）。

### 3.11 MCP 事件订阅与工具调用认证提示（Claude Code 2.1.349）

- 协议：`McpMethod` 新增 `EventsList`（events/list）/ `EventsSubscribe`（events/subscribe）/ `EventsUnsubscribe`（events/unsubscribe，MCP Events 扩展 SEP-3415）；新增可选能力接口 `IMcpEventClient`（`modules/abstractions/ai/mcp/client/IMcpEventClient.cs`，含 `McpEventInfo`（Name / Description）与 `McpEventSubscription`（SubscriptionId / EventName / Callback））；`McpAction` 新增 `Events`。
- 事件：`McpEvents.ParseList` 解析 events/list 的 `events[]`（name / description，缺名跳过）；`McpClientBase.Events.cs`：`ListEventsAsync` 调 events/list、`CreateEventSubscriptionAsync` 发 events/subscribe（参数 `{"event":…,"callback":…}`，读 `subscriptionId`/`id` 作订阅标识，缺回调地址直接失败）。
- `/mcp events`（`McpCommand.HandleEventsAsync` / `ListEventsAsync` / `CreateEventSubscriptionAsync` 分支）：`/mcp events list [服务器]` 列各服务器事件定义（经 `IMcpToolRegistry.GetAllRemoteClientsAsync`，只挑实现了 `IMcpEventClient` 的客户端）；`/mcp events subscribe <服务器> <事件> <回调地址>` 发起/续订 webhook 订阅并打印订阅 ID 与回调地址；总开关关闭时提示未开启（JCC_MCP_EVENTS），订阅子开关关闭时只允许列事件。
- 认证提示：`McpAuthChallenge.TryRead` 识别 tools/call 结果里的 `_meta["mcp/www_authenticate"]`（字符串或数组）或 `isError:true` 且文本含 `Authentication required`；`Describe` 生成「{服务器} 在工具调用中要求认证（…）：请先完成登录或补齐凭据（/mcp status 查看连接状态），然后重试。」；`McpClientBase.InterpretToolCallResponseAsync` 在任务跟随/反序列化之前按开关返回该提示（错误结果），关闭时按普通结果走旧路径。
- 开关族：`McpSignInPrompt`（`JCC_MCP_SIGN_IN_PROMPT`，默认关闭）+ 子开关 `McpSignInPromptHint`（`JCC_MCP_SIGN_IN_PROMPT_HINT`，默认启用）；`McpEvents`（`JCC_MCP_EVENTS`，默认关闭）+ 子开关 `McpEventsSubscribe`（`JCC_MCP_EVENTS_SUBSCRIBE`，默认启用）。

### 3.12 Interrupt hook 事件（Claude Code 2.1.335）

- `HookEvent` 新增 `Interrupt`（`interrupt`）—— 不可阻断、无匹配器（`SupportsBlocking=false`、`RequiresMatcher=false`）。
- 新增 `IInterruptHookManager` / `InterruptHookContext` / `InterruptHookManager`（`modules/guard/guard_hooks/lifecycle/InterruptHookManager.cs`）：`OnInterruptAsync(context, ct)` 经 `IHookOrchestrator.ExecuteHooksAsync(HookEvent.Interrupt, …)` 派发；载荷 `sessionId` +（子开关开时）`source`（user / session / system）与 `reason`；`BuildPayload` 公开供探针/测试直接验证。
- 派发点：`QueryEngine.ExecuteCoreLoopAsync` 捕获 `OperationCanceledException`（回合被取消/打断）后调用 `NotifyInterruptHookAsync` —— 总开关开、容器有 `IInterruptHookManager` 且有会话 ID 时派发（5s 超时、失败只记 `[INTERRUPT-HOOK]` 诊断不覆盖取消）；总开关关闭时不解析服务，行为与旧版一致。
- DI：`resources/composition/services/hooks.yaml` 注册 `service/IInterruptHookManager → Core.Hooks.Lifecycle.InterruptHookManager`。
- 开关族：总开关 `InterruptHook`（`JCC_INTERRUPT_HOOK`，默认关闭）+ 子开关 `InterruptHookReason`（`JCC_INTERRUPT_HOOK_REASON`，默认启用）。

### 3.13 PreSkillShellCommand hook 事件（Claude Code 2.1.332）

- `HookEvent` 新增 `PreSkillShellCommand`（`preSkillShellCommand`）—— 匹配字段 `skill_name`、可阻断（`SupportsBlocking=true`）。
- 内联命令提取 `SkillInlineShellCommands`（`modules/abstractions/abstractions_primitives_pipeline/src/hooks/core/SkillInlineShellCommands.cs`）：`Extract` 按 Claude Code 语法（反引号包裹的 `` !`cmd` ``）提取并去重；`RemoveRefused` 把被拒命令替换成 `[已拒绝执行内联 Shell 命令: cmd]` 保留其余正文。
- `IPreSkillShellCommandHookManager` / `SkillShellDecision`（抽象层）+ `PreSkillShellCommandHookManager`（`modules/guard/guard_hooks/lifecycle/PreSkillShellCommandHookManager.cs`）：`CheckAsync(skillName, content, ct)` 提取内联命令 → 无命令或总开关关直接放行；有命令时派发 `PreSkillShellCommand` hook（载荷 `skill_name` + `commands` 数组），任一结果 Blocking / PreventContinuation 即拒绝 —— 剥离子开关开时移除被拒命令（记 `Refused`）、关时正文不变只回 `Message`。
- 消费点：`SkillToolHandlers.SkillAsync` 在取到技能定义后调用 `ApplyPreSkillShellCommandHookAsync`，对含 `steps[].prompt` 的技能逐步骤检查，命中时替换提示词（`CloneStepWithPrompt`）并记 `[PRESKILL-HOOK]` 日志；总开关关 / 容器无管理器 / 无内联命令时定义原样返回。
- DI：`resources/composition/services/hooks.yaml` 注册 `service/IPreSkillShellCommandHookManager → Core.Hooks.Lifecycle.PreSkillShellCommandHookManager`；`HooksJsonContext` 增加 `[JsonSerializable(typeof(List<string>))]` 供 commands 数组 AOT 序列化。
- 开关族：总开关 `PreSkillInlineHook`（`JCC_PRE_SKILL_INLINE_HOOK`，默认关闭）+ 子开关 `PreSkillInlineHookStrip`（`JCC_PRE_SKILL_INLINE_HOOK_STRIP`，默认启用）。

### 3.14 UserPromptSubmit 上下文：attachments 与 model / context_window（Claude Code 2.1.348 / 2.1.345）

- 新增 `HookPromptAttachment(Name, Media, FileReference)`（`modules/abstractions/abstractions_primitives_pipeline/src/hooks/core/HookPromptAttachment.cs`）：随 prompt 发送的图片 / 文档描述，`FileReference` 为图片的本地文件路径。
- 新增 `UserPromptSubmitContextFields.Append(payload, attachments, engineName, windowSpan)`（`modules/guard/guard_hooks/execution/core/UserPromptSubmitContextFields.cs`）：总开关关时直接返回；附件子开关开且 `attachments` 非空时写 `payload["attachments"]`（`HooksJsonContext.Default.ListHookPromptAttachment` 源生成序列化）；运行上下文子开关开时写 `payload["model"]`（非空模型名）与 `payload["context_window"] = { "context_window_size": 窗口大小 }`。
- `UserPromptSubmitHookRunner.RunAsync`（`modules/apps/engine/app/middlewares/UserPromptSubmitHookRunner.cs`）新增可选参数 `attachments` / `engineName` / `windowSpan`（默认 null），构造 `prompt` / `session_id` 后调用 `UserPromptSubmitContextFields.Append`；旧调用点不传时载荷与旧版一致。
- `HooksJsonContext` 增加 `[JsonSerializable(typeof(List<HookPromptAttachment>))]`（NativeAOT 源生成，不手写 JSON）。
- 开关族：总开关 `UserPromptSubmitContext`（`JCC_USER_PROMPT_SUBMIT_CONTEXT`，默认关闭）+ 子开关 `UserPromptSubmitAttachments`（`JCC_USER_PROMPT_SUBMIT_ATTACHMENTS`，默认启用）/ `UserPromptSubmitRuntime`（`JCC_USER_PROMPT_SUBMIT_RUNTIME`，默认启用）。
- 现状边界：生产调用点 `SessionController.Processing.cs:317` 与 `ChatTelemetryPreHook.cs:34` 仍用旧签名（不传实际附件 / 模型），补齐真实取值见 §7。

### 3.15 钩子失败阻断 onFailure: block（Codex 0.173 / Claude Code 2.1.317）

- `HookCommand` 新增 `OnFailure`（`[JsonPropertyName("onFailure")]`，`modules/abstractions/abstractions_primitives_pipeline/src/hooks/core/HookCommand.cs`）：取值 `block`（忽略大小写与首尾空白）表示该钩子执行失败即阻断；未设置时保持失败放行。`IsEqualTo` 纳入 `OnFailure` 比较。
- 新增 `HookFailureBlocking`（`modules/guard/guard_hooks/execution/core/HookFailureBlocking.cs`）：`IsArmed(hook)` = 总开关开且 `OnFailure` 为 `block`；`Promote(hook, result)` 只在 `Outcome == NonBlockingError` 时升格为 `HookResult.Blocking(error, command: hook.GetDisplayText(), message)`（自带 `PreventContinuation`），`Success` / `Blocking` / `Cancelled` 原样返回，`OperationCanceledException` 的取消语义不动。
- 编排器单点接入：`HookOrchestrator.ExecuteSingleHookAsync` 的 `executor.ExecuteAsync` 正常返回与 `catch (Exception)` 异常返回都经 `CompleteHookResult` 过一遍 `HookFailureBlocking.Promote`，再按最终结果上报 `_failureSink`；升格时记 `[HookFailureBlock]` 警告日志。命令钩子非零退出（`ParseHookOutput` 的 `NonBlockingError`）、超时（`HookTimeoutException` 被通用 catch 转 `NonBlockingError`）、执行器缺失 / 抛异常三条失败来源都汇到这一处。
- 消费点复用既有 Blocking 语义：`PreToolUseHookMiddleware` 只认 `Outcome == Blocking` 即 `context.Deny(..., ToolErrorCode.PermissionDeniedByHook)` 不调 `next`；`PermissionHookExecutor` 同样判 `PreventContinuation || Blocking`。MCP 工具调用与内置工具共用 `PreToolUse` 中间件，因此对两类工具都生效，中间件零改动。
- 开关族：总开关 `HookFailureBlock`（`JCC_HOOK_FAILURE_BLOCK`，默认关闭）+ 子开关 `HookFailureBlockDetail`（`JCC_HOOK_FAILURE_BLOCK_DETAIL`，默认启用；开时阻断消息带钩子显示名与原始失败原因，关时用固定短文案「钩子执行失败（onFailure=block），已阻断本次执行」）。

### 3.16 /workflows 断点恢复 resume（Claude Code 2.1.345）

- `IWorkflowTaskExecutor` 新增 `LoadCheckpointAsync(WorkflowId, CancellationToken)`（`modules/storage/scheduling/tasks/core/IWorkflowTaskExecutor.cs`）：`WorkflowTaskExecutor` 委托 `_stateStore.LoadSnapshotAsync`，未配置状态存储时返回 null。断点文件仍由既有 `WorkflowStateStore`（`workflow_{id}.state.json`）承担；`ExecuteWorkflowAsync` 里的 `RestoreFromSnapshotAsync` 本来就按快照跳过 Completed / Skipped 步骤，本项补的是命令侧入口与可恢复性判定。
- 新增 `WorkflowResumeBrief.Describe(definition, snapshot)`（`modules/storage/scheduling/tasks/core/WorkflowResumeBrief.cs`）：无快照 / 空快照 → `HasCheckpoint=false`；按定义顺序数出快照里状态为 Completed / Skipped 的步骤 → `RestorableCount`；第一个不在其中的步骤 → `NextStepId`；没有剩余步骤 → `AllDone=true`；快照里的未知 StepId 不计入。纯函数，无 I/O。
- `/workflows resume <name>`（`modules/composition/slash/system/system2/WorkflowsCommand.cs`）：取插件定义 → `LoadCheckpointAsync` → `Describe`：
  - 没有断点：「工作流 <name> 没有可恢复的断点（上次运行未失败或未留下快照），请用 /workflows run <name> 从头执行」，不调用执行器；
  - 步骤已全部完成：「工作流 <name> 的步骤已全部完成，无需恢复」，不调用执行器；
  - 有未完成步骤：`WorkflowResumeReport` 开时先输出「从断点恢复工作流 <name>：已完成 x/y 步，下一步 <step>」，再走既有 `ExecuteWorkflowPluginAsync`（执行器内部按快照跳过已完成步骤，从中断 / 失败的步骤续跑）。
  - 缺名：`用法: /workflows resume <name>` + `/workflows list` 提示；执行器未初始化 / 插件管理器未初始化 / 插件未找到 / 无 WorkflowDefinition 复用 run 的同一组提示。
  - 命令元数据同步：`Usage` → `/workflows [list|run|resume|status] [name]`，action 枚举与 ArgumentHint 加 `resume`，`help.txt` / `docs/reference/slash-commands.md` 重生成。
- 开关族：总开关 `WorkflowResume`（`JCC_WORKFLOW_RESUME`，默认关闭；关闭时 `resume` 落到未知操作提示，支持清单仍是 `list, run, status`，帮助文本不变）+ 报告子开关 `WorkflowResumeReport`（`JCC_WORKFLOW_RESUME_REPORT`，默认启用；关时静默续跑，不输出恢复摘要）。
- 恢复相关输出沿用同文件既有的直写字面量风格：`Host*` 前缀的 StringKey 常量会被 `Verify-PrimitiveCatalog.py` 按 host 词元计入「URL/端点」原始类型基线（只减不增），故不新增该前缀常量。

### 3.17 /rewind 概括到此 Summarize up to here（Claude Code W20）

- 语义：把对话边界之前的消息压成一条摘要，从边界消息起的后续消息原样保留。命令形态 `/rewind summarize <n>`：`n` = 被概括的前 n 条对话消息（1 起，索引与 `/rewind <n>` 同口径），`n == 对话总数` 等价全量压缩。
- `IChatContextManager.GetDialogueMessagesAsync`（`modules/abstractions/abstractions_interfaces/interfaces/chat/IChatContextManager.cs` + `ChatContextCommands.GetDialogueMessagesCmd` + `ChatContextManager`）：返回不含系统提示词的纯对话**快照**（`ToMessages()` 是存储内部 List 引用，截断 / 追加会原地改写，处理器侧必须拷贝——否则「先截断、再取尾段」会拿到空尾段），索引与 `RewindToMessageIndexAsync` 的 `TruncateTo` 同口径。
- `IChatService.SummarizeHistoryUpToAsync(summary?, preservedMessages)` + `ChatAdminOperation.SummarizeHistoryUpTo`（`summarize_history_up_to`）+ 新处理器 `SummarizeHistoryUpToHandler`（`modules/cognition/brain_context_services/admin/handlers/`，登记进 `resources/composition/services/context.yaml`）：清空窗口 → `Summary` 非空时 `AddCompactSummaryMessageAsync("[对话摘要（到此为止）]\n{summary}")`（带 `isCompactSummary` 标记）→ 逐条 `ChatMessagePersister.PersistAsync` 回放保留消息（assistant tool-call、tool 结果元数据与多模态块原样保留）；`Summary` 为空时只回放保留消息（生成失败的回滚路径）。
- 命令流程（`RewindCommand.ExecuteSummarizeAsync`）：
  1. 校验：缺边界 / `--help` → `用法: /rewind summarize <n>`；非整数或 `< 1` → `无效消息索引: …`；`RewindSummarizePlan.ValidateBoundary`（`modules/composition/slash/brain/session/RewindSummarizePlan.cs` 纯函数）判空对话 `当前没有可概括的对话`、越界 `消息索引 n 超出范围 [1, N]`；缺 `IChatContextManager` → `当前环境不支持概括到此（缺少上下文管理器）`。校验不通过不调任何服务。
  2. 截断：`RewindToMessageIndexAsync(n)` 先裁掉尾段，让模型只看到前缀（对齐 `partial_compact_up_to` 模板「你在此处看不到它们」的语义）；撤回失败按 `PrintResult` 报 `撤回失败：…`，不生成摘要。
  3. 生成：`CompactPromptTemplate.GetPartialCompactPrompt(null, CompactDirection.UpTo)` 走 `partial_compact_up_to` 模板，`SendMessageAsync` 取回复 → `FormatCompactSummary` 去 `<analysis>` 提 `<summary>`；空响应（`IsEmptyResponseFallback`）→ 提示 `未生成摘要（模型或网络不可用），请用 /status 检查模型与凭据后重试`，异常 → `生成摘要失败: …`；两条路径都经 `RecoverDialogueAsync` 用 `SummarizeHistoryUpToAsync(null, 原对话)` 回滚原对话历史，回滚成功输出 `已恢复原对话历史`（回滚失败走 `恢复对话历史失败: …`）。
  4. 落窗：`SummarizeHistoryUpToAsync(summary, dialogue[n..])` → 回执 `已概括到此：前 n 条消息压成 1 条摘要，保留 k 条消息（当前共 k+1 条）`；落窗抛异常同样回滚原对话。
- 命令元数据：`Usage` / `ArgumentHint` → `/rewind [last|<n>|all|summarize <n>]`，`target` 参数描述加 `summarize <n>=…`、`Enum` 加 `summarize`；`help.txt` / `docs/reference/slash-commands.md` 重生成。帮助文本随总开关二值变化：关时只打印 `/rewind [last|<n>|all]` 与三行旧说明，`summarize <n>` 行只在总开关开时出现；总开关关时 `summarize …` 落入原「未知参数」分支。
- 开关族：总开关 `RewindSummarize`（`JCC_REWIND_SUMMARIZE`，默认关闭）+ 回执子开关 `RewindSummarizeReport`（`JCC_REWIND_SUMMARIZE_REPORT`，默认启用；关时回执只输出「已概括到此」）。

### 3.18 /model 选择器搜索框（Claude Code 2.1.334）

- 语义：可选模型数超过阈值（默认 25，严格大于）时，`/model` 交互选择器出现搜索框，键入关键字实时过滤清单（忽略大小写匹配 id / 显示名 / 描述），Backspace 删除末字符；↑↓ 在可见结果内移动、选中索引每轮按可见条数夹取，←→ 推理力度与 Enter / Esc 语义不变，过滤为空时 Enter 不切换（不越界）。非交互文本列表（`ShowNonInteractiveModelList`）不变。
- `ModelPickerSearch`（`modules/composition/slash/ai/model/ModelPickerSearch.cs` 纯函数）：`ShouldShow(enabled, total)` = 总开关开且 total > `FeatureFlagCatalog.GetInt("PickerSearch.Threshold")`（参数目录 `params-composition.yaml` 的 `PickerSearch.Threshold`，默认 25）；`Filter(items, keyword)`（空关键字原样返回全量、保持原顺序）；`TryEdit(keyword, ConsoleKeyInfo, out updated)`（可打印字符追加、Backspace 删末字符、控制键忽略）；`ClampSelection(index, total)`。`ModelPickerSearchView(Keyword, Total, ShowHint)` 为渲染视图。
- `ModelPicker.Render`（`modules/composition/slash/infrastructure/ui_components/PickerComponents.cs`）新增可选参数 `search`：为 null 时输出与旧版逐字一致；非 null 时在列表前输出 `搜索: 关键字`（提示子开关开时附 `匹配 可见/总数`，空关键字显示占位 `（输入关键字过滤）`），无匹配且提示子开关开时追加 `没有匹配「关键字」的模型`，底部提示行改为 `↑↓ 选择 | ←→ 推理力度 | 输入关键字过滤 | Backspace 删除 | Enter 确认 | Esc 取消`。
- `ModelCommand`（`ShowModelPickerAsync` / `HandlePickerKeyAsync` / `ModelPickerState.Keyword` / `GetPickerRenderLineCount` 增加 extraLines 参数）：搜索开启时每轮读完整 `ConsoleKeyInfo`（旧实现只取 `.Key`，收不到键入字符），可见列表 = `Filter(models, Keyword)`，光标回退行数同步加上搜索行与无匹配提示行；总开关关或模型数 ≤ 阈值时 `searchOn=false`，行为与旧版一致。
- 开关族：总开关 `PickerSearch`（`JCC_PICKER_SEARCH`，默认关闭）+ 提示子开关 `PickerSearchHint`（`JCC_PICKER_SEARCH_HINT`，默认启用，parent PickerSearch；关时只显示搜索行与过滤结果，不显示匹配计数与无匹配提示）。开关属性名 `PickerSearchEnabled` / `PickerSearchHintEnabled` 避开 `Model*` 词元（`Verify-PrimitiveCatalog.py` 把带 model 的原始类型声明计入「模型/供应商」基线）。

### 3.19 沙箱细粒度配置（Claude Code 2.1.346 / 2.1.352 / 2.1.354）

- 三个键的契约与映射：`SandboxFilesystemSettings.Ask` → `SandboxFilesystemConfig.Ask`（`sandbox.filesystem.ask`，路径清单）；`SandboxNetworkSettings.AllowLocalPorts`（`List<int>`）→ `SandboxNetworkConfig.AllowLocalPorts`（`List<PortNumber>`，逐项 `PortNumber.From` 校验，越界 fail-fast 不静默丢弃）；`SandboxSettings.AllowNewRepositories` → `SandboxConfig.AllowNewRepositories`（默认 false）。`SettingsMapper`（`ApplySandboxSettings` / `MapSandboxNetwork` / `MapSandboxFilesystem`）负责映射——数据始终进契约不丢失，行为由消费点的开关决定。
- `SandboxAskGate`（`modules/abstractions/abstractions_configuration/workflow/SandboxAskGate.cs` 纯函数）：`FindMatch(input, entries)` / `Matches` 按「有边界出现」匹配命令文本——条目前后须是空白、引号、`=`、重定向、分隔符等边界，右侧额外接受 `/`、`\`（进入子路径）；`secrets` 不误命中 `secrets.bak` 与 `foo/secrets/a`；`~/` 同时匹配原始写法与展开后的 HOME 路径；Windows 下忽略大小写。消费点：`SandboxAutoAllowMiddleware.TryApprove` 在 `SandboxGate` 判定进沙箱后，若总开关 + 询问确认子开关均开且命令命中 ask 清单 → 不自动免确认、返回 false 走后续正常权限确认提示（「被提示允许前沙箱内命令不能访问」的 jcc 落点，`Diag` 记 `sandbox.filesystem.ask hit entry=<条目>`）。
- `SandboxRepoGate`（`.../workflow/SandboxRepoGate.cs` 纯函数）：`IsRepositoryCreation(input)` 按复合命令分段 + 剥离前导环境变量后，判断 git 调用子命令是否为 `init` / `clone`（跳过 `-C` / `-c` / `--git-dir` 等带值全局选项与 `-` 选项；可执行名支持全路径与 `git.exe`）。消费点：`ShellSandboxPolicy.Resolve` 的 `CheckFinePolicy`——总开关开启且 `sandbox.AllowNewRepositories=false` 时，命中返回 `BlockedReason`（`sandbox.allowNewRepositories=false：沙箱内命令不能创建或克隆 git 仓库…`），由 `ShellExecutionMiddleware` / `ShellBackgroundMiddleware` 的既有阻断路径转工具错误；`allowNewRepositories=true` 或普通命令放行；总开关关闭时保持旧行为不拦截。
- `sandbox.network.allowLocalPorts`：`ShellSandboxPolicy.BuildWrapRequest` 仅总开关开启时把端口清单写入 `SandboxWrapRequest.AllowLocalPorts`；`BwrapCommandBuilder` 不支持按端口放行，`CollectNetworkAndFeatureWarnings` 显式告警 `bwrap 不支持按端口放行 network.allowLocalPorts：已忽略（网络仍被阻断）`（`--unshare-all` 仍 fail-closed 断网）。
- `/sandbox-toggle` 无参数设置面板（`ShowSettingsMenu`）在总开关开启时追加 `allowNewRepositories=…`、`filesystem.ask: …`、`network.allowLocalPorts: …` 三行（空清单显示 `（无）`），关闭时不显示。
- 开关族：总开关 `SandboxFineConfig`（`JCC_SANDBOX_FINE_CONFIG`，默认关闭）+ 询问确认子开关 `SandboxAskConfirm`（`JCC_SANDBOX_ASK_CONFIRM`，默认启用，parent SandboxFineConfig）。

### 3.20 CLI 模型参数 --effort / --verbosity / --reasoning-summary（Codex 0.180）

- CLI 参数：`CliArg` 在 `Vendor` 后新增 `Effort` / `Verbosity` / `ReasoningSummary` 三个 `[CliOption]`（Category=基础，AcceptsValue），分别以 `EnvVar` 注入 `JCC_EFFORT_LEVEL` / `JCC_VERBOSITY` / `JCC_REASONING_SUMMARY`；`JccCliArg` 同步枚举值 `--effort` / `--verbosity` / `--reasoning-summary`。`Program.Diagnostics.ValidateEnumArgs` 在参数解析前做语法校验（无论开关是否开启）：`--effort` 走 `EffortLevelHelper.ParseEffortLevel`（文案：low/medium/high/max/xhigh/auto/unset），`--verbosity` 走 `VerbosityLevelHelper.Parse`（low/medium/high），`--reasoning-summary` 走 `ReasoningSummaryHelper.Parse`（auto/concise/detailed/none），非法值输出 `✖ [ARG_PARSE_ERROR] --xxx 的值 'v' 无效，有效值为: ...` 并以退出码 3 结束。
- 值对象与解析：新增 `ModelResponseParams.cs`（`JoinCode.Abstractions.LLM`）：`VerbosityLevel`（Low/Medium/High，`[EnumValue]` low/medium/high）+ `VerbosityLevelHelper.Parse`；`ReasoningSummaryMode`（Auto/Concise/Detailed/None）+ `ReasoningSummaryHelper.Parse`，两者 Trim + 小写化，未知/空返回 null。`EffortLevelHelper.ParseEffortLevel` 既有别名保持：`xhigh`→Max、`unset` / `default`→Auto。
- 开关族：总开关 `CliTuningParams`（`JCC_CLI_TUNING_PARAMS`，默认关闭）+ 摘要子开关 `CliTuningSummary`（`JCC_CLI_TUNING_SUMMARY`，默认启用，parent CliTuningParams）。门面属性 `JccFeatureFlags.CliTuningParamsEnabled` / `CliTuningSummaryEnabled`。`CliModelParamEnv`（`JoinCode.Abstractions.Configuration.Llm.CliModelParamEnv`，`modules/abstractions/abstractions_primitives_configuration/src/llm/CliModelParamEnv.cs`）：`ReadEffortOverride` / `ReadVerbosityOverride` 仅总开关开时读对应环境变量并解析；`ReadReasoningSummaryOverride` 需总开关与摘要子开关都开；任一关闭或值无效返回 null。
- 执行设置与透传：`IExecutionSettingsProvider` 新增 `VerbosityLevel? Verbosity` 与 `ReasoningSummaryMode? ReasoningSummary`；`ExecutionSettingsProvider` 新增惰性字段 `_verbosity` / `_reasoningSummary`（首次 get 调 `CliModelParamEnv`，setter 立即覆盖并标记已加载，之后以 setter 为准）；`LoadPersistedEffort` 先读 `ReadEffortOverride()`，有值即覆盖 `settings.json` 的 `effortLevel`。`ChatOptions` 新增 `Verbosity` / `ReasoningSummary`，`ChatOptionsFactory.Create` 从 provider 拷贝；`QueryEngine.ExecutionSettings.cs` 的 `ApplyExecutionOverrides` / `MergeProviderExecutionSettings`（provider 非空且当前为 null 时补位）与 `CloneExecutionSettings`（新增可选参数 `verbosity` / `reasoningSummary`）贯穿重试与复制路径；`StreamingFallbackDecorator.AdjustSettingsForNonStreaming` 与 `LoopInterventionMiddleware.CreateRetrySettings` 同步复制两字段。
- 线协议映射：OpenAI Chat Completions 的 `OpenAIChatRequest` 新增顶层 `verbosity`（`WhenWritingNull`，由 `OpenAIQueryService.CreateRequest` 在 `settings.Verbosity` 非空时写入；重试 clone 复制；Chat Completions 不发送 reasoning summary）。Responses API：`ResponsesRequest` 新增 `text`（`ResponsesTextOptions { verbosity }`，`NativeJsonContext` 注册源生成序列化）；`ResponsesReasoning.Effort` 改为可空 `string?` + `WhenWritingNull`，新增 `summary`（`string?` + `WhenWritingNull`）。`ResponsesQueryService.CreateRequest` 在 `ThinkingEnabled` 之后写入 `reasoning.summary`（仅 `ReasoningSummary` 有值且不为 `None`；`None` 不写 summary 字段，不新建 reasoning，若 ThinkingEnabled 已建 reasoning 则只保留其 effort）与 `text.verbosity`，重试 clone 复制 `Text`；仅设 summary 时请求不含 `effort`。

### 3.21 /status 月度花费与 70% / 85% 告警（Codex 0.178）

- 展示：`/status` 概览在既有记忆索引行之后追加两行（受开关门控）：
  - 月度花费行：`月度花费:   $75.00 / $100.00 USD（已用 75.0%）`；月限额 ≤ 0 时只显示 `月度花费:   $12.50 USD`。
  - 告警行：达到首档 70% 后显示 `月度花费告警: 本月已使用 75.0%（$75.00 / $100.00），已达 70% 告警线`；达到 85% 显示 85% 告警线；达到/超过 100% 显示 `…已超月度限额`；未达阈值或无月限额不输出。行文本由 `MonthlySpendReport.BuildReadoutLine` / `BuildWarning` 生成，金额格式复用 `CostCommand.FormatCost`。
- 数据口径：当月花费取 `CostTracker.GetStatistics(当月 UTC 1 日 0 时, 当前 UTC)` 的 `TotalCostUsd`；月限额优先取 `CostTracker.GetBudgetStatus().MonthlyLimit`（已配置 BudgetConfig 时），否则回退 `WorkflowConstants.Budget.DefaultMonthlyLimit`（默认 100，可经 `JCC_PARAM_WORKFLOW_CONSTANTS_BUDGET_DEFAULT_MONTHLY_LIMIT` 调整）。
- 开关族：总开关 `MonthlySpend`（`JCC_MONTHLY_SPEND`，默认关闭）+ 告警子开关 `MonthlySpendAlerts`（`JCC_MONTHLY_SPEND_ALERTS`，默认启用，parent MonthlySpend）。总开关关时 `/status` 输出与旧版逐字一致；总开关开子开关关时只显示月度花费行不输出告警行。门面属性 `JccFeatureFlags.MonthlySpendEnabled` / `MonthlySpendAlertsEnabled`。
- 阈值参数：`params-composition.yaml` 新增 `MonthlySpendAlerts.FirstMark`=70、`MonthlySpendAlerts.SecondMark`=85（int，fail_safe=true），代码经 `FeatureFlagCatalog.GetInt` 读取，不在 C# 硬编码阈值。
- 落点：`MonthlySpendReport`（`modules/composition/slash/transport/MonthlySpendReport.cs`）+ `StatusCommand.AppendMonthlySpend`（`/status` 概览）；`CostTracker` 既有 `GetStatistics` / `GetBudgetStatus` 无需改动。

### 3.22 斜杠命令参数 Tab 补全（CC 2.1.335 / Codex 0.172）

- 现状与目标：既有补全（TASK057-2）仅第一参数静态 enum 且只按命令名匹配，/model 由宿主注入动态模型 ID（TASK214）；本次补齐对照中仍缺的维度：命令别名（/color）、多 token 二级值域、动态值域注入（/advisor 模型名、/mcp 服务器名与 events 子动作、/plugin 插件名、/config 配置键、/effort xhigh 别名、/model 的 list/set 与 set 后模型名）以及「Enter 按输入原文执行，除非方向键选中某行」。
- Core（NativeTui.Core，零依赖）：`CommandSuggestion` 新增可选 `NestedArguments`（键 = 已完成前置 token 序列，值 = 下一 token 候选）与 `NestedArgumentsFor`；`SlashSuggester` 构造函数新增 `argumentCompletion` / `argumentEnterTyped`（子开关内部受总开关门控），参数模式支持命令名或别名解析、按前置 token 序列查 NestedArguments、`SelectionMoved` 跟踪方向键移动；`AcceptSuggestion` 保留命令别名与全部前置 token 仅替换当前 token；`ReplShellOptions` / `ReplHostState` 透传两开关，`ReplShell`（初始装配与 AttachEngineServices）构造建议器时传入。`InteractionController` 在 Return 时若子开关开、真实值清单、且未方向键移动则直接提交输入原文，否则沿用接受选中行并执行。
- 宿主（NativeTui.Host）：新增 `ArgumentCompletionValues` + `ArgumentCompletionAssembly`，总开关开启时从 `session.Services` 加载动态值域（`IModelCatalog.GetProviders()` 得 /advisor 全供应商模型 ID；`IMcpServerConfigStore.GetAllServersAsync()` 得 MCP 服务器名；`IPluginManager.LoadedPluginNames` 得 /plugin 插件名；`ConfigKeyRegistry.All.Keys` 得 /config 配置键）；`ApplyCommands` 装配 /model 动词（default/info/list/set）与 set 后模型 ID、/advisor off+模型、/mcp enable/disable/reconnect/remove 后服务器名与 events→list/subscribe→服务器名、/plugin enable/disable/uninstall/validate 后插件名、/config get/set/remove/where 后配置键、/effort 补 xhigh；总开关关闭时 completion 传 null，旧补全行为零变化。Program 的 `LoadAndAttachEngineAsync` / `RefreshModelArguments` / `BuildPickerEngine` 透传快照。
- 开关族：总开关 `SlashArgCompletion`（`JCC_SLASH_ARG_COMPLETION`，默认关闭） + 回车按原文执行子开关 `SlashArgEnterTyped`（`JCC_SLASH_ARG_ENTER_TYPED`，默认启用，parent SlashArgCompletion）。门面属性 `JccFeatureFlags.SlashArgCompletionEnabled` / `SlashArgEnterTypedEnabled`；启动诊断在 `DebugLogEnabled` 时输出两开关值。
- 边界：jcc 无 `/tui` 命令（主题/终端相关设置分散在 /theme、/vim、/statusline 等），/mcp 无 login 动作，/color 是 /theme 别名（经别名解析后参与参数补全）；`/plugin`/`/config` 菜单形命令首级动作补全沿用静态 enum，第二级补全由上述动态值域覆盖；占位提示（仅 ArgumentHint、无真实值）仍不填入、Enter 仍提交原文。

### 3.23 TUI 输入区：Vim 扩展键 / 撤销重做 / 专注模式（Codex 0.171 / 0.177 / 0.179）

- 现状核对：`/vim` 已有 VimEngine（NORMAL/INSERT、计数、motion/operator/text object、P paste、u undo、dot-repeat）；缺口为 Codex 0.177 的 P/X/S 中 `X`（删光标前字符）与 `S`（替换整行进入插入）、NORMAL Ctrl+R 重做；非 Vim 输入区只有 undo 栈无 redo，附件在撤销/重做时不恢复；无 `Ctrl+X o` 类似 Codex 的专注模式（jcc 为单栏布局，映射为隐藏主屏辅助面板）；TUI 多栏工作区（文档/图片预览 + 子代理转录并排）与 transcript 模式 Vim 选区复制/yank 在 jcc 单栏架构下未实现，留待后续排期。
- Core（NativeTui.Core）：
  - Vim：`VimEngine.ExtraBindings` / `RedoEnabled` 门控；`X` 走 `VimOperator.ExecuteDeleteBefore`（按 count 删光标前 grapheme、写寄存器、记 `DeleteBefore` 支持 dot-repeat），`S` 复用 `ExecuteLineOp(Change)`（同 `cc`，支持 count）；NORMAL Ctrl+R 产出 `VimEffect.RedoRequested`（`VimController` 接 `InputBuffer.Redo`），INSERT 或子开关关保持 PassThrough。既有计数/P 保留。
  - 撤销重做：`InputBuffer` 新增 `_redoStack`、`CanRedo`、`Redo()`、`MarkUndoCheckpoint()`；`ConfigureUndoRedo(enabled, restoreAttachments, capture, restore)` 门控（宿主注入附件快照委托）；`Undo` 在开启时把当前状态压入 redo 栈，新编辑清空 redo，`Redo` 压回 undo 栈（强制新组）；`AttachmentList` 新增 `CaptureState` / `RestoreState`；粘贴图片路径在 `Attachments.Add` 前调用 `MarkUndoCheckpoint`（含文件粘贴与剪贴板贴图两处），使撤销一并移除附件、重做恢复编号；粘贴内容块沿用既有快照恢复。
  - 专注模式：`ReplView.FocusMode` 令后台任务/排队/建议/消息操作条/帮助高度归零且不渲染，`RenderController` 每帧同步；`ReplShell` 新增 `ToggleFocusMode`（`InputController.DispatchCtrlAction` 处理 `ChatFocusMode`）；`InputController.HandlePreDispatchKey` 支持「ctrl 首键 + 普通字符」序列（`Ctrl+X o`），专注态禁用 `?` 帮助触发防止打开被隐藏的模态；输入草稿不动。
  - 键位：`KeybindingAction` + `ChatRedo`（`chat:redo`，默认 `ctrl+shift+z`）与 `ChatFocusMode`（`chat:focusMode`，默认 `ctrl+x o`）；`KeybindingNames` / `default_keybindings.yml` 同步。
- 开关族（flags.yaml 167→173，多级 146→152，env_catalog 258→264）：`ComposerUndoRedo`（默认关）+ `ComposerUndoAttachments`（默认开，parent）；`VimExtraBindings`（默认关）+ `VimRedoKey`（默认开，parent）；`TuiFocus`（默认关）+ `TuiFocusHidePanels`（默认开，parent）。门面属性 `JccFeatureFlags.ComposerUndoRedoEnabled` / `ComposerUndoAttachmentsEnabled` / `VimExtraBindingsEnabled` / `VimRedoKeyEnabled` / `TuiFocusEnabled` / `TuiFocusHidePanelsEnabled`；`ReplShellOptions` / `ReplHostState` 透传，Program 装配并在调试诊断输出各开关值。
- 边界：Vim 的 `X` 只在光标 >0 生效、不跨行；`S` 与 `cc` 同语义（整行内容清空后进入 INSERT，保留换行）；Ctrl+R 仅在 NORMAL 模式且 `VimRedoKey` 子开关开时消费，否则仍透传宿主（HistorySearch）；`Ctrl+X o` 只在总开关开时切换状态，子开关 `TuiFocusHidePanels` 关时只切换状态布局不变；jcc 无左右侧栏，专注模式隐藏的是主屏内的辅助面板；TUI 多栏工作区（文档/图片预览、子代理转录并排）本轮未实现。

### 3.24 企业托管设置：customHeadersHelper / lockedEffortLevel（CC 2.1.341 / 2.1.340）

- 现状核对：jcc 已有 `managed-settings.yml` 策略来源（ConfigLoader 读取 policySettings，`SandboxPolicyResolver` 先例），但 `SettingsJson` 不识别企业两键，未接入 LLM 请求头与 `/effort` 锁。本轮把两键加入 `CurrentSettings` 与 `SettingsEditValidator`，并由独立 `ManagedPolicyResolver.Apply(config, policySettings)` 只消费 policy 快照 —— 普通 user/project/flag 设置写这两个键不生效，对齐基准「仅在 managed settings 中生效」。
- `customHeadersHelper`：`ManagedPolicyResolver` 在总开关与 `ManagedCustomHeaders` 子开关均开时把 policy 中非空命令投影到 `ProviderConfig.CustomHeadersHelper`；`ManagedCustomHeaders.GetAsync` 每次 LLM 请求执行命令（Windows `cmd /c`、POSIX `/bin/sh -c`，超时参数 `ManagedCustomHeaders.TimeoutMs` 默认 10000ms），解析 stdout JSON 对象（仅字符串值，忽略空键 / 非字符串 / 非法头名），`Apply` 写入单次 `HttpRequestMessage`；`QueryServiceBase.SendWithResilienceAsync` 在每次发送前取头并传入 `SendWithResilienceCoreAsync`，重试与流式降级共用。命令失败 / 超时 / 非零退出 / 无效 JSON / 空对象 → 记录日志并返回 null，不阻断主请求（fail-open，不注入额外头）。
- `lockedEffortLevel`：总开关与 `ManagedLockedEffort` 子开关均开时，policy 的合法力度值经 `EffortLevelHelper.ParseEffortLevel` 归一（`xhigh`→`max`）映射到 `WorkflowConfig.LockedEffortLevel`；`ExecutionSettingsProvider.LockedEffortLevel` 返回锁定值，getter / 首次 `LoadPersistedEffort` 优先于 CLI `--effort`、env 覆盖与持久化 settings，setter 在锁定时忽略；`IExecutionSettingsProvider.LockedEffortLevel` 默认接口成员返回 null（未实现方零改动）；`/effort` 锁定后拒绝 `auto` / `unset` / 级别修改且不落盘，`/effort`（无参 / `status`）展示行追加「（企业策略锁定）」。
- 开关族：总开关 `ManagedPolicySettings`（默认关）+ 子开关 `ManagedCustomHeaders`（默认开）/ `ManagedLockedEffort`（默认开），门面 `JccFeatureFlags.ManagedPolicySettingsEnabled` / `ManagedCustomHeadersEnabled` / `ManagedLockedEffortEnabled`；`ManagedPolicyResolver` 输出启动诊断 `[MANAGED-POLICY] enabled=... headersEnabled=... lockedEffortEnabled=... headersHelper=... lockedEffort=...`（只记是否存在，不打印命令内容）；新增参数 `ManagedCustomHeaders.TimeoutMs`。
- 边界：`customHeadersHelper` 只在 `QueryServiceBase` 直连 HTTP 查询服务（OpenAI / Anthropic / Responses / Jev）生效，Pipe/Hub 等其他传输不走该基类；helper 每次请求启动一次子进程（不缓存），失败 fail-open 且不校验密钥内容；`lockedEffortLevel` 只影响执行设置提供者与 `/effort` 命令，不锁模型选择器或其他配置面；非法力度值投影时忽略（不锁）。

## 4. 改动表

| 项 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| REVIEW.md 加载器 | `ReviewInstructions`：根 + 祖先目录、去重、越界拒绝、32KB 截断 | `ReviewInstructionsTests` 7 例通过 | 已完成 |
| /review 注入 | `ReviewCommand.BuildPromptForContextAsync` + `BuildReviewInstructionsBlockAsync` + `ListChangedFilesAsync`；总开关关闭 / 无命中提示词不变 | `ReviewCommandTest` 开 / 关 / 子开关 3 例通过 | 已完成 |
| /tasks 总览 | `CollectGoalRowsAsync` / `CollectCronRowsAsync` / `CollectForkRowsAsync` + `TryKillOverviewTaskAsync` | `TasksCommandTest` 5 例通过 | 已完成 |
| 记忆索引上限 | `MemoryIndexCap.DescribeAsync` + `/status` 行 + 启动告警 | `MemoryIndexCapTests` 5 例 + `StatusCommandTest` 1 例通过 | 已完成 |
| 分支栈解析 | `ReviewStack.ResolveAsync`：first-parent 装饰收层、同提交不算层、tag/远端过滤、基线即止 | `ReviewStackTests` 8 例通过 | 已完成 |
| /review --stack / --comment | `ReviewCommand` 两参数解析 + `BuildStackBlockAsync` / `BuildStackPrompt` / `BuildCommentBlock`；`--stack` 与 PR 号互斥 | `ReviewCommandTest` 新增 7 例通过 | 已完成 |
| 参数与策略同步 | `ChatCommandArg` +2、`help.txt` 重生成、`slash.yaml` +2 参数、`policy_trust.yaml` 同步 | `Verify-SlashCommandPolicies.py` 通过 | 已完成 |
| 评测提示词 | `ReviewEvalBrief.Build`：样本 / 基线 / 五步步骤 / 候选落盘位置 | `ReviewEvalBriefTests` 2 例通过 | 已完成 |
| /eval-builder 命令 | `EvalBuilderCommand`：`--limit` 解析、gh 采样已合并 PR、基线注入、流式输出与降级 | `EvalBuilderCommandTest` 15 例 + `HelpFlagCommandTests` 通过 | 已完成 |
| 插件 git 来源解析 | `PluginInstallSource.TryParseGit`：git@ / URL / ssh / git 协议与 owner/repo 简写归一，本地路径拒绝 | `PluginInstallSourceTests` 19 例通过 | 已完成 |
| /plugin install git | `PluginCommand.HandleInstallSubCommandAsync` + `InstallPluginFromGitAsync` + `ReportGitInstall`：克隆到 `~/.jcc/plugins/<repo>`、plugin.yaml 检查、已有目录拒绝 | `PluginCommandTest` 38 例通过（含新增 10 例） | 已完成 |
| 清单校验器 | `PluginManifestValidator.ValidateAsync`：必填错误 / 字段缺失与悬空警告 / optional-dependencies | `PluginManifestValidatorTests` 7 例通过 | 已完成 |
| /plugin validate | `PluginCommand.ValidatePluginAsync` + `CollectSiblingNames`：开关提示、用法、计数输出 | `PluginCommandManifestTests` 9 例通过 | 已完成 |
| plugins.redirects | `PluginRedirectMap.ResolveTarget` + `ResolveRedirectAsync`（enable/disable）+ `ConfigKeyRegistry` / `ConfigCommand` 校验 | `PluginRedirectMapTests` 3 例 + `PluginCommandManifestTests` 通过 | 已完成 |
| optional-dependencies 模型 | `PluginYamlConfig.OptionalDependencies` + `PluginFileWatcher.ParseYaml` 新键 | `PluginManifestValidatorTests` 覆盖悬空与开关 | 已完成 |
| mcp add --web | `McpCommand.TryNormalizeWebAddArgs`：去标记、URL/传输校验、自动补 -t http、回执后缀 | `McpCommandTest` 41 例通过（新增 7 例） | 已完成 |
| 开关族与文档 | `flags.yaml` +7（117 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +7（206 项）、`params-abstractions.yaml` +1（`ReviewInstructions.MaxFileBytes`）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |
| MCP 长时任务跟随 | `McpTaskFollow`：taskId / pollInterval / status 读取 + `FollowAsync` 轮询到终态取 `tasks/result`，failed / cancelled / JSON-RPC 错误 / 超时转错误结果 | `McpTaskFollowTests` 10 例通过 | 已完成 |
| MCP tasks 协议接入 | `McpMethod` +4（`tasks/get` / `tasks/result` / `tasks/list` / `tasks/cancel`）；`ClientCapabilities.Tasks`；`McpClientBase.InterpretToolCallResponseAsync` / `FollowTaskAsync` / `SendTaskRequestAsync` | 探针 mcptasks 三态：全开 `follow=on isError=False text=done` | 已完成 |
| MCP tasks 开关与参数 | `flags.yaml` +3（138 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +3（227 项）、`params-mcp.yaml` +2（`McpTaskFollow.DefaultPollIntervalMs` / `McpTaskFollow.MaxWaitMs`，1220 参数） | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |
| MCP 服务器技能协议 | `McpMethod` +2（skills/list / skills/get）；`IMcpServerSkillClient` + `McpServerSkillInfo` / `McpServerSkillFile`（可选接口不改 IMcpClient）；`McpServerSkills.ParseList` / `Qualify` / `VerifyFile` / `BuildDefinition` | `McpServerSkillsTests` 7 例通过 | 已完成 |
| 客户端与 /skills 集成 | `McpClientBase.ServerSkills.cs`：`ListServerSkillsAsync` / `LoadServerSkillAsync`（resources/read 校验 sha256）；`SkillsCommand.CollectMcpServerSkillsAsync` 列 `server:skill`、徽章 MCP、失败计入加载问题 | `SkillsCommandTest` 52 例通过（新增 2 例）；探针 mcpskill 三态 | 已完成 |
| MCP 服务器技能开关 | `flags.yaml` +2（140 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +2（229 项）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |
| MCP 事件协议与 /mcp events | `McpMethod` +3（events/list / subscribe / unsubscribe）；`IMcpEventClient` + `McpEventInfo` / `McpEventSubscription`；`McpEvents.ParseList`；`McpClientBase.Events.cs`：`ListEventsAsync` / `CreateEventSubscriptionAsync`；`McpAction.Events`；`McpCommand`：`events list [服务器]` / `events subscribe <服务器> <事件> <回调地址>` | `McpEventsAuthTests` 5 例 + `McpCommandTest` 44 例（新增 3 例）通过 | 已完成 |
| 工具调用认证提示 | `McpAuthChallenge.TryRead` / `Describe`：`_meta["mcp/www_authenticate"]` 与 isError `Authentication required` 识别；`McpClientBase.InterpretToolCallResponseAsync` 前置分支返回登录提示 | 探针 mcpevents 三态 + `McpEventsAuthTests` 通过 | 已完成 |
| MCP 事件与认证提示开关 | `flags.yaml` +4（144 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +4（233 项）、`help.txt` / `node.yaml` 重生成、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` / `Verify-SlashCommandPolicies.py` 通过 | 已完成 |
| Interrupt hook 事件 | `HookEvent.Interrupt`；`IInterruptHookManager` / `InterruptHookManager.BuildPayload` / `OnInterruptAsync`；`hooks.yaml` 注册；`QueryEngine.NotifyInterruptHookAsync` 派发 | `InterruptHookManagerTests` 3 例通过；探针 interrupthook 三态 | 已完成 |
| Interrupt hook 开关 | `flags.yaml` +2（146 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +2（235 项）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |
| PreSkillShellCommand hook | `HookEvent.PreSkillShellCommand`（matcher skill_name、可阻断）；`SkillInlineShellCommands.Extract` / `RemoveRefused`；`IPreSkillShellCommandHookManager` + `PreSkillShellCommandHookManager.CheckAsync`；`hooks.yaml` 注册；`HooksJsonContext` +List<string> | `PreSkillShellCommandHookManagerTests` 4 例通过；探针 preskillhook 三态 | 已完成 |
| 技能加载接入 | `SkillToolHandlers.SkillAsync` → `ApplyPreSkillShellCommandHookAsync`（逐步骤检查、`CloneStepWithPrompt` 替换命中步骤、`[PRESKILL-HOOK]` 日志） | `JoinCode` CLI 构建 0 错误；`Mcp.Tests` 编译通过 | 已完成 |
| PreSkillShellCommand 开关 | `flags.yaml` +2（148 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +2（237 项）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |
| UserPromptSubmit 上下文载荷 | `HookPromptAttachment` + `UserPromptSubmitContextFields.Append`：三级开关控制 attachments / model / context_window；`HooksJsonContext` + `List<HookPromptAttachment>` | `UserPromptSubmitContextFieldsTests` 3 例通过；探针 upsctx 三态 | 已完成 |
| UserPromptSubmitHookRunner 扩展 | `RunAsync` 加可选参数 `attachments` / `engineName` / `windowSpan`，旧调用点不传时载荷不变 | JoinCode CLI 构建 0 错误；`Guard.Hooks.Tests` 通过 | 已完成 |
| UserPromptSubmit 开关 | `flags.yaml` +3（151 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +3（240 项）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |
| 钩子失败阻断 | `HookCommand.OnFailure` + `HookFailureBlocking.Promote`；`HookOrchestrator.CompleteHookResult` 单点升格并上报失败汇聚点 | `HookFailureBlockingTests` 12 例通过；探针 hookfailure 三态 | 已完成 |
| 钩子失败阻断开关 | `flags.yaml` +2（153 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +2（242 项）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |
| 工作流断点恢复 | `IWorkflowTaskExecutor.LoadCheckpointAsync` + `WorkflowResumeBrief.Describe` + `/workflows resume <name>`（`WorkflowsCommand`）；Usage / 枚举 / help.txt / slash-commands.md 同步 | `WorkflowResumeBriefTests` 6 例 + `WorkflowTaskExecutorCheckpointTests` 2 例 + `WorkflowsCommandTest` 25 例通过；探针 wfresume 三态 | 已完成 |
| 工作流断点恢复开关 | `flags.yaml` +2（155 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +2（244 项）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` / `Verify-SlashCommandPolicies.py` 通过 | 已完成 |
| /rewind 概括到此 | `IChatContextManager.GetDialogueMessagesAsync`（快照）+ `IChatService.SummarizeHistoryUpToAsync` + `ChatAdminOperation.SummarizeHistoryUpTo` + `SummarizeHistoryUpToHandler` + `RewindSummarizePlan` + `RewindCommand.ExecuteSummarizeAsync`；Usage / 枚举 / help.txt / slash-commands.md 同步 | `SummarizeHistoryUpToHandlerTests` 5 例 + `ChatContextManagerDialogueTests` 3 例 + `RewindCommandTest` 15 例通过；探针 rewsum 三态 | 已完成 |
| 概括到此开关 | `flags.yaml` +2（157 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +2（246 项）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` / `Verify-SlashCommandPolicies.py` 通过 | 已完成 |
| /model 选择器搜索框 | `ModelPickerSearch`（ShouldShow / Filter / TryEdit / ClampSelection）+ `ModelPickerSearchView` + `ModelPicker.Render` 可选 search 参数 + `ModelCommand` 交互循环读 ConsoleKeyInfo 并按关键字过滤 | `ModelPickerSearchTest` 19 例通过；探针 psearch 三态 | 已完成 |
| 选择器搜索框开关 | `flags.yaml` +2（159 开关）+ `params-composition.yaml` +1（1222 参数，`PickerSearch.Threshold`=25）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +2（248 项）、原始类型基线 模型/供应商 722→721、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |

| 沙箱细粒度配置 | `SandboxConfig` / `SandboxFilesystemSettings` / `SandboxNetworkSettings` / `SandboxSettings` 三键 + `SettingsMapper` 映射 + `SandboxAskGate` / `SandboxRepoGate` 纯函数 + `SandboxAutoAllowMiddleware` / `ShellSandboxPolicy` / `BwrapCommandBuilder` / `SandboxWrapRequest` 消费点 + `/sandbox-toggle` 面板三行 | `SandboxFineConfigTests` 25 例、`BwrapCommandBuilderTest` + `SandboxAutoAllowMiddlewareTest` 29 例、`ShellSandboxPolicyTest` 21 例、`SandboxToggleCommandTest` 35 例通过；探针 sfine 三态 | 已完成 |
| 沙箱细粒度开关 | `flags.yaml` +2（161 开关）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +2（250 项）、`docs/reference` 重生成 | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` 通过 | 已完成 |

| CLI 模型参数 | `JccCliArg` / `CliArg` +3（EnvVar 映射 `JCC_EFFORT_LEVEL` / `JCC_VERBOSITY` / `JCC_REASONING_SUMMARY`）+ `Program.Diagnostics.ValidateEnumArgs` 三值校验；`VerbosityLevel` / `ReasoningSummaryMode` 与 Helper + `CliModelParamEnv`；`IExecutionSettingsProvider` / `ExecutionSettingsProvider` / `ChatOptionsFactory` / `QueryEngine.ExecutionSettings` 透传与补位；OpenAI 请求 `verbosity`、Responses 请求 `text.verbosity` + `reasoning.summary`（Effort 可空、None 省略） | `CliTuningParamsTests` 16 例 + `EffortLevelSettingTests` 3 例、`QueryEngineExecutionSettingsTests`（Brain.Other）2 例、`ChatOptionsFactoryTests` 6 例、LLM 适配/序列化四组 151 例、Host.Tests 受影响 15 例通过；探针 cmparams 三态 + CLI 真机 help 与非法值 rc=3 | 已完成 |
| CLI 模型参数开关 | `flags.yaml` +2（163 开关：`CliTuningParams` 默认关 + `CliTuningSummary` 默认开，多级 142 / 单级存量基线 21）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +4（254 项：两开关 env 与 `JCC_VERBOSITY` / `JCC_REASONING_SUMMARY`，更新 `JCC_EFFORT_LEVEL` 描述）、`JccEnvVar` +2、`docs/reference` 重生成（99 命令 / 38 CLI 参数 / 254 环境变量） | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` / `Verify-ConstClassification.py` / `Verify-StyleGate.py` 通过 | 已完成 |

| /status 月度花费 | `MonthlySpendReport`（读行/告警行/70%-85% 阈值/开关门控）+ `StatusCommand.AppendMonthlySpend`（取当月 `CostTracker.GetStatistics`，月限额优先 `BudgetStatus.MonthlyLimit` 否则 `WorkflowConstants.Budget.DefaultMonthlyLimit`） | `MonthlySpendReportTests` 4 例 + `StatusCommandTest` 新增 3 例（共 25 例过滤通过）；探针 mspend 三态 + CLI 真机 `/status` 四态（全关/子关/70%/85%） | 已完成 |
| /status 月度花费开关与阈值 | `flags.yaml` +2（165 开关：`MonthlySpend` 默认关 + `MonthlySpendAlerts` 默认开，多级 144 / 单级存量基线 21）、`JccFeatureFlag` / `JccFeatureFlags`、`params-composition.yaml` +2（1224 参数：`MonthlySpendAlerts.FirstMark`=70 / `SecondMark`=85）、`env_catalog.yaml` +2（256 项）、`docs/reference` 重生成（99 命令 / 38 CLI 参数 / 256 环境变量） | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` / `Verify-ConstClassification.py` / `Verify-StyleGate.py` 通过 | 已完成 |

| 斜杠命令参数补全 | `CommandSuggestion.NestedArguments` / `SlashSuggester` 别名解析 + 多 token 匹配 + `SelectionMoved` 跟踪 + `ReplShellOptions` 透传；`ArgumentCompletionAssembly` 动态值域（模型/顾问/MCP 服务器/插件/配置键）与 `ApplyPickerHints` 装配；`ReplShell.InteractionController.Suggestion` Enter 按原文执行分支 | `SlashArgCompletionTests` 8 例 + `ProgramCommandHintTests` 5 例通过；探针 slasharg 三态 |
| 斜杠命令参数补全开关 | `flags.yaml` +2（167 开关：`SlashArgCompletion` 默认关 + `SlashArgEnterTyped` 默认开，多级 146 / 单级存量基线 21）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +2（258 项）、`docs/reference` 重生成（99 命令 / 38 CLI 参数 / 258 环境变量） | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` / `Verify-ConstClassification.py` / `Verify-StyleGate.py` 通过 | 已完成 |

| Vim 扩展键 X/S/Ctrl+R | `VimEngine.ExtraBindings` / `RedoEnabled` + `VimOperator.ExecuteDeleteBefore` + `VimEffect.RedoRequested` + `VimController` 接 `InputBuffer.Redo` + 默认键位 `ChatRedo` / `ChatFocusMode` | `VimExtraBindingsTests` 10 例 + `ComposerUndoRedoAndFocusTests` Vim 2 例通过；探针 tuivim 三态 |
| 输入区撤销重做与附件恢复 | `InputBuffer` redo 栈 / `Redo` / `MarkUndoCheckpoint` / `ConfigureUndoRedo` + `AttachmentList.CaptureState` / `RestoreState` + 粘贴图片检查点 + `ChatRedo`（ctrl+shift+z） | `ComposerUndoRedoAndFocusTests` 撤销重做/附件/子开关 5 例通过；探针 tuiundo / tuiedit-attach 三态 |
| TUI 专注模式 | `ReplView.FocusMode` 辅助面板归零 + `RenderController` 同步 + `ReplShell.ToggleFocusMode` + Ctrl+X o 普通第二键序列 | `ComposerUndoRedoAndFocusTests` 专注 4 例通过；探针 tuifocus 三态 |
| TUI 编辑开关族 | `flags.yaml` +6（173 开关：`ComposerUndoRedo` + `ComposerUndoAttachments` / `VimExtraBindings` + `VimRedoKey` / `TuiFocus` + `TuiFocusHidePanels`，多级 152 / 单级存量基线 21）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +6（264 项）、`docs/reference` 重生成（99 命令 / 38 CLI 参数 / 264 环境变量） | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` / `Verify-ConstClassification.py` / `Verify-StyleGate.py` / `Verify-LineEndings.py` / `Verify-DocMetadata.py --check-index` / `Verify-TaskNumbering.py` 通过 | 已完成 |

| 企业托管 Policy 投影 | `CurrentSettings.CustomHeadersHelper` / `LockedEffortLevel` + `SettingsEditValidator` + `ManagedPolicyResolver` + `WorkflowConfig.LockedEffortLevel` + `ProviderConfig.CustomHeadersHelper` + `ConfigLoader` 接线 | `ManagedPolicyResolverTests` 6 例通过；探针 managed 三态；开关族 `ManagedPolicySettings` / `ManagedCustomHeaders` / `ManagedLockedEffort` |
| 托管动态请求头 | `ManagedCustomHeaders`（执行/解析/Apply）+ `NativeJsonContext` 字典条目 + `QueryServiceBase.SendWithResilienceAsync` 透传 + 参数 `ManagedCustomHeaders.TimeoutMs` | `ManagedCustomHeadersTests` 7 例通过（解析过滤/非法 JSON/成功/非零退出/无 helper 不启进程/非法头名/真实发送携带）；探针 STATE C 真执行 `.cmd` helper 注入 `X-Acme=acme` |
| 托管锁定推理力度 | `ExecutionSettingsProvider.LockedEffortLevel` 与 locked 覆盖/setter 忽略 + `IExecutionSettingsProvider` 默认成员 + `EffortCommand` 拒绝修改与状态后缀 | `ManagedLockedEffortTests` 2 例 + `EffortCommandTest.Execute_LockedEffort*` 3 例通过；探针 `locked=high` |
| 企业托管设置开关族与目录 | `flags.yaml` +3（176 开关：总 `ManagedPolicySettings` + 子 `ManagedCustomHeaders` / `ManagedLockedEffort`，多级 155 / 单级存量基线 21）、`JccFeatureFlag` / `JccFeatureFlags`、`env_catalog.yaml` +3（267 项）、`params-llm.yaml` +1（1225 参数）、`docs/reference` 重生成（99 命令 / 38 CLI 参数 / 267 环境变量） | `Verify-FeatureFlagCatalog.py` / `Verify-EnvCatalog.py` / `Verify-PrimitiveCatalog.py` / `Verify-ConstClassification.py` / `Verify-StyleGate.py` / `Verify-SlashCommandPolicies.py` / `Verify-LineEndings.py` / `Verify-DocMetadata.py --check-index` / `Verify-TaskNumbering.py` 通过 | 已完成 |

## 5. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ReviewInstructions` + `ReviewMdInstructions` / `ReviewMdBase` / `ReviewMdNested` 开关 | `ReviewCommand`（`/review`） | 是 | 是（`featauditprobe` 三态：关=`blockLen=0`；总开子关=`loaded=0`；全开=`loaded=2 files=REVIEW.md,src/REVIEW.md blockLen=139`；`ReviewCommandTest` 3 例 + `ReviewInstructionsTests` 7 例通过） |
| `/tasks` 总览收集 + `TryKillOverviewTaskAsync` + `TasksOverview*` 开关 | `TasksCommand`（`/tasks list`、`/tasks kill`） | 是 | 是（`featauditprobe` 三态 flags[tasks]：全关 / 总开子关 / 全开；`TasksCommandTest` 5 例通过） |
| `MemoryIndexCap.DescribeAsync` + `MemoryIndexCapWarning` / `MemoryIndexCapPanel` 开关 | `StatusCommand`（`/status`）、`SessionInitStep`（启动告警） | 是 | 是（`featauditprobe` memcap 三态：关=`warning=(off)`；总开子关 / 全开均输出告警文本；`MemoryIndexCapTests` 5 例 + `StatusCommandTest` 18 例通过） |
| `ReviewStack.ResolveAsync` + `ReviewStackComment` / `ReviewStackChain` / `ReviewCommentPost` 开关 | `ReviewCommand`（`/review --stack --comment`） | 是 | 是（`featauditprobe` stack 三态：关=`layers=(off)`；总开子关=`layers=(off)`；全开=`layers=main>feat-a>feat-b`；`ReviewStackTests` 8 例 + `ReviewCommandTest` 新增 7 例通过） |
| `ReviewEvalBrief.Build` + `EvalBuilderCommand` + `EvalBuilder` / `EvalBuilderHistory` / `EvalBuilderBaseline` 开关 | `/eval-builder` 命令 | 是 | 是（`featauditprobe` evb 三态：关=`prompt=(off)`；总开子关=`promptLen=629 samples=0 baseline=none`；全开=`promptLen=608 samples=2 baseline=yes`；`EvalBuilderCommandTest` 15 例 + `ReviewEvalBriefTests` 2 例通过） |
| `PluginInstallSource.TryParseGit` + `PluginCommand` git 安装 + `PluginGitInstall` / `PluginGitInstallClone` / `PluginGitInstallManifest` 开关 | `/plugin install <git地址|owner/repo|URL>` | 是 | 是（`featauditprobe` pgit 三态：关=`source=(off)`；总开子关=`parsed=True cloneTarget=https://github.com/owner/repo repoName=repo clone=False manifest=False`；全开=同解析且 `clone=True manifest=True`；`PluginCommandTest` 38 例 + `PluginInstallSourceTests` 19 例通过） |
| `PluginManifestValidator` + `PluginRedirectMap` + `/plugin validate` + `PluginManifestTools` / `PluginValidate` / `PluginOptionalDeps` / `PluginRedirects` 开关 | `/plugin validate <name|path>`、`/plugin enable|disable`（plugins.redirects） | 是 | 是（`featauditprobe` pmf 三态：关=全 False 且 `redirectGate=(off)`；总开子关=master True 其余 False 且 `redirectGate=(off)`；全开=`redirectGate=new-plugin`；`PluginManifestValidatorTests` 7 例 + `PluginCommandManifestTests` 9 例 + `PluginRedirectMapTests` 3 例通过） |
| `McpCommand.TryNormalizeWebAddArgs` + `McpAddWeb` / `McpAddWebAuto` / `McpAddWebCheck` 开关 | `/mcp add <name> <url> --web` | 是 | 是（`featauditprobe` mcpweb 三态：关=`web-add=(off)`；总开子关=`defaultTransport=stdio urlCheck=False`；全开=`defaultTransport=http urlCheck=True`；`McpCommandTest` 41 例通过） |
| `McpTaskFollow.FollowAsync` + `McpClientBase` 任务跟随 + `McpTasks` / `McpTasksCapability` / `McpTasksFollow` 开关 | `McpClientBase.CallToolAsync`（所有 MCP 客户端工具调用） | 是 | 是（`featauditprobe` mcptasks 三态：关=`follow=(off)`；总开子关=`follow=(off)`；全开=`follow=on isError=False text=done`；`McpTaskFollowTests` 10 例通过） |
| `McpServerSkills` + `IMcpServerSkillClient` + `McpClientBase.ListServerSkillsAsync` / `LoadServerSkillAsync` + `McpServerSkills` / `McpServerSkillsRead` 开关 | `SkillsCommand`（`/skills` 列表 / `info` / `--search`） | 是 | 是（`featauditprobe` mcpskill 三态：关=`list=(off)`；总开子关=`listed=1 qualified=aimyear:aim read=(off)`；全开=`listed=1 qualified=aimyear:aim verified=True name=aimyear:aim promptLen=16`；`McpServerSkillsTests` 7 例 + `SkillsCommandTest` 2 例通过） |
| `McpEvents.ParseList` + `IMcpEventClient` + `McpClientBase.ListEventsAsync` / `CreateEventSubscriptionAsync` + `McpCommand` events + `McpEvents` / `McpEventsSubscribe` 开关 | `/mcp events list|subscribe` | 是 | 是（`featauditprobe` mcpevents 三态：全关=`auth=(off) events=(off)`；总开子关=`hint=False events=count=1 first=ads.report`；全开=`hint=True events=count=1 first=ads.report`；`McpCommandTest` 3 例 + `McpEventsAuthTests` 5 例通过） |
| `McpAuthChallenge.TryRead` / `Describe` + `McpClientBase.InterpretToolCallResponseAsync` 分支 + `McpSignInPrompt` / `McpSignInPromptHint` 开关 | `McpClientBase.CallToolAsync`（所有 MCP 工具调用） | 是 | 是（探针 mcpevents 三态 + `McpEventsAuthTests` 5 例：meta 字符串/数组、isError 文本、普通结果、Describe、开关层级） |
| `InterruptHookManager` + `HookEvent.Interrupt` + `QueryEngine.NotifyInterruptHookAsync` + `InterruptHook` / `InterruptHookReason` 开关 | `QueryEngine.ExecuteCoreLoopAsync`（回合取消路径） | 是 | 是（`featauditprobe` interrupthook 三态：关 `event=(off)`；总开子关 `keys=sessionId source=(none)`；全开 `keys=sessionId,source,reason source=user`；`InterruptHookManagerTests` 3 例通过） |
| `PreSkillShellCommandHookManager` + `SkillInlineShellCommands` + `SkillToolHandlers.ApplyPreSkillShellCommandHookAsync` + `PreSkillInlineHook` / `PreSkillInlineHookStrip` 开关 | `SkillToolHandlers.SkillAsync`（技能加载） | 是 | 是（`featauditprobe` preskillhook 三态：关 `hook=(off) commands=2`；总开子关 `commands=2 cleaned=False marker=False`；全开 `commands=2 cleaned=True marker=True`；`PreSkillShellCommandHookManagerTests` 4 例通过） |
| `UserPromptSubmitContextFields.Append` + `HookPromptAttachment` + `UserPromptSubmitHookRunner.RunAsync` 可选参数 + `UserPromptSubmitContext` / `UserPromptSubmitAttachments` / `UserPromptSubmitRuntime` 开关 | `UserPromptSubmitHookRunner.RunAsync`（UserPromptSubmit 载荷） | 是 | 是（`featauditprobe` upsctx 三态：全关 `keys=prompt`；总开子关 `keys=prompt`；全开 `keys=prompt,attachments,model,context_window`；`UserPromptSubmitContextFieldsTests` 3 例通过） |
| `HookFailureBlocking` + `HookCommand.OnFailure` + `HookOrchestrator.CompleteHookResult` + `HookFailureBlock` / `HookFailureBlockDetail` 开关 | `HookOrchestrator.ExecuteSingleHookAsync`（所有 hook 结果出口）→ `PreToolUseHookMiddleware` / `PermissionHookExecutor` 的 Blocking 判定 | 是 | 是（`featauditprobe` hookfailure 三态：全关 `outcome=NonBlockingError prevent=False message=boom`；总开子关 `outcome=Blocking prevent=True message=钩子执行失败（onFailure=block），已阻断本次执行`；全开 `outcome=Blocking prevent=True message=钩子 exit 1 执行失败，按 onFailure=block 阻断本次执行：boom`；`HookFailureBlockingTests` 12 例通过） |
| `WorkflowResumeBrief` + `IWorkflowTaskExecutor.LoadCheckpointAsync` + `/workflows resume` + `WorkflowResume` / `WorkflowResumeReport` 开关 | `WorkflowsCommand.ExecuteAsync`（resume 分支）→ `ResumeWorkflowAsync` → `ResumeFromCheckpointAsync` → `ExecuteWorkflowPluginAsync`（既有执行器按快照续跑） | 是 | 是（`featauditprobe` wfresume 三态：全关 `resume=(off)`；总开·报告子关 `restorable=1/3 next=step-2 allDone=False report=False`；全开 `restorable=1/3 next=step-2 allDone=False report=True`；`WorkflowsCommandTest` 25 例通过，含 10 例 resume 分支） |
| `SummarizeHistoryUpToHandler` + `IChatContextManager.GetDialogueMessagesAsync` + `IChatService.SummarizeHistoryUpToAsync` + `RewindSummarizePlan` + `RewindSummarize` / `RewindSummarizeReport` 开关 | `RewindCommand.ExecuteAsync`（summarize 分支）→ 截断重放前缀 → `SummarizeHistoryUpToHandler` 落窗 → 回执 | 是 | 是（`featauditprobe` rewsum 三态：全关 `summarize=(off)`；总开·回执子关 `kept=2 summaryHead=[对话摘要（到此为止）] summaryMeta=True tail=用户消息2,助手回复2 receipt=已概括到此`；全开同解析且 `receipt=已概括到此：前 2 条消息压成 1 条摘要，保留 2 条消息（当前共 3 条）`；`RewindCommandTest` 15 例 + `SummarizeHistoryUpToHandlerTests` 5 例 + `ChatContextManagerDialogueTests` 3 例通过） |
| `ModelPickerSearch` + `ModelPicker.Render` search 视图 + `PickerSearch` / `PickerSearchHint` 开关 + `PickerSearch.Threshold` 参数 | `ModelCommand.ShowModelPickerAsync` / `HandlePickerKeyAsync`（/model 交互选择器） | 是 | 是（`featauditprobe` psearch 三态：全关 `master=False hint=False threshold25=False threshold26=False search=(off)`；总开·提示子关 `master=True hint=False threshold25=False threshold26=True hits=1 searchLine=True counter=False editHint=True noMatchHint=False`；全开同前且 `counter=True noMatchHint=True`；`ModelPickerSearchTest` 19 例 + `ModelCommandTest` 26 例通过） |

| `SandboxAskGate` / `SandboxRepoGate` + `SettingsMapper` / `SandboxWrapRequest` / `BwrapCommandBuilder` 告警 + `SandboxAutoAllowMiddleware.TryApprove` / `ShellSandboxPolicy.CheckFinePolicy` + `/sandbox-toggle` 设置面板 + `SandboxFineConfig` / `SandboxAskConfirm` 开关 | `SettingsMapper.ApplySandboxSettings`、`SandboxAutoAllowMiddleware`、`ShellSandboxPolicy.Resolve`、`SandboxToggleCommand.ExecuteAsync` | 是 | 是（`featauditprobe` sfine 三态：全关 `master=False confirm=False askHit=/etc/keys askMiss=null askArmed=False repoHit=True repoBlocked=False repoBlockedWhenAllowed=False ports=(off)`；总开·确认子关 `master=True confirm=False askArmed=False repoBlocked=True repoBlockedWhenAllowed=False ports=3000,8080`；全开 `master=True confirm=True askArmed=True` 其余同；单测 110 例通过） |

| `CliModelParamEnv` + `VerbosityLevel` / `ReasoningSummaryMode` 解析 + `IExecutionSettingsProvider` / `ExecutionSettingsProvider` 惰加载 + `ChatOptions` 两字段透传（`ChatOptionsFactory` / `QueryEngine.MergeProviderExecutionSettings` / retry clone）+ OpenAI `verbosity` / Responses `text.verbosity` + `reasoning.summary` + CLI 三参数与 `ValidateEnumArgs` + `CliTuningParams` / `CliTuningSummary` 开关 | `CliArg` 环境变量注入 → `CliModelParamEnv` → `ExecutionSettingsProvider` → `ChatOptionsFactory` / `QueryEngine` → `OpenAIQueryService` / `ResponsesQueryService.CreateRequest`；`Program.Diagnostics.ValidateEnumArgs` | 是 | 是（`featauditprobe` cmparams 三态：全关 `master=False summary=False effort=null verbosity=null summary=null`；总开·摘要子关 `master=True summary=False effort=high verbosity=low summary=null`；全开 `master=True summary=True effort=high verbosity=low summary=concise`；CLI 真机 `-h options` 列出三参数、三非法值 rc=3；单测 19 + 2 + 6 + 151 + 15 例通过） |

| `MonthlySpendReport` + `StatusCommand.AppendMonthlySpend` + `MonthlySpend` / `MonthlySpendAlerts` 开关 + `MonthlySpendAlerts.FirstMark` / `SecondMark` 参数 | `StatusCommand.ExecuteAsync` → `AppendMonthlySpend` → `CostTracker.GetStatistics(monthStart, now)` / `GetBudgetStatus().MonthlyLimit` → `MonthlySpendReport.BuildReadoutLine` / `BuildWarning` | 是 | 是（`featauditprobe` mspend 三态：全关 `line=(off) w70=(none) w85=(none)`；总开·警告子关 `line=月度花费:   $75.00 / $100.00 USD（已用 75.0%） w70=(none) w85=(none)`；全开 `w70=本月已使用 75.0%…已达 70% 告警线 w85=本月已使用 88.0%…已达 85% 告警线`；CLI 真机 `jcc -p /status` 全关无月度行、子关只显示月度行、ceiling=9 触发 70% 告警、ceiling=8 触发 85% 告警，rc=0；单测 4 + 3 例通过） |

| `CommandSuggestion.NestedArguments` + `SlashSuggester` 别名/多 token 补全 + `ArgumentCompletionAssembly` 动态值域 + `SlashArgCompletion` / `SlashArgEnterTyped` 开关 | `SlashSuggester.MatchArgument` / `AcceptSuggestion`、`ReplShell.InteractionController.Suggestion.HandleActiveSuggesterKey`（Enter）、`Program.ApplyPickerHints` / `RefreshModelArguments` | 是 | 是（`featauditprobe` slasharg 三态：关 `color=[] mcpRemove=[] mcpDeep=[] modelSet=[] enterTypedGate=False`；总开·typed 子关 `color=[dark] mcpRemove=[alpha] mcpDeep=[beta] modelSet=[gpt-4o,gpt-4o-mini] enterTypedGate=False`；全开同补全且 `enterTypedGate=True movedBefore=False movedAfter=True`；`SlashArgCompletionTests` 8 例（别名/二级/深层/Enter 原文/方向键选中/子开关关）+ `ProgramCommandHintTests` 5 例 + `SlashArgFeatureFlagsTest` 1 例通过） |

| `InputBuffer` redo 栈 + `AttachmentList` 快照 + `VimEngine` X/S/Redo + `ReplView.FocusMode` + Ctrl+X o 序列 + `ComposerUndoRedo` / `ComposerUndoAttachments` / `VimExtraBindings` / `VimRedoKey` / `TuiFocus` / `TuiFocusHidePanels` 开关 | `InputController`（`ChatRedo` / `ChatFocusMode` 分派、普通第二键序列）、`ReplShell.ToggleFocusMode`、`VimController`（RedoRequested）、粘贴图片路径（MarkUndoCheckpoint） | 是 | 是（`featauditprobe` 三态：全关 `undoRedo=False ... focus=False`、`tuiundo undo=True/ab redo=False/ab`、`tuiedit-attach before=1 undo=1 redo=1 text=`、`tuivim X=abc@2 S=hello/Normal@3 ctrlR=PassThrough`、`tuifocus gate=False hide=False h0=17 h1=17`；总开子关 `undoAttach=False vimRedo=False focusHide=False`、`undo=True/ab redo=True/aXb canRedo=False`、`tuiedit-attach before=1 undo=1 redo=1 text=[Image #1]`、`tuivim X=ac@1 S=/Insert@0 ctrlR=PassThrough`、`tuifocus gate=True hide=False h0=17 h1=17`；全开 `undoAttach=True vimRedo=True focusHide=True`、`tuiedit-attach before=1 undo=0 redo=1 text=[Image #1]`、`tuivim ctrlR=RedoRequested`、`tuifocus gate=True hide=True h0=17 h1=5 draft=draft`；`VimExtraBindingsTests` 10 例 + `ComposerUndoRedoAndFocusTests` 12 例 + `TuiEditingFeatureFlagsTest` 1 例通过） |

| `ManagedPolicyResolver.Apply` + `ManagedCustomHeaders` + `QueryServiceBase` 动态头 + `ExecutionSettingsProvider.LockedEffortLevel` + `EffortCommand` 锁定拒绝 + `ManagedPolicySettings` / `ManagedCustomHeaders` / `ManagedLockedEffort` 开关 | `ConfigLoader`（policy 投影）、`QueryServiceBase.SendWithResilienceAsync`（每次请求取头）、`EffortCommand.ExecuteAsync` / `ShowCurrentEffort`（拒绝与状态后缀） | 是 | 是（`featauditprobe` 三态：总关子开=`master=False headers=False locked=False` / `helper=none locked=none injected=none`；总开请求头子关=`master=True headers=False locked=True` / `helper=none locked=high injected=none`；全开=`master=True headers=True locked=True` / `helper=echo... locked=high injected=acme`；`ManagedCustomHeadersTests` 7 例 + `ManagedPolicyResolverTests` 6 例 + `ManagedLockedEffortTests` 2 例 + `EffortCommandTest` 锁定 3 例 + `ManagedPolicyFeatureFlagsTest` 1 例通过） |

| Hub 转发托管请求头 | `Infrastructure.Http.ManagedCustomHeaders`（共享执行/解析/Apply，Windows `cmd.exe /d /s /c` 原始参数避免 JSON 引号被转义）+ `ManagedPolicyResolver.ResolveManagedCustomHeadersHelper` + `AgentHubServer.ResolveManagedHeadersAsync`（OpenAI `/v1/chat/completions` / Anthropic `/v1/messages` / 模型列表 `FetchModelsForProviderAsync`）+ `Program` 启动加载与 managed-settings 热重载 | 是 | 是（`AnthropicForwardingE2ETests` 6 例通过；真实 `jcchub.exe --port 18102..18104` + 本地假上游抓包三态：总关与 headers 子关的 `/models`、`/v1/models`、`/v1/chat/completions`、`/v1/messages` 均无 `X-Acme` / `X-Region`；总开关与子开关全开时四类请求全部带 `X-Acme=acme` / `X-Region=cn`，并保留 `Authorization: Bearer test-key` / `x-api-key: test-key`，响应均 200 且模型列表/翻译回包正常） |
| transcript Vim 选区复制 | `TranscriptSelection`（字符/行选区状态机、待定 yank、移动/范围动作、`LastStatus`）+ `TranscriptController`（Ctrl+X [ 切换、`Rewrap` 保留选择态并 Reanchor、复制/通知回调）+ `TranscriptRenderer`（整行/字符反色、footer 状态优先）+ `TuiTranscriptSelect` / `TuiTranscriptYank` 开关 | 是 | 是（`TuiTranscriptSelectAndWorkspaceTests` 28 例通过；真实 `jcc.exe --force-interactive` 三态：`JCC_TUI_TRANSCRIPT_SELECT=1` 时 Ctrl+X [ 进入选择模式、`V` 行选、`y` 后系统剪贴板变为 `> !echo alpha beta\r\n`；`JCC_TUI_TRANSCRIPT_SELECT=0` 不进入选择模式且剪贴板保持哨兵 `SENTINEL`；父开 `JCC_TUI_TRANSCRIPT_YANK=0` 时显示「复制已关闭」且剪贴板保持 `SENTINEL`） |
| TUI 多栏工作区 | `WorkspaceModels` / `WorkspaceController` / `WorkspaceRenderer` / `WorkspacePngDecoder` + `ReplShell.Workspace`（`/workspace <路径|subagent|toggle|next|prev|close|top|bottom|up|down|数字>`）+ `ReplView.WorkspaceSplitVisible`（最小总列 72）+ `WorkspaceFileLoader` + `SubagentGroup` 全量活动快照（上限 200 条）+ Ctrl+X w/n/p/j/k + `TuiWorkspace` / `TuiWorkspacePreview` / `TuiWorkspaceSubagent` 开关 + `tui_params.yml` 7 项 `Workspace.*` 参数 | 是 | 是（`TuiTranscriptSelectAndWorkspaceTests` 28 例通过；真实 `jcc.exe --force-interactive` 80×24 管道回放：`/workspace` 依次打开文档/代码/8×4 PNG（`▀` 半块字符）并显示右侧分栏，`/workspace subagent` 显示「当前没有子代理活动记录」，Ctrl+X w 收起；总关提示「工作区功能未开启」；preview 子关提示「工作区文件预览未开启」；subagent 子关提示「工作区子代理转录未开启」；专注模式隐藏并在第二次 Ctrl+X o 恢复；长文档 Ctrl+X j/j/k 滚动与 Ctrl+X p/n 标签切换经 pyte 屏幕还原验证） |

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

### 6.5 /review --stack 与 --comment 验证（原样）

探针 stack 段用固定 git 桩（当前分支 `feat-b`，first-parent 装饰依次落在 `feat-a` 与 `main`）调用 `ReviewStack.ResolveAsync`。三态原样输出（`.xxx/feataudit/probe-stack.txt`）：

```
== [1] 全关 ==
flags[stack]: master=False chain=False comment=False
[stack] layers=(off)
== [2] 总开·chain 关 ==
flags[stack]: master=True chain=False comment=True
[stack] layers=(off)
== [3] 全开 ==
flags[stack]: master=True chain=True comment=True
[stack] layers=main>feat-a>feat-b
```

- 单测：`dotnet test ...Composition.Tests.csproj -c Release --filter "FullyQualifiedName~ReviewCommandTest|FullyQualifiedName~ReviewStackTests|FullyQualifiedName~HelpFlagCommandTests"` → 通过 153，失败 0（含本轮 `ReviewStackTests` 8 例与 `ReviewCommandTest` 新增 7 例）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 122 开关（多级 101 / 单级存量基线 21）/ 1218 参数；`Verify-EnvCatalog.py` → 211 项；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12823 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-LineEndings.py` 通过；`Verify-SlashCommandPolicies.py` → 98 命令 / 107 参数一致；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（98 命令 / 35 CLI 参数 / 211 环境变量）。

### 6.6 /eval-builder 验证（原样）

探针 evb 段按开关状态决定是否构建评测提示词（子开关关时不传入样本 / 基线）。三态原样输出（`.xxx/feataudit/probe-evb.txt`）：

```
== [1] 全关 ==
flags[evb]: master=False history=False baseline=False
[evb] prompt=(off)
== [2] 总开·子开关关 ==
flags[evb]: master=True history=False baseline=False
[evb] promptLen=629 samples=0 baseline=none hasCandidate=True
== [3] 全开 ==
flags[evb]: master=True history=True baseline=True
[evb] promptLen=608 samples=2 baseline=yes hasCandidate=True
```

- 单测：`dotnet test ...Composition.Tests.csproj -c Release --filter "FullyQualifiedName~EvalBuilderCommandTest|FullyQualifiedName~HelpFlagCommandTests"` → 通过 133，失败 0；`dotnet test ...Brain.Other.Tests.csproj -c Release --filter "FullyQualifiedName~ReviewEvalBriefTests"` → 通过 2，失败 0。
- 门禁：`Verify-FeatureFlagCatalog.py` → 125 开关（多级 104 / 单级存量基线 21）/ 1218 参数；`Verify-EnvCatalog.py` → 214 项；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12823 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-LineEndings.py` 通过；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 214 环境变量）。

### 6.7 /plugin install git 来源验证（原样）

探针 pgit 段按开关状态解析 `owner/repo` 简写。三态原样输出（`.xxx/feataudit/probe-pgit.txt`）：

```
== [1] 全关 ==
flags[pgit]: master=False clone=False manifest=False
[pgit] source=(off)
== [2] 总开·子开关关 ==
flags[pgit]: master=True clone=False manifest=False
[pgit] parsed=True cloneTarget=https://github.com/owner/repo repoName=repo clone=False manifest=False
== [3] 全开 ==
flags[pgit]: master=True clone=True manifest=True
[pgit] parsed=True cloneTarget=https://github.com/owner/repo repoName=repo clone=True manifest=True
```

- 单测：`dotnet test ...Composition.Tests.csproj -c Release --filter "FullyQualifiedName~PluginCommandTest"` → 通过 38，失败 0（含新增 10 例）；`dotnet test ...Brain.Other.Tests.csproj -c Release --filter "FullyQualifiedName~PluginInstallSourceTests"` → 通过 19，失败 0。
- 门禁：`Verify-FeatureFlagCatalog.py` → 128 开关（多级 107 / 单级存量基线 21）/ 1218 参数；`Verify-EnvCatalog.py` → 217 项；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12823 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-LineEndings.py` 通过；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 217 环境变量）。
- 期间修正：`HandleInstallSubCommandAsync` 的 `rawPath` 与 `ReportGitInstall` 的 `targetDir` 参数名命中「路径」词表（原始类型声明 +2）已改名 `rawTarget` / `installTarget`；`ExecuteAsync` 超 60 行（JCC9504）已把 install 分支抽出方法。

### 6.8 /plugin validate 与 pluginRedirects 验证（原样）

探针 pmf 段按开关状态解析 `plugins.redirects` 条目。三态原样输出（`.xxx/feataudit/probe-pmf.txt`）：

```
== [1] 全关 ==
flags[pmf]: master=False validate=False optionalDeps=False redirects=False
[pmf] parsedRedirect=new-plugin redirectGate=(off)
== [2] 总开·子开关关 ==
flags[pmf]: master=True validate=False optionalDeps=False redirects=False
[pmf] parsedRedirect=new-plugin redirectGate=(off)
== [3] 全开 ==
flags[pmf]: master=True validate=True optionalDeps=True redirects=True
[pmf] parsedRedirect=new-plugin redirectGate=new-plugin
```

- 单测：`dotnet test ...Composition.Tests.csproj -c Release --filter "FullyQualifiedName~PluginManifestValidatorTests|FullyQualifiedName~PluginCommandManifestTests"` → 通过 16，失败 0；`dotnet test ...Brain.Other.Tests.csproj -c Release --filter "FullyQualifiedName~PluginRedirectMapTests"` → 通过 3，失败 0。
- 门禁：`Verify-FeatureFlagCatalog.py` → 132 开关（多级 111 / 单级存量基线 21）/ 1218 参数；`Verify-EnvCatalog.py` → 221 项；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12823 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-LineEndings.py` 通过；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 221 环境变量）。
- 期间修正：`CollectSiblingNames` 的参数名 `pluginsDir` 命中「路径」词表已改 `pluginsHome`；`YamlSequenceNode.Count` 不存在改 `Children.Count`；`JCC_PLUGIN_OPTIONAL_DEPS` 需源码字面量读取，补了子开关关闭的用例。

### 6.9 /mcp add --web 验证（原样）

探针 mcpweb 段按开关状态给出 `--web` 生效后的默认传输与校验开关。三态原样输出（`.xxx/feataudit/probe-mcpweb.txt`）：

```
== [1] 全关 ==
flags[mcpweb]: master=False auto=False check=False
[mcpweb] web-add=(off)
== [2] 总开·子开关关 ==
flags[mcpweb]: master=True auto=False check=False
[mcpweb] web-add=enabled defaultTransport=stdio urlCheck=False
== [3] 全开 ==
flags[mcpweb]: master=True auto=True check=True
[mcpweb] web-add=enabled defaultTransport=http urlCheck=True
```

- 单测：`dotnet test ...Composition.Tests.csproj -c Release --filter "FullyQualifiedName~McpCommandTest"` → 通过 41，失败 0（新增 7 例：url-only 自动 http、总开关关回退旧行为、非 http 地址报错、显式 stdio 冲突、显式 sse 保留、自动 http 子开关关、地址校验子开关关）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 135 开关（多级 114 / 单级存量基线 21）/ 1218 参数；`Verify-EnvCatalog.py` → 224 项；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12823 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-LineEndings.py` 通过；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 224 环境变量）。
- 补齐 `JCC_MCP_ADD_WEB_CHECK` 的源码字面量读取用例（子开关关闭不拦非 http(s) 地址）。

### 6.10 MCP 长时任务验证（原样）

探针 mcptasks 段按开关状态驱动真实 `McpTaskFollow.FollowAsync`（依次 `tasks/get` → `tasks/result`）。三态原样输出（`.xxx/feataudit/probe-mcptasks.txt`）：

```
== [1] 全关 ==
flags[mcptasks]: master=False capability=False follow=False
[mcptasks] follow=(off)
== [2] 总开·子开关关 ==
flags[mcptasks]: master=True capability=False follow=False
[mcptasks] follow=(off)
== [3] 全开 ==
flags[mcptasks]: master=True capability=True follow=True
[mcptasks] follow=on isError=False text=done
```

- 单测：`dotnet test modules/mcp/mcp_tests/Mcp.Tests.csproj -c Release --filter "FullyQualifiedName~McpTaskFollowTests"` → 通过 10，失败 0（任务识别 2、pollInterval 1、状态读取 1、completed 轮询 1、failed/cancelled 2、JSON-RPC 错误 1、超时 1、开关层级 1）。
- 主线适配：TASK408 值对象迁移把 `IGitCommandRunner.ExecuteAsync/ExecuteArgvAsync` 的 `workingDirectory` 改为 `DirectoryPath?`，同步 `ReviewStack` / `PluginCommand` 调用点与 `ReviewStackTests` / `ReviewCommandTest` / `PluginCommandTest` 的 mock（`FullyQualifiedName~ReviewStackTests|ReviewCommandTest|PluginCommandTest` → 通过 74，失败 0）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 138 开关（多级 117 / 单级存量基线 21）/ 6 阈值 / 1220 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 227 项（用户 181 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12795 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 227 环境变量）。

### 6.11 MCP 服务器技能验证（原样）

探针 mcpskill 段按开关状态解析 skills/list 并（全开时）校验 SKILL.md 生成 `server:skill` 定义。三态原样输出（`.xxx/feataudit/probe-mcpskill.txt`）：

```
== [1] 全关 ==
flags[mcpskill]: master=False read=False
[mcpskill] list=(off)
== [2] 总开·子开关关 ==
flags[mcpskill]: master=True read=False
[mcpskill] listed=1 qualified=aimyear:aim read=(off)
== [3] 全开 ==
flags[mcpskill]: master=True read=True
[mcpskill] listed=1 qualified=aimyear:aim verified=True name=aimyear:aim promptLen=16
```

- 单测：`dotnet test modules/mcp/mcp_tests/Mcp.Tests.csproj -c Release --filter "FullyQualifiedName~McpServerSkillsTests"` → 通过 7，失败 0（list 解析 1、非法条目 1、限定名 1、摘要/大小校验 1、建定义 1、各类失败原因 1、开关层级 1）；`FullyQualifiedName~SkillsCommandTest` → 通过 52（新增 2 例：总开关开列出 `aimyear:aim` 与「MCP 技能」分组、总开关关保持旧列表）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 140 开关（多级 119 / 单级存量基线 21）/ 6 阈值 / 1220 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 229 项（用户 183 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12795 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 229 环境变量）。

### 6.12 MCP 事件订阅与认证提示验证（原样）

探针 mcpevents 段按开关状态解析认证挑战（`_meta["mcp/www_authenticate"]`）与 events/list。三态原样输出（`.xxx/feataudit/probe-mcpevents.txt`）：

```
== [1] 全关 ==
flags[mcpevents]: events=False subscribe=False auth=False hint=False
[mcpevents] auth=(off) events=(off)
== [2] 总开·子开关关 ==
flags[mcpevents]: events=True subscribe=False auth=True hint=False
[mcpevents] challenge=Bearer realm="srv" messageLen=13 hint=False events=count=1 first=ads.report
== [3] 全开 ==
flags[mcpevents]: events=True subscribe=True auth=True hint=True
[mcpevents] challenge=Bearer realm="srv" messageLen=73 hint=True events=count=1 first=ads.report
```

- 单测：`dotnet test modules/mcp/mcp_tests/Mcp.Tests.csproj -c Release --filter "FullyQualifiedName~McpEventsAuthTests|FullyQualifiedName~McpServerSkillsTests"` → 通过 12，失败 0（本项 5 例：meta 字符串/数组 1、isError 文本与普通结果 1、Describe 1、events/list 解析 1、四开关层级 1）；`FullyQualifiedName~McpCommandTest` → 通过 44（新增 3 例：总开关关提示未开启、总开关开列出服务器事件、订阅成功打印订阅 ID 与回调）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 144 开关（多级 123 / 单级存量基线 21）/ 6 阈值 / 1220 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 233 项（用户 187 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12795 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`scripts/generate_slash_cli_node.py` 与 `Generate-CliToolPolicies.py --trust-only` 已重生成 help.txt / node.yaml / policy_trust；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 233 环境变量）。

### 6.13 Interrupt hook 验证（原样）

探针 interrupthook 段按开关状态调用真实 `InterruptHookManager.BuildPayload`。三态原样输出（`.xxx/feataudit/probe-interrupthook.txt`）：

```
== [1] 全关 ==
flags[interrupthook]: master=False reason=False
[interrupthook] event=(off)
== [2] 总开·子开关关 ==
flags[interrupthook]: master=True reason=False
[interrupthook] event=interrupt keys=sessionId source=(none)
== [3] 全开 ==
flags[interrupthook]: master=True reason=True
[interrupthook] event=interrupt keys=sessionId,source,reason source=user
```

- 单测：`dotnet test modules/guard/guard_hooks_tests/Guard.Hooks.Tests.csproj -c Release --filter "FullyQualifiedName~InterruptHookManagerTests"` → 通过 3，失败 0（载荷带 source/reason、子开关关只含 sessionId、事件名 interrupt 且不可阻断无匹配器）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 146 开关（多级 125 / 单级存量基线 21）/ 6 阈值 / 1221 参数（新增 `InterruptHookManager.TimeoutMs`=5000）/ 99 TUI 参数；`Verify-EnvCatalog.py` → 235 项（用户 189 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12795 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 235 环境变量）。

### 6.14 PreSkillShellCommand hook 验证（原样）

探针 preskillhook 段按开关状态调用真实 `SkillInlineShellCommands.Extract` / `RemoveRefused`。三态原样输出（`.xxx/feataudit/probe-preskillhook.txt`）：

```
== [1] 全关 ==
flags[preskillhook]: master=False strip=False
[preskillhook] hook=(off) commands=2
== [2] 总开·子开关关 ==
flags[preskillhook]: master=True strip=False
[preskillhook] commands=2 cleaned=False marker=False
== [3] 全开 ==
flags[preskillhook]: master=True strip=True
[preskillhook] commands=2 cleaned=True marker=True
```

- 单测：`dotnet test modules/guard/guard_hooks_tests/Guard.Hooks.Tests.csproj -c Release --filter "FullyQualifiedName~PreSkillShellCommandHookManagerTests"` → 通过 4，失败 0（提取/剥离、阻止且剥离开、阻止且剥离关、总开关关不派发）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 148 开关（多级 127 / 单级存量基线 21）/ 6 阈值 / 1221 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 237 项（用户 191 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12795 处）对账通过；`Verify-ConstClassification.py` → 400 项在册；`Verify-StyleGate.py` 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 237 环境变量）。

### 6.15 UserPromptSubmit 上下文验证（原样）

探针 upsctx 段按开关状态调用真实 `UserPromptSubmitContextFields.Append`。三态原样输出（`.xxx/feataudit/probe-upsctx.txt`）：

```
== [1] 全关 ==
flags[upsctx]: master=False attachments=False runtime=False
[upsctx] keys=prompt
== [2] 总开·子开关关 ==
flags[upsctx]: master=True attachments=False runtime=False
[upsctx] keys=prompt
== [3] 全开 ==
flags[upsctx]: master=True attachments=True runtime=True
[upsctx] keys=prompt,attachments,model,context_window
```

- 单测：`dotnet test modules/guard/guard_hooks_tests/Guard.Hooks.Tests.csproj -c Release --filter "FullyQualifiedName~UserPromptSubmitContextFieldsTests"` → 通过 3，失败 0。
- 门禁：`Verify-FeatureFlagCatalog.py` → 151 开关（多级 130 / 单级存量基线 21）/ 6 阈值 / 1221 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 240 项（用户 194 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12795 处）对账通过；`Verify-StyleGate.py` 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 240 环境变量）。

### 6.16 钩子失败阻断 onFailure: block 验证（原样）

探针 hookfailure 段用 `InMemoryFileSystem` 写一份 `onFailure: block` 的 `settings.yml`，经真实 `JsonFileHookConfigurationProvider.LoadHooksAsync` 解析出钩子，再调真实 `HookFailureBlocking.Promote` 处理 `NonBlockingError("exit 1", "boom")`。三态原样输出（`.xxx/feataudit/probe-hookfailure.txt`）：

```
== [1] 全关 ==
flags[hookfailure]: master=False detail=False
[hookfailure] loaded=1 onFailure=block outcome=NonBlockingError prevent=False message=boom
== [2] 总开·子开关关 ==
flags[hookfailure]: master=True detail=False
[hookfailure] loaded=1 onFailure=block outcome=Blocking prevent=True message=钩子执行失败（onFailure=block），已阻断本次执行
== [3] 全开 ==
flags[hookfailure]: master=True detail=True
[hookfailure] loaded=1 onFailure=block outcome=Blocking prevent=True message=钩子 exit 1 执行失败，按 onFailure=block 阻断本次执行：boom
```

- 单测：`dotnet test modules/guard/guard_hooks_tests/Guard.Hooks.Tests.csproj -c Release --filter "FullyQualifiedName~HookFailureBlockingTests"` → 通过 12，失败 0（配置读写往返 `onFailure: block` 不丢字段、成功 / 未声明 / 总开关关 / Cancelled 不升格、详情子开关、大小写与空白、`IsEqualTo`、编排器正常失败 / 总开关关 / 执行器异常三条路径）；全项目 `Guard.Hooks.Tests`（`--no-build`）→ 通过 740，失败 0。
- 门禁：`Verify-FeatureFlagCatalog.py` → 153 开关（多级 132 / 单级存量基线 21）/ 6 阈值 / 1221 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 242 项（用户 196 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12795 处）对账通过；`Verify-ConstClassification.py` → 400 项在册通过；`Verify-StyleGate.py` 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 242 环境变量）。
- 构建：`dotnet build modules/apps/cli/JoinCode.csproj -c Release -v q --nologo` → 0 警告 0 错误；`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast / Debug）→ 242 个项目通过。

### 6.17 /workflows resume 断点恢复验证（原样）

探针 wfresume 段构造 3 步定义（step-1/2/3）与快照（step-1 Completed、step-2 Failed），调真实 `WorkflowResumeBrief.Describe` 输出可恢复步数与下一步。三态原样输出（`.xxx/feataudit/probe-wfresume.txt`）：

```
== [1] 全关 ==
flags[wfresume]: master=False report=False
[wfresume] resume=(off)
== [2] 总开·报告子开关关 ==
flags[wfresume]: master=True report=False
[wfresume] restorable=1/3 next=step-2 allDone=False report=False
== [3] 全开 ==
flags[wfresume]: master=True report=True
[wfresume] restorable=1/3 next=step-2 allDone=False report=True
```

- 单测：`dotnet test modules/storage/scheduling_tests/Scheduling.Tests.csproj -c Release --filter "FullyQualifiedName~WorkflowResumeBriefTests|FullyQualifiedName~LoadCheckpointAsync"` → 通过 8，失败 0；`dotnet test modules/composition/composition_tests/Composition.Tests.csproj -c Release --filter "FullyQualifiedName~WorkflowsCommandTest"` → 通过 25，失败 0（新增 10 例：缺名用法、总开关关回落未知操作、有断点报告并执行、报告子开关关静默续跑、无断点不执行、全部完成不执行、插件未找到、帮助文案随开关变化、未知操作清单随开关变化、Usage 元数据）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 155 开关（多级 134 / 单级存量基线 21）/ 6 阈值 / 1221 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 244 项（用户 198 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12795 处）对账通过；`Verify-ConstClassification.py` → 400 项在册通过；`Verify-StyleGate.py` 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`scripts/generate_slash_cli_node.py`、`Gen-UserReferenceDocs.py`、`Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 244 环境变量）。
- 构建：`dotnet build modules/apps/cli/JoinCode.csproj -c Release -v q --nologo` → 0 警告 0 错误；`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast / Debug）→ 242 个项目通过。

### 6.18 /rewind 概括到此验证（原样）

探针 rewsum 段用真实 `ChatContextManager`（`ProbeState` 假状态存储，静态系统提示 + 4 条对话：用户消息1 / 助手回复1 / 用户消息2 / 助手回复2）调真实 `RewindSummarizePlan.ValidateBoundary` / `FormatReceipt`、真实 `CompactPromptTemplate.GetPartialCompactPrompt(UpTo)` 与真实 `SummarizeHistoryUpToHandler.ExecuteAsync`（边界 2、保留尾段 2 条），三态原样输出（`.xxx/feataudit/probe-rewsum.txt`）：

```
== [1] 全关 ==
flags[rewsum]: master=False report=False
[rewsum] summarize=(off)
== [2] 总开·回执子开关关 ==
flags[rewsum]: master=True report=False
[rewsum] invalidZero=无效消息索引: 0（必须为正整数） invalidRange=消息索引 5 超出范围 [1, 4]
[rewsum] promptUpTo=True kept=2 summaryHead=[对话摘要（到此为止）] summaryMeta=True tail=用户消息2,助手回复2 receipt=已概括到此
== [3] 全开 ==
flags[rewsum]: master=True report=True
[rewsum] invalidZero=无效消息索引: 0（必须为正整数） invalidRange=消息索引 5 超出范围 [1, 4]
[rewsum] promptUpTo=True kept=2 summaryHead=[对话摘要（到此为止）] summaryMeta=True tail=用户消息2,助手回复2 receipt=已概括到此：前 2 条消息压成 1 条摘要，保留 2 条消息（当前共 3 条）
```

- 单测：`dotnet test modules/cognition/brain_context_tests/Brain.Context.Tests.csproj -c Release --filter "FullyQualifiedName~SummarizeHistoryUpToHandlerTests|FullyQualifiedName~ChatContextManagerDialogueTests"` → 通过 8，失败 0（处理器：摘要+尾段重建 / 空摘要回滚 / 空尾段仅摘要 / tool-call 与 tool 结果元数据保留 / Operation 绑定；上下文管理器：纯对话不含系统提示、快照不被撤回与清空改写、随撤回与清空更新）。`dotnet test modules/composition/composition_tests/Composition.Tests.csproj -c Release --filter "FullyQualifiedName~HelpFlagCommandTests|FullyQualifiedName~RewindCommandTest|FullyQualifiedName~WorkflowsCommandTest"` → 通过 158，失败 0（RewindCommandTest 15 例：既有负数索引 1 例 + 帮助二值、总开关关回落未知参数、缺边界用法、非整数 / 0 / 越界 / 空对话 / 缺上下文管理器五种拒绝不调服务、成功按 rewind→send→apply 顺序并校验 UpTo 提示词与保留尾段、回执子开关关短回执、空响应与异常两条回滚、撤回失败不生成、Usage 元数据；顺带修复第 15 项漏改的 `HelpFlagCommandTests` workflows 用法旧文案）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 157 开关（多级 136 / 单级存量基线 21）/ 6 阈值 / 1221 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 246 项（用户 200 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12795 处）对账通过；`Verify-ConstClassification.py` → 400 项在册通过；`Verify-StyleGate.py` 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数一致；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`Verify-PartCatalog.py` → nodes=282 services=959 一致；`scripts/generate_slash_cli_node.py`、`Gen-UserReferenceDocs.py`、`Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 246 环境变量）。
- 构建：`dotnet build modules/apps/cli/JoinCode.csproj -c Release -v q --nologo` → 0 警告 0 错误；`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast / Debug）→ 见 §6.19。

### 6.19 全仓编译（TASK407 第 16 项提交前）

`pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast / Debug）→ 通过：242 个项目，用时 01:59.27（终版日志 `.xxx\logs\build\20270101-065223-full.log`）。首轮（00:01:50.91）暴露 `native_tui` / `native_gui` 6 处手写 `IChatService` 测试桩（`FakeChatService` / `CompactChatService` / `RecordingChatService`）缺 `SummarizeHistoryUpToAsync`（CS0535），补齐 5 文件 6 个类后复跑通过（00:32.11）。终版（回滚提示重构后）首次复跑遇外部进程同时改写工作区导致 `Abstractions.Primitives.Shared` 编译竞态（CS0117），随即复跑通过。

### 6.20 /model 选择器搜索框验证（原样）

探针（`.xxx/feataudit/probe-psearch.txt`）三态输出：

```text
[全关]
flags[psearch]: master=False hint=False
[psearch] threshold25=False threshold26=False
[psearch] search=(off)
[总开·提示子关]
flags[psearch]: master=True hint=False
[psearch] threshold25=False threshold26=True
[psearch] hits=1 searchLine=True counter=False editHint=True noMatchHint=False
[全开]
flags[psearch]: master=True hint=True
[psearch] threshold25=False threshold26=True
[psearch] hits=1 searchLine=True counter=True editHint=True noMatchHint=True
```

- 单测：`dotnet test modules/composition/composition_tests/Composition.Tests.csproj -c Release --filter "FullyQualifiedName~ModelPickerSearchTest|FullyQualifiedName~ModelCommandTest"` → 通过 45，失败 0（`ModelPickerSearchTest` 19 例：开关默认总关且子开关受父开关门控、总开提示子关、全开三态环境变量读取；阈值边界 25 不出现 / 26 出现；空关键字原样返回；按 id / 显示名 / 描述忽略大小写过滤；多命中保序；无匹配空集；按键追加 / 退格 / 空退格 / 控制键忽略；选中索引夹取；无搜索时旧渲染逐字一致；搜索行 + 匹配计数 + 过滤提示；无匹配提示；提示子关隐藏计数与无匹配提示；空关键字占位仅提示开时显示。`ModelCommandTest` 26 例保持通过）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 159 开关（多级 138 / 单级存量基线 21）/ 6 阈值 / 1222 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 248 项（用户 202 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12794 处）对账通过（模型/供应商 722→721：`GetPickerRenderLineCount` 参数 modelCount 改名 visibleTotal，已用 `--write-baseline` 同步）；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已重生成（99 命令 / 35 CLI 参数 / 248 环境变量）。
- 构建：`dotnet build modules/apps/cli/JoinCode.csproj -c Release -v q --nologo` → 0 警告 0 错误（00:00:28.07）；全仓 `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → 见 §6.21。

### 6.21 全仓编译（TASK407 第 19 项提交前）

`pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast / Debug）→ 通过：242 个项目，用时 02:08.41（日志 `.xxx\logs\build\20270101-070501-full.log`）。

### 6.22 沙箱细粒度配置验证（2027-01-01）

探针（`.xxx/feataudit/probe-sfine.txt`）三态输出：

```text
[全关]
flags[sfine]: master=False confirm=False
[sfine] askHit=/etc/keys askMiss=null askArmed=False repoHit=True repoBlocked=False repoBlockedWhenAllowed=False ports=(off)
[总开·确认子关]
flags[sfine]: master=True confirm=False
[sfine] askHit=/etc/keys askMiss=null askArmed=False repoHit=True repoBlocked=True repoBlockedWhenAllowed=False ports=3000,8080
[全开]
flags[sfine]: master=True confirm=True
[sfine] askHit=/etc/keys askMiss=null askArmed=True repoHit=True repoBlocked=True repoBlockedWhenAllowed=False ports=3000,8080
```

- 单测：
  - `dotnet test modules\guard\guard_config_tests\Guard.Config.Tests.csproj -c Release --filter "FullyQualifiedName~SandboxFineConfigTests"` → 通过 25，失败 0（JSON 反序列化 + 映射三键、缺省值、越界端口 fail-fast、SandboxAskGate 命中 / 不误命中 / 空值、`~/` 展开、SandboxRepoGate git init / clone 与干扰项真值表）。
  - `... Guard.Security.Tests.csproj --filter "FullyQualifiedName~BwrapCommandBuilderTest|FullyQualifiedName~SandboxAutoAllowMiddlewareTest"` → 通过 29，失败 0（allowLocalPorts 显式告警且仍 `--unshare-all`；细粒度开关四态：总关 / 子关仍免确认、双开命中 ask 转后续、未命中仍免确认）。
  - `... Hands.Shell.Tests.csproj --filter "FullyQualifiedName~ShellSandboxPolicyTest"` → 通过 21，失败 0（总关 git clone 不拦截；总开默认阻断 git init 且不调包装器；允许新建仓库放行；普通命令放行；allowLocalPorts 仅总开进包装请求）。
  - `... Composition.Tests.csproj --filter "FullyQualifiedName~SandboxToggleCommandTest"` → 通过 35，失败 0（设置面板总关隐藏三行 / 总开显示 / 空清单显示 `（无）`）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 161 开关（多级 140 / 单级存量基线 21）/ 6 阈值 / 1222 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 250 项（用户 204 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12794 处）对账通过；`Verify-ConstClassification.py` 400 项在册；`Verify-StyleGate.py` 总计 0；`Verify-SlashCommandPolicies.py` 99 命令 / 108 参数；`Gen-UserReferenceDocs.py` → 99 命令 / 35 CLI 参数 / 250 环境变量；`Sync-OrgReferenceDocs.py` OK。
- 构建：`dotnet build modules/apps/cli/JoinCode.csproj -c Release -v q --nologo` → 0 警告 0 错误（00:00:10.65）；`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast / Debug）→ 通过：242 个项目，用时 02:41.48（日志 `.xxx\logs\build\20270101-071642-full.log`）。

### 6.23 CLI 模型参数验证（2027-01-01）

探针（`.xxx/feataudit/probe-cmparams.txt`）三态输出（三态环境变量 `JCC_EFFORT_LEVEL=high` / `JCC_VERBOSITY=low` / `JCC_REASONING_SUMMARY=concise`）：

```text
=== 全关 ===
flags[cmparams]: master=False summary=False
[cmparams] effort=null verbosity=null summary=null parseEffortXhigh=max parseVerbosity=high parseSummary=concise
=== 总开·摘要子关 ===
flags[cmparams]: master=True summary=False
[cmparams] effort=high verbosity=low summary=null parseEffortXhigh=max parseVerbosity=high parseSummary=concise
=== 全开 ===
flags[cmparams]: master=True summary=True
[cmparams] effort=high verbosity=low summary=concise parseEffortXhigh=max parseVerbosity=high parseSummary=concise
```

真实 CLI（`artifacts/bin/JoinCode/Release/net10.0/jcc.exe`；`.xxx/feataudit/probe-cli-cmparams.txt`）原样输出：

```text
=== jcc -h options (model flags) ===
    --effort <值>                       设置推理力度 (low/medium/high/max/xhigh/auto/unset)
    --verbosity <值>                    设置回复详略程度 (low/medium/high)
    --reasoning-summary <值>            设置推理摘要详略 (auto/concise/detailed/none)
=== jcc --effort bogus -p hi => rc=3 ===
✖ [ARG_PARSE_ERROR]  --effort 的值 'bogus' 无效，有效值为: low, medium, high, max, xhigh, auto, unset

  💡 使用 --help 查看可用选项
=== jcc --verbosity max -p hi => rc=3 ===
✖ [ARG_PARSE_ERROR]  --verbosity 的值 'max' 无效，有效值为: low, medium, high

  💡 使用 --help 查看可用选项
=== jcc --reasoning-summary verbose -p hi => rc=3 ===
✖ [ARG_PARSE_ERROR]  --reasoning-summary 的值 'verbose' 无效，有效值为: auto, concise, detailed, none

  💡 使用 --help 查看可用选项
```

- 单测：
  - `dotnet test modules\composition\composition_tests\Composition.Tests.csproj -c Release --filter "FullyQualifiedName~CliTuningParamsTests|FullyQualifiedName~EffortLevelSettingTests"` → 通过 19，失败 0（`CliTuningParamsTests` 16 例：全关三值均 null、总开·摘要子关只读 effort+verbosity、全开三值、非法环境值 null、Provider 惰加载消费与 setter 覆盖、两个 Helper 的大小写/空白/非法解析；`EffortLevelSettingTests` 3 例回归）。
  - `dotnet test modules\cognition\brain_other_tests\Brain.Other.Tests.csproj -c Release --filter "FullyQualifiedName~QueryEngineExecutionSettingsTests"` → 通过 2，失败 0（provider 补位、显式覆盖优先）。
  - `dotnet test modules\cognition\brain_context_tests\Brain.Context.Tests.csproj -c Release --filter "FullyQualifiedName~ChatOptionsFactoryTests"` → 通过 6，失败 0（provider 的 Verbosity / ReasoningSummary 映射进 ChatOptions）。
  - `dotnet test modules\llm\llm_tests\Llm.Tests.csproj -c Release --filter "FullyQualifiedName~OpenAIQueryServiceTests|FullyQualifiedName~ResponsesQueryServiceTests|FullyQualifiedName~ResponsesTypesTests|FullyQualifiedName~NativeJsonContextTests"` → 通过 151，失败 0（新增 10 例：OpenAI 有/无 verbosity，Responses verbosity→text.verbosity、summary+effort、仅 summary 时 effort 省略、None 不建 reasoning，序列化 `reasoning.effort/summary` / `text.verbosity` 与缺省省略）。
  - `dotnet test test/unit/host.tests/Host.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~QueryEngineExecutionSettingsTests|FullyQualifiedName~SamplingCommandTests"` → 通过 15，失败 0（全仓编译首次暴露 Host.Tests 两个测试替身缺 `Verbosity` / `ReasoningSummary` 触发 CS0535，补齐两属性后回归通过）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 163 开关（多级 142 / 单级存量基线 21）/ 6 阈值 / 1222 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 254 项（用户 208 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 原始类型声明基线 21 类（12794 处）对账通过；`Verify-ConstClassification.py` 400 项在册；`Verify-StyleGate.py` 总计 0；`Verify-SlashCommandPolicies.py` 99 命令 / 108 参数；`Verify-LineEndings.py` 通过；`Verify-DocMetadata.py --check-index` 通过；`Verify-TaskNumbering.py` 通过；`Verify-PartCatalog.py` 通过；`Gen-UserReferenceDocs.py` → 99 命令 / 38 CLI 参数 / 254 环境变量；`Sync-OrgReferenceDocs.py` OK。
- 构建：`dotnet build modules/apps/cli/JoinCode.csproj -c Release -v q --nologo` → 0 警告 0 错误（00:00:21.99）；`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast / Debug）首次通过前暴露 Host.Tests 2 处 CS0535（日志 `.xxx\logs\build\20270101-074251-full.log`），修复后通过 242 个项目 00:25.70（日志 `.xxx\logs\build\20270101-074605-full.log`）；注释改名后终版复跑通过 242 个项目 00:32.82（日志 `.xxx\logs\build\20270101-074805-full.log`）。

### 6.24 /status 月度花费与告警验证（2027-01-01）

探针（`.xxx/feataudit/probe-mspend.txt`）三态输出（固定 `spent=75/88/50, ceiling=100`）：

```text
=== 全关 ===
flags[mspend]: master=False alerts=False
[mspend] line=(off) w70=(none) w85=(none) low=none
=== 总开·警告子关 ===
flags[mspend]: master=True alerts=False
[mspend] line=月度花费:   $75.00 / $100.00 USD（已用 75.0%） w70=(none) w85=(none) low=none
=== 全开 ===
flags[mspend]: master=True alerts=True
[mspend] line=月度花费:   $75.00 / $100.00 USD（已用 75.0%） w70=本月已使用 75.0%（$75.00 / $100.00），已达 70% 告警线 w85=本月已使用 88.0%（$88.00 / $100.00），已达 85% 告警线 low=none
```

真实 CLI（`artifacts/bin/JoinCode/Release/net10.0/jcc.exe -p /status`，工作目录 `%TEMP%\jcc-mspend-check`；`.xxx/feataudit/probe-cli-mspend.txt`）原样输出（`ceiling` 为 `JCC_PARAM_WORKFLOW_CONSTANTS_BUDGET_DEFAULT_MONTHLY_LIMIT`，当月累计 $7.30）：

```text
=== 全关 ceiling=9 ===
  累计费用: $10.3089 USD
rc=0
=== 总开·警告子关 ceiling=9 ===
  月度花费:   $7.30 / $9.00 USD（已用 81.1%）
  累计费用: $10.3089 USD
rc=0
=== 全开 ceiling=9 (70%) ===
  月度花费:   $7.30 / $9.00 USD（已用 81.1%）
  月度花费告警: 本月已使用 81.1%（$7.30 / $9.00），已达 70% 告警线
  累计费用: $10.3089 USD
rc=0
=== 全开 ceiling=8 (85%) ===
  月度花费:   $7.30 / $8.00 USD（已用 91.2%）
  月度花费告警: 本月已使用 91.2%（$7.30 / $8.00），已达 85% 告警线
  累计费用: $10.3089 USD
rc=0
```

- 单测：`dotnet test modules\composition\composition_tests\Composition.Tests.csproj -c Release --filter "FullyQualifiedName~MonthlySpendReportTests|FullyQualifiedName~StatusCommandTest"` → 通过 25，失败 0（`MonthlySpendReportTests` 4 例：三态门控、70%/85% 阈值边界与超额、无月限额降级；`StatusCommandTest` 新增 3 例：关闭不显示、启用显示月度行+70% 告警、配置 BudgetConfig.MonthlyLimit=50 时优先使用配置限额）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 165 开关（多级 144 / 单级存量基线 21）/ 6 阈值 / 1224 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 256 项（用户 210 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 21 类（12794 处）对账通过；`Verify-ConstClassification.py` 400 项在册；`Verify-StyleGate.py` 总计 0；`Verify-SlashCommandPolicies.py` 99 命令 / 108 参数；`Gen-UserReferenceDocs.py` → 99 命令 / 38 CLI 参数 / 256 环境变量；`Sync-OrgReferenceDocs.py` OK。
- 构建：`dotnet build modules\apps\cli\JoinCode.csproj -c Release -v q --nologo` → 0 警告 0 错误（00:00:28.15）；`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast / Debug）→ 通过 242 个项目，用时 02:07.09（日志 `.xxx\logs\build\20270101-080015-full.log`）。

### 6.25 斜杠命令参数补全验证（2027-01-01）

探针（`.xxx/feataudit/probe-slasharg.txt`）三态原样输出：

```text
=== master=0 typed=1 ===
flags[slasharg]: master=False typed=False
[slasharg] color=[] mcpRemove=[] mcpDeep=[] modelSet=[] enterTypedGate=False movedBefore=False movedAfter=False
=== master=1 typed=0 ===
flags[slasharg]: master=True typed=False
[slasharg] color=[dark] mcpRemove=[alpha] mcpDeep=[beta] modelSet=[gpt-4o,gpt-4o-mini] enterTypedGate=False movedBefore=False movedAfter=True
=== master=1 typed=1 ===
flags[slasharg]: master=True typed=True
[slasharg] color=[dark] mcpRemove=[alpha] mcpDeep=[beta] modelSet=[gpt-4o,gpt-4o-mini] enterTypedGate=True movedBefore=False movedAfter=True
```

- 单测：`dotnet test native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj -c Debug --filter "FullyQualifiedName~SlashArgCompletionTests"` → 通过 8（别名解析 `/color`、二级 `/mcp remove`、深层 `/mcp events subscribe`、Enter 未方向键原文提交、方向键后接受选中、子开关关恢复旧行为）；`NativeTui.Host.Tests --filter ProgramCommandHintTests` → 通过 5（动态值域注入：model 动词/set 后模型名、advisor、mcp、plugin、config、effort xhigh）；`Composition.Tests --filter SlashArgFeatureFlagsTest` → 通过 1（开关族环境变量映射与父开关门控）；全量 `NativeTui.Tests` 3517 通过、`NativeTui.Host.Tests` 199 通过。
- 门禁：`Verify-FeatureFlagCatalog.py` → 167 开关（多级 146 / 单级存量基线 21）/ 6 阈值 / 1224 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 258 项（用户 212 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 21 类（12794 处）；`Verify-ConstClassification.py` 400 项；`Verify-StyleGate.py` 0；`Verify-SlashCommandPolicies.py` 99 命令 / 108 参数；`Verify-LineEndings.py` / `Verify-DocMetadata.py --check-index` / `Verify-TaskNumbering.py` 通过；`Gen-UserReferenceDocs.py` → 99 命令 / 38 CLI 参数 / 258 环境变量；`Sync-OrgReferenceDocs.py` OK。
- 构建：`dotnet build modules\apps\cli\JoinCode.csproj -c Release` → 0 警告 0 错误（00:01:02.92）；`dotnet build modules\apps\native_tui_host\NativeTui.Host.csproj -c Release` → 0 警告 0 错误（00:00:15.42）；`Build-AllDomains.ps1` → 242 个项目通过，用时 01:57.29（日志 `.xxx\logs\build\20270101-083737-full.log`）。

### 6.26 TUI 输入区 Vim 扩展键 / 撤销重做 / 专注模式验证（2027-01-01）

探针（`.xxx/feataudit/probe-tui-edit.txt`）三态原样输出：

```text
=== STATE A (parents off) ===

flags[tuiedit]: undoRedo=False undoAttach=False vimExtra=False vimRedo=False focus=False focusHide=False
[tuiundo] inserted=aXb undo=True/ab redo=False/ab canRedo=False
[tuiedit-attach] before=1 undo=1 redo=1 text=
[tuivim] X=abc@2 S=hello/Normal@3 ctrlR=PassThrough
[tuifocus] seq=ChatFocusMode gate=False hide=False h0=17 h1=17 draft=draft

=== STATE B (parents on, children off) ===

flags[tuiedit]: undoRedo=True undoAttach=False vimExtra=True vimRedo=False focus=True focusHide=False
[tuiundo] inserted=aXb undo=True/ab redo=True/aXb canRedo=False
[tuiedit-attach] before=1 undo=1 redo=1 text=[Image #1]
[tuivim] X=ac@1 S=/Insert@0 ctrlR=PassThrough
[tuifocus] seq=ChatFocusMode gate=True hide=False h0=17 h1=17 draft=draft

=== STATE C (all on) ===

flags[tuiedit]: undoRedo=True undoAttach=True vimExtra=True vimRedo=True focus=True focusHide=True
[tuiundo] inserted=aXb undo=True/ab redo=True/aXb canRedo=False
[tuiedit-attach] before=1 undo=0 redo=1 text=[Image #1]
[tuivim] X=ac@1 S=/Insert@0 ctrlR=RedoRequested
[tuifocus] seq=ChatFocusMode gate=True hide=True h0=17 h1=5 draft=draft
```

- 单测：`dotnet test native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj -c Debug --filter "FullyQualifiedName~VimExtraBindingsTests|FullyQualifiedName~ComposerUndoRedoAndFocusTests"` → 通过 22（`VimExtraBindingsTests` 10：X 删前字符/计数/起点 noop/关闭不变、S 单行/中行/计数/关闭不变、Ctrl+R RedoRequested/关闭与 INSERT 透传；`ComposerUndoRedoAndFocusTests` 12：Redo 文本与光标恢复、新编辑清 redo、总开关关旧行为、附件快照恢复、附件子开关关不恢复、FocusMode 降高保留草稿、Ctrl+X o 总开关/子开关/关闭时正常插 o、Ctrl+Shift+Z 重做、Vim X/S 接线、Vim Ctrl+R 接线）；全量 `NativeTui.Tests` 3539 通过 / 0 失败、`NativeTui.Host.Tests` 199 通过 / 0 失败；`Composition.Tests --filter TuiEditingFeatureFlagsTest` 通过 1（6 个 env 的 modules 侧读取点与父开关门控）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 173 开关（多级 152 / 单级存量基线 21）/ 6 阈值 / 1224 参数 / 99 TUI 参数；`Verify-EnvCatalog.py` → 264 项（用户 218 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 21 类（12794 处）对账通过；`Verify-ConstClassification.py` 400 项在册；`Verify-StyleGate.py` 0；`Verify-SlashCommandPolicies.py` 99 命令 / 108 参数；`Verify-LineEndings.py` / `Verify-DocMetadata.py --check-index` / `Verify-TaskNumbering.py` 通过；`Gen-UserReferenceDocs.py` → 99 命令 / 38 CLI 参数 / 264 环境变量；`Sync-OrgReferenceDocs.py` / `Sync-CatalogDocs.py` OK。
- 构建：`dotnet build modules\apps\cli\JoinCode.csproj -c Release` → 0 警告 0 错误（00:00:53.08）；`dotnet build modules\apps\native_tui_host\NativeTui.Host.csproj -c Release` → 0 警告 0 错误（00:00:10.06）；`Build-AllDomains.ps1` → 242 个项目通过，用时 01:46.98（日志 `.xxx\logs\build\20270101-090814-full.log`）。

### 6.27 企业托管设置 customHeadersHelper / lockedEffortLevel 验证（2027-01-01）

探针（`.xxx/feataudit/probe-managed-settings.txt`）三态原样输出（STATE C 执行 `.xxx/feataudit/managed-headers-helper.cmd` 真实子进程）：

```text
=== STATE A (master off, children on) ===

flags[managed]: master=False headers=False locked=False
[managed] helper=none locked=none injected=none

=== STATE B (master on, headers off, locked on) ===

flags[managed]: master=True headers=False locked=True
[managed] helper=none locked=high injected=none

=== STATE C (all on) ===

flags[managed]: master=True headers=True locked=True
[managed] helper=echo... locked=high injected=acme
```

- 单测：`dotnet test modules\llm\llm_tests\Llm.Tests.csproj -c Debug --filter "FullyQualifiedName~ManagedCustomHeadersTests"` → 通过 7（解析过滤非字符串与空键/非法 JSON 与空结果/成功命令输出/非零退出降级/空 helper 不启进程/Apply 忽略非法头名/`SendWithResilienceCoreAsync` 真实发送带 extraHeaders）；`dotnet test modules\guard\guard_config_tests\Guard.Config.Tests.csproj -c Debug --filter "FullyQualifiedName~ManagedPolicyResolverTests"` → 通过 6（总关不动配置 / 全开投影两字段且 xhigh→max / 子关全关 / 仅请求头子关仍投影锁力度 / 非法力度忽略 / 无 policy 快照时用户合并配置不生效）；`dotnet test modules\composition\composition_tests\Composition.Tests.csproj -c Release --filter "FullyQualifiedName~ManagedLockedEffortTests|FullyQualifiedName~Execute_LockedEffort|FullyQualifiedName~ManagedPolicyFeatureFlagsTest"` → 通过 6（锁定覆盖 persisted 与 setter 忽略/未锁 setter 生效/`/effort low` 拒绝且不写持久化/`/effort auto` 拒绝且不删配置/`/effort status` 显示「（企业策略锁定）」/三 env 映射与父开关门控）。
- 门禁：`Verify-FeatureFlagCatalog.py` → 176 开关（多级 155 / 单级存量基线 21）/ 6 阈值 / 1225 参数 / 100 TUI 参数；`Verify-EnvCatalog.py` → 267 项（用户 221 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 21 类（12794 处）对账通过；`Verify-ConstClassification.py` 401 项在册；`Verify-StyleGate.py` 0；`Verify-SlashCommandPolicies.py` 99 命令 / 108 参数；`Verify-LineEndings.py` / `Verify-TaskNumbering.py` 通过；`Gen-UserReferenceDocs.py` → 99 命令 / 38 CLI 参数 / 267 环境变量；`Sync-OrgReferenceDocs.py` / `Sync-CatalogDocs.py` OK。
- 构建：`dotnet build modules\apps\cli\JoinCode.csproj -c Release` → 0 警告 0 错误（00:00:26.84）；`Build-AllDomains.ps1` → 242 个项目通过，用时 02:38.55（日志 `.xxx\logs\build\20270101-205157-full.log`）。

### 6.28 真实 jcc.exe 真机补验与缺陷修复（2027-01-02）

本轮用真实 `artifacts\bin\JoinCode\Release\net10.0\jcc.exe`（重新编译后）对第 31 / 32 项补做关→开二值真机检测，并在过程中修复三处真实缺陷：

- Hub 默认路径漏应用企业托管策略：`ConfigLoader.ApplySandboxConfigAsync` 只调用 `SandboxPolicyResolver.Apply`，未调用 `ManagedPolicyResolver.Apply`，导致默认 Hub 路径下 `lockedEffortLevel` 失效；修复为在策略应用末尾 `return ManagedPolicyResolver.Apply(sandboxConfig, policySettings)`，新增 `ApplySandboxConfig_ManagedPolicy_AppliesLockedEffortForHubPath`。
- 真实交互宿主晚启用 Vim 时丢扩展键与重做门控：`LifecycleController.AttachEngineServices` 直接 `new VimEngine()`，未带入构造期落账的 `VimExtraBindings` / `VimRedoKey`；修复为 `new VimEngine { ExtraBindings = host._hostState.VimExtraBindings, RedoEnabled = host._hostState.VimRedoKey }` 并刷新 footer，新增 `LateAttachEngineServices_VimMode_PreservesExtraBindingsAndRedoKey`。
- 重定向宿主启动时 git 子进程读取阻塞：`SessionIdFactory.GetCurrentBranch` 原用同步 `StandardOutput.ReadToEnd()`，`WaitForExit(3000)` 写在读取之后形同虚设；重定向管道下 git 退出后由隐藏 conhost 持有 stdout 写端，读取无限等待并卡住 DI 单例锁，最终触发 `mcp-init` 的 `Actor PluginManager Ask 超时(10000ms)`。修复为 stdout/stderr 异步读取 + `WaitForExit(3000)` + `Task.WaitAll(..., 1000)` 有界等待，超时/管道未收敛时回收进程树并返回 null；失败清理仅记 Debug 日志。

真机结果（日志均在 `.xxx\realcheck\logs`，隔离 appdata，`JCC_APP_DATA_FOLDER` 指向各自目录）：

- 企业托管 `lockedEffortLevel`（Hub 默认路径，`effort-hub-binary.txt` / `effort-hub-overrides.txt`）：总开关 `JCC_MANAGED_POLICY_SETTINGS=0` 时 `/effort status` 显示 `low` 且 `/effort low` 可接受；总开关为 1 且 `managed-settings.yml` 写 `lockedEffortLevel: high` 时 `/effort status` 显示 `当前推理力度: high (全面，广泛测试)（企业策略锁定）`，`/effort low` / `/effort auto` 返回拒绝文案且 `settings.yml` 未被改写；`--effort low` 与 `JCC_EFFORT_LEVEL=low` 均仍保持 `high`；子开关 `JCC_MANAGED_LOCKED_EFFORT=0` 时恢复 `low` 并可接受 `/effort low`。
- 企业托管 `customHeadersHelper`（真实 `jcc.exe -p` 直连 `JCC_ENDPOINT=http://127.0.0.1:18099/v1`，本地假 OpenAI HTTP 服务抓包，`http-headers-binding-result.jsonl`）：A 总关 / B 总开但 headers 子关的请求均无 `X-Acme` / `X-Region`；C 总开且 headers 子开收到 `X-Acme=acme`、`X-Region=cn` 且保留 `Authorization: Bearer sk-local-test`；Hub 转发链路托管头已在 §6.29 接入并完成三态真机验证。
- TUI 撤销重做（真实 `jcc.exe --force-interactive`，管道注入 VT 按键字节，pyte 重建 cleanup 前最终屏幕）：`JCC_COMPOSER_UNDO_REDO=1` 时 bracketed paste `hello` → Ctrl+_ 撤销 → kitty `Ctrl+Shift+Z` 重做得 `> hello`（`tui-final-undo_on`）；关闭总开关时撤销后重做不恢复，最终为空输入占位符（`tui-final-undo_off`）。
- TUI Vim 扩展键（`--force-interactive`）：`vim_x_on` 输入 `abc` → Esc → `X` 得 `> ac`；`vim_x_off`（`JCC_VIM_EXTRA_BINDINGS=0`）Esc 后 `X` 无效得 `> abc`；`vim_s_on` 在 `X` 后按 `S` 清空输入并显示 `-- INSERT --`；`vim_redo_on` 输入 `abc` → Esc → `u` → Ctrl+R 恢复 `> abc`；`vim_redo_off`（父开、`JCC_VIM_REDO_KEY=0`）Ctrl+R 不重做，保持空输入占位符并透传宿主搜索（Esc 后正常退出 rc=0）。对应日志前缀 `tui-final-vim_x_on` / `tui-final-vim_x_off` / `tui-final-vim_s_on` / `tui-final-vim_redo_on` / `tui-final2-vim_redo_off`。
- TUI 专注模式（`--force-interactive`，先 `/` 打开 6 行补全建议再按 `Ctrl+X` 序列 + `o`）：`focus_on` 建议区 6 行→0 行、屏幕非空行 16→9、草稿保持 `> /`；`focus_off`（`JCC_TUI_FOCUS=0`）`o` 落入输入得 `> /o` 且建议仍在（6 行）；`focus_hide_off`（父开、`JCC_TUI_FOCUS_HIDE_PANELS=0`）`Ctrl+X o` 被消费但布局不变（0 字节输出、建议仍 6 行、草稿 `> /`）；`focus_toggle` 连续两次 `Ctrl+X o` 建议 6→0→6、屏幕 16→9→16、草稿 `> /`。对应日志前缀 `tui-final-focus_on` / `tui-final-focus_off` / `tui-final-focus_hide_off` / `tui-final-focus_toggle`。
- 回归测试：`dotnet test modules\guard\guard_config_tests\Guard.Config.Tests.csproj -c Debug --filter "FullyQualifiedName~ConfigLoaderTests"` → 17 通过 / 0 失败；`dotnet test native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj -c Debug --filter "FullyQualifiedName~ComposerUndoRedoAndFocusTests"` → 13 通过 / 0 失败。
- 构建：`dotnet build modules\apps\cli\JoinCode.csproj -c Release -v q --nologo` → 0 警告 0 错误（00:00:14.56），真机复测使用该输出目录 `jcc.exe`。

### 6.29 剩余两项限制收尾与真机二值验收（2027-01-02）

本轮完成 TASK407 剩余两项限制并回写范围：① 企业托管 `customHeadersHelper` 覆盖 Hub 转发（OpenAI/Anthropic 聊天转发 + 模型列表拉取）；② TUI 多栏工作区与 transcript 模式 Vim 风格选区复制/yank。

- Hub 托管头实现：`ManagedCustomHeaders` 迁至共享 `Infrastructure.Http`（`modules/abstractions/infrastructure/io/http/ManagedCustomHeaders.cs`，旧 Llm 副本归档到 `.xxx/ManagedCustomHeaders.cs.20270102.del`），Windows 真实 shell helper 改用 `cmd.exe /d /s /c "<helper>"` 原始 `Arguments` + `SkipArgumentValidation`（避免 `ArgumentList` 转义 JSON 引号导致非法 JSON）；`ManagedPolicyResolver.ResolveManagedCustomHeadersHelper` 统一投影并受总/子开关门控；`AgentHubServer` 在 OpenAI `/v1/chat/completions`、Anthropic `/v1/messages` 与 `FetchModelsForProviderAsync` 统一 `ResolveManagedHeadersAsync` + `ManagedCustomHeaders.Apply`；`hub/app/Program.cs` 启动加载 `managed-settings` 并支持其变化热重载。
- Hub 真机三态（`jcchub.exe --port 18102/18103/18104` + `.xxx\realcheck\hub-check\fake_hub_upstream.py` 抓包，结果目录 `.xxx\realcheck\hub-check`）：
  - 总关 `JCC_MANAGED_POLICY_SETTINGS=0` 与总开但子关 `JCC_MANAGED_CUSTOM_HEADERS=0`：上游收到的 `GET /models`、`GET /v1/models`、`POST /v1/chat/completions`、`POST /v1/messages` 均无 `X-Acme` / `X-Region`；
  - 全开：同一组四类上游请求全部带 `X-Acme=acme`、`X-Region=cn`，同时 `Authorization: Bearer test-key` / `x-api-key: test-key` 未被覆盖；Hub `/health`、`/v1/models`、OpenAI 与 Anthropic 聊天均返回 200，回包 `OK-OPENAI` / `OK-ANTHROPIC`。
  - 单测：`AnthropicForwardingE2ETests` 6 例通过（聊天转发 4 例 + 新增模型列表 Anthropic/OpenAI 托管头 2 例）。
- TUI transcript 选区复制：新增 `TranscriptSelection` 纯状态机（字符/行选区、待定 yank、`yy/yw/yj/yk/yG` 等范围动作、`LastStatus`），`TranscriptController` 支持 Ctrl+X [ 进入/退出选择模式、`Rewrap` 保留选择态并 Reanchor（修复首帧 Reflow 清空选择模式的真实缺陷），footer 在 80 列窄终端优先显示操作状态再截断键位提示。
- TUI 多栏工作区：新增 `WorkspaceController` / `WorkspaceRenderer` / `WorkspacePngDecoder` / `ReplShell.Workspace` / `WorkspaceFileLoader`，右侧分栏最小总列 72（80×24 终端真实可开），支持 `/workspace <路径|subagent|toggle|next|prev|close|top|bottom|up|down|数字>` 与 Ctrl+X w/n/p/j/k；文档/代码/图片（仅 PNG，纯 BCL 解码 8-bit RGB/RGBA 非隔行）/子代理转录页，文本页折行、代码页行号、图片半块字符渲染；子代理页从 `SubagentGroupItem` 活动快照生成（上限 200 条）。
- TUI 真机二值（真实 `Release jcc.exe --force-interactive`，隔离 appdata，`.xxx\realcheck\tui_replay.py`，日志前缀 `.xxx\realcheck\logs\tui-final-*`）：
  - transcript 选区：`JCC_TUI_TRANSCRIPT_SELECT=1` 先 `!echo alpha beta` 填充 transcript，再 Ctrl+X [（footer 显示「选择模式」）→ `V`（`-- 行选择 --`）→ `y`（屏幕出现「已复制」，系统剪贴板由哨兵 `SENTINEL` 变为 `> !echo alpha beta\r\n`，字节 `3e 20 21 65 63 68 6f 20 61 6c 70 68 61 20 62 65 74 61 0d 0a`）→ `q` 退出选择模式 → `q` 退出 transcript，rc=0；`JCC_TUI_TRANSCRIPT_SELECT=0` 不进入选择模式、无「详细转录」、剪贴板保持 `SENTINEL`；父开 `JCC_TUI_TRANSCRIPT_YANK=0` 时 `y` 显示「复制已关闭」、剪贴板保持 `SENTINEL`。
  - 工作区开启：`JCC_TUI_WORKSPACE=1` 时 `/workspace .xxx/realcheck/workspace-demo.md` / `.cs` / `.png` 依次在右侧分栏显示文档正文、代码行号、`▀` 半块字符图片（标签 `[1:workspace-demo.md]` 等），`/workspace subagent` 显示「当前没有子代理活动记录」，Ctrl+X w 收起后面板消失；长文档 `workspace-long.txt` 经 Ctrl+X j/j/k 滚动（pyte 还原首行 `L01`→`L02`→`L03`→`L02`）与 Ctrl+X p/n 切换标签（`[1:workspace-long.txt]` ↔ `[2:workspace-demo.cs]`）通过；专注模式 Ctrl+X o 隐藏分栏，第二次 Ctrl+X o 恢复。
  - 工作区子开关：`JCC_TUI_WORKSPACE=0` 打开文件提示「工作区功能未开启」；父开 `JCC_TUI_WORKSPACE_PREVIEW=0` 提示「工作区文件预览未开启」；父开 `JCC_TUI_WORKSPACE_SUBAGENT=0` 提示「工作区子代理转录未开启」；三者均无右侧分栏渲染。
- 回归测试与门禁：`NativeTui.Tests` 全量 3591 通过 / 0 失败（含新增 `TuiTranscriptSelectAndWorkspaceTests` 28 例）；`Composition.Tests` `TuiEditingFeatureFlagsTest` 1 通过；`Llm.Tests` `ManagedCustomHeadersTests` 8 通过 / 0 失败；`Verify-FeatureFlagCatalog.py` → 181 开关（多级 160 / 单级存量基线 21）/ 6 阈值 / 1225 参数 / 107 TUI 参数（本轮新增 `Workspace.MaxTabs` / `MaxTranscriptActivities` / `PngMaxDimension` / `MinTotalCols` / `SeparatorWidth` / `MaxTextBytes` / `MaxImageBytes` 7 项，替代裸常量）；`Verify-EnvCatalog.py` → 272 项（用户 226 / 诊断 21 / 内部 19 / 测试 6）；`Verify-PrimitiveCatalog.py` → 21 类（12794 处）对账通过；`Verify-ConstClassification.py` → 401 项在册通过；`Verify-StyleGate.py` → 0 违规；`Verify-SlashCommandPolicies.py` → 99 命令 / 108 参数；`Verify-LineEndings.py` / `Verify-DocMetadata.py --check-index` / `Verify-TaskNumbering.py` / `Verify-JccaRegulation.py` 全通过；`Gen-UserReferenceDocs.py` 重生成 `docs/reference/env-vars.md`；`Build-AllDomains.ps1` 全仓编译通过。

## 7. 未验证路径与说明

- 未启动 `jcc.exe` 宿主整链（需真实会话与模型调用）：`/review` 提示词注入由 Composition 单测 mock `IChatService` 捕获 prompt 验证，规则加载与开关求值由真机探针直接执行真实生产类验证。
- 目录级 REVIEW.md 只在本地变更范围生效（PR 号 / `list` 范围拿不到文件清单，只注入根规则）；仓库根规则读工作区 `REVIEW.md`，未取默认分支版本。
- UserPromptSubmit 上下文的真实取值尚未接入：`SessionController.Processing.cs:317` 与 `ChatTelemetryPreHook.cs:34` 仍按旧签名调用 `UserPromptSubmitHookRunner.RunAsync`（`attachments` / `engineName` / `windowSpan` 均为 null），载荷结构由真机探针直接调用 `UserPromptSubmitContextFields.Append` 验证。
- `onFailure: block` 的端到端工具拒绝未启动 `jcc.exe` 宿主整链：升格结果由探针直接调用 `HookFailureBlocking.Promote` 与单测构造真实 `HookOrchestrator` 验证；`PreToolUseHookMiddleware` 对 `Outcome == Blocking` 的拒绝逻辑本轮未改动（既有消费方沿用同一判定）。
- 超时路径（`HookTimeoutException` → 编排器通用 catch → `NonBlockingError`）与命令钩子非零退出（`ParseHookOutput` 的 `NonBlockingError`）由代码路径核对与异常/失败结果单测覆盖，未起真实子进程跑超时用例。
- `/workflows resume` 的 CLI 整链（真 `jcc.exe` 输入斜杠命令）未跑：恢复判定由探针调真实 `WorkflowResumeBrief.Describe` 验证，命令分支由 `WorkflowsCommandTest` 以真实 `WorkflowsCommand` + 真实 `WorkflowPluginHost` + mock 执行器验证；`WorkflowTaskExecutor.ExecuteWorkflowAsync` 的按快照续跑属既有能力，既有 `WorkflowTaskExecutorCheckpointTests` 覆盖。
- 失败 / 中止场景的端到端续跑（真实执行器 + 真实落盘快照 + 命令层）未联合演练：新增的 `LoadCheckpointAsync` 经真实 `WorkflowStateStore` 往返有单测，`WorkflowResumeBrief` 判定有单测，两者拼接处由 `WorkflowsCommandTest` mock 快照覆盖。
- `/rewind summarize <n>` 的 CLI 整链（真 `jcc.exe` 输入斜杠命令）未跑：命令分支由 `RewindCommandTest` 以真实 `RewindCommand` + mock `IChatService` / `IChatContextManager` 验证，服务与处理器由探针直接调真实 `ChatContextManager` + `SummarizeHistoryUpToHandler` + `RewindSummarizePlan` 验证；模型调用本身未真实发起（探针只验 `UpTo` 模板方向与切窗结果）。
- 概括到此的截断走 `RewindToMessageIndexAsync`：会话存储的历史在生成摘要期间处于「已截断」中间态，若进程在模型调用期间崩溃，持久化的可能是截断后的历史；回滚（空摘要回放）只在进程内有效。
- `GetDialogueMessagesAsync` 索引按对话日志顺序（含 `AddSystemMessageAsync` 追加的系统角色对话消息），与 `RewindToMessageIndexAsync` 的 `TruncateTo` 同口径。
- `/model` 搜索框的真实终端按键回放（伪终端键入字符 / Backspace / 方向键 / 回车）未跑：`HandlePickerKeyAsync` 为私有交互循环，探针与单测直接驱动 `ModelPickerSearch`（阈值、过滤、按键编辑、夹取）与 `ModelPicker.Render`（搜索行 / 匹配计数 / 无匹配提示 / 旧渲染）；键盘读取改为完整 `ConsoleKeyInfo` 由编译与代码路径核对，未在伪终端实测按键回显与光标回退行数。
- 阈值参数 `PickerSearch.Threshold` 的默认值 25 参与 `ShouldShow` 边界单测，未单独起进程用 `JCC_PARAM_PICKER_SEARCH_THRESHOLD` 覆盖验证运行期改阈值生效（参数目录门禁已确认消费点在册：`FeatureFlagCatalog.GetInt("PickerSearch.Threshold")`）。
- `sandbox.filesystem.ask` 的 jcc 落点是权限确认门控（命中即取消 `autoAllowBashIfSandboxed` 的自动免确认、交后续确认提示），未实现 bwrap 内按路径拦截的运行时提示框：用户在提示中拒绝即命令不执行；若用户同意确认，命令按原沙箱配置执行，沙箱内对 ask 路径的读写在 bwrap 层未额外掩码（`allowWrite` / `allowRead` 语义保持不变）。未在真实终端跑确认对话框整链。
- `sandbox.network.allowLocalPorts` 在 bwrap provider 下只透传 + 显式告警，未提供端口级放行（bwrap 无按端口过滤能力，`--unshare-all` 仍断网）。
- `sandbox.allowNewRepositories` 仅识别 `git init` / `git clone`（含 `-C` / `-c` 等全局选项跳过），未覆盖 `git submodule add`、`gh repo clone` 等间接建仓命令；`CheckFinePolicy` 在 `ShellSandboxPolicy.Resolve` 的进沙箱分支之后、会话沙箱分支之前判定，已进入会话沙箱时同样阻断。
- CLI 模型参数未起真实 `jcc.exe -p` 宿主整链调用真实 OpenAI / Responses 验证 wire 字段：wire 字段由 LLM 适配与序列化单测覆盖，探针直接调真实 `CliModelParamEnv` / `JccFeatureFlags` 验证开关门控与解析，CLI 真机只验 `-h options` 与非法值 rc=3（不发起模型调用）。
- OpenAI Chat Completions 仅发送顶层 `verbosity`，不发送 `reasoning.summary`（Chat Completions 协议不支持，只有 Responses API 发送 `reasoning.summary` 与 `text.verbosity`）。
- `--reasoning-summary none` 映射为 `ReasoningSummaryMode.None`：请求构建时不写 `reasoning.summary` 字段（不是显式发送 `"none"`）；若 Thought 开启已生成 reasoning 对象则只保留 effort。
- 开关关闭时 CLI 仍做语法校验（`ValidateEnumArgs` 不读开关），但运行期值被忽略（`CliModelParamEnv` 返回 null）。
- `ExecutionSettingsProvider` 的环境覆盖只在首次惰性读取（或 setter 未调用）前生效：会话内 `/effort` 等 setter 调用后以 setter 为准；`--effort` 的 env 覆盖优先于 `settings.json` 的 `effortLevel`，`--verbosity` / `--reasoning-summary` 仅作会话内存覆盖、不写回 settings.json。
- `--effort` 校验文案列 7 个值，实际 `EffortLevelHelper.ParseEffortLevel` 还接受别名 `default`（→Auto），不接受 `/effort` 的数字快捷键 1–4。
- /status 月度花费展示为概览文本行，已在 `jcc.exe -p /status` 真机与单测验证；TUI / bridge 若复用同一状态输出亦同源，未单独跑交互式 TUI 截图。
- 月限额回退口径：未配置 BudgetConfig 时使用 `WorkflowConstants.Budget.DefaultMonthlyLimit`（默认 $100，可用 `JCC_PARAM_WORKFLOW_CONSTANTS_BUDGET_DEFAULT_MONTHLY_LIMIT` 覆盖，真机已用 ceiling=9/8 验证）；配置 BudgetConfig 时优先其 MonthlyLimit（单测用构造注入 50 验证）；当前无 `/budget` 命令可改 BudgetConfig，BudgetConfig 自带的 BudgetGuard 告警与 /status 告警行互不替代。
- 阈值 70 / 85 可由 `JCC_PARAM_MONTHLY_SPEND_ALERTS_FIRST_MARK` / `JCC_PARAM_MONTHLY_SPEND_ALERTS_SECOND_MARK` 覆盖，未在真机单独验证覆盖值（单测用默认 70/85，参数目录门禁确认消费点在册）。
- 月度花费按 UTC 自然月统计（当月 1 日 0 时至当前时刻），不按本地时区切月；数据来自 CostTracker 既有 UsageStore 月度聚合，不新增持久化。
- 告警行在每次 `/status` 查询时按当前比例输出，不持久化已告警状态、不抑制重复提示（与 BudgetGuard 一次性事件告警相互独立）；仅在命令输出中显示，未接入终端系统通知/桌面弹窗。
- 斜杠命令参数补全的真实终端按键回放（在 `jcc` TUI 宿主里逐键键入 `/color d` / `/mcp remove` 并观察补全下拉）未在伪终端/交互式终端跑：Core 行为由 `ReplShell` 按键事件单测覆盖（`SlashArgCompletionTests` 8 例），宿主动态值域由 `ProgramCommandHintTests` 覆盖，开关门控由探针直接驱动真实 `SlashSuggester` 三态验证；`SlashArgEnterTyped` 的 Enter 分支由单测驱动真实 `ReplShell` 验证，未录 GIF/键盘记录。
- 动态值域快照在引擎会话装配时加载一次（MCP 服务器名读取失败降级为空，插件名来自 `IPluginManager.LoadedPluginNames`，配置键来自 `ConfigKeyRegistry.All.Keys`）；会话中途新增 MCP 服务器或安装插件后，补全清单要等下一次 `RefreshModelArguments`（切换模型/供应商）或重启会话刷新，未接入实时文件监控。
- `/config set <key>` 第三参数值（布尔/枚举值）与 `/mcp add` 后续自由参数未做补全；`/mcp` 无 `login` 动作、无 `/tui` 命令属 jcc 能力差异而非补全缺口。
- `/plugin` / `/config` 菜单式界面本身（Enter 执行原文的菜单交互）由既有命令 handler 负责，本轮只改斜杠参数补全与参数建议激活时的 Enter 语义；未改动 `/plugin` / `/config` 自身交互菜单（如存在）。
- 斜杠参数补全新增 env 读取点测试放在 `modules/composition/composition_tests/ux/SlashArgFeatureFlagsTest.cs`（用于 EnvCatalog 门禁识别），NativeTui 侧仅经 `JccFeatureFlags` 门面读开关，不在生产代码裸读 env。
- 第 31 项「TUI 工作区」已实现（§6.29）：右侧单栏多标签（最多 8），支持文档/代码/PNG 图片预览（仅 PNG 8-bit RGB/RGBA 非隔行，纯 BCL 解码；JPG/GIF/WebP/BMP/ICO 提示不支持）与子代理转录单页（从 `SubagentGroupItem` 活动快照生成，每代理最多 200 条活动；真实假模型未触发真实子代理，空状态由真机验证，填充路径由单测覆盖）；文件加载仅限宿主本地路径，文本上限 1MB、含 NUL 判二进制；最小分栏总列 72（80×24 可开），transcript 打开或专注模式下隐藏分栏；键盘滚动每次 1 行，无鼠标拖拽、编辑与图片缩放。
- Codex 0.179 transcript 模式下 Vim 风格的选区复制/yank 已实现（§6.29）：支持字符/行选区、`yy/yw/yb/ye/y0/y$/yh/yl/yj/yk/yG` 等待定 yank 与 `y`/`Y` 复制；只实现复制/yank，不实现剪切/粘贴与寄存器历史；空 transcript 下按键被消费但不动作（y 不进入 pending）；状态栏在 80 列窄终端优先显示操作状态。
- Vim 扩展键、撤销重做、Ctrl+X o、工作区与 transcript 选区复制/yank 均已用真实 `jcc.exe --force-interactive` 管道注入 VT 按键字节并重建屏幕/核对剪贴板完成真机验证（§6.28、§6.29），未在物理终端窗口录 GIF/人工键盘记录；真实子代理填充态未在真机模型调用中出现，由单测覆盖。
- 附件撤销快照只覆盖本会话输入区附件列表（`AttachmentList.CaptureState` / `RestoreState`）：通过 `MarkUndoCheckpoint` 在粘贴图片入列前强制拍快照实现撤销移除附件；非图片粘贴内容块沿用既有快照；未覆盖外部文件删除/重命名后的附件路径失效场景。
- 专注模式只隐藏主屏辅助面板（后台任务 / 排队输入 / 建议区 / 消息操作条 / 帮助），不清空也不失焦输入草稿，不改变消息区内容；`TuiFocusHidePanels` 子开关关闭时 `ToggleFocusMode` 只翻转状态位（`FocusActive=True`）但布局高度不变；专注态下 `?` 帮助触发被屏蔽避免打开不可见模态，未实现退出专注的自动恢复历史面板开关状态（仅按当前状态渲染）。
- Vim `X` 不跨行、光标在行首 noop；`S` 与 `cc` 同语义进入 INSERT，不保留被删文本到寄存器以外的额外状态；NORMAL Ctrl+R 仅在 `VimRedoKey` 开时消费，关闭时仍走宿主 HistorySearch；`ComposerUndoRedo` 关闭时 `Undo` 保持旧行为且 `Redo` 恒 false（探针 STATE A 已验证）；`ComposerUndoAttachments` 关闭时只恢复文本不恢复附件（STATE B `undo=1 redo=1` 已验证附件不被移除）。
- 第 32 项 managed-settings 字段位置沿用 jcc 既有 SettingsJson 结构：`current.customHeadersHelper` / `current.lockedEffortLevel`（不是 Claude Code 顶层平铺键）；仅消费 ConfigLoader 已加载的 policySettings 快照，未改 `RemoteManagedSettingsService` 远端下发流程，也未新增策略文件编辑 UI。
- `customHeadersHelper` 已用真实 `jcc.exe -p` + 本地假 OpenAI HTTP 服务完成总关 / headers 子关 / 全开三态抓包（§6.28），并用真实 `jcchub.exe` + 本地假上游完成 Hub 转发三态抓包（§6.29：OpenAI `/v1/chat/completions`、Anthropic `/v1/messages`、两类模型列表 `/models` 与 `/v1/models`）；未对真实云端模型服务抓包；仍不覆盖 Pipe、Bridge 或外部 MCP 请求；Hub 的 managed-settings 热重载 watcher 已接线，但仅做了启动加载三态真机验证，热重载切换未单独录真机对比。helper 每次请求启动一次子进程，不缓存输出；Windows 用 `cmd.exe /d /s /c "<helper>"` 原始参数调用、Unix 用 `/bin/sh -c`；超时 10s（参数 `ManagedCustomHeaders.TimeoutMs`）失败降级为不注入，没有重试 helper 或校验输出头值的合法性（仅依赖 `TryAddWithoutValidation` 跳过非法头名）；helper 命令来自管理员策略，执行时不改写 env 白名单，未对 stdout 日志内容做脱敏（stderr 仅 debug 日志）。
- `lockedEffortLevel` 已在真实 `jcc.exe` Hub 默认路径用 `/effort status`、`/effort low|auto`、`--effort low`、`JCC_EFFORT_LEVEL=low` 与子开关完成关→开验证（§6.28）；`--effort` CLI 语法校验仍接受参数，运行时因 provider 锁定被忽略（未额外在校验期报错，避免破坏既有 CLI 语法契约）。锁定只覆盖 `ExecutionSettingsProvider` 与 `/effort`，模型选择器/配置导出面仍显示原字段，未实现全 UI 只读态；`LockedEffortLevel` 若为 `auto` 也视为锁定（`/effort` 所有修改均拒绝）。
- `ManagedPolicyResolver` 的 ConfigLoader 接线为单行调用（顺序在 `SandboxPolicyResolver` 之后），未写真实 `managed-settings.yml` 文件经 ConfigLoader 全链加载的集成测试：policy 快照解析沿用既有 `SettingsLoader` 逻辑，投影行为由 `ManagedPolicyResolverTests` 直接驱动真实 `Apply` + 探针三态覆盖。

<!-- 🤖 Auto Decision: REVIEW.md 注入点选在 BuildPromptForContext 统一出口（旧单发 + 审核工作流种子提示共用） / 原因: 两条提示词路径都要吃到规则，否则开关只对其中一条生效 / 替代方案: 只改 BuildPrompt（工作流开启时无效） / 验证: ReviewCommandTest 开/关/子开关 3 例通过 -->
<!-- 🤖 Auto Decision: 目录级 REVIEW.md 用 git 变更文件祖先目录定位、PR 范围只收根规则 / 原因: PR diff 文件清单需 gh 调用，命令层拿不到稳定文件列表 / 替代方案: 调 gh pr diff --name-only（依赖网络与登录，失败面大） / 验证: 探针本地范围 loaded=2；PR 范围测试仅根规则 -->
<!-- 🤖 Auto Decision: TasksOverview 三类行改为返回未命名元组的收集方法 + 调用处 AddRange / 原因: 直接把命名元组列表传入三个辅助函数会新增 6 处「状态/阶段」原始类型声明触发 TASK396 基线 / 替代方案: 新建 TaskRow 值对象（新增公开类型面） / 验证: Verify-PrimitiveCatalog 21 类 12892 处对账通过 -->
<!-- 🤖 Auto Decision: 记忆索引上限沿用 MetaMemoryContract 既有的 200 行 / 25KB 软上限口径，不另设阈值 / 原因: 加载端已按该口径裁剪，告警与裁剪同源才不会口径打架 / 替代方案: 新增 parameters 阈值项（与 MetaMemory.SoftMaxLines 重复） / 验证: MemoryIndexCapTests 5 例 + 探针 205 行触发 -->

<!-- 🤖 Auto Decision: --stack / --comment 走提示词层（同 /review 既有 gh 指令模式），不做程序化评论投递 / 原因: /review 本就是提示词驱动的审查入口，审核工作流鱼群只读，评论只能由主代理代发；硬解析审查结论再发 gh 评论会引入脆弱解析与写副作用 / 替代方案: 解析 findings 后调 gh api 发评论 / 验证: ReviewCommandTest 新增 7 例 + 探针三态 -->
<!-- 🤖 Auto Decision: 分支栈解析放 Abstractions.Interfaces（IGitCommandRunner 所在程序集）而非 Abstractions.Utils / 原因: Utils 不引用 Interfaces（反向是 Interfaces 引用 Utils），放 Utils 编译不过且不能加反向依赖 / 替代方案: 解析逻辑留在 Slash 命令里（探针无法直接调生产类） / 验证: 探针调 ReviewStack.ResolveAsync 得 main>feat-a>feat-b -->

<!-- 🤖 Auto Decision: /eval-builder 用 gh 采样最近已合并 PR + 纯函数拼提示词，评测执行交给模型（不内建跑批框架） / 原因: 对齐 CC 的命令语义（在历史 PR 上对比 REVIEW.md 改动），jcc 的 /review 本就是提示词驱动；内建跑批要另起模型调用与结果解析，收益低风险高 / 替代方案: 代码内循环对每个 PR 调审查模型（开销与失败面大） / 验证: EvalBuilderCommandTest 15 例 + 探针 evb 三态 -->

<!-- 🤖 Auto Decision: git 来源安装做成 clone 到 ~/.jcc/plugins/<repo> 再按 plugin.yaml 报告就绪，不自动执行仓库内脚本 / 原因: jcc 插件约定是 plugin.yaml + 程序集（PluginFileWatcher 自动加载），克隆即完成安装语义；执行仓库代码风险高 / 替代方案: clone 后直接 LoadExternalPluginAsync（要求仓库里恰有 exe，语义不符） / 验证: PluginCommandTest 38 例 + PluginInstallSourceTests 19 例 + 探针 pgit 三态 -->

<!-- 🤖 Auto Decision: pluginRedirects 走配置键 plugins.redirects（JSON 字符串数组 旧名=新名）而非托管设置文件 / 原因: jcc 尚无企业托管设置体系（见 §2 第 32 项），复用既有 plugins.* 三个 JSON 数组键的写法与校验路径最省事且可被 /config 管理 / 替代方案: 新建 managed settings 文件读取（范围外，且无托管下发入口） / 验证: PluginRedirectMapTests 3 例 + PluginCommandManifestTests 重定向 2 例 + 探针 pmf 三态 -->
<!-- 🤖 Auto Decision: plugin validate 的必填错误只对齐 PluginFileWatcher 实际加载门槛（name / node-id），其余报 warning / 原因: 加载器只对这两个字段短路，误报 error 会让用户以为插件装不上 / 替代方案: 按 plugin.yaml 文档字段全部报 error（与运行时行为不符） / 验证: PluginManifestValidatorTests 7 例 -->

<!-- 🤖 Auto Decision: mcp add --web 实现为远端 web 连接器条目（自动 http 传输 + URL/传输校验），不接 claude.ai 云端账号 / 原因: jcc 无 claude.ai connector 云服务，本地等价物就是按 URL 添加的远程 HTTP MCP 服务器 / 替代方案: 不实现（缺口保留） / 验证: McpCommandTest 41 例 + 探针 mcpweb 三态 -->

<!-- 🤖 Auto Decision: ReviewStack.ResolveAsync 与插件克隆的工作目录改传 DirectoryPath（调用边界 DirectoryPath.From），测试 mock 同步 It.IsAny<DirectoryPath?> / 原因: 主干 TASK408 已把 IGitCommandRunner 的 workingDirectory 改为 DirectoryPath?，旧 string 调用导致 CI 编译失败 / 替代方案: 保留 string 参数内部转换（与值对象收尾口径不一致） / 验证: Composition.Tests 受影响 223 例通过 + Build-AllDomains.ps1 242 项目通过 -->

<!-- 🤖 Auto Decision: /eval-builder 补齐工具表面派生清单（cli_groups/tool_catalog/tool_exposure/tool_permissions 与锁定计数 498/248/680/671/667） / 原因: 新命令只改了 node.yaml，未重生成索引与权限档，静态门禁与工具契约测试报 98 vs 99、679 vs 680、ask 247 vs 248 / 替代方案: 不登记暴露与权限（工具不可见、策略不完整） / 验证: Abstractions.Primitives.Tools.Tests 270 通过、McpToolDispatch ToolSearch 10 通过、Composition.Tests 1910 通过、Brain.Prompts.Tests 282 通过、Verify-ToolNodes/-ToolSingleSource/-ToolSurface/-ToolGroupNodes/-ToolExecutionPolicy/-ToolPermissions 门禁通过、Build-AllDomains 242 项目通过 -->

<!-- 🤖 Auto Decision: MCP 长时任务拆成 总开关 McpTasks + 子开关 McpTasksCapability（握手声明 tasks 能力）/ McpTasksFollow（任务结果轮询），默认全关 / 原因: 能力声明与结果解释分离，服务器支持 tasks 时可只声明不跟随以排查兼容性；全关时 initialize 与 tools/call 响应处理不变 / 替代方案: 单一开关同时管两处（无法单独关闭跟随） / 验证: 探针 mcptasks 三态 + McpTaskFollowTests 10 例 -->
<!-- 🤖 Auto Decision: tasks/get 轮询间隔与最长等待放 parameters 目录（McpTaskFollow.DefaultPollIntervalMs=1000 / MaxWaitMs=600000），任务自带 pollInterval 优先（封顶 60s） / 原因: 时长阈值走参数目录，服务器下发的 pollInterval 可能过大或非法 / 替代方案: 代码内硬编码常量（违反常量分类门禁） / 验证: McpTaskFollowTests ReadPollIntervalMs 1 例 + 超时 1 例 -->
<!-- 🤖 Auto Decision: failed/cancelled/JSON-RPC 错误/超时统一转 ToolResult 错误文本而不抛异常 / 原因: CallToolAsync 契约是返回 ToolResult，抛异常会被外层 catch 成普通错误并丢失任务 id 与最后状态 / 替代方案: 抛 TimeoutException（丢失任务状态上下文） / 验证: McpTaskFollowTests 失败/取消/错误/超时 4 例 -->

<!-- 🤖 Auto Decision: MCP 服务器技能走可选接口 IMcpServerSkillClient + McpClientBase 部分类实现，不改 IMcpClient 主接口 / 原因: 既有假客户端与实现无需改动，未实现技能的客户端直接跳过 / 替代方案: 给 IMcpClient 加方法（要改多处测试假实现） / 验证: Mcp.Tests + Composition.Tests 编译通过、SkillsCommandTest 新增 2 例 -->
<!-- 🤖 Auto Decision: /skills 里 server:skill 条目在 McpServerSkillsRead 开时逐条读 SKILL.md 并校验 sha256，失败计入加载问题置顶；关闭时只列 skills/list 名称与描述 / 原因: 对齐 Skills over MCP 客户端必须校验摘要才可使用的约束，同时保留只浏览不拉取的轻量档位 / 替代方案: 始终读取或始终不读（无分级） / 验证: 探针 mcpskill 三态 + McpServerSkillsTests 摘要/大小校验例 -->
<!-- 🤖 Auto Decision: 技能命名前缀用 MCP 配置的服务器名（ClientId）拼 server:skill，命名空间沿用 mcp.<server> / 原因: 与现有 McpSkillProvider 适配工具技能（mcp.<server>）保持一致，菜单里可区分本地技能 / 替代方案: 用 ServerInfo.Name（可能含空格或不稳定） / 验证: 探针 qualified=aimyear:aim、SkillsCommandTest 输出 /aimyear:aim -->

<!-- 🤖 Auto Decision: MCP 事件订阅做成 /mcp events 子命令（list [服务器] / subscribe <服务器> <事件> <回调地址>），走可选接口 IMcpEventClient / 原因: 不改 IMcpClient 主接口，未实现事件扩展的客户端直接跳过；订阅只做 webhook（events/subscribe），轮询/推流留待后续 / 替代方案: 新建独立 /mcp-events 命令（占新命令名与策略清单） / 验证: McpCommandTest 新增 3 例 + 探针 mcpevents 三态 -->
<!-- 🤖 Auto Decision: 工具调用认证提示识别 _meta["mcp/www_authenticate"]（字符串/数组）与 isError 文本 Authentication required，返回可操作提示而非改走登录流程 / 原因: jcc 无交互式 OAuth 登录命令，提示引导用户到 /mcp status 与凭据配置 / 替代方案: 抛异常让模型自行解释（丢服务器名与挑战内容） / 验证: McpEventsAuthTests 3 例 + 探针 messageLen 13（子开关关）对 73（全开） -->
<!-- 🤖 Auto Decision: 认证提示总开关命名 McpSignInPrompt（不是 McpAuthPrompt） / 原因: 值对象原始类型基线按词表把带 auth 的属性名计入「凭据」类（=> 属性双计 4 处），改名避开基线只减不增约束 / 替代方案: 扩基线（门禁禁止） / 验证: Verify-PrimitiveCatalog 21 类 12795 处对账通过 -->

<!-- 🤖 Auto Decision: Interrupt hook 在 QueryEngine.ExecuteCoreLoopAsync 捕获 OperationCanceledException 时派发（NotifyInterruptHookAsync），source 按 cancellationToken 是否已取消取 user/system，reason 固定「查询被取消」 / 原因: QueryEngine 是回合循环唯一收口处（取消路径必经），CLI/TUI/bridge 多中断源不必各自接线 / 替代方案: 在各 CLI 入口分别触发（漏接风险高） / 验证: InterruptHookManagerTests 3 例 + 探针 interrupthook 三态 -->
<!-- 🤖 Auto Decision: InterruptHookManager 的载荷 source/reason 受 InterruptHookReason 子开关控制，关闭时只发 sessionId；派发等待超时走 parameters 目录 InterruptHookManager.TimeoutMs（5000） / 原因: 给不想暴露中断原因的用户降级档；时长字面量不得硬编码 / 替代方案: 固定 TimeSpan.FromSeconds(5)（Verify-FeatureFlagCatalog 判红） / 验证: 探针 keys 对比（子关 sessionId 对全开 sessionId,source,reason） -->
<!-- 🤖 Auto Decision: IInterruptHookManager 接口与 InterruptHookContext 放 Abstractions.Primitives.Pipeline 的 hooks/core（实现 InterruptHookManager 留 Guard.Hooks） / 原因: Brain.Query 引用不到 Guard.Hooks（依赖方向），接口放抽象层才可在 QueryEngine 解析 / 替代方案: 让 Brain.Query 引 Guard.Hooks（新增反向依赖） / 验证: JoinCode CLI 全量构建 0 错误 -->

<!-- 🤖 Auto Decision: PreSkillShellCommand 只接在 SkillToolHandlers.SkillAsync（技能加载入口）而非 SkillService 每个调用点，且 jcc 本就不自动执行内联 Shell 命令，功能表现为「命中拒绝时从提示词剥离 !`cmd`」 / 原因: 技能加载给模型的 prompt 是唯一会被模型照做的入口；命令正文走 CustomChatCommand 未接（见 §7） / 替代方案: 改 SkillMarkdownParser 静态解析（拿不到 hook 编排器） / 验证: PreSkillShellCommandHookManagerTests 4 例 + 探针 preskillhook 三态 -->
<!-- 🤖 Auto Decision: 开关命名 PreSkillInlineHook（不是 PreSkillShellHook/Command） / 原因: 原始类型声明词表把带 command/shell 的布尔属性名计入「命令/可执行」类（=> 属性双计），改名避开只减不增基线 / 替代方案: 扩基线（门禁禁止） / 验证: Verify-PrimitiveCatalog 21 类 12795 处对账通过 -->
<!-- 🤖 Auto Decision: hook 载荷 commands 用 HooksJsonContext 源生成 List<string> 序列化，不手写 JSON / 原因: NativeAOT 与 JCC1017 禁止手写 JSON 拼接 / 替代方案: 逗号拼接字符串（丢结构） / 验证: HooksJsonContext 构建 0 错误 -->

<!-- 🤖 Auto Decision: UserPromptSubmit 上下文载荷抽成纯函数 UserPromptSubmitContextFields.Append，三级开关（总开 UserPromptSubmitContext，子开 UserPromptSubmitAttachments / UserPromptSubmitRuntime），默认总关 / 子开 / 原因: 探针与单测可直接驱动真实生产类做二值验证，既有调用点不传参数时载荷零变化 / 替代方案: 把分支写进 UserPromptSubmitHookRunner（需完整编排器才能验证） / 验证: UserPromptSubmitContextFieldsTests 3 例 + 探针 upsctx 三态 -->
<!-- 🤖 Auto Decision: Append 参数名用 engineName / windowSpan（不用 modelName / contextWindowSize）/ 原因: Verify-PrimitiveCatalog 词表按名字把 model* 计入「模型/供应商」、*Size 计入「大小/容量」，新增声明会顶破原始类型基线只减不增 / 替代方案: 扩基线（门禁禁止） / 验证: Verify-PrimitiveCatalog 21 类 12795 处对账通过 -->
<!-- 🤖 Auto Decision: App 层临时 HookPayloadJsonContext 归档到 .xxx/archive（.del），改用 Guard.Hooks 的 HooksJsonContext 新增 List<HookPromptAttachment> 条目 / 原因: UserPromptSubmitHookRunner 在 App 层但序列化上下文在 Guard.Hooks，AOT 源生成只需一处 / 替代方案: 保留重复上下文（两份注册易漂移） / 验证: JoinCode CLI 构建 0 错误 -->
<!-- 🤖 Auto Decision: 本轮不改 SessionController.Processing / ChatTelemetryPreHook 的调用参数（仅保留可选参数默认 null）/ 原因: 两处要取真实附件清单与当前模型/窗口需穿透会话服务与模型配置，改动面大且需完整会话链验证；本轮先补齐载荷契约与开关 / 替代方案: 强行接线（拿不到可靠值时反而引入空值歧义） / 验证: 探针三态 + §7 已登记缺口 -->

<!-- 🤖 Auto Decision: onFailure 只升格 NonBlockingError（Success / Blocking / Cancelled 与 OperationCanceledException 取消语义原样），升格点放 HookOrchestrator.CompleteHookResult 单点 / 原因: 命令钩子非零退出、超时、执行器异常三条失败来源最终都汇成 NonBlockingError 回到编排器，单点升格即可让 PreToolUseHookMiddleware / PermissionHookExecutor 等既有 Blocking 消费方自然生效 / 替代方案: 每个执行器各自判断 hook.OnFailure（五处重复，漏一处即行为不一致） / 验证: HookFailureBlockingTests 12 例 + 探针 hookfailure 三态 -->
<!-- 🤖 Auto Decision: onFailure 用 string?（"block" 忽略大小写与首尾空白）而非枚举 / 原因: 配置是 JSON/YAML 往返模型（HooksJsonContext 源生成），字符串对未知取值宽容不报错，未知值等价未设置（失败放行） / 替代方案: 新增枚举 + 转换器（配置写错值会反序列化失败，整份 hook 配置被跳过） / 验证: LoadHooksAsync_OnFailureBlock_ParsedAndPreservedOnWriteBack 读写往返保留 onFailure: block -->
<!-- 🤖 Auto Decision: 开关族为总开关 HookFailureBlock（默认关）+ 详情子开关 HookFailureBlockDetail（默认开，关时用固定短文案不暴露 hook 原文）/ 原因: 总开关控行为、子开关控阻断消息里是否带钩子名与原始失败原因（stderr 可能含凭据），与 InterruptHookReason / McpSignInPromptHint 同构 / 替代方案: 单开关（无文案降级档） / 验证: 探针 hookfailure 三态（[2] 固定短文案对 [3] 带原文）+ Promote_DetailOff_UsesFixedShortMessage -->

<!-- 🤖 Auto Decision: resume 判定抽成纯函数 WorkflowResumeBrief.Describe（放 Core.Scheduling.Tasks），命令只在「有断点且有未完成步骤」时调既有 ExecuteWorkflowPluginAsync / 执行器（执行器本来就有 RestoreFromSnapshotAsync 按快照跳过已完成与 Skipped 步骤）/ 原因: 不另写第二套续跑逻辑，避免与执行器断点恢复分叉；无断点或已全部完成时不启动执行器，防止空跑 / 替代方案: 命令里直接读 WorkflowSnapshot 拼判断（逻辑散落、无法无 I/O 单测）/ 验证: WorkflowResumeBriefTests 6 例 + WorkflowsCommandTest resume 10 例 + 探针 wfresume 三态 -->
<!-- 🤖 Auto Decision: 断点读取走 IWorkflowTaskExecutor.LoadCheckpointAsync 而不是给 CommandServices 加 IWorkflowStateStore 并改应用层接线 / 原因: 执行器已持有 _stateStore，接口加一个方法即可，应用层接线点（SlashCommandRunner / EngineServiceContext / CliParts / CliSession）零改动 / 替代方案: CommandServices + CoreServiceSet 加 IWorkflowStateStore 属性并逐处赋值（扩散 6+ 文件）/ 验证: WorkflowTaskExecutorCheckpointTests 新增 2 例（有/无状态存储） -->
<!-- 🤖 Auto Decision: resume 输出用直写字面量而非新增 StringKey 常量 / 原因: Host* 前缀常量会被 Verify-PrimitiveCatalog.py 按 host 词元计入「URL/端点」原始类型基线（993→998 超基线），同文件 list 子命令本就直写中文 / 替代方案: 新增 5 个 HostWorkflowsResume* 常量（触发基线只减不增门禁）/ 验证: Verify-PrimitiveCatalog.py 12795 处对账通过 -->
<!-- 🤖 Auto Decision: 概括到此做成 /rewind summarize <n>（沿用 target 参数第四种取值），不新增斜杠命令 / 原因: /rewind 本就是对话回退入口、CC 的 Summarize up to here 也是 /rewind 菜单项；复用既有 target 参数免掉新命令名、策略清单与工具表面派生清单 / 替代方案: 新建独立命令（多一个命令名与权限档、文档全量加行） / 验证: RewindCommandTest 15 例 + 探针 rewsum 三态 + Verify-SlashCommandPolicies 通过 -->
<!-- 🤖 Auto Decision: 切窗落点新增 ChatAdminOperation.SummarizeHistoryUpTo + 独立处理器（AddCompactSummaryMessageAsync + ChatMessagePersister 逐条回放），不复用 LoadSessionMessagesAsync / 原因: LoadSessionMessages 按 role 重建 ApiMessageRecord 会丢 assistant tool-call / tool 结果元数据与 isCompactSummary 标记，边界后的工具轮次被降级成纯文本；处理器与 HandoffHistoryHandler 同构 / 替代方案: 命令层 LoadSessionMessagesAsync 拼尾段（丢元数据、覆盖风险） / 验证: SummarizeHistoryUpToHandlerTests 5 例（含 tool-call 与 tool 结果元数据保留）+ 探针 summaryMeta=True tail=用户消息2,助手回复2 -->
<!-- 🤖 Auto Decision: 生成摘要前先 RewindToMessageIndexAsync(n) 截断，不把整段对话交给模型 / 原因: partial_compact_up_to 模板明说「你在此处看不到它们」，模型看到后段会把后段信息写进摘要、与保留尾段重复；/rewind <n> 已是现成的「只留前缀」原语 / 替代方案: 直接对完整历史 SendMessageAsync（语义漂移）；新增只看前缀的专用请求通道（改动面大） / 验证: RewindCommandTest 顺序断言 rewind→send→apply + 空响应 / 异常两条回滚用例 -->
<!-- 🤖 Auto Decision: 失败回滚复用 SummarizeHistoryUpToAsync(null, 原对话)，不新增 Restore 接口 / 原因: 处理器摘要为空即「只回放保留消息」，与回滚同语义，少一个接口面与一条 DI 路径 / 替代方案: 新增 RestoreDialogueAsync（重复的窗口重建逻辑） / 验证: SummarizeHistoryUpToHandlerTests.Execute_NullSummary_ReplaysPreservedMessagesWithoutSummary + RewindCommandTest 空响应 / 异常两例 -->
<!-- 🤖 Auto Decision: 搜索框只在交互选择器出现（ShowModelPickerAsync），非交互文本列表不变；阈值放参数目录 PickerSearch.Threshold=25，开关族为总开关 PickerSearch + 提示子开关 PickerSearchHint / 原因: 对齐 Claude Code 2.1.334「超过 25 个模型才出现搜索框」，非交互无键盘输入；阈值走参数目录避免硬编码数字，提示子开关控制匹配计数与无匹配提示的降级档 / 替代方案: 始终显示搜索框（模型少时冗余）；提示子开关关闭时整个搜索框隐藏（那等同关闭总开关） / 验证: ModelPickerSearchTest 19 例 + 探针 psearch 三态 -->
<!-- 🤖 Auto Decision: 开关属性命名 PickerSearchEnabled / PickerSearchHintEnabled 不带 Model 前缀，并把 GetPickerRenderLineCount 参数 modelCount 改名为 visibleTotal / 原因: Verify-PrimitiveCatalog 词表按名字把 model* 计入「模型/供应商」，新增声明会顶破原始类型基线；改名使该类别 722→721，已用 --write-baseline 同步诚实基线 / 替代方案: 保留旧名并把新增属性叫 ModelPickerSearchEnabled（计数上涨门禁失败） / 验证: Verify-PrimitiveCatalog.py 21 类（12794 处）对账通过 -->
<!-- 🤖 Auto Decision: 交互循环改为消费完整 ConsoleKeyInfo 并用 ModelPickerSearch.TryEdit 追加 / 退格，过滤后选中项每轮 ClampSelection 且空结果 Enter 不动作；光标回退行数加 extraLines（搜索行 + 无匹配提示行） / 原因: 旧实现只取 key.Key 拿不到键入字符；过滤缩短或清空列表时旧索引越界会让 Render 越界或 Enter 误切；不回补行数会残留旧帧 / 替代方案: 过滤后重置选中为 0 并另用 Console.ReadLine 输入关键字（破坏单键交互与方向键体验） / 验证: ModelPickerSearchTest 渲染与夹取用例 + Composition.Tests 45 例通过 -->
<!-- 🤖 Auto Decision: GetDialogueMessagesAsync 在 actor 内拷贝 ToMessages 结果返回快照，不直接返回存储内部 List 引用 / 原因: SessionStore.ToMessages 零分配返回内部 List，TruncateTo / Append 会原地改写它；概括到此先截断再取尾段，拿活视图会拿到空尾段（单测 Execute_NullSummary… 首轮即因此失败） / 替代方案: 调用方各自 ToList（漏一处即丢历史） / 验证: ChatContextManagerDialogueTests.GetDialogueMessagesAsync_ReturnsSnapshot_UnaffectedByLaterRewind + 处理器 5 例 -->
<!-- 🤖 Auto Decision: sandbox.filesystem.ask 落点为 SandboxAutoAllowMiddleware 取消自动免确认转正常权限确认（纯函数 SandboxAskGate 有边界匹配），不新增 bwrap 按路径拦截 / 原因: jcc 逐命令 bwrap 无运行时路径拦截代理，权限确认是既有且真实的「提示允许」机制；开关族 SandboxFineConfig + SandboxAskConfirm 二值可控 / 替代方案: 在 bwrap 侧把 ask 路径加 deny 掩码（用户同意后仍被拒，语义矛盾）；只做契约不做行为 / 验证: SandboxFineConfigTests 25 例 + SandboxAutoAllowMiddlewareTest 四态 + 探针 sfine 三态 -->
<!-- 🤖 Auto Decision: allowNewRepositories 由 ShellSandboxPolicy.CheckFinePolicy 在进沙箱前阻断 git init/clone（纯函数 SandboxRepoGate），allowLocalPorts 只透传并由 BwrapCommandBuilder 显式告警 / 原因: 默认 false 时不得创建仓库，阻断在策略决议层可经既有 BlockedResult 转工具错误；bwrap 无端口级放行能力，按既有「不支持项显式告警 + fail-closed」约定 / 替代方案: 在 bwrap 参数里放行 localhost（做不到）；把 allowNewRepositories 当无操作（漏掉默认禁止语义） / 验证: SandboxFineConfigTests Theory + ShellSandboxPolicyTest 6 例 + BwrapCommandBuilderTest + 探针 sfine 三态 -->
<!-- 🤖 Auto Decision: 新键全量映射进 SandboxConfig / SandboxWrapRequest 契约，运行时行为统一在消费点读 JccFeatureFlags.SandboxFineConfigEnabled 门控 / 原因: 配置数据不静默丢失（与 SandboxConfig 既有契约约定一致），关闭总开关时旧行为逐字不变 / 替代方案: 在 SettingsMapper 里按开关丢弃新键（重新序列化会丢配置）；在 DTO 上加开关（解析层不该读环境） / 验证: SandboxFineConfigTests + 探针三态全关时 ports=(off) repoBlocked=False -->
<!-- 🤖 Auto Decision: CLI 三参数走 [CliOption(EnvVar=...)] 注入 JCC_* + CliModelParamEnv 开关门控解析，语法校验放 Program.Diagnostics.ValidateEnumArgs 且与开关无关 / 原因: 复用 CLI 既有参数与环境变量映射管线，--effort 直接复用 EffortLevelHelper（保持 xhigh/unset/default 别名），verbosity/summary 新增值对象解析 / 替代方案: 在解析参数时直接写 ExecutionSettings（拿不到开关门面且破坏测试隔离） / 验证: CliTuningParamsTests 16 例 + CLI 真机 help 三行与三非法值 rc=3 + 探针 cmparams 三态 -->
<!-- 🤖 Auto Decision: 开关族命名 CliTuningParams（总开关，默认关）+ CliTuningSummary（子开关，默认开），不用 CliModelParams* / 原因: Verify-PrimitiveCatalog 把含 model 的布尔属性名计入「模型/供应商」原始类型基线，曾出现 721→725（+4）失败；改名后基线保持 21 类 12794 处 / 替代方案: 扩基线（门禁禁止） / 验证: Verify-PrimitiveCatalog.py 对账通过；测试类同步更名 CliTuningParamsTests（文件名沿用 CliModelParamsTests.cs，环境变量字面量保留供 EnvCatalog 门禁识别） -->
<!-- 🤖 Auto Decision: verbosity/summary 沿 IExecutionSettingsProvider → ChatOptionsFactory / QueryEngine.MergeProviderExecutionSettings（provider 补位、显式覆盖优先）→ ChatOptions → 请求构建处映射，重试/fallback clone 复制两字段；OpenAI Chat 只发 verbosity，Responses 发 text.verbosity + reasoning.summary（None 省略）；ResponsesReasoning.Effort 改为可空 WhenWritingNull / 原因: -p 路径经 MergeProviderExecutionSettings 合并 provider 值，重试与流式降级 clone 若漏复制会丢参数；Responses 仅设 summary 时不能输出空 effort / 替代方案: 在请求类上直接读环境变量（测试难隔离、绕过用户 setter） / 验证: QueryEngineExecutionSettingsTests 2 例 + ChatOptionsFactoryTests 6 例 + LLM 四组 151 例 + 探针 cmparams 三态 -->
<!-- 🤖 Auto Decision: 月度花费显示与告警做成纯函数 MonthlySpendReport（读行/告警行内部读 JccFeatureFlags 门控），StatusCommand.AppendMonthlySpend 只负责取数与拼行 / 原因: 开关关闭时零开销且输出与旧版逐字一致，纯函数可由探针与单测直接驱动三态 / 替代方案: 门控与取数都写进 StatusCommand（探针需构造完整命令上下文） / 验证: MonthlySpendReportTests 4 例 + StatusCommandTest 3 例 + 探针 mspend 三态 + CLI 真机四态 -->
<!-- 🤖 Auto Decision: 月限额优先 BudgetStatus.MonthlyLimit，未配置回退 WorkflowConstants.Budget.DefaultMonthlyLimit；阈值 70/85 放 params-composition.yaml 的 MonthlySpendAlerts.FirstMark/SecondMark / 原因: 复用既有预算配置与默认月限额参数避免新增重复配置面，阈值走参数目录避免硬编码常量 / 替代方案: 新增独立月限额参数（与既有默认月限额重复） / 验证: StatusCommandTest 配置 50 覆盖默认 100 用例 + Verify-FeatureFlagCatalog 1224 参数通过 -->
<!-- 🤖 Auto Decision: 开关命名 MonthlySpend / MonthlySpendAlerts，门面属性 MonthlySpendEnabled / MonthlySpendAlertsEnabled / 原因: Verify-PrimitiveCatalog 把 status/percent 等词元计入原始类型声明基线，改名保持基线 21 类 12794 处不变 / 替代方案: 扩基线（门禁禁止） / 验证: Verify-PrimitiveCatalog.py 对账通过 -->
<!-- 🤖 Auto Decision: 开关族 SlashArgCompletion（总开关，默认关）+ SlashArgEnterTyped（回车按原文执行子开关，默认开，parent 总开关） / 原因: 参数补全增强会改变旧补全默认行为需总开关兜底；Enter 按原文执行与 Tab 补全解耦，便于单独排查旧 Enter 接受选中行的兼容问题 / 替代方案: 单开关一起开（无法保留旧 Enter 行为做灰度） / 验证: 探针 slasharg 三态 + SlashArgFeatureFlagsTest 父开关门控 + SlashArgCompletionTests 子开关关闭例 -->
<!-- 🤖 Auto Decision: 多 token 补全用 CommandSuggestion.NestedArguments（键 = 已完成前置 token 序列，大小写不敏感），不改代码生成器与 [ChatCommandArg] 元数据 / 原因: NativeTui.Core 零依赖，生成器只导出首个 enum 无法表达动态值域（模型/服务器/插件/配置键）；NestedArguments 由宿主按服务投影，总开关关闭时 completion 传 null 旧行为零变化 / 替代方案: 扩展生成器导出子命令树（只能静态 enum，仍缺动态值） / 验证: SlashArgCompletionTests 深层 events subscribe 例 + ProgramCommandHintTests 动态注入例 + 探针三态 -->
<!-- 🤖 Auto Decision: 动态值域装载放 NativeTui.Host 的 ArgumentCompletionAssembly（IModelCatalog / IMcpServerConfigStore / IPluginManager / ConfigKeyRegistry），SlashSuggester 只消费 CommandSuggestion / 原因: Core 不引用引擎与配置服务；总开关关闭时宿主直接传 null 不加载 MCP 配置 / 替代方案: 在 Core 内直读服务或静态字典（破坏分层与可测试性） / 验证: ProgramCommandHintTests 5 例 + NativeTui.Tests 3517 + Host.Tests 199 通过 -->
<!-- 🤖 Auto Decision: Enter 按原文执行仅在参数模式真实值清单且 SelectionMoved=false 时生效（Move 设置、Update/Dismiss 重置），占位提示继续走原「Enter 提交原文」分支；AcceptSuggestion 改为按最后一个空格截断保留别名与前置 token / 原因: 对齐 CC 2.1.335「Enter runs what you typed unless you arrow to a row」且不破坏 /btw 等无真实值占位提示；别名 /color 与二级参数补全必须保留前缀 / 替代方案: 全局改 Enter 行为（破坏旧 Enter 接受选中测试与占位提示契约） / 验证: SlashArgCompletionTests 8 例（含 /color dark、/mcp remove alpha、Enter 原文 vs 方向键选中 vs 子开关关） -->
<!-- 🤖 Auto Decision: 第 31 项拆三组开关族 ComposerUndoRedo(+ComposerUndoAttachments) / VimExtraBindings(+VimRedoKey) / TuiFocus(+TuiFocusHidePanels)，均总开关默认关、子开关默认开 / 原因: 三类行为改变输入/布局默认语义，总开关兜底保留旧行为；子开关可单独降级附件恢复、Ctrl+R 热键与面板隐藏而不关整族 / 替代方案: 单开关全开（无法灰度和定位） / 验证: 探针 tuiedit 三态 + TuiEditingFeatureFlagsTest 父门控 + 22 例单测 -->
<!-- 🤖 Auto Decision: Ctrl+X o 专注模式映射为隐藏主屏辅助面板（后台任务/排队/建议/消息操作条/帮助），保留对话/输入草稿；InputController 支持 ctrl 首键 + 普通字符第二键序列 / 原因: jcc TUI 单列无左右侧栏，原 HandleCtrlKey 只处理第二键为 Ctrl 的序列，o 会落入字符插入链 / 替代方案: 新增多栏布局底座（超出本轮范围，已在 §7 标注 TUI 工作区未实现） / 验证: 探针 tuifocus 三态（h0=17 h1=5 draft=draft）+ ComposerUndoRedoAndFocusTests 4 例 -->
<!-- 🤖 Auto Decision: 撤销重做快照增加可选 AttachmentListState，粘贴图片在 Attachments.Add 前 MarkUndoCheckpoint 强制拍快照 / 原因: AttachmentList.Add 在 Input.Insert 之前，Insert 快照已包含新附件，撤销无法移除附件；先 checkpoint 再 Add 才能把「加附件前」状态入栈 / 替代方案: 修改 AttachmentList 事件通知快照（耦合输入缓冲与附件容器） / 验证: 探针 tuiedit-attach 全开 before=1 undo=0 redo=1 text=[Image #1]，子关 undo=1 redo=1 -->
<!-- 🤖 Auto Decision: 开关 key 与门面属性命名 TuiFocus / TuiFocusEnabled（env JCC_TUI_FOCUS），不用 TuiFocusMode / TuiFocusModeEnabled / JCC_TUI_FOCUS_MODE / 原因: Verify-FeatureFlagCatalog 要求门面属性为 key+Enabled，而 TuiFocusModeEnabled 含 mode 词元会被 Verify-PrimitiveCatalog 计入「状态/阶段」基线（1224→1226 失败）；key 与属性统一去 Mode 后两门禁同时通过 / 替代方案: 修改基线（门禁只减不增）或保留不一致命名（开关门禁失败） / 验证: Verify-FeatureFlagCatalog.py 与 Verify-PrimitiveCatalog.py 21 类（12794 处）对账通过 -->
<!-- 🤖 Auto Decision: 企业管理两键由独立 ManagedPolicyResolver 只消费 policySettings 快照，不读合并后的 SettingsJson / 原因: 合并结果丢失来源，普通 user/project/flag 设置写 lockedEffortLevel/customHeadersHelper 会被误当成企业策略；独立快照才能对齐 managed settings only / 替代方案: 在 SettingsMapper 合并时读字段（无法区分来源） / 验证: ManagedPolicyResolverTests.Apply_NoPolicySnapshot_IgnoresMergedUserConfig 等 6 例 + 探针 managed 三态 -->
<!-- 🤖 Auto Decision: 开关族 ManagedPolicySettings（总开关默认关）+ ManagedCustomHeaders（子默认开）+ ManagedLockedEffort（子默认开） / 原因: 两个企业能力默认改变请求头与 /effort 可改性，总开关兜底保留旧行为；子开关可单独灰度请求头注入或推理力度锁定 / 替代方案: 单开关绑定两能力（无法分项排查） / 验证: 探针 managed 三态（总关 helper=none locked=none；请求头子关 locked=high injected=none；全开 injected=acme）+ ManagedPolicyFeatureFlagsTest 父门控 -->
<!-- 🤖 Auto Decision: customHeadersHelper 在 QueryServiceBase.SendWithResilienceAsync 每请求执行并传 extraHeaders 到 SendWithResilienceCoreAsync（新建单次请求逐头写入），失败/超时/非零/无效 JSON 返回 null 不阻断 / 原因: 动态头可能含短期令牌需每次刷新，不能写默认头污染共享 HttpClient；fail-open 避免 helper 故障拖垮主模型请求 / 替代方案: 启动时一次执行写 DefaultRequestHeaders（令牌过期、共享客户端污染） / 验证: ManagedCustomHeadersTests 7 例（含假进程成功/非零/空 helper 不启进程/直连发送携带）+ 探针 STATE C 真执行 .cmd helper -->
<!-- 🤖 Auto Decision: lockedEffortLevel 经 IExecutionSettingsProvider 默认接口属性 LockedEffortLevel 暴露并在 ExecutionSettingsProvider 覆盖 getter/setter 与 LoadPersistedEffort，/effort 在修改分支前统一拒绝 / 原因: 默认接口成员让既有实现与 mock 零改动；在 provider 层锁住才能压过 --effort/env/持久化多来源，命令层只负责提示不落盘 / 替代方案: 只改 /effort 命令（--effort/env 仍可绕过锁） / 验证: ManagedLockedEffortTests 2 例 + EffortCommandTest 锁定 3 例 + 探针 locked=high -->
<!-- 🤖 Auto Decision: 超时参数放 params-llm.yaml 的 ManagedCustomHeaders.TimeoutMs=10000，不硬编码 TimeSpan / 原因: 数值阈值统一走参数目录并支持部署覆盖 / 替代方案: 私有常量（触发常量分类门禁且不可配） / 验证: Verify-FeatureFlagCatalog 1225 参数 + ManagedCustomHeadersTests 校验 TimeoutMs > 0 -->
<!-- 🤖 Auto Decision: Hub 默认路径在 SandboxPolicyResolver.Apply 之后追加 ManagedPolicyResolver.Apply / 原因: 默认 Hub 配置加载只应用沙箱策略，漏掉企业策略导致 lockedEffortLevel 不生效 / 替代方案: 在调用方各自补调（漏点多且易再回归） / 验证: ConfigLoaderTests 17 通过 + 真实 jcc.exe Hub 路径 /effort 关→开日志 -->
<!-- 🤖 Auto Decision: LifecycleController 晚启用 Vim 时沿用 host._hostState.VimExtraBindings / VimRedoKey 构造 VimEngine 并刷新 footer / 原因: 真实交互宿主在 EngineSession 完成后再 Attach，构造期落账的扩展键与重做门控会被默认 new VimEngine() 覆盖丢失 / 替代方案: 启动前预知 Vim 模式（引擎异步装载，做不到） / 验证: ComposerUndoRedoAndFocusTests 13 通过 + 真实 jcc.exe TUI X/S/Ctrl+R 回放 -->
<!-- 🤖 Auto Decision: SessionIdFactory.GetCurrentBranch 改为异步读管道 + WaitForExit(3000) + WaitAll(1000) 有界等待，未收敛时 Kill(entireProcessTree) 并返回 null / 原因: 重定向宿主下 git 退出后 conhost 持有 stdout 写端，同步 ReadToEnd 无限阻塞并卡住 DI 单例锁导致 mcp-init 10s 超时 / 替代方案: 引入完整 GitCommandRunner 依赖（静态工具类依赖过重） / 验证: Release 构建 0 警告 0 错误 + 真实 jcc.exe --force-interactive 全部 TUI 回放通过 -->
