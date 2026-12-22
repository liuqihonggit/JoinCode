# 0241. JCC-A 条例（JoinCode 项目风格总条例）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：项目风格长期散落在 AGENTS.md 与 200+ 篇 ADR 中，AI 凭记忆执行导致分层、装配、验收口径漂移；不设总条例则新规则无处归位、旧规则无法对账。
> 触发条件：JoinCode 仓库内一切代码/配置/文档/协作行为均适用；仓库外一次性探针不适用（第二条）。条件不明时按第三十八条先作适用解释。
> 有效期：2027-12-22（复审前有效；到期按第四十一条复审续期，不得凭记忆沿用）

- 状态：accepted（2026-12-22）
- 日期：2026-12-22
- 决策者：项目负责人
- 效力：项目风格最高层级规范。既有 ADR、门禁与本条例不一致的，以本条例为准；既有 ADR 为本条例各条的实施细则。
- 配套登记：[`resources/jcca/regulation.yaml`](../../../../resources/jcca/regulation.yaml)（条文与执法者对照）· [`resources/jcca/layers.yaml`](../../../../resources/jcca/layers.yaml)（层定义与归层规则）· [`resources/jcca/state_machines.yaml`](../../../../resources/jcca/state_machines.yaml)（关键流程状态机登记）
- 关联：[ADR 0199](../architecture/0199-design-philosophy-ai-friendly-parts-yaml-jit-debug-real-machine-first.md)（设计理念）· [ADR 0180](../component_strategy/0180-service-manifest-yaml-single-truth.md)（YAML 单一装配）· [ADR 0040](../state_machine_serialization/0040-enterprise-fsm-framework.md) / [ADR 0041](../state_machine_serialization/0041-fsm-source-generator.md)（状态机）· [ADR 0185](../engineering_ci_test/0185-defense-in-depth-acceptance-method.md)（纵深防御验收）· [ADR 0080](../engineering_ci_test/0080-manual-exe-testing-guide.md)（真机验收）· [ADR 0194](../engineering_ci_test/0194-test-only-key-points-policy.md)（只守关键点）· [ADR 0228](../security_concurrency/0228-deletion-guard-policy-chain-and-yaml-rules.md)（防御规则链）· [ADR 0193](0193-docs-governance-and-reading-protocol.md)（文档治理/状态流转）· [ADR 0242](0242-cross-project-governance-portability.md)（跨项目移植与适用解释）· [ADR 0243](0243-governance-elasticity-and-binary-verification.md)（规则位阶、二值验收与分批验证细则）

## 第一章 总则

### 第一条【目的与名称】

为统一 JoinCode 项目的代码组织、配置装配、流程表达、防御设计与验证方式，制定《JCC-A 条例》（以下简称本条例）。本条例是项目风格的总规范，凡仓库内新建、修改的代码、配置、文档与协作行为，均适用本条例。

### 第二条【适用范围】

本条例适用于仓库内全部生产代码、测试代码、资源配置、门禁脚本、文档与提交信息。仓库外的临时探针、一次性取证脚本不适用本条例，但不得污染仓库目录。

### 第三条【效力与解释】

本条例为项目风格的上位规范。本条例由项目负责人解释与修改；修改须以 ADR 形式记录，并与配套登记同步。

### 第四条【基本原则】

项目风格以下列七项为纲：

（一）分层设计，类用洋葱模型，摆放文件都要分层；

（二）YAML 提取可配置项作为 key 与开关，装配用 LINQ 链式编程；

（三）用状态机描述整个流程，便于理解；

（四）纵深防御，层次化设计；

（五）用 Actor 邮箱模型代替锁，项目庞大，须全面废锁；

（六）真机验收，不得用单元测试作挡箭牌；

（七）对话直白，文书采用中国法律文书体例。

### 第五条【术语】

本条例下列用语的含义：

（一）洋葱模型：代码按依赖方向分层，只允许外层依赖内层，内层不得依赖外层。

（二）层：按第八条划定的契约层、核心层、应用层、基础设施层、宿主层。

（三）可配置项：凡可调整的阈值、时长、容量、重试次数、路径、行为策略等值。

