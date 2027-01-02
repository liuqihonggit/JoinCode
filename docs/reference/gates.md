# 门禁脚本索引

> ⚠️ 本文件由 `non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 生成，**不要手改**；改数据源后运行 `python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 重新生成（CI 校验是否过期）。

> 数据源：`non_deliverables_tools/scripts/Verify-*.py` 模块说明 + `.github/workflows/*.yml` 引用。改动相关区域后按本表选跑门禁（本地运行：`python non_deliverables_tools/scripts/<脚本>`）。

共 **63** 个门禁脚本。

| 门禁脚本 | 目的（取自脚本头说明） | CI 工作流 |
|---|---|---|
| [`Verify-AdrNumbering.py`](../../non_deliverables_tools/scripts/Verify-AdrNumbering.py) | ADR 编号唯一性门禁 — 新 ADR 从 0193 起单一递增，禁止并发 PR 复用同一编号。 | `ci-architecture.yml` |
| [`Verify-AiSlashMapWiring.py`](../../non_deliverables_tools/scripts/Verify-AiSlashMapWiring.py) | DSG084 接线门禁 — AI 主动斜杠命令与 MapReduce 上下文折叠/按需检索。 | `ci-architecture.yml` |
| [`Verify-AnalyzerGuidance.py`](../../non_deliverables_tools/scripts/Verify-AnalyzerGuidance.py) | AI 引导式诊断契约审计（ADR 0207）。 | `ci-architecture.yml` |
| [`Verify-AnalyzerRuleIds.py`](../../non_deliverables_tools/scripts/Verify-AnalyzerRuleIds.py) | 扫描 [AnalyzerRule] 的 Id 唯一性与号段占用。 | `ci-architecture.yml` |
| [`Verify-AtomicFileSingleWriter.py`](../../non_deliverables_tools/scripts/Verify-AtomicFileSingleWriter.py) | 原子文件写入门禁：租约 + 临时文件 + rename 只允许存在于 AtomicFile.cs。 | `ci-unit-tests.yml` |
| [`Verify-BackgroundPerceptionFlow.py`](../../non_deliverables_tools/scripts/Verify-BackgroundPerceptionFlow.py) | DSG078 §9 万物皆后台感知真机验收（本地 SSE mock + 真实 jcc.exe）。 | —（本地） |
| [`Verify-BuildCoverage.py`](../../non_deliverables_tools/scripts/Verify-BuildCoverage.py) | 构建覆盖门禁（ADR 0210）。 | `ci-architecture.yml` |
| [`Verify-Capabilities.py`](../../non_deliverables_tools/scripts/Verify-Capabilities.py) | 能力/插件清单一致性门禁（TASK169 P4）。 | `ci-unit-tests.yml` |
| [`Verify-CliNodeInheritance.py`](../../non_deliverables_tools/scripts/Verify-CliNodeInheritance.py) | G2 节点继承的生产落地门禁（TASK097 §14）：node.inherit.yaml 叠加文件必须真的生效。 | `ci-unit-tests.yml` |
| [`Verify-ComponentReferences.py`](../../non_deliverables_tools/scripts/Verify-ComponentReferences.py) | 门禁：modules/** 方向的 ProjectReference 必须带「源码 / 打包组件」条件对。 | `ci-unit-tests.yml` |
| [`Verify-ConstClassification.py`](../../non_deliverables_tools/scripts/Verify-ConstClassification.py) | 数值常量分类台账门禁 — ADR 0213 阶段三。 | `ci-unit-tests.yml` |
| [`Verify-DeadCode.py`](../../non_deliverables_tools/scripts/Verify-DeadCode.py) | 死代码同步门禁（TASK362 P5）：只跑 analyze 或受影响的单域 scope，严禁全仓 audit。 | —（本地） |
| [`Verify-DocMetadata.py`](../../non_deliverables_tools/scripts/Verify-DocMetadata.py) | 文书三要素与时效门禁 — 根因/触发条件/有效期登记对账（JCC-A 条例第三十七、三十三、四十一条）。 | `ci-architecture.yml` |
| [`Verify-EntityIdentity.py`](../../non_deliverables_tools/scripts/Verify-EntityIdentity.py) | TASK399 门禁：唯一身份映射与实体 Registry 视图边界。 | `ci-architecture.yml` |
| [`Verify-EnvCatalog.py`](../../non_deliverables_tools/scripts/Verify-EnvCatalog.py) | 环境变量语义词典门禁 — ADR 0213 组织层扩展。 | `ci-unit-tests.yml` |
| [`Verify-ErrorCatalog.py`](../../non_deliverables_tools/scripts/Verify-ErrorCatalog.py) | 运行时错误词典门禁 — ADR 0213 组织层扩展。 | `ci-unit-tests.yml` |
| [`Verify-ExecutionToolRegistry.py`](../../non_deliverables_tools/scripts/Verify-ExecutionToolRegistry.py) | 执行工具治理注册表门禁 — ADR 0213。 | `ci-architecture.yml` |
| [`Verify-ExplicitOrder.py`](../../non_deliverables_tools/scripts/Verify-ExplicitOrder.py) | 真机校验「显式顺序表」是否生效 — 启动 jcc 比对实际装配顺序与 YAML 声明。 | `ci-unit-tests.yml` |
| [`Verify-FailFastConsumers.py`](../../non_deliverables_tools/scripts/Verify-FailFastConsumers.py) | TASK100 S10 / §25.7 D6 — 锁住「实例型消费点必须显式开启 failFastOnMissing」。 | `ci-unit-tests.yml` |
| [`Verify-FastRunnerSubset.py`](../../non_deliverables_tools/scripts/Verify-FastRunnerSubset.py) | 校验 fastrunner 用例集是正式测试集的子集（ADR 0186）。 | `ci-unit-tests.yml` |
| [`Verify-FeatureFlagCatalog.py`](../../non_deliverables_tools/scripts/Verify-FeatureFlagCatalog.py) | 安全开关与阈值/参数注册表门禁 — ADR 0213。 | `ci-unit-tests.yml` |
| [`Verify-GhProtocolConsistency.py`](../../non_deliverables_tools/scripts/Verify-GhProtocolConsistency.py) | jcc-gh 协议一致性静态门禁 — 校验 jcc-gh.yaml 动作参数/别名 与 handler 特性 + gh_cli.yml 不漂移。 | `ci-architecture.yml` |
| [`Verify-GuiHostConfigIo.py`](../../non_deliverables_tools/scripts/Verify-GuiHostConfigIo.py) | GUI 宿主配置 I/O 门禁：Host 层不得绕过共享配置入口读写用户配置文件。 | `ci-architecture.yml` |
| [`Verify-HonestyChecklist.py`](../../non_deliverables_tools/scripts/Verify-HonestyChecklist.py) | 诚实清单一致性门禁 —— resources/honesty/checklist.yaml 与它的可视化文档必须同源。 | `ci-unit-tests.yml` |
| [`Verify-HostProcessIsolation.py`](../../non_deliverables_tools/scripts/Verify-HostProcessIsolation.py) | 宿主 ↔ 分组进程隔离门禁 — 宿主不引用 process 实现，分组 exe 不反向依赖宿主（ADR 0267 / TASK392 P3）。 | `ci-architecture.yml` |
| [`Verify-ImmutablePrefix.py`](../../non_deliverables_tools/scripts/Verify-ImmutablePrefix.py) | 不可变前缀门禁 — 禁止运行期改写协议 tools 数组与系统提示前缀（ADR 0267 / TASK391）。 | `ci-architecture.yml` |
| [`Verify-Invariants.py`](../../non_deliverables_tools/scripts/Verify-Invariants.py) | 不变量登记册可执行性校验（ADR 0235）。 | `ci-daily-main-verify.yml` |
| [`Verify-JccaRegulation.py`](../../non_deliverables_tools/scripts/Verify-JccaRegulation.py) | JCC-A 条例门禁 — 条文对账 + 落层洋葱 + 生产零锁 + 状态机登记（ADR 0241）。 | `ci-daily-main-verify.yml` |
| [`Verify-LegacyIdCatalog.py`](../../non_deliverables_tools/scripts/Verify-LegacyIdCatalog.py) | TASK402 门禁：旧字符串 ID 分层目录、源生成清单与统一共享内核。 | `ci-architecture.yml` |
| [`Verify-LineEndings.py`](../../non_deliverables_tools/scripts/Verify-LineEndings.py) | 仓库行尾门禁 — 索引中的文本文件必须存 LF。 | `ci-unit-tests.yml` |
| [`Verify-NoBareTaskCompletionSource.py`](../../non_deliverables_tools/scripts/Verify-NoBareTaskCompletionSource.py) | JCC 门禁：生产代码禁止裸 TaskCompletionSource（ADR 0200）。 | `ci-unit-tests.yml` |
| [`Verify-NoHandwrittenNodeFactory.py`](../../non_deliverables_tools/scripts/Verify-NoHandwrittenNodeFactory.py) | 禁止新增手写节点工厂 — 「一个节点只在一处声明」的最后一道闸。 | `ci-unit-tests.yml` |
| [`Verify-NoLockPrimitives.py`](../../non_deliverables_tools/scripts/Verify-NoLockPrimitives.py) | JCC4008 门禁：显式锁原语基线只减不增。 | `ci-unit-tests.yml` |
| [`Verify-NoWarnCentralized.py`](../../non_deliverables_tools/scripts/Verify-NoWarnCentralized.py) | 豁免归零门禁（ADR 0210）。 | `ci-architecture.yml` |
| [`Verify-NodeBridgeCapability.py`](../../non_deliverables_tools/scripts/Verify-NodeBridgeCapability.py) | TASK097 §15 — 锁住插件节点桥接与能力路由的架构约定。 | `ci-unit-tests.yml` |
| [`Verify-NodeConsistency.py`](../../non_deliverables_tools/scripts/Verify-NodeConsistency.py) | 真机校验「节点表 ↔ 工厂 catalog ↔ 契约」三方一致 — 启动 jcc 读结构化 dump。 | `ci-unit-tests.yml` |
| [`Verify-NodeFactoryCoverage.py`](../../non_deliverables_tools/scripts/Verify-NodeFactoryCoverage.py) | 真机校验「节点声明 ↔ 运行期工厂来源」的分类一致性 — 启动 jcc 读结构化 dump。 | `ci-unit-tests.yml` |
| [`Verify-NullForgivingBudget.py`](../../non_deliverables_tools/scripts/Verify-NullForgivingBudget.py) | JCC11003 门禁：null-forgiving `!` 生产代码零容忍 + 测试代码存量只减不增。 | `ci-daily-main-verify.yml` |
| [`Verify-ParkedParts.py`](../../non_deliverables_tools/scripts/Verify-ParkedParts.py) | 校验停放台账纪律 — 「未声明零件必须 parked；parked 必须交代原因、ADR、负责人、到期条件」。 | `ci-unit-tests.yml` |
| [`Verify-PartCatalog.py`](../../non_deliverables_tools/scripts/Verify-PartCatalog.py) | 校验零件目录三方一致 — 「profile 声明 ↔ 零件目录 ↔ 工厂实现」。 | `ci-unit-tests.yml` |
| [`Verify-PerceptionCatalog.py`](../../non_deliverables_tools/scripts/Verify-PerceptionCatalog.py) | DSG078 感知目录门禁 — 校验 YAML 目录、强类型常量、内嵌资源与工厂入口一致。 | `ci-architecture.yml` |
| [`Verify-PerceptionDaemonFlow.py`](../../non_deliverables_tools/scripts/Verify-PerceptionDaemonFlow.py) | ADR 0244 感知独立进程（jccperception）真机验收（本地 SSE mock + 真实 jcc.exe / jccperception.exe）。 | —（本地） |
| [`Verify-PerceptionDecisionFlow.py`](../../non_deliverables_tools/scripts/Verify-PerceptionDecisionFlow.py) | DSG078 感知推荐/决策/执行/实验真机验收（本地 SSE mock + 真实 jcc.exe）。 | —（本地） |
| [`Verify-PrimitiveCatalog.py`](../../non_deliverables_tools/scripts/Verify-PrimitiveCatalog.py) | TASK396 门禁：非 ID 原始类型值对象目录 + 存量声明基线只减不增。 | `ci-architecture.yml` |
| [`Verify-ProfileFragments.py`](../../non_deliverables_tools/scripts/Verify-ProfileFragments.py) | 校验 profile 分片结构 — 「分片存在、无环、无重复 consumer:node、根清单完整」。 | `ci-unit-tests.yml` |
| [`Verify-PromptYamlConsistency.py`](../../non_deliverables_tools/scripts/Verify-PromptYamlConsistency.py) | 提示词 yml 一致性门禁（DSG055）。 | `ci-unit-tests.yml` |
| [`Verify-RegistrationOrder.py`](../../non_deliverables_tools/scripts/Verify-RegistrationOrder.py) | 注册顺序表双向对账 — resources/orders.yaml 与源码实现必须完全一致。 | `ci-unit-tests.yml` |
| [`Verify-RgProtocolSync.py`](../../non_deliverables_tools/scripts/Verify-RgProtocolSync.py) | jcc-rg 协议单源一致性门禁（ADR 0271 D1/D3，P13b）— 静态对照解析器与 jcc-rg.yaml。 | `ci-architecture.yml` |
| [`Verify-ServiceClassification.py`](../../non_deliverables_tools/scripts/Verify-ServiceClassification.py) | 服务装配清单门禁 — `services/*.yaml` 必须覆盖零件目录里的每个服务，且条目只增不减。 | `ci-unit-tests.yml` |
| [`Verify-SharedMetricsIsolation.py`](../../non_deliverables_tools/scripts/Verify-SharedMetricsIsolation.py) | 静态隔离门禁：读写进程级全局计数器的测试必须归入同一 xUnit Collection。 | `ci-architecture.yml` |
| [`Verify-SituationHostSwitch.py`](../../non_deliverables_tools/scripts/Verify-SituationHostSwitch.py) | TASK336 跨电脑切换可重复真机验收脚本（DSG076 / ADR 0240）。 | —（本地） |
| [`Verify-SituationReactFlow.py`](../../non_deliverables_tools/scripts/Verify-SituationReactFlow.py) | TASK336 ReAct 行为状态机与协议剥离真机验收（DSG076 / ADR 0240）。 | —（本地） |
| [`Verify-SlashCommandPolicies.py`](../../non_deliverables_tools/scripts/Verify-SlashCommandPolicies.py) | 斜杠命令源码与生成物/权限策略对账 — ADR 0168「有参无权/有权无参编译期拦截」。 | `ci-unit-tests.yml` |
| [`Verify-StyleGate.py`](../../non_deliverables_tools/scripts/Verify-StyleGate.py) | 风格门禁 — 全仓风格统一检查（TASK099 B7）。 | `ci-daily-main-verify.yml` |
| [`Verify-TaskNumbering.py`](../../non_deliverables_tools/scripts/Verify-TaskNumbering.py) | TASK 编号唯一性门禁 — 防止任务文档重号复发。 | `ci-unit-tests.yml` |
| [`Verify-ToolCoreBoundary.py`](../../non_deliverables_tools/scripts/Verify-ToolCoreBoundary.py) | ToolCore 纯核边界门禁 — 纯核零 DI/IO/会话，宿主与分组 exe 共用单一实现（TASK392）。 | `ci-architecture.yml` |
| [`Verify-ToolExecutionMiddlewareWiring.py`](../../non_deliverables_tools/scripts/Verify-ToolExecutionMiddlewareWiring.py) | 校验数据驱动工具执行管道中间件接线完整 — 「service 登记 ↔ nodes 绑定 ↔ profile 装配」。 | `ci-unit-tests.yml` |
| [`Verify-ToolExecutionPolicy.py`](../../non_deliverables_tools/scripts/Verify-ToolExecutionPolicy.py) | 执行语义注册表门禁 — 把 node.yaml 的真实工具清单与 tool_execution.yaml 对齐（ADR 0173）。 | `ci-architecture.yml` |
| [`Verify-ToolGroupNodes.py`](../../non_deliverables_tools/scripts/Verify-ToolGroupNodes.py) | 工具组三方一致性门禁 + profile 工具面对账表。 | `ci-unit-tests.yml` |
| [`Verify-ToolParamNames.py`](../../non_deliverables_tools/scripts/Verify-ToolParamNames.py) | 真机验证：独立工具 exe 的参数名归一化与宿主路径一致。 | `ci-unit-tests.yml` |
| [`Verify-ToolSingleSource.py`](../../non_deliverables_tools/scripts/Verify-ToolSingleSource.py) | 工具单一真相源派生一致性门禁 — tool_exposure.yaml 为唯一登记，其余清单必须精确派生（ADR 0267 / TASK393）。 | `ci-architecture.yml` |
| [`Verify-ToolSurface.py`](../../non_deliverables_tools/scripts/Verify-ToolSurface.py) | 工具与命令表面四表对账（TASK168 S1）。 | `ci-unit-tests.yml` |
| [`Verify-WarningSuppression.py`](../../non_deliverables_tools/scripts/Verify-WarningSuppression.py) | 警告抑制审计：三层载体（NoWarn / pragma / SuppressMessage）分类 + 分级建议。 | `ci-architecture.yml` |
