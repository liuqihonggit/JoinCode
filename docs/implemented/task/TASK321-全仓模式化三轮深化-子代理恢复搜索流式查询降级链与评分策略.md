# TASK321 — 全仓模式化三轮深化：子代理恢复、搜索/流式/查询降级链与评分策略

- 状态：completed（2026-12-20，源自 DSG064 审计）
- 上游：DSG064（全仓模式化深挖审计三轮）、DSG063、TASK320、ADR 0040、ADR 0036、ADR 0196、ADR 0228、ADR 0202
- 目标：按 DSG064 优先级逐项落地 P1-1~P1-3、P2-1~P2-3：每项完成 YAML 单源/具名链/轨迹/状态机、单测、编译与真机可验证路径后本地提交；本轮不创建 PR。

## 1. 设计决定

1. **配置单源 fail-fast**：新建 `subagent_recovery.yml`、`search_providers.yml`、`streaming_fallback.yml`、`memory_relevance.yml`、`compression_strategy.yml`、`query_routing.yml`，严格拒绝未知键、重复项、空链与非法数值；缺失内嵌资源启动抛错。
2. **具名链优先，状态机克制**：只有 `SubAgentStallDefenseCoordinator` 是跨事件生命周期，使用显式状态/事件迁移表与 CAS；其余候选为单次决策链，不硬造 FSM。
3. **行为兼容**：默认配置保持现有行为与结果语义；新增诊断轨迹不改变既有正常输出主字段，旧测试须全部保持通过。
4. **遇到 bug 一并修复**：过程中发现的缺陷按“复现→根因→修复→验收”处理，并记录在验收表/文档。
5. **与 DSG064 初稿的已确认偏差**（以实际实现为准）：
   - P1-2：配置中出现但未注册的 provider 名不抛启动错，而是记入 `UnresolvedConfiguredProviders` 诊断属性并 `LogWarning`，避免可选 DI 子集注入场景直接崩；重复 provider 名仍构造抛错。
   - P2-2：配置字段落地为 `strategy_order`（默认内置策略注册顺序，可裁剪为子集）+ `scoring_chain: [priority, ratio]` + `priority_weight`/`ratio_weight`；不设 `fallback_on_all_failed` 字段，估算失败的候选保留其已得分（如 priority 分）并由轨迹 `Failed=true` 记录原因，全部失败仍稳定回退到排序首项。
   - P2-3：配置字段落地为 `route_by_kind`（symbol/semantic/hybrid → 具名处理器）+ `fallback_order: [vector, symbol]`；不设 `vector_ready_statuses`（`EmbeddingIndex.Status` 仍为 Ready/Partial 才可查，轨迹记录 `unavailable` 原因）。

## 2. 任务清单