（四）开关：可独立开启或关闭某项行为的布尔配置。

（五）状态机：以有限状态集合与显式迁移表描述流程的模型。

（六）纵深防御：同一风险由多层相互独立的检查分别拦截的防御方式。

（七）Actor 邮箱：以单写者串行消费消息队列独占共享状态的并发模型。

（八）真机验收：实际启动真实可执行程序或真实链路，并留存原样输出的验证。

### 第六条【执法与基线】

凡可自动判定的条文，应当有对应的门禁、分析器或检查脚本，并在 CI 中执行。存量违规不得以口头豁免：应当登记进基线文件，基线只减不增；新增违规一律拦截。不可自动判定的条文，依评审执行，评审否决即为不合规。

### 第七条【禁止破例】

本条例不设逐点豁免。确需例外的，应当修改本条例，不得在代码、注释、配置或测试中私自放行。

## 第二章 分层设计与洋葱模型

### 第八条【五层划分】

生产项目按下列五层归类，层号自内向外递增：

（一）第零层 契约层：`abstractions`、`collections` 域，以及目录名以 `_contracts`、`_interfaces` 结尾的项目。只放接口、模型、原语与抽象契约。

（二）第一层 核心层：目录名含 `core` 段或项目名以 `.Core` 结尾的项目，但编排协调器（目录名含 `coordinator`）与显式归层覆盖（`layers.yaml` 的 `overrides`，须写明理由）除外。只放领域核心逻辑，不得依赖外层。

（三）第二层 应用层：各域其余业务项目。负责编排核心层与契约层。

（四）第三层 基础设施层：目录名含 `infrastructure`、以 `_impl` 结尾或名称含 `adapter` 的项目，以及协议适配实现项目（MCP 客户端传输、Bridge 桥接服务等，见 `layers.yaml` 的 `overrides`）。实现 IO、网络、进程与协议适配。

（五）第四层 宿主层：`apps` 域与 `native_tui`、`native_gui`，以及组合根、命令界面与宿主管线装配项目（Composition、Slash、Pipelines 等，见 `layers.yaml` 的 `overrides`）。只做进程入口、用户界面与装配，不得被内层依赖。

### 第九条【依赖方向】

项目引用只允许从高层指向低层，或同层互引；低层不得引用高层。禁止契约层引用核心层、应用层、基础设施层、宿主层；禁止核心层引用应用层、基础设施层、宿主层；禁止应用层引用宿主层。违反本条的项目引用称为洋葱违规，应当登记基线，只减不增。

类与其所属项目同层，只得依赖同层或更内层的类型；内层类需要外层能力时，应当经契约层接口反转，由组合根注入，不得直接构造外层实现。

### 第十条【文件摆放】

（一）每个生产 `.csproj` 应当归入且仅归入一层；无法归层的项目不得入库。

（二）源码文件应当放在所属层项目目录内；不得在 `modules/` 根或域根散落 `.cs` 文件。

（三）同一项目内，文件按职责进子目录，遵守「纯文件夹或纯文件」「单文件夹直接文件不超过 40 个」（JCC10001、JCC10002）。

（四）层定义与归层规则以 `resources/jcca/layers.yaml` 为唯一真相，门禁按该文件校验，禁止在脚本中另写一份层表。

### 第十一条【禁止跨层抄近路】

外层项目不得为省事把本层实现塞进内层项目；内层不得直接构造具体基础设施。确需回调或依赖反转的，通过契约层接口加组合根注入实现。

## 第三章 配置与装配

### 第十二条【可配置项入 YAML】

凡可调阈值、时长、容量、重试次数、开关、路径策略，一律以 key 形式登记在 `resources/config/feature_flags/*.yaml` 或对应域参数 YAML 中，写全 key、env、type、default、fail_safe、group、description；代码通过强类型目录读取。禁止把可配置值写死在业务代码里。

数值常量确有必要留于代码的，应当登记常量分类台账（`Verify-ConstClassification.py`）。

### 第十三条【行为必须有开关】

一切行为变化应当有开关，统一走 `JccFeatureFlags` 与 `flags.yaml`；开关应当写明默认值与 fail_safe 属性。禁止隐式永远开启或永远关闭。新增开关应当同步 XML 注释与启动诊断。

