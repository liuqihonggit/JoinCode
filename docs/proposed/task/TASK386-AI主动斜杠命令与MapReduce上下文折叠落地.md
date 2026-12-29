# TASK386 — AI 主动斜杠命令与 MapReduce 上下文折叠落地

<!-- TASK-STATUS
status: in_progress
evidence: P0–P3 已实现并分段提交（cdb40d1b2 / 5dc51e289 / 965d07af4 / a112c6b36）；新增 /compaction 用户压缩模式入口（默认 claude-code；mode 三策略 + model on/off 持久化，6ea0fd0bf）；真机命令输出与 settings.yml 写回验证通过；11 个探针臂全绿（含 mode-map / mode-handoff / mode-claude 用户配置臂）；P4 指标脚本与 18 项合成自测通过并接 CI；四臂 30 任务真实实验因本机模型凭据 401 阻塞
updated: 2026-12-29
-->

- 状态：实施中（P0–P3 已实现并验收；/compaction 用户入口已验收；P4 指标脚本已交付并自测，四臂 30 任务真实实验待可用模型凭据）
- 关联：[DSG084](../../proposed/design/DSG084-AI主动斜杠命令与MapReduce上下文折叠设计.md) · [DSG082](../../proposed/design/DSG082-上下文交接与渐进式压缩AB实验设计.md) · [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0253](../adr/architecture/0253-all-foreground-execution-mode-switches.md)

## 1. 范围与批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P0 契约/门禁/探针 | DSG084、`Verify-AiSlashMapWiring.py`、`Probe-AiContextMapFlow.py`、验收矩阵 | 门禁先红后绿；Legacy 基线探针通过；文档门禁通过 | 已完成（`cdb40d1b2`） |
| P1 活会话斜杠入口 | 6 开关、白名单、`slash_call`、状态机、挂起队列、回合末消费、台账 | 单测 6/6；off/影子/正式/拒绝真机探针 | 已完成（`5dc51e289`） |
| P2 MapReduce 与会话索引 | 切块器、map/reduce、`FileContextMapIndexStore`、统一编排、自动/手动/AI 入口、指针注入 | 单测 6/6；off/影子/正式/消融真机探针 | 已完成（`965d07af4`） |
| P3 默认不可见检索 | `recall_map`、显式延迟、指针发现、上次会话入口、token 上限、slash schema 预算 | 单测 4/4；指针前无 `recall_map`、指针后下钻读回原文；消融/隔离开关 | 已完成（`a112c6b36` 及 P4 前 schema 预算收紧） |
| P4 全链 AB 实验 | `Summarize-AiContextMapExperiment.py`（台账 + 任务记录 + §7.3 判据 + 合成自测）；CI 接线 | 脚本自测通过；每臂 5 烟测 + ≥30 长任务配对出采纳/保留双轨结论 | 部分完成（脚本/自测/CI 已交付；真实 30 任务实验因模型凭据 401 阻塞） |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 6 个多级开关 + 5 个参数 + `JccAiContextMapMode` + 启动诊断两行 | 编排器、工具可见性、`SessionController`、`CompactCommand` | 是 | 是（`Verify-FeatureFlagCatalog.py`：97 开关 / 1215 参数；探针诊断 `[AI-SLASH]`/`[CTX-MAP]`；`.xxx/ai-ctx-map/map-on/summary.json`） |
| `slash_call` 通用工具 + 白名单 YAML + schema 校验 | 首轮条件工具面、`SlashCommandRunner` | 是 | 是（`AiSlashInvokeTests` 6/6；`ai-shadow`/`ai-on` 探针通过；slash schema 598 字符 ≤600，见 `requests.json`） |
| `IAiSlashInvokeQueue` + `AiSlashInvokeStateMachine` + 回合末消费 | `SessionController.Processing.cs`、回合事件 | 是 | 是（`ai-on` 探针 9 项：Queued→Completed、下一回合含摘要且旧口令移除、无配对错误） |
| `SessionChunkPartitioner` + `ContextMapFoldService`（map/reduce）+ `ContextMapFoldStateMachine` | `ChatService`、`SessionController`、`CompactCommand` 三入口 | 是 | 是（`ContextMapFoldTests` 6/6；`map-shadow`/`map-on`/`map-ai` 探针通过，chunks=2） |
| `FileContextMapIndexStore`（`{sessionId}/index.json` + 节点 + 全局会话索引） | 编排器、`recall_map` | 是 | 是（`map_index_files_exist` + 台账 `window_switched` + `rootMapId` 非空；`map-on`/`map-ai` summary） |
| `MapFoldHistoryHandler` 指针注入 + `ToolReferences:["recall_map"]` | 替换历史、`ToolReferenceExtractor` | 是 | 是（`pointer_in_window`/`pointer_diag` 真；`ToolReferenceExtractorTests` 6/6） |
| `recall_map` 工具 + 显式延迟清单 + 按需发现 | `ToolSpecStore` / `EffectiveTools` / 指针 | 是 | 是（`RecallMapToolHandlersTests` 4/4；`map-on`/`map-ai` 17 项全过：压缩前无 `recall_map`，指针后发现并读回原文；`map-ablation` 15 项全过） |
| `Verify-AiSlashMapWiring.py` + `Probe-AiContextMapFlow.py` + 指标脚本 | CI、每阶段验收 | 是 | 是（接线门禁 `[OK]` 并接入 `.github/workflows/ci-architecture.yml`；11 臂探针全绿；指标脚本 `--selftest` 18 项通过） |
| 状态机登记（`AiSlashInvokeStateMachine` / `ContextMapFoldStateMachine`） | `resources/jcca/state_machines.yaml` | 是 | 是（`Verify-JccaRegulation.py`：22 个状态机登记通过） |