- [x] P1-1 `SubAgentStallDefenseCoordinator` 显式状态机（修复激活失败残留记录）+ `ProgressiveCompactor` 三级升级链配置化
- [x] P1-2 `SearchProviderCoordinator` 供应商顺序配置化 + 跳过/失败轨迹
- [x] P1-3 `StreamingFallbackDecorator` 具名 fallback 触发链 + 默认配置 YAML 化
- [x] P2-1 `MemoryRelevanceSelector` 评分层链 + 权重 YAML 化
- [x] P2-2 `CompressionStrategyFactory` 策略顺序/权重配置化 + 选择链与异常诊断
- [x] P2-3 `HybridQueryRouter` 路由/降级链配置化 + 降级轨迹
- [x] 全量编译、受影响测试组、门禁脚本、jcc 真机探针与 TASK321 回写

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| P1-1 `SubAgentRecoveryStateMachine`（冻结迁移表 + CAS）、`SubAgentRecoveryData` + `subagent_recovery.yml`、`ProgressiveCompactor` 具名档位链与 `Trace`（提交 `39c2b70eb`） | `SubAgentStallDefenseCoordinator` 全部卡死/恢复/压缩路径；`ProgressiveCompactor.CompactProgressiveAsync` | ✅ | ✅ `Agents.Tests` 15 passed；内嵌资源反射命中 `JoinCode.Agents.Coordinator.Core.subagent_recovery.yml` |
| P1-2 `SearchProviderChainData` + `search_providers.yml`、`SearchProviderCoordinator` 配置顺序链、`SearchAttemptTrace`/`SearchExecutionResult`/`SearchWithTraceAsync`、未注册配置名诊断（提交 `14d90cec5`） | `SearchProviderCoordinator.SearchAsync` 及 Web 搜索供应商调度 | ✅ | ✅ `Hands.Api.Tests` 14 passed；内嵌资源反射命中 `JoinCode.Hands.Web.search_providers.yml` |
| P1-3 `StreamingFallbackData` + `streaming_fallback.yml`、`IFallbackTrigger` 五个具名规则、`StreamingFallbackConfig` 默认值单源、`DecideFallback` 返回 ruleId/cause 并写日志（提交 `f43254a0b`） | `StreamingFallbackDecorator.ShouldFallback` / `ExecuteFallbackAsync` | ✅ | ✅ `Llm.Tests` 43 passed；内嵌资源反射命中 `JoinCode.Llm.streaming_fallback.yml` |
| P2-1 `MemoryRelevanceData` + `memory_relevance.yml`、`MemoryRelevanceScoringChain` 六个具名评分层与 `Trace`、`MemoryRelevanceSelector.ScoreMemory` 层链化（提交 `0b441e6a9`） | `MemoryRelevanceSelector.SelectRelevantMemoriesAsync` / `ScoreMemory` | ✅ | ✅ `Vault.Memdir.Tests` 53 passed；内嵌资源反射命中 `JoinCode.Vault.memory_relevance.yml` |
| P2-2 `CompressionStrategyData` + `compression_strategy.yml`、`CompressionScoringChain`（priority/ratio 具名层）、`CompressionStrategyFactory` 按配置注册与轨迹/失败日志（提交 `79126382e`） | `CompressionStrategyFactory.TryGetStrategy` / `GetStrategiesForType` / 默认内置策略注册 | ✅ | ✅ `Brain.Context.Tests` 27 passed；内嵌资源反射命中 `JoinCode.Brain.ContextCompression.compression_strategy.yml` |
| P2-3 `QueryRoutingData` + `query_routing.yml`、`VectorQueryEngine`/`SymbolQueryEngine`/三个具名路由处理器与 `QueryRouteChain`、`HybridQueryRouter.SearchWithTraceAsync`（提交 `59f60703a`） | `HybridQueryRouter.SearchAsync` 路由与降级路径 | ✅ | ✅ `CodeIndex.Tests` 11 passed；内嵌资源反射命中 `JoinCode.CodeIndex.query_routing.yml` |
| 全量跨域编译、门禁、真机探针与文档回写（本提交） | 仓库 CI/本地验收与后续维护 | ✅ | ✅ 见 §4 |

## 4. 验收记录

### 4.1 编译（真实输出摘要）

命令：`pwsh -NoProfile -File non_deliverables_tools\scripts\Build-AllDomains.ps1`

```text
[build] 模式=Fast 项目=239 配置=Debug
[build] 临时解决方案: D:\project\w1\.xxx\build\full.slnx
[build] 通过：239 个项目，用时 02:22.72
[build] 日志: D:\project\w1\.xxx\logs\build\20261220-020401-full.log
exit=0
```

### 4.2 受影响测试组（全量编译后复跑，真实输出摘要）

| 测试项目 | 过滤条件 | 结果 |
|---|---|---|
| `Agents.Tests` | `ProgressiveCompactorTests \| SubAgentRecoveryTests` | 15 passed，0 failed，exit=0 |
| `Hands.Api.Tests` | `SearchProviderCoordinatorTests` | 14 passed，0 failed，exit=0 |
| `Llm.Tests` | `StreamingFallback` | 43 passed，0 failed，exit=0 |
| `Vault.Memdir.Tests` | `MemoryRelevance` | 53 passed，0 failed，exit=0 |
| `Brain.Context.Tests` | `CompressionStrategyFactoryTests` | 27 passed，0 failed，exit=0 |
| `CodeIndex.Tests` | `HybridQueryRouterTests` | 11 passed，0 failed，exit=0 |