行为开关应当分级：至少具备总开关与子开关/档位（如 off / shadow / on）；每级独立可配，便于局部试点、灰度与回退。父子关系通过 `flags.yaml` 的 `parent` 字段声明，父级关闭时子开关不得生效；存量单级开关走 `non_deliverables_tools/jcca/flag-hierarchy-baseline.txt`，由 `Verify-FeatureFlagCatalog.py` 对账。仅有一级布尔开关不足以表达多场景验证的，不得以单开关蒙混。开关的关闭态与开启态都应当在真机验收中各执行一次并留存二值证据（第二十五条）。

### 第十四条【装配用 LINQ 链式】

装配与清单组装代码应当以 LINQ 链式一次成链表达：按声明式顺序拼接 `Where`、`Select`、`SelectMany`、`OfType`、`OrderBy`、`ToArray` 等操作；禁止用多段 `if` 加 `List.Add` 的散装写法表达同一装配结果。YAML 是装配关系的唯一真相（ADR 0180）；代码只负责把 YAML 声明按链式展开。

### 第十五条【配置与装配的执法】

配置项与开关的登记、去重与对账，由 `Verify-FeatureFlagCatalog.py`、`Verify-ConstClassification.py` 执行；装配关系由 `Verify-PartCatalog.py`、`Verify-ServiceClassification.py`、`Verify-RegistrationOrder.py` 守护。

## 第四章 流程与状态机

### 第十六条【流程须状态机化】

凡具备生命周期、阶段迁移、重试、等待、取消、完成态的流程，应当以显式有限状态机描述：定义状态枚举、事件、迁移表与非法迁移处理。禁止用多个布尔标志、魔法字符串或嵌套条件隐式拼装流程状态。

### 第十七条【状态机的实现方式】

状态机实现限于项目既有三种机制：

（一）`[FsmStateMachine]` 源码生成器（ADR 0041）；

（二）`StateMachine<TState>` 显式迁移表（ADR 0040）；

（三）`ActorFsm<TState, TData, TCommand, TOut>`（Actor 内置状态机）。

新增关键流程应当登记到 `resources/jcca/state_machines.yaml`；登记内容含流程名、类型名、文件与机制。

### 第十八条【状态可观测、可恢复】

状态变更应当可记录、可断言；跨轮次、跨会话流程应当把状态以 DTO 序列化保存并支持恢复（checkpoint）。禁止把流程状态只留在局部变量或闭包中。

## 第五章 纵深防御

### 第十九条【层次设防】

对每一类风险，按下列层次分别设防；外层失守，内层仍须拦截：

（一）输入层：解析、归一化、类型与边界校验；

（二）策略层：权限、危险分级、规则链判定；

（三）执行层：执行前守卫、参数与实际目标核对；

（四）持久层：原子写入、租约、审计与回滚。

禁止把全部安全责任压在一个函数或一处检查上。

### 第二十条【fail-closed】

安全相关判定遇未知、异常、解析失败、超时，一律按拒绝处理（fail-closed），不得以「默认放行」兜底。安全相关告警不得静默吞掉。

### 第二十一条【防御须逐层验收】

每一防御层应当真机验证其拦截效果，并验证外层被绕过时内层仍能独立拦截（ADR 0185）。

## 第六章 并发与废锁

### 第二十二条【Actor 邮箱模型】

共享可变状态的并发访问，一律归 Actor 单写者邮箱串行化；消息载体用有界 `Channel<T>`，容量与背压策略应当可配置。禁止多个线程或任务直接改写同一共享状态。

### 第二十三条【全面废锁】

（一）禁止使用显式锁原语：`lock`、`Monitor`、`SemaphoreSlim`、`Semaphore`、`Mutex`、`ReaderWriterLockSlim`、`SpinLock`、事件等待句柄、`Barrier`、`CountdownEvent`，以及项目内 `AsyncLock`、`LockRef`、`AsyncLockedDictionary`、`LockRegistry`、`TimeoutLock`、`OrderedLockManager`（JCC4008）。

