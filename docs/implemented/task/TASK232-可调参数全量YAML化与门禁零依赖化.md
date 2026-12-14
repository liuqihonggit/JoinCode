# TASK232 — 可调参数全量 YAML 化与门禁零依赖化

- 状态：已完成（2026-12-14）
- 关联：[ADR 0213 §6](../proposed/adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、ADR 0186（高频环预算）、ADR 0010（GlobalUsings）、ADR 0023（减法）
- 用户指令：「我想把所有的开关、超参数都写到 yml，这样就可以方便区分。而且还有什么东西没有零件化的，都去做完它。」

## 1. 目标与边界

把散落在 156 个文件的可调参数收敛到 `resources/config/feature_flags.yaml`，让用户在 `/doctor` 一眼看全「有哪些可调项、默认值多少、怎么覆盖」。

盘点（`.xxx/inventory_consts.py` / `classify_params.py`）结果：

| 层 | 数量 | 处置 |
|---|---|---|
| string 常量 | 3211 | 不动（错误码/协议字面量，非超参数） |
| tier1 可调参数 | 289 → 实际迁入 248 | 进 YAML + 消费点改属性 |
| tier2 只读魔数 | 467 | 保留 C#（Win32/协议码） |
| tier3 编译期约束 | 150 | 保留 C#（switch attribute 数组 pattern 方法内局部 循环依赖） |

35 个 tier1 候选在编译验证中识别为不可迁并回退：方法内局部 const（13）、循环依赖工程（5）、链式基座（1）、pattern matching（6）、generator 工程（2）、孤立清理（3）等。

## 2. 实施

1. `feature_flags.yaml` 新增 `parameters:` 段（248 项），字段复用 flags 的 key/env/type/default/fail_safe/group/description；env 统一 `JCC_PARAM_<CLASS>_<NAME>`。
2. `FeatureFlagCatalog` 扩展：解析 parameters、支持 double/float、GetInt/GetLong 兼容两段、新增 GetDouble/GetFloat/GetFloat。
3. 消费点脚本化迁移：`const TYPE X = V;` → `static readonly TYPE X = FeatureFlagCatalog.GetX("key"); // yaml默认 V`（185 文件改动，消费侧零改动）；50 个工程 GlobalUsings 追加 using。
4. `Verify-FeatureFlagCatalog.py` 移除 pyyaml 依赖，改零依赖解析器，对账 parameters。
5. `DoctorCommand` 新增 `[可调参数]` 节并分页：默认首页 20 项 + 域计数 + 续页提示；`/doctor params [域] [页码]` 只看参数，越界钳到末页，未知域/参数报用法。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 248 个可调参数进 YAML | `feature_flags.yaml` parameters 段 | `FeatureFlagCatalog.Default.Parameters` | ✅ | ✅ 门禁 `[OK] 10 开关 / 6 阈值 / 248 参数` |
| 类型系统支持 double/float | `GetDouble`/`GetFloat` | SearchConfig 等 27 个浮点参数 | ✅ | ✅ `FeatureFlagCatalogParametersTests` GetDouble 通过 |
| 消费点零改动迁移 | `static readonly` 属性 | 248 处声明替换，消费侧未改 | ✅ | ✅ 全量编译 0 警告 0 错误 |
| 默认值零漂移 | YAML default = const 原值求值 | 248 项算术求值对账 | ✅ | ✅ 0 不一致 |
| YAML↔代码消费对账 | `verify_migration.py` | 参数 key ↔ GetX 消费 | ✅ | ✅ 0 孤立（测试假 key 除外） |
| 门禁零依赖 | 自研极简解析器 | `python -S` 可跑 | ✅ | ✅ 0.43s，无 site-packages 仍 `[OK]` |
| /doctor 展示参数（分页 + 可读口径） | `[可调参数]` 节 + `ParameterPageSize=20` | TUI/CLI | ✅ | ✅ 真机：默认「248 项 — 第 1/13 页」；`params cognition 2`→2/3；`params guard`→1/1；`params cognition 99`→钳到 3/3；`params bogus`/`foo` 报用法；标签用 description、整型走单位化（`32 KiB（32768 字节）`/`1500 ms`）、key/env 仅 `JCC_DOCTOR_VERBOSE=1` 露出 |
| 环境变量覆盖 | `JCC_PARAM_*` | 部署覆盖 | ✅ | ✅ 真机设 `...MIN_VERIFIER_LENGTH=50` 显示 50 |
| 性能（热路径） | `static readonly` 启动期求值 | 搜索排序循环 | ✅ | ✅ 编译期确认无每读环境变量 |
| 手写注册零件化评估 | 63 处逐类评估 | Scan 门禁台账 | ✅ | ✅ 结论：均不适合，台账 67 > 扫描 63（只减不增） |

## 4. 未验证路径

- GUI 宿主的 /doctor 面板未实测（CLI/TUI 已验）；环境变量覆盖只验了 1 个参数（机制对全部 248 项一致）。
- 248 个参数逐一真机行为回归未做（编译 + 默认值对账 + 单测三层保证）；仅高风险的删除阈值、搜索权重走了针对性验证。

## 5. 决策记录

见 ADR 0213 §6 的四条 Auto Decision。核心：全量口径取「可调参数全量」而非字面 915 个 const 全迁——把 3211 个 string 字面量和 150 个编译期约束混进 YAML 只会淹没真正可调项，且技术上不可行。
