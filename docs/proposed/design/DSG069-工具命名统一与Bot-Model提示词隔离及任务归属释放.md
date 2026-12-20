# DSG069 — 工具统一命名、Bot×Model 提示词隔离与工具任务归属释放

> 状态：已定稿并实施（2026-12-20）
> 上游：[DSG068 工具三级暴露与 MCP-CLI 同构](DSG068-jcc工具三级暴露与MCP-CLI同构设计.md)、[TASK095 工具 ID 命名决策](../../implemented/task/TASK095-工具ID命名决策-全名别名模式.md)、[TASK098 DSH 与 Harness² 融合](../../proposed/task/TASK098-DSH与Harness2融合-统一Delta与Probe门禁-四问深度版.md)
> 影响面：`resources/tools/*`、`scripts/generate_slash_cli_node.py`、`CliArgNormalizer` / `CliNodeRunner` / `SlashCallExecutor`、`IToolTaskHost` / `ToolTaskHost` / `AgentDisposeContext`、`resources/prompts/bots/*`、`AgentPromptBuilder` / `PromptBuildingMiddleware` / `ContextSetupMiddleware`

---

## 0. 一句话结论

DSG068 已经让**「首轮只暴露 4 个一级工具，其余按需走 CLI -h」**成立；本轮把剩下的四块拼图补成硬契约：

1. **工具 ID 只有一种格式**：657 个 canonical id 全部 `snake_case`，斜杠命令的 `/kebab-case` 只保留为调用别名，不再污染工具清单。
2. **Bot×Model 提示词可隔离**：`resources/prompts/bots/<bot>.yml` 声明 `default` 与 `models` 覆盖，查找链固定为 `bot+model → bot default → global model → global default`，字典缺失自动回退通用。
3. **工具任务有主**：`ToolTaskStartOptions` / `ToolTaskSnapshot` 记录 `AgentId` 与 `Bot`；Agent 释放管道调用 `CancelByAgent`，Bot 被杀后它派发的长任务不会继续偷跑。
4. **先立规则再写代码**：以上约束均有 YAML 数据源 + 单元测试双向锁定，不靠注释与自觉。

---

## 1. 用户守则（防遗忘，原文语义固化）

| # | 守则 | 落地位置 |
|---|------|----------|
| G1 | **工具名称统一格式**：避免 AI 因命名模式不一致产生偏差；整洁、唯一。 | §2 全量 canonical id 统一 `snake_case`；斜杠命令别名保留旧写法；契约测试锁死。 |
| G2 | **子代理 = bot**：权限与工具按 bot 区分，专业的人做专业的事；建立 `map[bot, map[model, 专属首次提示词]]`；提示词通过 YAML 注入，不同功能分文件。 | §3 `resources/prompts/bots/<bot>.yml`；`AgentPromptBuilder` 按 bot + model 解析。 |
| G3 | **工具层标记哪个 bot 派发**：杀死一个 bot 时连带杀死它派发的工具，避免长任务工具存活。 | §4 `AgentId` + `Bot` 写入任务选项与快照；`CancelByAgent` 接入 dispose 管道。 |
| G4 | **通用 + 字典隔离**：不同 bot × model 的提示词/流程可以不同；字典没有就回退通用。 | §3 固定四级回退链；模型键支持 provider 前缀剥离；未命中不报错。 |
| G5 | **配置不跟代码打架**：不允许的转换在 YAML 里显式写允许值；数据与代码通过单元测试对齐；一次只改一处真相源。 | §2–§4 所有清单/开关来自 YAML；契约测试与单测同提交。 |

补充工作纪律（沿用项目既有约定）：每完成一个阶段任务独立提交一次；不碰无关代码；不删文件；零编译警告。

---

## 2. D1 — 工具名称统一格式（canonical id 唯一）

### 2.1 现状缺口（改造前实测）

- 4 个一级工具：`read` / `write` / `edit` / `bash`，均为小写短动词（本身符合 `snake_case`）。
- 653 个 CLI 工具中 **641 个是 `snake_case`**；仅 `slash` 组的 12 个是 kebab-case：
  `add-dir`、`bridge-kick`、`code-index`、`extra-usage`、`install-github-app`、`oauth-refresh`、
  `privacy-settings`、`rate-limit-options`、`release-notes`、`reset-config`、`sandbox-toggle`、`security-review`。