（二）生产代码锁原语数量必须为零。测试与 Mock 的存量进入基线，只减不增。

（三）存量锁按「新代码零新增、逐文件改造、最后清空基线」的顺序消灭；禁止新功能引入锁。

### 第二十四条【无锁替代顺位】

需要互斥或同步时，按下列顺位选择：

（一）Actor 单写者邮箱；

（二）不可变快照加 `Interlocked.CompareExchange`；

（三）`Channel<T>` 或 `TaskCompletionSource` 单飞；

（四）跨进程互斥用原子文件租约加 TTL 心跳。

## 第七章 验证与验收

### 第二十五条【真机验收为准】

交付前应当实际启动真实 exe 或真实链路验证目标行为，留存命令与原始输出。编译通过、单元测试通过均不构成可用证明；不得用单元测试作挡箭牌。

真机验收应当按变更类型自验证取证：（一）命令行/服务变更：真实命令与原样输出；（二）UI 变更：真实截图；（三）交互变更：真机键鼠操作回放（如 `tui_driver.py`）。命令行的开关关/开两态采集可用 `SwitchBinaryProbe.py`。

凡带开关的行为变更，验收必须做二值对比：由 AI 实际操作开关「关闭 → 开启」，同一输入各执行一次，留存两次原样输出/截图/键鼠记录及差异；只跑开启或只跑关闭一侧、只贴单组结果或只给结论的，视为未验收。

### 第二十六条【单元测试的合法用途】

单元测试只守三类关键点：核心业务规则（金额、权限、计费）、对外契约（API、DB schema）、曾出 bug 之处（ADR 0194）。禁止为覆盖率补测试，禁止写 getter/setter 等无意义测试。

### 第二十七条【验收报告】

验收应当报告：已执行命令与真实输出；覆盖的成功、失败、边界路径；未验证路径及原因。修复或门禁改造应当留存失败与通过两份证据。

### 第二十八条【证据构成】

凡验证机制有效性、优化效果或修复成效，应当以对比实验作为证据构成：

（一）消融实验：撤去待验机制或改动，观察结果是否退化，以证明该机制是结果所必需；

（二）AB 实验：新旧方案或实验组与对照组在同一条件下对照；

（三）AAB 实验：同一实验组重复两次并与对照组对照，以校验结果可复现。

验收报告应当写明实验分组、变量、指标、样本与真实输出；禁止只给结论、只给单组结果或以单元测试替代。

### 第二十九条【门禁即防线】

新增或修复的规则应当同时落门禁；门禁未接入 CI 的，应当在任务文档写明原因与本地执行命令。

## 第八章 对话与文书

### 第三十条【对话直白】

与用户沟通应当直白：先给结论，再给依据；不绕弯、不堆术语、不说套话；有冲突、有风险、有未验证项必须如实说明。

### 第三十一条【法律文书体例】

本条例及同类规范文书采用中国法律文书体例：分章列条，条文冠以「第X条【条旨】」；使用「应当」「不得」「可以」「一律」「必须」等规范用语，直白无歧义；条下分项用（一）（二）（三）。

### 第三十二条【分任务提交】

用户一次提出两个以上任务要求时，应当按任务分别提交（单独 commit）：每个提交只含一个任务的改动及其对应文档。除用户明确要求合并提交外，不得把多个任务的改动放一起提交。

### 第三十三条【记录纪律】

重大结论写入 ADR，一次性执行写入 TASK 台账；TASK 应当附四列验收表（基建实现、消费点、已实现、已验收）。踩坑记录应当写清当前条件；仅不可从代码或 git 推导的事实才写入记忆。

文书落点依其目的区分：`design/` 专用于尚未收敛的多候选方案设计与 AB/AAB/消融等对比实验设计，不得当作 `task/` 的一次性执行计划来写；一次性执行（迁移、对齐、功能实现）一律写 `task/`。判定口诀：文档的核心产出是「实验结论或多候选取舍」的进 `design/`，是「完成态与验收记录」的进 `task/`。

## 第九章 执法与附则

### 第三十四条【执法分工】

