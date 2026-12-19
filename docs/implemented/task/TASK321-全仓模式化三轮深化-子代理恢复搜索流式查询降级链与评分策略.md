# TASK321 — 全仓模式化三轮深化：子代理恢复、搜索/流式/查询降级链与评分策略

- 状态：in_progress（2026-12-20，源自 DSG064 审计）
- 上游：DSG064（全仓模式化深挖审计三轮）、DSG063、TASK320、ADR 0040、ADR 0036、ADR 0196、ADR 0228、ADR 0202
- 目标：按 DSG064 优先级逐项落地 P1-1~P1-3、P2-1~P2-3：每项完成 YAML 单源/具名链/轨迹/状态机、单测、编译与真机可验证路径后本地提交；不创建 PR。

## 1. 设计决定

1. **配置单源 fail-fast**：新建 `subagent_recovery.yml`、`search_providers.yml`、`streaming_fallback.yml`、`memory_relevance.yml`、`compression_strategy.yml`、`query_routing.yml`，严格拒绝未知键、重复项、空链与非法数值；缺失配置启动抛错。
2. **具名链优先，状态机克制**：只有 `SubAgentStallDefenseCoordinator` 是跨事件生命周期，使用显式状态/事件迁移表与 CAS；其余候选为单次决策链，不硬造 FSM。
3. **行为兼容**：默认配置保持现有行为与结果语义；新增诊断轨迹不改变既有正常输出主字段，旧测试须全部保持通过。
4. **遇到 bug 一并修复**：过程中发现的缺陷按“复现→根因→修复→验收”处理，并记录在验收表/文档。

## 2. 任务清单

- [ ] P1-1 `SubAgentStallDefenseCoordinator` 显式状态机（修复激活失败残留记录）+ `ProgressiveCompactor` 三级升级链配置化
- [ ] P1-2 `SearchProviderCoordinator` 供应商顺序配置化 + 跳过/失败轨迹
- [ ] P1-3 `StreamingFallbackDecorator` 具名 fallback 触发链 + 默认配置 YAML 化
- [ ] P2-1 `MemoryRelevanceSelector` 评分层链 + 权重 YAML 化
- [ ] P2-2 `CompressionStrategyFactory` 策略顺序/权重配置化 + 选择链与异常诊断
- [ ] P2-3 `HybridQueryRouter` 路由/降级链配置化 + 降级轨迹
- [ ] 全量编译、受影响测试组、门禁脚本、jcc 真机探针与 TASK321 回写

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 待实施 | 待实施 | ⏳ | ⏳ |

## 4. 验收记录

待全量验收后回写。