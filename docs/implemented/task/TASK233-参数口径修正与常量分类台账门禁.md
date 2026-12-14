# TASK233 — 参数目录口径修正、decimal 支持与数值常量分类台账门禁

- 状态：已完成（2026-12-15）
- 关联：[ADR 0213 §7](../adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK232](TASK232-可调参数全量YAML化与门禁零依赖化.md)
- 起点：main `d55c1b15c`（PR #1027 合并后）

## 1. 背景（为什么还有这一轮）

TASK232 交付「248 个可调参数进 YAML」并合并后，复核时发现旧盘点脚本有两处盲区：

1. 扫描类型漏了 `decimal`：预算上限、会议默认预算、兜底计费单价没进候选；
2. `classify_params.py` 的魔数文件正则含未锚定 `Native` / `Constants\.cs$`：`native_tui`、`native_gui` 整目录与 `WorkflowConstants.cs` 被误判成魔数文件，53 个在用可调常量从未进入第一批。

同时 `Verify-FeatureFlagCatalog.py` 从未接进 CI，且留在代码里的数值常量没有已提交台账——新写硬编码 `const` 无人拦截。

## 2. 实施

1. **decimal 支持**：`FeatureFlagCatalog` `AllowedTypes` 加 `decimal`，新增 `GetDecimal`；`/doctor` 展示 decimal；门禁允许类型同步。
2. **补迁 74 个参数**：`WorkflowConstants` 可达非编译期约束 41 项；modules 误判可调项 25 项；decimal 预算/计费 8 项（cognition `ModelPricingTable` 两别名改为引用 abstractions 属性，不占新 key）。参数总量 248 → 322。
3. **数值常量分类台账**：`non_deliverables_tools/scripts/const-classification-ledger.json`（614 项：compiletime 177 / local 18 / unreachable 197 / internal 222）。
4. **新门禁 `Verify-ConstClassification.py`**（零依赖，约 1.4s）：未登记新增 / 类型漂移 / 未分类 / 台账过期均 FAIL；`--write` 只清过期并把新增标 unclassified。
5. **`Verify-FeatureFlagCatalog.py` 增强**：thresholds + parameters 消费点检查（全量生产源码），孤立 YAML 参数判红。
6. **CI 接线**：`ci-unit-tests.yml` module-order job 新增两步门禁。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| decimal 参数类型 | `GetDecimal` + `AllowedTypes` + doctor 分支 | 预算/计费 8 项 | ✅ | ✅ 单测 `GetDecimal_BudgetAndPricingDefault_ReadsYamlDefault` 通过；真机 `JCC_PARAM_MEETING_CONFIG_VALIDATOR_DEFAULT_BUDGET_USD=250.5` 显示 250.5 |
| 补迁被误判可调参数 | `WorkflowConstants` 41 + modules 25 迁为 `static readonly` | 66 处声明，消费侧零改动 | ✅ | ✅ 门禁 `10 开关 / 6 阈值 / 322 参数`；默认值对账 322 处 0 漂移；0 孤立消费点 |
| 编译期约束/死常量保留 | 回退保持 const 并登记台账原因 | 12 编译期约束 + 14 死常量 | ✅ | ✅ 全量编译 0 警告 0 错误 |
| 数值常量分类台账 | `const-classification-ledger.json` 614 项 | 4 类 + 原因 | ✅ | ✅ 门禁 `[OK] 数值常量分类台账通过：614 项在册（compiletime=177 / local=18 / unreachable=197 / internal=222）` |
| 新增硬编码拦截 | `Verify-ConstClassification.py` | 扫描 modules/native_tui/native_gui | ✅ | ✅ 负向实验：临时 `MaxProbeRetries=7` 判红；台账过期判红；还原后 OK（1.4s） |
| YAML 消费点对账 | `Verify-FeatureFlagCatalog` parameters 消费检查 | 全量生产源码 | ✅ | ✅ 正向 OK（3.0s，`python -S` 可跑）；负向伪造孤立参数判红 |
| CI 门禁接线 | `ci-unit-tests.yml` module-order 两步 | 两道门禁 | ✅ | ✅（待本轮 PR CI 结果；已本地跑通两道门禁） |
| 跨 slnx 边界 | `native_tui_host`（不在 slnx 44 工程内）单独编译 | 3 个文件迁入 | ✅ | ✅ `dotnet build modules/apps/native_tui_host/NativeTui.Host.csproj` 0 警告 0 错误 |
| 全量编译 | `dotnet build build/sln/JoinCode.slnx -m:1` | — | ✅ | ✅ 0 个警告 0 个错误（3m07s） |

## 4. 未验证路径

- GUI 宿主 `/doctor` 面板未实测（CLI 真机已验证）。
- 322 项参数未逐项行为回归（编译 + 默认值算术对账 + 定向单测 + 真机展示四层保证）。
- `WorkflowConstants` 14 个死常量只记账未清理；native_tui/native_gui 93 个疑似可调常量因零依赖架构只登记 `unreachable`。

## 5. 决策记录

见 ADR 0213 §7 的 Auto Decision。