本条例各条的执法方式与执法者，以 `resources/jcca/regulation.yaml` 登记为准。条文对账、层模型检查、状态机登记核对，由 `Verify-JccaRegulation.py` 一并对账并执行结构性检查。

### 第三十五条【语言与文字】

项目文档以中文为主。代码标识符使用英文；提交信息、文档文件名按仓库既有约定。

### 第三十六条【生效】

本条例自 2026-12-22 起施行。既有 ADR 与本条例不一致之处，自本条例生效之日起按本条例执行。

## 第十章 规则的时效与适用解释

### 第三十七条【文书三要素】

凡法规、条例、ADR、design 等长期规范性文书，文首应当具备三项要素，缺一不得作为执行依据；task / fix / refactor 属一次性执行记录，以状态行与日期替代三要素，不重复登记：

（一）根因：本规则因何而设，不设将发生何种损失，须写可验证的问题而非泛泛而谈；

（二）触发条件：在何种项目状态、技术栈、版本、数据规模、平台条件下适用，条件不成立时不得机械套用；

（三）有效期：明确的复审日期或失效事件；到期未复审的，视为「待确认」状态，执行前必须先复核，不得凭记忆继续执行。

三要素登记于 `resources/jcca/doc_metadata.yaml`，由 `Verify-DocMetadata.py` 对账：登记文书必须真实含此三项且未过期；存量未登记文书按基线只减不增，新增规范文书必须登记。

### 第三十八条【适用条件判定（司法解释）】

执行任一规则前，应当先判定当前条件是否满足该规则的触发条件，此判定称为适用解释。触发条件不成立的，不得援引该规则，并应当记录「不适用＋理由」。规则之间冲突时，按第四十二条的位阶与冲突规则解释；仍不能消解的，提请决策者裁决，不得自行选择性执行。

### 第三十九条【质问权与落后条例清理】

执行者发现任务所依据的规则已过有效期、触发条件不成立、或已被上位规范取代的，应当依据规则向任务派发者提出一次复核请求（选择题形式），不得以「用户说了就算」为由默默执行。确认规则落后后，应当按 ADR 0193 的状态流转标记为 `superseded` / `deprecated` 并归档；归档走移动，不得删除（ADR 0008）。清理落后条例是执行者的积极义务，发现即提出，不等待指派。

### 第四十条【方向不明的外部取证】

穷尽 MCP 记忆、项目代码、既有技能后仍无法确定方向时，应当联网取证：查阅 GitHub 现行实现、同行论文与官方文档，记录来源、日期与可复用结论后再决策，禁止以猜测代替取证。外部取证所得结论应当写清「当前条件」，条件变化即重新取证，不得无限期沿用。

### 第四十一条【本章生效与复审】

本章自 2026-12-22 起施行，与第九章具同等效力。第三十七条至第四十条登记文书的有效期统一为 2027-12-22，到期由决策者复审：确认继续有效的，续期并更新登记册；条件已变或有更优规则的，按第三十九条清理。复审前本章条文按「待确认」处理，但不得据此暂停其余章条执行。

## 第十一章 规则位阶与实施

### 第四十二条【冲突与有限原则】

规则冲突按下列顺序解释：（一）上位法优于下位法；（二）同层，适用条件更具体者优于更一般者（特别法优于一般法）；（三）同层同具体程度，生效日期新者优于旧者（新法优于旧法）。下位法只在上位法授权范围内细化（有限原则），不得增设与上位法相反的限制；个别条款抵触的，仅该条款无效，其余条款继续有效。仍不能消解的，提请决策者裁决并记录。

### 第四十三条【要求的层级化与分批验证】

凡提出改进、禁止或优化类要求，应当拆分为可自动判定（门禁、分析器或脚本）、执行验证（分批任务与真机证据）、评审或提示三层之一并明确落点。实施应当分批次：每批写明改动面、退出判据与验证证据，前批通过后方可进入下一批。

## 附：落地与验证