### 4.3 嵌入资源核验（PowerShell 反射 `GetManifestResourceNames()`，真实输出）

```text
agents_coordinator_core: JoinCode.Agents.Coordinator.Core.subagent_recovery.yml
hands_web: JoinCode.Hands.Web.search_providers.yml
llm: JoinCode.Llm.streaming_fallback.yml
vault: JoinCode.Vault.memory_relevance.yml
compression: JoinCode.Brain.ContextCompression.compression_strategy.yml
code_index: JoinCode.CodeIndex.query_routing.yml
```

### 4.4 jcc 真机探针（真实输出摘要）

| 命令 | 真实输出摘要 | exit |
|---|---|---|
| `jcc.exe --help` | 输出 `JoinCode - AI 智能体命令行工具` 用法帮助 | 0 |
| `jcc.exe mcp_call bash '{"command":"echo probe-ok"}'` | `{"ok":true,"data":"probe-ok\n\| ExitCode \| Success \| Duration \|\n...` | 0 |
| `jcc.exe mcp_call read '{"file_path":"resources/config/compression_strategy.yml"}'` | `{"ok":true,"data":"1\tschema_version: 1\n2\tpriority_weight: 10\n..."}` | 0 |
| `jcc.exe mcp_call read '{"file_path":"resources/perception/query_routing.yml"}'` | `{"ok":true,"data":"... route_by_kind ... fallback_order ..."}` | 0 |
| `jcc.exe --dump-nodes --json` | 输出节点清单 JSON 尾部 `] }` 完整闭合 | 0 |

覆盖路径：jcc 启动与帮助、MCP 工具调用（bash/read）、新 YAML 实体文件可读、节点树导出。
**未覆盖路径及原因**：未在真机触发完整“子代理真实卡死→恢复/压缩”、真实 LLM 流式降级、真实外部搜索供应商切换、真实向量索引语义降级与真实 LLM 压缩请求——这些需要真实模型 API Key / 外部网络或长时间阻塞场景，本轮由各模块单元/集成测试与内嵌资源加载核验覆盖；Windows 本机环境，未跨平台验证。

### 4.5 门禁脚本

- 全部 `Verify-*.py` 逐个运行；本轮在本地安装 PyYAML 后 `Verify-Capabilities.py` / `Verify-EnvCatalog.py` / `Verify-ExecutionToolRegistry.py` 均 exit=0（能力清单 capabilities=7；环境变量词典 153 项；执行工具注册表 25 工具）。
- `Verify-LineEndings.py` / `Verify-NullForgivingBudget.py` / `Verify-FeatureFlagCatalog.py` 每个特性提交前均 exit=0。
- `Verify-FastRunnerSubset.py` 需真实 fast runner 参数（`--exe/--test-dll` 且 runner 支持 `--list`），本轮未用正确 runner DLL 调用，exit=2（参数/运行时前提不满足），未作为本任务改动失败的证据。

### 4.6 顺带修复的缺陷

1. **P1-1 激活失败残留记录**：原实现激活失败后 `_activationTimes` 记录未移除，导致该 Agent 后续卡死永久跳过；改用状态机 `ActivationFailed → Compacting → CompactionCompleted → Idle` 回收，并补“激活失败回收/恢复超时/链路接管/并发仅一个 Stalled 成功”测试。
2. **P2-1 无查询词但带标题场景产生 NaN**：原 `title` 评分以查询词数为分母，空词表时 0/0；评分链在关键词层无有效词时短路加 0，并补“空词表返回空结果而非 NaN”测试。
3. **P2-2 估算异常静默吞**：原 `catch { continue; }` 无任何记录；现 `RatioScoreStage` 产出 `Failed=true` 轨迹（含异常类型与消息）并由工厂 `LogWarning`，不影响其他候选正常评分。
4. **P2-3 搜索异常静默降级**：原 `SearchSemanticAsync`/`SearchSymbolsAsync` `catch { return []; }` 丢异常信息；现 `VectorQueryEngine`/`SymbolQueryEngine` 归类为 `unavailable/empty/failed` 并有原因，`HybridQueryRouter` 统一记录轨迹与 `LogWarning`，取消异常继续原样抛出。