- 同一批斜杠工具在三份数据里三种写法：`cli_groups.yaml` / `node.yaml` 用裸 kebab（`add-dir`），
  `policies/slash.yaml` 用 `/add-dir`，`tool_permissions.yaml` 用裸 kebab；`tool_execution.yaml` 也用裸 kebab。
  这既违反「唯一」，也会让模型在不同清单里看到 `file_delete` 与 `add-dir` 两种命名范式。

### 2.2 决策

| 项 | 规则 |
|----|------|
| canonical tool id | **所有 657 个工具（一级 + 二级 + 插件）统一匹配 `^[a-z][a-z0-9_]*$`**。 |
| 斜杠命令 canonical id | 命令名中的 `-` 归一为 `_`：`add-dir → add_dir`、`security-review → security_review`。 |
| 兼容别名 | `node.yaml` 的斜杠条目保留原命令名（如 `add-dir`）为 alias；`CliToolEntry` 匹配忽略前导 `/`，故 `/add-dir` 与 `add-dir` 仍可调用；CLI `-h` 展示仍是 `/add-dir`（面向人的原生命令语法不变）。 |
| 斜杠调用入参 | 斜杠分组 exe 的 `NameNormalizer` 把 `_` 还原为 `-`；宿主 `jcc slash_call` 查找时增加 `_ → -` 回退，因此 `add_dir`、`add-dir`、`/add-dir` 三种写法命中同一条命令。 |
| 策略文件键 | `policies/slash.yaml` 继续用 `/add-dir`（执行期授权入参就是原始斜杠命令名）；`Generate-CliToolPolicies.py` 与契约测试用「去前导 `/` + `-` 换 `_`」映射回 canonical id，避免生成器与清单漂移。 |
| 允许值/配置 | 工具清单只接受 canonical id；是否开放其它写法由别名表/归一化层决定并在测试中锁定，不在各处散落特判。 |

### 2.3 改造清单

1. `scripts/generate_slash_cli_node.py`：生成 `node.yaml` 时 `id` 转 snake，`aliases` 自动补原 kebab 名；重新生成 `slash/node.yaml` 与 `cli_groups.yaml`。
2. `resources/tools/tool_permissions.yaml`：12 个 kebab 条目替换为 snake（总数仍为 480，三档仍为 194/240/46）。
3. `resources/tools/tool_execution.yaml`：`security-review` → `security_review`。
4. `CliNodeRunner` / slash `Program` / `SlashCallExecutor`：canonical ↔ 斜杠原生命令名互认。
5. `ToolExposureContractTests` 新增 `AllToolIds_AreSnakeCase_657`；已有全局唯一/数量断言继续生效。
6. 真机验收：`jcc tool call slash add_dir -h`、`jcc tool call slash /add-dir -h`、`jcc slash_call add_dir ...` 三者同路。

---

## 3. D2 — Bot×Model 专属首次提示词（YAML 注入 + 通用回退）

### 3.1 现状缺口

- 子代理系统提示词入口是 `PromptBuildingMiddleware → IAgentPromptBuilder.BuildSystemPromptAsync → AgentPromptBuilder`。
- 内置子代理定义只有 `Description/Tools/DisallowedTools`，没有 `SystemPrompt`；`AgentPromptBuilder` 一律退回硬编码模板
  `"你是一个专业的助手，正在执行以下任务: {task}"`。用户/项目/插件定义可带 `SystemPrompt`，但**没有按 bot 分文件，更没有按 model 分流**。
- 主代理提示词走另一条链（`SystemPromptMiddleware` + 静态 section + profile `prompt-assembly`），与子代理链无共享的 bot 提示词目录。
- 所以「模仿 Google Harness² / DSH」目前已完善的是**结构与 Profile 的节点继承/回滚**（DSG048 / TASK098：`NodeProfileResolver.Merge`、`HarnessComposer.ApplyPatch`、`CompositionDelta` 等），
  **未完善的是「按 bot × model 隔离提示词」**：本仓此前不存在该层数据与解析器。本轮补齐，不重写已验收的 DSH 继承机制。

### 3.2 数据形状（一 bot 一文件，字典隔离）

目录：`resources/prompts/bots/`（内嵌资源前缀 `JoinCode.Prompts.Bots.`），外部调优仍可通过 `JCC_PROMPT_DIR/bots/` 同名覆盖。