| 条文 | 执法者 | 说明 |
|------|--------|------|
| 第八条、第九条、第十条、第三十四条 | `Verify-JccaRegulation.py --check-layer-model` | 读 `resources/jcca/layers.yaml` 归层；洋葱违规对账 `non_deliverables_tools/jcca/onion-baseline.txt`（只减不增）；散落 `.cs` 与未归层项目报错 |
| 第十二条、第十三条、第十五条 | `Verify-FeatureFlagCatalog.py`、`Verify-ConstClassification.py` | 配置 key/开关目录、`parent` 多级开关层级与存量基线、数值常量台账；真机二值验收由第二十五条与评审把关 |
| 第十四条、第十五条 | `Verify-PartCatalog.py`、`Verify-ServiceClassification.py`、`Verify-RegistrationOrder.py`；评审 | YAML 装配唯一真相；LINQ 链式由代码评审把关 |
| 第十六条、第十七条、第三十四条 | `Verify-JccaRegulation.py --check-state-machines` | 读 `resources/jcca/state_machines.yaml` 核对类型、文件与状态机机制真实存在 |
| 第十九条、第二十条、第二十一条 | [ADR 0185](../engineering_ci_test/0185-defense-in-depth-acceptance-method.md)、[ADR 0196](../security_concurrency/0196-security-critical-fail-closed.md)；评审 | 纵深防御逐层验收；fail-closed 安全评审 |
| 第二十二条、第二十三条、第二十四条 | `JCC4008`（`ForbiddenLockPrimitiveRule`）、`Verify-NoLockPrimitives.py`、`Verify-JccaRegulation.py --check-locks` | 生产代码零锁；锁基线只减不增 |
| 第二十五条、第二十六条、第二十七条、第二十八条 | [ADR 0080](../engineering_ci_test/0080-manual-exe-testing-guide.md)、[ADR 0194](../engineering_ci_test/0194-test-only-key-points-policy.md)；验收评审 | 真机验收报告（命令行/截图/键鼠、开关关→开二值对比）；单测只守关键点；消融/AB/AAB 对比实验为证据构成 |
| 第三十条、第三十一条、第三十二条、第三十三条 | 评审；`Check-TaskDocStatus.py` | 对话直白；文书体例；分任务提交；TASK 台账四列验收表；`design/` 只放实验/多候选设计、不放 TASK 计划 |
| 第三十七条、第四十一条 | `Verify-DocMetadata.py` | 文书三要素登记册对账（根因/触发条件/有效期），到期未复审即报「待确认」，新增规范文书必须登记，design 须含实验/候选要素，基线只减不增，docs/README 计数对账 |
| 第三十八条、第三十九条、第四十条 | 评审；[ADR 0242](0242-cross-project-governance-portability.md) | 适用解释先于执行；质问权与落后条例清理；方向不明时 GitHub/论文/官方文档取证 |
| 第四十二条、第四十三条 | 评审；[ADR 0243](0243-governance-elasticity-and-binary-verification.md) | 位阶与冲突解释（上位法→特别法→新法、有限原则、部分无效）；要求分层（门禁/执行验证/评审提示）与分批验证 |
| 全条登记 | `Verify-JccaRegulation.py --check-registry` | 条例文本条号、条旨与 `resources/jcca/regulation.yaml` 双向一致，硬性条文均有可执行执法者 |

**验证命令**：

```bash
python non_deliverables_tools/scripts/Verify-JccaRegulation.py
python non_deliverables_tools/scripts/Verify-DocMetadata.py
python non_deliverables_tools/scripts/Verify-NoLockPrimitives.py
python non_deliverables_tools/scripts/Verify-FeatureFlagCatalog.py
python non_deliverables_tools/scripts/Verify-ConstClassification.py
python non_deliverables_tools/scripts/Verify-AdrNumbering.py
```

**替代方案（不采纳）**：

- 只写文档、不设门禁：条例会退化为口号，无法拦住新增违规；
- 一次性把 20 条洋葱违规全部重构：不采纳——改为先入基线只减不增，再分批按职责归层、契约下沉与引用调整逐条清零；
- 为「分层」另写一套分析器规则：项目引用是 MSBuild 图，Roslyn 分析器看不到全仓图，放门禁脚本与架构门禁同层更合适；
- 把「对话直白」「文书体例」也做成脚本：属于沟通约定，无客观判据，依评审执行。
