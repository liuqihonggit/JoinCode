# TASK333-架构审计与开关管线可验证门禁

> 一次架构审计 + 可验证门禁落地：洋葱中间件、LINQ 链、YAML 配置、功能开关。

## 审计结论（先查证后修改）

| 主题 | 审计发现 | 处置 |
|---|---|---|
| 洋葱模型（中间件管道） | `PipelineParts` 的 15 条 Task/Stream 管道 + Query 管道都订阅 `ProfileSwitching` 重建，但 `BrainParts` 的 preprocess analyze/prepare 链只在首次解析时构建一次，`/profile` 运行期切换后仍走旧链（`ProfileCommand` 只提示重建 Task/Stream） | 修复：`ChatPreprocessor.Rebuild` + `BrainParts` 订阅 `ProfileSwitching` 重建；补 `ChatPreprocessorProfileRebuildTests` 回归；真机同进程验证 |
| 洋葱模型文档 | README 手工维护的 14 条管线表与实际 `resources/profiles/base/*.yaml`（31 消费点 / 273 节点）严重漂移（缺 CrashSnapshot/RateLimit/Modality 等节点，顺序旧） | 脚本从 YAML 生成 `docs/reference/pipelines.md`，CI `Sync-OrgReferenceDocs.py --check` 防再次漂移；README 指向生成页 |
| LINQ 链式编程 | 生产核心查询链路无长链性能问题（静态扫描仅少量冷路径诊断/分析代码）；唯一算法热循环 `GraphAnalytics.LabelPropagation` 每次迭代对每节点 `GroupBy().OrderByDescending().First()` 并反复分配 list | 改为复用 `List<int>` + 复用统计字典的单趟计数 `PickDominantLabel`，保持并列时首次出现顺序；补确定性单测，`CodeIndex.Tests` 70/70 通过 |
| 功能开关 | `JCC_DEBUGLOG` 存在多份 ad-hoc 判定：`Diag` 只认 1/true/yes（不认 on、不 trim），`NodeRegistry`/`PluginNodeBridge`/`Program.Diagnostics`/服务注册生成器只认 `== "1"`，与 `flags.yaml` 门面语义不一致；真机修复前 `JCC_DEBUGLOG=on` 调试输出 0 条，`1` 为 16 条 | `Diag.IsDebugLog` 改为 `JccFeatureFlags.DebugLogEnabled`（Lazy 缓存）；其余调用点统一走 `Diag.IsDebugLog` / `JccFeatureFlags.DebugLogEnabled`；扩展 `Verify-FeatureFlagCatalog.py` 门禁 |
| YAML / 开关配置门禁 | `Verify-FeatureFlagCatalog.py` 只查枚举与阈值消费点，不查 flag 孤立/裸读 env；`service-classification-baseline.txt` 落后 2 条（1087 vs 1089，门禁只告警）；`docs/reference/params.md` 缺新开关行导致 `--check` 红 | 门禁新增：flags 必须有生产消费点、`JccFeatureFlags` 必须有 `*Enabled` 属性、禁止 `Environment.GetEnvironmentVariable` 裸读已登记开关 env；更新基线到 1089；重新生成全部参考页 |
| 文档编号冲突（主分支合入 #1132/#1133 后） | 合并后新增 `TASK330-属性测试推广到MicrocompactService.md` 与 `ADR 0236`；本分支原 `TASK330` / `ADR 0233` / `TASK326`（显式流程感知）与主干重号，`Verify-AdrNumbering.py`、`Verify-TaskNumbering.py` 均红 | 本分支后合并文档重编号：ADR 0233→**0237**、TASK330→**TASK333**、TASK326→**TASK334**，同步所有引用并重新生成参考页；两项编号门禁通过 |