```yaml
# resources/prompts/bots/code.yml
schema_version: 1
bot: code
description: 代码子代理
default: |-
  你是代码执行子代理，正在执行以下任务: {{task}}
  先读后改、改动最小化、完成后报告改动文件与验证结果。
models:
  claude-sonnet-4-5: |-
    （仅 claude-sonnet-4-5 生效的专属提示词，覆盖 default）
  gpt-5: |-
    （仅 gpt-5 生效的专属提示词）
```

- 全局兜底：`resources/prompts/bots/_default.yml`（必须存在，`bot: _default`）。
- 文件名校验：`^[a-z][a-z0-9_]*$` 或 `_default`，且 `bot` 字段必须等于文件名。
- 占位符只允许 `{{task}}`、`{{bot}}`、`{{model}}`；未声明占位符在加载期 fail-closed。
- 内置 bot 文件按现有 `ExecutorVariant` / `AgentRole` 覆盖：`coordinator`、`code`、`search`、`explore`、`plan`、`doctor`、`verification`、`claude_code_guide`、`context_compression`、`teammate`。
  bot key 由原始 agentType 归一化：驼峰转 `snake_case`、小写、非字母数字转 `_`（如 `claudeCodeGuide → claude_code_guide`）。

### 3.3 查找与回退规则（固定顺序）

对子代理输入 `(bot, model)`：

1. 归一化 bot key；若存在 `bots/<bot>.yml`，先尝试 `models` 中匹配 model 的条目（`BotModel`）。
2. 否则取该 bot 文件的 `default`（`BotDefault`）。
3. 若没有该 bot 文件，取 `_default.yml` 的 `models[model]`（`GlobalModel`）。
4. 否则取 `_default.yml` 的 `default`（`GlobalDefault`）。

模型键匹配：先小写精确匹配；不中时若模型 ID 含 `/`（如 `anthropic/claude-sonnet-4-5`），用最后一段再匹配一次；仍不中回退。不做模糊猜模型族，避免误配。
`inherit`/空模型在进入查找前先由 `SubAgentModelResolver` 解析为父模型 ID（与 `ContextSetupMiddleware` 同一函数，保证生效模型唯一）。

### 3.4 与既有 `AgentDefinition.SystemPrompt` 的优先级

- bot 专属 YAML（步骤 1、2 命中）> `AgentDefinition.SystemPrompt`（用户/项目/插件自定义）> 全局兜底 YAML（步骤 3、4）。
- 原因：内置 bot 定义本来没有 `SystemPrompt`，由 YAML 全面接管；外部自定义 agent 若自带 `SystemPrompt` 且未提供同名 bot yml，保持既有行为不被打断；新增同名 bot yml 即显式接管。

### 3.5 注入点与模型传递

- `PromptBuildingMiddleware` 在调用 `BuildSystemPromptAsync` 前，用与 `ContextSetupMiddleware` 共用的 `ResolveSubagentEffectiveModel` 计算生效模型（环境变量 > spawn 覆盖 > 定义模型 > 父模型，保留 Bedrock 前缀规则）。
- `IAgentPromptBuilder.BuildSystemPromptAsync` 增加可选 `model` 参数（尾置可选，兼容既有调用/测试）。
- 除首段提示词来自 YAML 外，其余（工具列表、上下文、团队上下文、模型、技能）仍由 `AgentPromptBuilder` 追加，保持单一职责。

### 3.6 边界与纪律

- 只做**提示词**隔离；流程/管线隔离继续由既有 profile `nodes` / DSH 继承体系负责，不把两套机制揉成一个。
- 不为所有模型预先写空泛覆盖：`models` 只在有实测差异时才加条目，空字典是常态。
- 主代理当前继续走 section 组合（profile 已可配 `prompt-assembly`）；`BotPromptCatalog` 是独立纯解析器，后续若要把主代理 profile 名当 bot 接入，不需要改数据格式。

---

## 4. D3 — 工具任务归属 Bot 与随释放取消

### 4.1 现状缺口

- `ToolTaskStartOptions` 只有 `ToolName/GroupId/SessionId/...`，`ToolTaskSnapshot` 没有执行者标识；`ToolTaskHost` 只支持按 `taskId` 与 `sessionId` 取消。
- Agent dispose 管道已有 `DisposeShellTasksMiddleware`（只取消 Shell 后台进程），**托管工具任务（`tooltask-*`）在 bot 被停止/释放后仍可能继续跑**。
- `QueryEngine` 启动托管任务时没有记录 `SubAgentContext.Current?.AgentId`。

