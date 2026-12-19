# TASK315 — 全仓模式化治理落地：规则 YAML、显式策略链与纵深防御

- 状态：in_progress（2026-12-19）
- 上游：DSG062（全仓模式化深挖审计：规则 YAML + 显式链 + 纵深防御）、ADR 0228（删除保护规则链/状态机白名单）、ADR 0202（声明式组织推广）、ADR 0036（纵深防御 L1-L10）、ADR 0196（安全 fail-closed）、ADR 0047（统一危险分级）、ADR 0040（状态机过渡键）、ADR 0215（状态机回退/取消/恢复评审）
- 目标：按 DSG062 审计结论，逐项落地全部 P0/P1/P2 候选：规则数据迁入严格加载的 YAML、策略顺序声明化并产出命中规则轨迹、未知/缺件/异常按 fail-closed 处理；仅对 `ToolHealthMonitor` 建显式状态机，不把无状态请求链强改状态机。全程分项编译、测试、真机验收并本地提交（不创建 PR）。

## 1. 设计决定

1. **YAML 单源与严格加载**：新增规则一律 `schema_version` + 严格解析；未知键、重复 id/order、非法值、缺失必填表抛错；安全判定缺件不得退化成放行。YAML 只承载数据/顺序/阈值，不承载 lambda/业务逻辑。
2. **显式链 + 命中轨迹**：`PsSecurityChecker`、`BashPreCheck/BashRegex`、`PathPermissionChecker`、`AutoModeClassifier`、`CompactOutputGuard`、`CommandDangerClassifier`、`DangerousCommandProtectionMiddleware` 均拆为命名有序规则/策略，结果携带规则或步骤 id（以及轨迹），保留既有对外行为与文案关键字。
3. **纵深层次不合并**：Bash 预检/AST/正则、删除 hard gate/策略链仍各守一层；只统一元数据、顺序与诊断，不删旧层兜底。WriteDefense 保留 `WriteDefense` 构建器，装配顺序改由 profile 消费点声明。
4. **SSRF 缺段先堵**：`PrivateNetworkGuard` 网段表迁入 `resources/guard/ssrf_guard.yml` 并补齐 RFC 保留段（尤其 `100.64.0.0/10` 覆盖云元数据 `100.100.100.200`），保留双闸与重定向逐跳复检。
5. **权限矩阵 fail-closed**：`DangerousCommandProtectionMiddleware` 的 `模式 × 危险等级 → 动作` 矩阵进 YAML；未知 mode/level/缺行返回拒绝或确认，不再 `default: break` 静默穿透；Bypass 黑灯红线保持独立硬规则。
6. **路径权限内建表迁 YAML**：`PathPermissionChecker` 只迁 7 个内建内部可读目录与决策链顺序元数据；用户自定义规则仍由 `PermissionConfig` 承担，显式 deny 先于隐式 allow。
7. **唯一状态机候选**：`ToolHealthMonitor` 从分数/计数隐式推导升级为显式 `ToolHealthState` 事件迁移表 + `resources/config/tool_health_policy.yml` 阈值；其他单请求链不建状态机。
8. **本地提交、不开 PR**：遵循用户历史约束，每完成一项并编译/测试通过后本地 commit，最终统一真机探针验收与文档回写。

## 2. 任务清单

- [ ] TASK315 文档与基线落盘
- [ ] P0-1 `PrivateNetworkGuard`：`ssrf_guard.yml` + 严格加载器 + 保留网段补全 + 命名判定链 + 测试 + 真机验收
- [ ] P1-1 `WriteDefense`：`write-defense-chain` profile 消费点 + mandatory 校验 + 6 个文件写类操作接入 + 测试 + 真机验收
- [ ] P1-3 `DangerousCommandProtectionMiddleware`：`permission_decision_matrix.yml` + 命名 precheck 链 + 未知分支 fail-closed + 测试 + 真机验收
- [ ] P1-2 `PsSecurityChecker`：`ps_security_rules.yml` + 规则链 + `MatchedRuleId`/轨迹 + 异常 fail-closed + 测试 + 真机验收
- [ ] P1-4 `PathPermissionChecker`：`path_permission.yml`（内建内部目录）+ 命名策略链 + 轨迹 + 黄金用例 + 真机验收
- [ ] P1-5 Bash 规则注册表：`bash_security_rules.yml` 统一预检/正则元数据与顺序 + 保留分层 + 测试 + 真机验收
- [ ] P2-1 `SedValidation`：`sed_validation.yml` + 命名步骤 + 测试 + 真机验收
- [ ] P2-2 `CommandDangerClassifier`：剩余规则表迁 YAML + 命名分类规则链 + 轨迹 + 测试 + 真机验收
- [ ] P2-3 `AutoModeClassifier`：命名有序规则链 + 规则 id 轨迹 + 测试 + 真机验收
- [ ] P2-4 `CompactOutputGuard`：`compact_guard.yml` + 有序校验规则 + 关键词单源 + 测试 + 真机验收
- [ ] P2-5 `ToolHealthMonitor`：显式状态机 + `tool_health_policy.yml` 阈值 + 迁移矩阵测试 + 真机验收
- [ ] 全仓编译、受影响测试组、门禁脚本、真机探针总验收
- [ ] 文档回写（TASK315 + DSG062 + 必要 ADR）、四列验收表逐项打勾、本地提交

## 3. 四列验收表

> 实施过程中逐行回写真实记录；未验收不得勾选。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| （待实施）SSRF 规则 YAML + 判定链 | `WebFetchMiddleware` / `WebSsrfGuardMiddleware` | ⏳ | ⏳ |
| （待实施）WriteDefense profile 链 | 6 个 `FileToolHandlers` 写类操作 | ⏳ | ⏳ |
| （待实施）权限模式矩阵 + precheck 链 | `DangerousCommandProtectionMiddleware` | ⏳ | ⏳ |
| （待实施）PowerShell 规则清单 + 规则链 | `PsSecurityChecker` / `PsPermissions` | ⏳ | ⏳ |
| （待实施）路径权限策略链 + 内建目录 YAML | `PathPermissionChecker` | ⏳ | ⏳ |
| （待实施）Bash 规则统一清单 | `BashPreCheckRegistry` / `BashRegexCheckRegistry` | ⏳ | ⏳ |
| （待实施）SedValidation YAML 化 | `SedValidation` / `SedValidator` | ⏳ | ⏳ |
| （待实施）CommandDangerClassifier 规则链 | `CommandDangerClassifier` | ⏳ | ⏳ |
| （待实施）AutoModeClassifier 规则链 | `AutoModeClassifier` | ⏳ | ⏳ |
| （待实施）CompactOutputGuard 规则链 + 关键词 YAML | `CompactOutputGuard` / `SummaryFormatValidator` | ⏳ | ⏳ |
| （待实施）ToolHealthMonitor 状态机 + 阈值 YAML | `ToolHealthMonitor` / `ToolHealthModels` | ⏳ | ⏳ |

## 4. 验收记录

待实施完成后回填真实命令与原始输出。

## 5. 后续（不在本任务范围）

- 次级观察项（CommandInterceptionDispatcher 拦截器顺序、SandboxManager 包装 provider profile 顺序、SecurityPatterns 残留字面量、RetryPolicy 默认可重试集合）如后续有实际改动需求再单独立项。
- 不创建 PR（遵循用户历史约束）。