## 账单验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ChatPreprocessor.Rebuild` + `BrainParts` Profile 订阅 | `BrainParts.ResolveChatPreprocessorAsync`、`ProfileCommand` | 是 | `ChatPreprocessorProfileRebuildTests` 1/1 通过；真机 /profile ci 切换前后打印两条 preprocess 链且排除 CrashSnapshot（见验收记录） |
| `docs/reference/pipelines.md` 生成 | `Sync-OrgReferenceDocs.py`、README Middleware Pipelines 节 | 是 | 生成 31 消费点 / 273 节点；`--check` 通过 |
| `GraphAnalytics.PickDominantLabel` | `GraphAnalytics.LabelPropagation` | 是 | `CodeIndex.Tests` 70/70 通过（含并列/多数新用例） |
| `Diag.IsDebugLog` 统一开关语义 | `Diag`、`NodeRegistry`、`PluginNodeBridge`、`Program.Diagnostics`、`ServiceRegistrationGenerator` | 是 | 真机矩阵 `on=18 / TRUE=18 / 1=18 / off=0 / garbage=0`（修复前 `on=0`）；`Verify-FeatureFlagCatalog.py` 通过 |
| 增强的开关/配置门禁与同步基线 | `Verify-FeatureFlagCatalog.py`、`Sync-OrgReferenceDocs.py`、`Verify-ServiceClassification.py` | 是 | 见验收记录原样输出 |
| 文档编号重排 | `docs/implemented/adr/architecture/0237-...`、`TASK333`、`TASK334`、`DSG075`、`flags.yaml` | 是 | `Verify-AdrNumbering.py`、`Verify-TaskNumbering.py` 通过 |

## 验收记录（原样输出）

### 1. 全仓完整构建（最新基线 + 全部改动）

```text
[build] 模式=Full 项目=239 配置=Debug
[build] 临时解决方案: D:\project\w1\.xxx\build\full.slnx
[build] 通过：239 个项目，用时 02:44.92
[build] 日志: D:\project\w1\.xxx\logs\build\20261221-210713-full.log
    0 个警告
    0 个错误
```

源码生成器刷新检查（`artifacts/obj/**/GeneratedServiceRegistration.g.cs`）：

```text
total 22 old 0 new 22
```

### 2. 定向单测

```text
CodeIndex exit=0
已通过! - 失败:     0，通过:    70，已跳过:     0，总计:    70，持续时间: 156 ms - JoinCode.CodeIndex.Tests.dll (net10.0)

Composition exit=0
已通过! - 失败:     0，通过:     1，已跳过:     0，总计:     1，持续时间: 314 ms - JoinCode.Composition.Tests.dll (net10.0)
```

### 3. 真机验证：preprocess 链随 `/profile ci` 同进程重建（`jcc.exe` 21:09:51 最新产物）

输入两条 stdin 用户行：`hi`、`/profile ci`，退出码 `exit=0`。

```text
[ORDER] middleware preprocess-analyze-pipeline: CrashSnapshotMiddleware`1 > KeywordInjectionMiddleware > SynonymInjectionMiddleware
[ORDER] middleware preprocess-prepare-pipeline: CrashSnapshotMiddleware`1 > SystemPromptMiddleware > SessionStartContextMiddleware > MemoryRecallMiddleware > ReminderInjectionMiddleware > ToolListingInjectionMiddleware > LspDiagnosticMiddleware
已重建: Task / Stream / Preprocess 中间件管道（订阅了 ProfileSwitching）
[ORDER] middleware preprocess-analyze-pipeline: KeywordInjectionMiddleware > SynonymInjectionMiddleware
[ORDER] middleware preprocess-prepare-pipeline: SystemPromptMiddleware > SessionStartContextMiddleware > MemoryRecallMiddleware > ReminderInjectionMiddleware > ToolListingInjectionMiddleware > LspDiagnosticMiddleware
```

### 4. 真机验证：`JCC_DEBUGLOG` 开关矩阵（同一 exe，NDJSON 单查询）