### 4.2 决策与改动

| 项 | 决策 |
|----|------|
| 归属字段 | `ToolTaskStartOptions` 末尾增加可选 `OwnerAgentId`、`Bot`（默认 null，兼容所有既有构造）。 |
| 快照暴露 | `ToolTaskSnapshot` 增加 `OwnerAgentId` / `Bot` 只读属性；`tool_task_list` / 诊断可看到是哪个 bot 派发。 |
| 启动注入 | `QueryEngine.StartHostedExecution` 从 `SubAgentContext.Current` 取 `AgentId`（无上下文回退 `"main"`）与 `Bot`（`Variant?.ToValue() ?? Role.ToValue()`，无上下文回退 `"coordinator"`）。 |
| 按 bot 取消 | `IToolTaskHost` 增加 `int CancelByAgent(string agentId)`：取消该 Agent 名下所有在跑任务并从表移除；同时提供 `List(sessionId, agentId)` 可选过滤。 |
| 释放管道 | 复用 `DisposeShellTasksMiddleware`（已挂 `agent-dispose-pipeline`）注入可选 `IToolTaskHost?`，在取消 Shell 任务后调用 `CancelByAgent(ctx.AgentId)`，结果写入 `AgentDisposeContext.CancelledToolTaskCount` 并记日志。 |
| 幂等/异常 | 取消数只统计真正从运行态转终态的条目；中间件异常吞掉并告警，不阻塞后续释放步骤（与 Shell 清理同口径）。 |
| 主代理/独立宿主 | `OwnerAgentId` 为空或 `"main"` 的任务仍由 `CancelSession` 收口；会话取消语义不变。 |

### 4.3 为什么加到 `DisposeShellTasksMiddleware` 而不是新建中间件

- 该中间件在 `resources/profiles/base/spawn.yaml` 的 `agent-dispose-pipeline` 中已有一等挂点，且语义就是「Agent 释放时清后台任务」；
- 新建中间件要在所有 profile 的 dispose 管道重复登记，且容易与 Shell 清理顺序打架；
- 保持单点：先 Shell 进程，再托管工具任务（托管任务可能驱动 Shell，先断执行体令牌更干净）。中间件文档注释同步更名口径为「后台任务（Shell + 托管工具任务）」。

---

## 5. D4 — 配置与代码的抗漂移契约

- 新增/修改 YAML 一律同步契约测试，测试失败即禁止合并：
  - 657 个 canonical id 全 snake_case、全局唯一、4+480+173 数量锁定；
  - 权限三档 194/240/46 与 `policies/*.yaml` ask 集合一致（斜杠键归一后对账）；
  - `cli_groups.yaml` ↔ 各 `node.yaml` 对账（含 `host_tool_ids`）；
  - bot 提示词每个文件 `bot` 字段=文件名、模型键非空、`_default.yml` 存在、内置 bot 全覆盖；
  - 回退链逐级单测（bot+model / bot default / global model / global default），以及自定义 `AgentDefinition.SystemPrompt` 优先级。
- 生成物（`node.yaml`、`cli_groups.yaml`、`policies/*.yaml`、`policy_trust.yaml`）只由脚本产生，不手改；修改后必须重跑对应生成器并一起提交。

---

## 6. 回答用户五问（意见与不舒服之处）

1. **工具名是否要统一格式？** 要。不是把 657 个名字改短，而是统一 canonical id 的字符集与词法为 `snake_case`；
   斜杠命令 `/add-dir` 是面向用户的 CLI 语法，继续当别名保留，但不再作为工具清单 ID。