## 3. 真机二值证据（同一 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`）

- 探针命令：`python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm <arm>`（默认 `--stage p3`）。
- 11 臂结果（证据 `.xxx/ai-ctx-map/<arm>/summary.json` 与 `requests.json`）：`legacy` 7 项、`ai-shadow` 7 项、`ai-on` 9 项、`map-off` 5 项、`map-shadow` 8 项、`map-on` 17 项、`map-ai` 17 项、`map-ablation` 15 项、`mode-map` 17 项、`mode-handoff` 11 项、`mode-claude` 6 项，全部 `pass=true`。
- `map-off`：Legacy 单发 compact、无 `[CTX-MAP]`、无 map 索引/台账。
- `map-shadow`：chunks=2 + reduce、写索引与台账 `shadow_recorded`、不切窗且下一回合仍走 Legacy 摘要。
- `map-on`：chunks≥2、交接文档 + `[context-map: root=…]` 指针、旧口令不再在窗口、`recall_map` 压缩前不可见/指针后注入并下钻读回原始口令、无 Legacy compact 请求、索引/台账/Diag 齐全。
- `map-ablation`（D 臂）：切窗但 `pointer=False`、无指针、无 `recall_map`、`ActiveNoMap`。
- `map-ai`：AI `slash_call compact` → 回合末执行 → MapReduce 切窗 + 检索，三入口共享同一台账结构。
- `mode-claude`（默认用户策略，不写 compactionMode 设置）：6 次 `read` 后下一请求旧工具结果被微压缩为占位符、最近 5 个保留，且无 compact/map/handoff 请求（6 项检查通过）。
- `mode-map`（仅 settings `compactionMode: map-reduce` + `compactionModelProactive: true`，无环境实验覆盖）：AI 主动 compact → MapReduce 切窗 → 指针 → `recall_map` 读回原文（17 项检查通过）。
- `mode-handoff`（仅 settings `compactionMode: handoff`，无环境实验覆盖）：自动触发 Handoff 交接硬切窗，无 map/legacy compact 请求，下一回合含交接文档且旧口令移除（11 项检查通过）。
- `slash_call` schema 598 字符（≤600 预算），首轮仅新增 1 个工具；97 个业务斜杠命令零逐条进入首轮 tools。
- 反事实/静态门禁：`python non_deliverables_tools/scripts/Verify-AiSlashMapWiring.py` 输出 `[OK]`；`Verify-SlashCommandPolicies.py` 98 命令/105 参数通过；`Verify-ToolSurface.py`、`Verify-FeatureFlagCatalog.py`、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py` 通过。

## 3.1 用户压缩模式入口（/compaction，默认 Claude Code）

- 日常配置入口由环境变量实验开关收敛为 `/compaction [status|mode <claude-code|map-reduce|handoff>|model <on|off>]`（别名 `/compact-mode`），持久化 `current.compactionMode` 与 `current.compactionModelProactive`。
- 策略三选一：`claude-code`（默认：ChatContextManager 每轮请求前微压缩旧工具结果保留最近 5 个 + 阈值单次结构化摘要）、`map-reduce`（DSG084 分块摘要 + map 索引 + recall_map）、`handoff`（DSG082 摘要 + 硬切窗口 + 档案检索）；`model on|off` 是正交触发器，开启后模型看到 `slash_call` 可主动触发 `/compact`，手动/AI 压缩按当前策略路由（CompactCommand 已接 MapFold + Handoff）。
- 环境变量实验开关（`ContextMapFold` / `ContextHandoff` / `AiSlashInvoke`）仍作为 DSG082/DSG084 探针与 AB 覆盖优先于用户配置；无环境覆盖时走用户配置，默认 `claude-code`。
- 验证：`CompactionCommandTests` 14/14、`CompactionModeTests` 11/11（含请求级微压缩开关验证）、`CompactCommandCompactionModeTests` 1/1；真机 stream-json 会话发送 `/compaction` 输出默认 `claude-code` / 模型主动压缩关闭，发送 `mode map-reduce` + `model on` 后 `settings.yml` 写回 `compactionMode: map-reduce`、`compactionModelProactive: true`；`mode-claude` / `mode-map` / `mode-handoff` 探针臂分别以默认设置、纯 settings 配置验证三条用户路径（见 §3），均不设对应环境实验开关。

## 4. P4 指标脚本与阻塞

**命令与结果**：

```
python non_deliverables_tools/scripts/Summarize-AiContextMapExperiment.py --selftest
[OK] Summarize-AiContextMapExperiment selftest: 18 项断言通过（好数据/样本不足/缺字段/H1-H4/归因/回退与索引红线/异常数据不误判）
```

- 脚本读取 slash/map ledger 与任务记录 JSONL，按 DSG084 §7.3 计算 H1–H4、C vs D 检索归因、回退率 >5% 与索引/指针失败率 >1% 红线；样本不足、缺字段或异常合成数据均输出「数据不足/保留双轨」，不误判采纳。已接入 `.github/workflows/ci-architecture.yml` 的静态门禁步骤（`Verify-AiSlashMapWiring.py`）。
- **真实四臂实验未执行**：本机模型凭据上游 401（TASK378/379 已记录 `DEEPSEEK_API_KEY` 401），无法完成每臂 5 任务烟测与 ≥30 长任务配对；按 DSG084 §7.3 不得用合成数据替代真实实验结论，因此当前保持「保留双轨/未出结论」，待可用模型凭据后按脚本输入格式采集四臂 `tasks.jsonl` 并重跑汇总。

## 5. 未验证路径及原因

- 四臂 A/B/C/D 每臂 ≥30 个长任务（≥8 轮或 ≥120K token）真实配对实验：缺可用模型凭据，未执行；未生成采纳 ADR。
- 其他：`Guard.Security.Tests.PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows` 为存量无关失败，不在本任务改动范围。