```text
=== on debugHits=18 exit=10 ===
[ORDER] sandbox_providers(profile): bubblewrap > process > soft > docker
[ORDER] middleware permission-pipeline: CrashSnapshotMiddleware`1 > BypassPermissionMiddleware > AgentRestrictionMiddleware > DangerousCommandProtectionMiddleware > SandboxAutoAllowMiddleware > ConfigGetOperationMiddleware > WebFetchPermissionMiddleware > EarlyPathDenyMiddleware > ToolListPermissionMiddleware > PathPermissionMiddleware > DangerousOperationMiddleware > PlanModeMiddleware > AutoClassifierMiddleware > DefaultResultMiddleware
=== TRUE debugHits=18 exit=10 ===
[ORDER] sandbox_providers(profile): bubblewrap > process > soft > docker
[ORDER] middleware permission-pipeline: CrashSnapshotMiddleware`1 > BypassPermissionMiddleware > AgentRestrictionMiddleware > DangerousCommandProtectionMiddleware > SandboxAutoAllowMiddleware > ConfigGetOperationMiddleware > WebFetchPermissionMiddleware > EarlyPathDenyMiddleware > ToolListPermissionMiddleware > PathPermissionMiddleware > DangerousOperationMiddleware > PlanModeMiddleware > AutoClassifierMiddleware > DefaultResultMiddleware
=== 1 debugHits=18 exit=10 ===
[ORDER] sandbox_providers(profile): bubblewrap > process > soft > docker
[ORDER] middleware permission-pipeline: CrashSnapshotMiddleware`1 > BypassPermissionMiddleware > AgentRestrictionMiddleware > DangerousCommandProtectionMiddleware > SandboxAutoAllowMiddleware > ConfigGetOperationMiddleware > WebFetchPermissionMiddleware > EarlyPathDenyMiddleware > ToolListPermissionMiddleware > PathPermissionMiddleware > DangerousOperationMiddleware > PlanModeMiddleware > AutoClassifierMiddleware > DefaultResultMiddleware
=== off debugHits=0 exit=10 ===
=== garbage debugHits=0 exit=10 ===
```

（exit=10 来自无有效上游 API Key 的 401，不影响启动期 `[ORDER]` 打点计数。）

### 5. 静态门禁与编号门禁（全部 exit=0）

```text
[Verify-AdrNumbering.py] exit=0
[OK] ADR 编号门禁通过：232 个 ADR，历史重号 12 组（冻结基线 12 组）

[Verify-TaskNumbering.py] exit=0
[OK] 任务编号门禁通过：327 份任务文档，TASK152+ 编号唯一且标题一致；历史归档重号基线冻结 32 组（TASK151 及以前）

[Verify-FeatureFlagCatalog.py] exit=0
[OK] 开关目录通过：27 开关 / 6 阈值 / 1169 参数 / 97 TUI 参数（分域 16 文件）

[Sync-OrgReferenceDocs.py --check] exit=0
[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md

[Verify-ServiceClassification.py] exit=0
[OK] typed=1089 serviceIds=648 baseline=1089 hostOnly=90

[Verify-ProfileFragments.py] exit=0
[OK] profile=4 分片=10 consumer=31 无重复/无孤儿/无循环

[Verify-NodeConsistency.py] exit=0
[OK] 节点一致性通过: 273 节点 / 124 消费点（契约分布: capability=8, command-group=4, guard=16, middleware=84, provider=8, role=4）

[Verify-PartCatalog.py] exit=0
[OK] 零件目录一致: nodes=273 services=938 consumers=124 byKind={'Middleware': 84, 'Role': 4, 'Guard': 16, 'Capability': 8, 'CommandGroup': 4, 'Provider': 8} factorySources={'handwritten': 0, 'catalog': 273, 'both': 0}

[Verify-EnvCatalog.py] exit=0
[OK] 环境变量词典通过：153 项（用户 109 / 诊断 22 / 内部 16 / 测试 6）

[Verify-ParkedParts.py] exit=0
[OK] 停放台账合规: entries=0 baseline=0

[Verify-Capabilities.py] exit=0
[OK] 能力/插件清单一致: capabilities=7 plugins=6 gated=2 catalog=6

[Verify-LineEndings.py] exit=0
[OK] 索引中的文本文件全部为 LF
```

### 6. 架构门禁与真机显式顺序校验

```text
ArchitectureGate exit=0
architecture gate: PASS
契约 18/18 OK，模块文档 16/16 OK，生产域环 0，跨域目标 API 准入 0 条

Verify-ExplicitOrder exit=0
段落 49/69 个（条件段按需注入），模块 9/9 个（cli←jcc，gui←JoinCode.Engine 7 个）
显式顺序表与真机装配一致，特性里无 Order 数字。
```

## 未处理观察项（后续优化，不影响本轮验收）

1. `BrainParts.ResolvePreprocessChainAsync` 的 `declared` 计数把 `EnabledWhenFeatureFlag != null` 节点一律排除；当前 base profile 的 preprocess 节点未使用 `enabled-when`，尚未触发，后续若给 preprocess 节点加开关需改为按 flag 实际启用状态计数。
2. 仍有少量低层生产代码直接调用 `FeatureFlagCatalog.GetBool("<flagKey>")` 字符串字面量（部分 Shared/Primitives 层无法引用 `JccFeatureFlags`）；本轮门禁已禁止裸读环境变量并强制 flag 有消费点，目录字符串字面量收口留后续批次。