2. **子代理=bot 的提示词怎么隔离？** 一 bot 一 YAML，`default` + `models` 字典；键缺失自动按四级链回退；模型解析复用既有 `SubAgentModelResolver`，避免「提示词选的是 A 模型、实际跑的是 B 模型」。
3. **工具标记 bot / 随 bot 清理放哪？** 归属放在 `ToolTaskStartOptions`/`Snapshot`，取消 API 放在 `IToolTaskHost.CancelByAgent`，释放触发复用既有 `DisposeShellTasksMiddleware`。不放工具 handler 里各自处理，否则又会出现 N 套取消逻辑。
4. **原模仿 Harness² 是否完善？** 结构/Profile 继承与回滚层已有（DSG048/TASK098），但 bot×model 提示词层此前为空白，本轮新建；Harness² 的「通用骨架 + 字典覆盖」思想保留在本目录，但**没有**把流程/状态机也做成 per-model YAML——那会爆炸式增加需要验证的组合，建议确有实测需求再做。
5. **不舒服 / 想做但克制的事**：
   - 不舒服一：斜杠命令在三份文件里曾有 kebab/slash/裸名三套写法，这次归一后仍有「对外 `/kebab` 语法 vs 对内 `snake_case` ID」的双写法，必须长期靠契约测试盯住，不能靠记忆。
   - 不舒服二：`ToolTaskHost` 终态条目目前只在 `CancelSession` 时清理；`CancelByAgent` 同样清理该 bot 的条目，但若调用方不触发 dispose，条目仍会留到会话收尾。本轮不引入 TTL，避免改变 `tool_task_output` 的历史语义。
   - 想做但本轮不做：按 model 隔离流程节点（只做了提示词）；主代理 profile 名直接作为 bot key 接入同一 YAML 目录；模型族别名（`opus/sonnet`）自动归一。等有真实需求与验收用例再加，避免先把配置面铺得比验证能力强。

---

## 7. 验收记录

> 实施完成后回填真实命令输出摘要（见 §7.1）。

### 7.1 结果

验收日期：2026-12-20。

**提交记录**

| 阶段 | 提交 | 内容 |
|------|------|------|
| 守则入档 | `697d9fc52` | DSG069 设计文档与用户五条守则 |
| 命名统一 | `9b370e700` | 657 个 canonical id 全 `snake_case`，斜杠别名保留 |
| 任务归属 | `794c9dc42` | 托管工具任务记录 OwnerAgentId/Bot，随 Bot 释放取消 |
| 提示词隔离 | `09aeb70b1` | Bot×Model 首次提示词 YAML 与四级回退 |
| 验收修正 | `7866445d7` | 一级工具退出 CLI 路由；`Verify-ToolNodes.ps1` 对齐 snake canonical、`cli_groups.yaml` 与 `base.yaml` 唯一归属 |

**构建与工具节点门禁**

- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Full`：通过 239 个项目，0 警告（日志 `.xxx/logs/build/20261220-233017-full.log`）。
- `pwsh non_deliverables_tools/scripts/Verify-ToolNodes.ps1`：全部 13 组通过编译与运行期对账，共 653 个 CLI 工具 + 4 个一级工具 = 657；进程隔离 383（58%），1 组委托（github → jcc-gh）；结论「声明与现实一致」。
- `pwsh non_deliverables_tools/scripts/Verify-ToolNodes.ps1 -DeclarationsOnly`：13 组 / 653 个 CLI 工具，结论「声明自洽（node.yaml 与 group_map.yaml 一致）」。
- 修复真机验收发现的三处遗留：`jcc-tool-file` / `jcc-tool-shell` 的可执行注册表仍路由 `read/write/edit/bash` 导致 JCC13001 且 `local_tool_count` 虚高，已将一级工具移出 CLI 路由并重算为 file 11/10、shell 27/10；`Verify-ToolNodes.ps1` 适配 `cli_groups.yaml` 新格式与 snake/kebab 策略键归一，并改用 `base.yaml` 校验一级工具唯一归属。

**单元测试与契约门禁**

| 范围 | 结果 |
|------|------|
| `Abstractions.Primitives.Tools.Tests` | 225/225 通过（含 657 个 snake_case 与斜杠 alias 断言） |
| `Hands.ToolHandlers.Tests`（ToolTaskHost / ToolTaskToolHandlers） | 27/27 通过 |
| `Brain.Other.Tests`（QueryEngineExecutionClassTests） | 21/21 通过 |
| `Agents.Tests` 全量 | 767/767 通过 |
| `Abs.Core.Tests`（BotPromptCatalogTests + PromptResourceLoaderTests） | 28/28 通过 |
| `Abs.Core.Tests` 全量 | 550 通过 / 1 失败；失败项 `FeatureFlagCatalogParametersTests.Default_AllSections_LoadWithoutThrow` 期望 Flags 22 条，而 DSG068 新增 `ToolExposureOverride` 后应为 23 条（已在 §7.3 CI 收敛中修正并转绿） |
| `scripts.tests.test_migrate_mcp_tools_to_cli_nodes` | 8/8 通过 |
| `Verify-PromptYamlConsistency.py` | `[PROMPT-GATE] OK 99 个 yml 全部通过` |
| `Sync-CatalogDocs.py --check` | `[CATALOG] OK 清单与 yml 一致` |

**真机命令验收**

- `jcc tool base`：恰 4 条，`read FileRead`、`write FileWrite`、`edit FileEdit`、`bash Bash`，均为 `[Primary/Mcp]`。
- `jcc tool call slash add_dir -h`、`jcc tool call slash /add-dir -h`、`jcc-tool-slash.exe add_dir -h`、`jcc-tool-slash.exe /add-dir -h`：四种写法均命中 `/add-dir` 并输出参数说明（此前异常确认为 `jcc-tool-slash.exe` 旧二进制未随全量构建重编，重编后通过）。
- `jcc tool call file read -h` / `jcc tool call shell bash -h`：分别提示 file 组无 `read`（共 11 个工具，10 个进程运行）、shell 组无 `bash`（共 27 个工具，10 个进程运行），确认一级工具无 CLI 双入口。

**未决与说明**

- `resources/prompts/bots/*.yml` 的 `models: {}` 全部保持为空：机制已建立并通过回退链测试，但不凭空填写模型专属提示词；待有实测差异时按文件追加。
- 主代理继续走 profile + section 提示词链；`BotPromptCatalog` 当前接入子代理首次提示词，数据格式已支持后续把主代理 profile 名作为 bot key 接入。
- 上述 `Abs.Core.Tests` 的 Flags 计数失败源于 DSG068 新增 `ToolExposureOverride` 后测试期望 22 条未同步；其余本次影响面测试与门禁全部通过。

### 7.3 CI 收敛（2026-12-21）

PR #1125 首轮 CI 暴露并修复 5 类问题：

| 失败项 | 根因 | 修复 |
|--------|------|------|
| architecture / gate | `BotPromptCatalog` 新增读取 `JCC_PROMPT_DIR`，`env-vars.md` 未重新生成 | 重跑 `Gen-UserReferenceDocs.py` 更新来源列表 |
| architecture / gate | DSG068 新增 `ToolExposureOverride` 后 `params.md` 仍为开关 22 条 | 重跑 `Sync-OrgReferenceDocs.py` 更新为 23 条与开关表 |
| unit-tests / Unit - abstractions-core | `FeatureFlagCatalogParametersTests` 仍断言 Flags 22 条 | 更新为 23 条，与 `flags.yaml` 唯一来源对齐 |
| unit-tests / Module order (CLI) | `Verify-ToolGroupNodes.py` 的计数正则假设 `exe` 紧跟 `id`，未适配 `cli_groups.yaml` 新增 `tier` 字段，解析出 0 工具 | 改为按组块解析 id/exe/tools，真机核对 13 组 / 653 工具一致 |
| unit-tests / Tool Nodes - reality | `-Sample` 仍抽 `file/read`，但一级工具 `read` 已移出 file 组，返回未知工具 2 而非鉴权拒绝 126 | 抽样改为 `file/directory_list`，真机直接调用返回 126/Auth.Missing |

修复后本地复核：`Gen-UserReferenceDocs.py --check`、`Sync-OrgReferenceDocs.py --check`、`Verify-ToolGroupNodes.py --live=...`、`Verify-ToolNodes.ps1 -SkipBuild -Sample`、`FeatureFlagCatalogParametersTests` 8/8 全部通过。

### 7.2 搜索工具真机抽查与修复（2026-12-20 追加）

**抽查发现的问题**

| 问题 | 真机表现 | 根因 |
|------|----------|------|
| 搜索数量不对 | `tool_search` / `mcp_search` 报 387 个工具；`jcc tool find` 只见节点不见工具 | 搜索层只读 `IMcpToolRegistry` 的 387 个运行时注册工具，漏掉 slash 97、github 172 等 CLI-only 工具；node.yaml 无逐工具 `description` |
| 分组不对 | `tool_search list_groups` 输出 52 条 `agent: no description`；`map[agent]` 仅 15 个工具 | 沿用旧 `ToolCategory`，且把分组路径当工具名查找；与统一 14 组（13 CLI 组 + primary）不一致 |
| 工具名/别名丢失 | `select:add-dir,gh_pr_create` 查不到 | `select:` 只查注册表且未处理 `add-dir → add_dir` 别名与 CLI-only 工具 |
| 搜索内容丢失 | `jcc tool find "pull request"` 只显示节点、不列匹配工具，且多词按 OR 带入 git/shell 噪音节点 | `CliToolSearch.Find` 未检索逐工具说明；节点评分按词求和而非全部命中 |

**修复方案（唯一真相源）**

- 生成器从 13 份 `node.yaml`（逐工具 `description` + `aliases`）和 `base.yaml`（4 个一级工具）产出唯一目录 `resources/tools/tool_catalog.yaml`（657 条：primary 4 + CLI 653，分组 14 个）。
- `Abstractions.Primitives.Tools` 新增内嵌资源 `ToolCatalog`（解析、按 id/别名查找、启动校验）；`NodeYamlParser` 读逐工具 `description`，继承合并保留 `Description`。
- `Mcp` 新增 `ToolSearchCatalog`：目录 657 条优先，运行时额外 MCP 工具追加；`ToolSearchToolHandlers`（`tool_search`）与 `McpCommand`（`mcp_search`）共用该目录，统一 14 组计数、别名 `select:`、`list_groups` 真实分组、`GroupName` 二级子分组保留；`mcp_search` JSON 的 `meta.note` 标明“共 657 个工具”。
- `CliToolSearch.Find` 纳入 `Description` 匹配，多词改为全部命中（AND），节点命中后列出具体匹配工具与摘要；`jcc tool find "pull request"` 输出 github（`subscribe_pr`）与 slash（`review`）两组。
- `Verify-ToolNodes.ps1` 增加 `tool_catalog.yaml` 对账门禁（条数=node.yaml+base.yaml 并集、id 唯一且 snake_case、分组计数、tier/mode 合法、无缺无多）；并修正 `-DeclarationsOnly` 仍触发预编译的问题。
- 语义说明：`tool_search` 保留既有 OR 排序与 `+term` 必含语法；`jcc tool find` 无 `+` 语法，多词按 AND 精确过滤。

**验收结果**

| 项目 | 结果 |
|------|------|
| `Abstractions.Primitives.Tools.Tests` | 232/232 通过（含 `ToolCatalogTests` 6 例与 `CliToolNodeTests` 描述匹配 1 例） |
| `Mcp.Tests` `ToolSearchEngineTests` | 17/17 通过（含别名 select 与别名/分组关键词 2 例） |
| `McpToolDispatch.Tests` `ToolSearchToolHandlersTests` | 10/10 通过（657 总数、list_groups 14 组无 `no description`、select 别名/canonical、map[agent] 72、pull request 命中 subscribe_pr/review） |
| `scripts.tests.test_migrate_mcp_tools_to_cli_nodes` | 8/8 通过 |
| `dotnet build modules/apps/cli/JoinCode.csproj -c Debug` | 0 警告 0 错误 |
| `Verify-PromptYamlConsistency.py` | `[PROMPT-GATE] OK 99 个 yml 全部通过` |
| `Sync-CatalogDocs.py --check` | `[CATALOG] OK 清单与 yml 一致` |
| `Verify-ToolNodes.ps1 -DeclarationsOnly -SkipBuild` | 13 组 / 653 CLI + 4 primary = 657，声明自洽；新增 catalog 对账通过 |

**真机复验**

- `jcc mcp_call tool_search --query "list_groups"`：14 个分组 / 657 个工具，分组计数 agent 72、code 32、file 11、git 10、github 173、mcp 25、media 60、primary 4、search 47、shell 27、slash 97、system 76、tools 18、web 5。
- `tool_search map[agent]`：72 个工具（含 `todo_list`/`todo_write`/`worktree_find_git` 等），末尾「匹配 72 个工具 (共 657 个)」。
- `tool_search select:add-dir,gh_pr_create,read,todo_write`：依次命中 `[primary] read`、`[agent] todo_write`、`[github] gh_pr_create`、`[slash] add_dir`，共 657。
- `tool_search no_such_tool_zzz`：未找到匹配，同时提示「共有 657 个已注册的工具可用」。
- `jcc tool find pull request`：命中 github（`subscribe_pr`）与 slash（`review`）两组，均列出匹配工具与说明。
- `jcc tool find add_dir`：slash 组 · `add_dir ... 别名: add-dir — 添加额外的工作目录`。
- `jcc mcp_search "pull request" --format text`：匹配 6 个 / 共 657 个工具，分组标签均为统一 14 组名称。
- `jcc mcp_search list_groups --format text`：14 个分组 / 657 个工具，逐组计数与 `cli_groups.yaml` + base.yaml 一致。