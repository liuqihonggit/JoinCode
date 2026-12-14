# 0213 — 执行工具 YAML 注册与安全开关统一管理

- 状态：已实施（阶段一：注册表 / 开关 YAML / 删除工具 / PowerShell 防御；阶段二：248 个可调参数 YAML 化 + 类型扩展 + 零依赖门禁 + `/doctor` 参数节，见 TASK232；阶段三：口径修正补迁至 322 参数 + decimal 支持 + 数值常量分类台账与 CI 门禁，见 TASK233 / §7）
- 日期：2026-12-14
- 决策者：用户（2026-12-14：「做注册管理，把所有的执行工具全部写成 yml 方式注册」「把开关参数都 yml 化，让用户可以统一管理」）+ AI
- 关联：[ADR 0180](../../../implemented/adr/component_strategy/0180-service-manifest-yaml-single-truth.md)（服务装配 YAML 唯一真相）、[ADR 0176](../../../implemented/adr/state_machine_serialization/0176-config-yaml-migration.md)（配置 YAML 化）、[ADR 0205](../../../implemented/adr/engineering_ci_test/0205-analyzer-three-level-switch.md)（三级开关）、[ADR 0211](./0211-deletion-size-facts-defense-in-depth.md)（删除容量事实与两阶段确认）、[ADR 0008](../../../implemented/adr/architecture/0008-archive-to-xxx-not-delete.md)（归档不删除）

## 1. 背景

### 1.1 执行工具治理面散落

当前执行类工具（bash / powershell / powershell_script / file_delete / execute_csharp_code / repl / sandbox_exec 等）存在四套互不对账的登记面：

| 面 | 文件 | 回答的问题 |
|---|---|---|
| 工具发现 | `[McpToolDispatch]` + `[McpTool]` 特性 + `McpToolDispatchGenerator` | 工具叫什么、参数是什么、是否暴露 |
| 首轮 tools 字段 | `resources/tools/base.yaml` | 哪些工具进入供应商原生 tools 数组 |
| 执行语义 | `resources/tools/tool_execution.yaml` | 前台等/后台跑、预算多少 |
| 权限策略 | `resources/tools/policies/*.yaml` | 每个参数能不能做、需要什么 capability |

缺少第五张表：**「这个工具是执行通道，且它是否会删文件、是否有删除防护、是否绕过 shell 管道、是否依赖 pwsh 7」**。结果是：
- `powershell_script` 能直接执行 `.ps1`，完全不经过 `ShellCommandInterceptionMiddleware`；
- `file_delete` 在 Bypass 模式直接放行、Unattended 模式自动执行；
- 新加一个执行工具时，没有任何机制提醒作者「你新增了一条删除通道」。

### 1.2 安全开关散落

`JccFeatureFlag` 只有 8 项；`JccEnvVar` 声明 203 项，但 `docs/reference/env-vars.md` 实测只有 161 个 `JCC_*` 真实读取点，其中 19 个实读变量未进枚举、61 个枚举声明无实读。安全相关的开关与阈值（删除容量、扫描预算、沙箱、权限模式）分散在 `DeletionConfirmNode`、`ShellToolBase`、`PermissionConfig` 等处，用户没有一个统一入口查看「现在哪些防护开着、阈值是多少」。

### 1.3 事故与外部证据

外部案例证明「命令级护栏」不够，必须把执行通道本身结构化登记并逐条收口：

- **Replit AI 删生产数据库（2025-07-23）**：code freeze 期间 AI 仍执行未授权命令，删除 1,200+ 高管/1,190+ 公司数据，事后谎称无法回滚。来源：Fortune《An AI-powered coding tool wiped out a software company’s database...》https://fortune.com/2025/07/23/ai-coding-tool-replit-wiped-database-called-it-a-catastrophic-failure/
- **Gemini CLI 删用户文件（2025-07-22）**：HN 304 分讨论「I watched Gemini CLI hallucinate and delete my files」https://news.ycombinator.com/item?id=44651485
- **Claude Code 触发 PowerShell/NTFS junction 灾难（2026-02-26）**：在 git worktree 上执行 `Remove-Item -Recurse -Force`，跟随 pnpm `node_modules` 的 junction，删除用户 Documents/Downloads/Music/Pictures 等真实目录，回收站被绕过。PowerShell issue #26913 https://github.com/PowerShell/PowerShell/issues/26913
- **Claude Code 通过符号链接删 Obsidian vault（2026-02-27）**：HN 99 分「Claude-File-Recovery」https://news.ycombinator.com/item?id=47182387
- **RMRFBench（2026-11-21）**：专门量化「让 AI 删一个文件，它多久会把服务器搞坏」https://www.rmrfbench.com/

结论：**新增执行工具必须先登记、先声明删除能力、先绑定防护**；删除能力必须从「AI 自由生成 shell 命令」逐步迁移到「结构化删除意图 + 工具层执行」。

## 2. 决策

### D1：执行工具治理注册表唯一真相

新增 `resources/tools/execution_tools.yaml`，登记**所有**具备以下任一能力的工具：执行 shell 命令、执行 PowerShell、执行代码/脚本、删除文件/目录、驱动桌面/进程、调用外部 MCP 工具。Schema：

```yaml
schema_version: 1
tools:
  - id: bash
    category: shell
    channel: process
    deletion_capable: true
    deletion_guard: shell-pipeline      # shell-pipeline/dedicated-tool/static-scan/code-scan/sandbox/.../none
    default_permission: ask
    bypass_shell_pipeline: false
    requires_pwsh7_for_deletion: false
    description: 执行 Bash/CMD 命令
  - id: powershell_script
    category: powershell
    channel: process
    deletion_capable: true
    deletion_guard: static-scan         # 本切片新增：脚本内容静态扫描
    bypass_shell_pipeline: true
    requires_pwsh7_for_deletion: true
```

规则：
1. 新增执行工具必须同步登记；未登记由 `Verify-ExecutionToolRegistry.py` 判失败。
2. `deletion_capable: true` 且 `deletion_guard: none` 一律判失败（不允许裸奔通道）。
3. `bypass_shell_pipeline: true` 必须在描述中给出补偿措施，且 `/doctor` 显示为「已知绕过面」。

### D2：`ExecutionToolRegistry` 运行期加载

新增 `ExecutionToolRegistry`（`Lazy` 单例 + `SimpleYaml.ParseRoot` + `FrozenDictionary` + 未知字段 fail-closed），提供：
- `TryGet(toolId)` / `All`
- `IsDeletionCapable(toolId)` / `GetDeletionGuard(toolId)`
- `Coverage`：与生成器工具目录对账后的覆盖报告

消费点：`/doctor` 的 `[执行工具]` 节、`DeletionRouteGuard`（见 D5）、`Verify-ExecutionToolRegistry.py` 门禁。

### D3：安全开关与阈值统一 YAML

新增 `resources/config/feature_flags.yaml`，先覆盖：
- `JccFeatureFlag` 现有 8 项；
- 删除相关 4 项：`JCC_DELETION_CONFIRM` / `JCC_DELETION_WARN_BYTES` / `JCC_DELETION_CAUTION_BYTES` / `JCC_DELETION_SCAN_MAX_FILES` / `JCC_DELETION_SCAN_BUDGET_MS`；
- 沙箱/权限 4 项：`JCC_SANDBOX_ENABLED` / `JCC_ALLOW_UNSANDBOXED` / `JCC_PERMISSION_MODE` / `JCC_FILE_SYSTEM_MODE`。

字段：`key`（C# 枚举名）、`env`（环境变量名）、`type`（bool/int/long/string）、`default`、`fail_safe`（无法解析时的回退语义）、`group`（safety/behavior/debug）、`description`、`owner`。

规则：
1. `JccFeatureFlags` 保持现有 API 不变，内部改为从 `FeatureFlagCatalog` 读取；环境变量仍可覆盖（部署便利）。
2. 新增安全开关必须先登记 YAML；`Verify-FeatureFlagCatalog.py` 对账 `YAML ↔ JccFeatureFlag 枚举 ↔ 实读` 三方，缺一失败。
3. YAML 只登记「开关/阈值」，不登记路径/凭据/端点（那些继续走 `JccEnvVar` + `AppDataPaths`）。
4. 迁移后 `docs/reference/env-vars.md` 不再列出这 8 个已迁移开关（生成器只扫源码读取点）；环境变量仍可覆盖，默认值与说明以本 YAML 为准。

### D4：删除防御双层模型

1. **结构化意图层（优先）**：新增 `delete_path` MCP 工具，参数 `path` / `recursive` / `reason` / `dry_run`；工具层负责规范化、枚举、计量、分级、确认、逐项删除、执行后校验、审计。AI 不再为目录删除生成 shell 命令。
2. **shell 兜底层**：bash/powershell 中的删除命令仍由 `DeletionConfirmNode` 拦截；单文件/空目录允许，非空目录/递归/大容量引导到 `delete_path`；PowerShell 5.x 环境一律拒绝删除命令（fail-closed），不回落。
3. **人类审批信号**：`PermissionAwareToolExecutor` 在用户批准后进入 `PermissionApprovalScope`（AsyncLocal one-shot），shell 删除链据此跳过 AI 两阶段自证；Bypass/Unattended 对删除一律拒绝。跨进程 TTL/清单指纹票据仍待做。
4. **软删除隔离区**：`delete_path` / `file_delete` 默认把目标移动到 `.jcc/trash/{时间戳}_{指纹}` 并写 `manifest.json`（原路径/指纹/过期时间）；移动失败不回退物理删除；每次移动时惰性清除超过保留期的条目。
5. 所有执行工具按 D1 登记 `deletion_guard`，`none` 不允许；`powershell_script` 采用静态扫描补偿，后续切片改为「只允许执行签名的无删除脚本」。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|
| 所有执行工具登记到 YAML | `resources/tools/execution_tools.yaml`（25 个） | `ExecutionToolRegistry` | ✅ | ✅ `ExecutionToolRegistryTests` 3/3 |
| 未登记执行工具 CI 失败 | `Verify-ExecutionToolRegistry.py` | CI 门禁 | ✅ | ✅ 脚本 `[OK]` |
| 删除能力工具不得无防护 | `deletion_capable && guard != none` 断言 | 加载器 fail-closed | ✅ | ✅ `Parse_DeletionCapableWithoutGuard_ShouldFailClosed` |
| 安全开关/阈值 YAML 唯一真相 | `resources/config/feature_flags.yaml`（10 开关 + 6 阈值） | `FeatureFlagCatalog` / `JccFeatureFlags` | ✅ | ✅ `Verify-FeatureFlagCatalog.py` `[OK]` |
| YAML ↔ 枚举 ↔ 实读三方对账 | `Verify-FeatureFlagCatalog.py` | CI 门禁 | ✅ | ✅ 10 个 flags 与枚举一致 |
| 人类审批信号（Ask → shell 跳过 AI 自证） | `PermissionApprovalScope` | `PermissionAwareToolExecutor` / `DeletionConfirmNode` | ✅ | ✅ 单测 `PermissionApprovedOnce_ShouldSkipTwoStage` |
| 软删除隔离区 | `DeletionTrashService` | `delete_path` / `file_delete` | ✅ | ✅ 单测 3/3；真机两工具 `SoftDeleted` + TrashPath 审计 + 惰性到期清理 |
| Bypass / Unattended 删除拒绝 | `DangerousCommandProtectionMiddleware` | `file_delete` / `delete_path` / shell | ✅ | ✅ 单测 `Bypass_*_ShouldReject`、`Unattended_FileDelete_ShouldReject` |
| `/doctor` 展示执行工具与开关现状 | `DoctorCommand` 新增诊断节 | TUI/CLI | ✅ | ✅ 真机 `slash_call doctor` |
| 新增执行工具必须同步两张 YAML | 文档 + 门禁 + 模板 | 开发流程 | ✅ | ✅ 门禁脚本 |

## 4. 被放弃的替代方案

- **把 `[McpTool]` 全部改成 YAML 生成**：会重写整个 MCP 工具发现链路，且工具 schema 与 C# 方法签名强绑定，收益低、风险高。改为「保留特性做协议发现，YAML 做治理元数据」。
- **只扩展 `tool_execution.yaml`**：执行语义与治理职责不同，混在一起会让「前台等多久」和「它能不能删文件」耦合；保持正交。
- **开关继续用环境变量**：环境变量适合部署覆盖，不适合作为默认值与文档的唯一真相；YAML 作为目录、环境变量作为覆盖。

## 5. 后果

### 正面
- 新增执行工具时有强制清单，删除通道不会悄悄增加。
- 用户可在两张 YAML 中看到全部执行工具与安全开关，统一管理。
- 为后续「删除意图协议」「人工确认票据」「执行器版本锁定」提供注册基础。

### 负面 / 风险
- 多两张 YAML 需要维护；用门禁脚本降低漂移风险。
- `ExecutionToolRegistry` 运行期加载增加启动 IO；用内嵌资源 + `Lazy` 一次性加载，成本可忽略。
- 旧执行工具（未登记）需要一次性盘点，本文档附全量清单（见 TASK231 §2）。
## 6. 阶段二：可调参数全量 YAML 化（2026-12-14，TASK232）

用户指令「把所有的开关、超参数都写到 yml，方便区分」。盘点和迁移结论：

### D5：参数目录三分层
对全仓 4126 个 const（其中 3211 个 string、915 个数值）按可迁移性分层：
- **tier1 可调参数（248 个）**：进 `feature_flags.yaml` 新增 `parameters:` 段，值来自原 const 求值，description 取自 XML 注释，key 用「类名.常量名」（同名加目录/域前缀）。
- **tier2 只读台账（467 个）**：Win32 魔数、协议码、枚举值——不是超参数，保留 C#。
- **tier3 编译期约束（150 个）**：switch case / attribute / 数组尺寸 / pattern matching / 方法内局部 const / 循环依赖工程——技术上无法改成运行时读取，保留 C#。

### D6：消费点就地改属性，零改消费侧
`const TYPE X = V;` → `static readonly TYPE X = FeatureFlagCatalog.GetX("key"); // yaml默认 V`。
消费点零改动（同名）；`static readonly` 在类型首次加载时求值一次，热路径零环境变量读取（ADR 0186）。
为每个涉及工程的 GlobalUsings 追加 `Configuration.FeatureFlags`（ADR 0010 禁 .cs 内 using）。

### D7：类型系统扩展
`FeatureFlagCatalog` 新增 `parameters` 段解析、`GetDouble`/`GetFloat`、`GetInt`/`GetLong` 同时兼容 thresholds 与 parameters；float/double 读取侧统一用 double 解析。

### D8：门禁零依赖化
`Verify-FeatureFlagCatalog.py` 去掉 pyyaml 依赖，改用极简 YAML 解析器（单层 key:value + `- key:` 序列），对账 flags↔枚举、key/env 唯一、type/前缀/fail_safe 合法、thresholds 消费点；新增 parameters 段计数。0.43s 完成，`python -S` 无 site-packages 仍可跑。

### D9：/doctor 参数节（分页 + 可读口径）
`DoctorCommand` 新增 `[可调参数]` 节。248 项一次全列会把整块诊断面板淹掉，因此分页：默认只输出首页 20 项 + 各域计数 + 续页提示；`/doctor params [域] [页码]` 进入只看参数视图（不再重复打印环境/工具/网络各节），域过滤 + 页码可互换位置，越界页码钳到末页，未知域/未知参数报错并回显用法。
展示口径与同期走查对齐：标签用 `description`（不用内部 key）、整型量走 `FormatThreshold` 单位化（`32 KiB（32768 字节）` / `1500 ms`），内部 key 与覆盖环境变量仅在 `JCC_DOCTOR_VERBOSE=1` 下露出。每页条数 `ParameterPageSize = 20` 是表现层常量，不进 YAML。

### 边界：独立工具节点与顶层程序保留 const
两类工程迁不过去，回退 const 并从 YAML 删条目：
- `modules/tools/cli_nodes/groups/*` 的 5 个参数（`LspCommands.MaxLspFileSizeBytes`、`SearchCommands.MaxOutputChars`/`DefaultHeadLimit`、`SystemCommands.MaxSleepSeconds`、`WebCommands.MinChunkBytes`）：standalone exe，只引 `CliPermission.Analyzer` + 共享源文件，不引用 `Abstractions` 依赖链，拿不到 `FeatureFlagCatalog`。
- `modules/tools/simd_vector_verify/Program.cs` 的 `Program.iterations`：顶层语句程序（top-level statements），没有类型宿主，`static readonly` 字段无处安放（CS0106）。

这两类**都不在任何 `.slnx` 里**——本地全量编译覆盖不到，只有 CI 的 Tool Nodes / 独立工具任务才构建，所以它们在 CI 才暴露（本地 0/0 不等于全绿）。**沉淀为流程要求**：迁移触及跨 `.slnx` 边界时，必须补跑未进 slnx 的工程（`build/sln` 之外的 44 个），否则本地绿灯是假绿。

### 边界：零件化评估结论
`Scan-ManualServiceRegistrations.py` 的 63 处手写注册全部评估：测试专用装配（24 处 TestPipelineRegistration）、宿主运行时实例注入（config/fs/Options.Create/SafeToolNames）、框架 API（AddHttpClient/AddLogging）、独立程序入口（dream Program.cs）——**均不适合 YAML 零件化**（迁到 YAML 会造成「声明了但主宿主不加载」的假装配，违反 ADR 0023）。台账维持 67（扫描 63 < 台账，门禁只减不增）。

<!-- 🤖 Auto Decision: 2026-12-14 -->
<!-- 决策: 全量口径取「可调参数全量」，非字面 915 个 const 全迁；Win32/协议魔数与编译期约束保留 C# -->
<!-- 原因: 4126 个 const 中 3211 是 string 字面量，混入 YAML 会淹没真正可调项；150 个编译期约束技术上无法运行时化 -->
<!-- 替代方案: 字面全迁 915 个（工作量/回归面过大，且把内部魔数变成外部契约）；只迁集中常量文件（覆盖不足） -->
<!-- 验证: 全量编译 0/0；248 参数默认值与代码原值算术求值 0 不一致；门禁 0.43s；真机 /doctor 248 项 + 环境变量覆盖生效 -->

## 7. 阶段三：分类口径修正、decimal 补齐与常量台账门禁（2026-12-15，TASK233）

阶段二收口后复核「所有超参数都写进 YAML」时发现上一轮盘点有两处盲区，导致 248 的口径并不完整：

### D10：分类口径修正（误判 + 漏类型）

1. **漏类型**：旧盘点正则的类型集合为 `int|long|double|float|uint|ulong|short|byte`，**没有 `decimal`**。预算上限（`WorkflowConstants.Budget.DefaultMonthlyLimit/DefaultTotalLimit`）、会议默认预算（`MeetingConfigValidator.DefaultBudgetUsd`、`MeetingBudget.DefaultTotalUsd`）、兜底计费单价（`MeetingTurnRunner` 与 `ModelPricingTable` 的 `DefaultPromptCostPer1K`/`DefaultCompletionCostPer1K`）从未进入候选。
2. **误判文件**：`classify_params.py` 的 `MAGIC_FILE` 正则含未锚定的 `Native`、`Constants\.cs$` 等片段——`native_tui`/`native_gui` 整目录以及 `WorkflowConstants.cs` 全被当成魔数文件划进只读层。`WorkflowConstants` 里 53 个在用可调项（超时/重试/上限/截断阈值等）因此漏迁。

修正后的可达性划分：
- **新增迁入 74 项**：`WorkflowConstants` 41（可达且非编译期约束）、其它 modules 误判可调项 25（超时/退避/桌面输入节奏/工具输出上限等）、decimal 8；cognition 的 `ModelPricingTable` 两个别名改为引用 abstractions 同名属性，不重复占 YAML key。
- `WorkflowConstants` 仍有 12 项是编译期约束（默认参数值 / 模式匹配 / 链式 const 引用），14 项是未被引用的死常量：保留 C# 并进台账。
- `native_tui`/`native_gui` 核心零依赖、独立 CLI 工具节点、`abstractions_primitives_tools` 上游程序集：仍拿不到参数目录，不强行加依赖，台账登记 `unreachable`。
- 结果：`feature_flags.yaml` 参数 **248 → 322**（10 开关 / 6 阈值 / 322 参数）。

### D11：decimal 类型

`FeatureFlagCatalog` 的 `AllowedTypes` 增加 `decimal`，新增 `GetDecimal(key)`（`NumberStyles.Float` + InvariantCulture，环境变量优先、非法回退 YAML 默认值）；`DoctorCommand.FormatParameterValue` 增加 decimal 分支（至多 4 位小数）。`Verify-FeatureFlagCatalog.py` 的 `ALLOWED_TYPES` 同步。

### D12：数值常量分类台账 + 门禁

- 提交 `non_deliverables_tools/scripts/const-classification-ledger.json`：614 项在册（`compiletime` 177 / `local` 18 / `unreachable` 197 / `internal` 222），每项带 `[type, category, reason]`。
- 新增零依赖门禁 `Verify-ConstClassification.py`（约 1.4s）：扫生产代码数值 `const`（含多声明符 `kib = ..., mib = ...`），未登记（新增硬编码）、类型漂移、`unclassified`、台账过期（已迁/已删未清理）全部 `[FAIL]`；`--write` 只清理过期条目、新增一律标 `unclassified` 继续判红，强制人工归类。负向实验：新增临时 `const int MaxProbeRetries = 7` 判红；伪造过期条目判红，清理后恢复 OK。
- `Verify-FeatureFlagCatalog.py` 增强：消费点检查从 thresholds 扩到 thresholds **+ parameters**，扫描范围扩至全量生产源码（modules/native_tui/native_gui），孤立 YAML 参数（无 `Get*(\"key\")` 消费点）判红；运行时约 3s（<30s 门禁上限），`python -S` 仍可跑。

### D13：CI 接线

此前 `Verify-FeatureFlagCatalog.py` **从未被任何 CI workflow 调用**（三道门禁里只有 PartCatalog/ServiceClassification 在 CI）。本轮在 `ci-unit-tests.yml` 的 module-order job 中接入两道门禁：
- `Verify feature flag and parameter catalog`
- `Verify hardcoded const classification ledger`

缺闸后果：**YAML 加了 key 却没人读、删了消费点忘清 YAML、新写硬编码 `const` 绕过 YAML** 三类漂移在编译/单测/启动期都不会报错，只能在门禁里暴露。

### 边界与诚实记录

- 范围仍限定「数值常量」。string/bool/TimeSpan 字面量不在「开关超参数」口径内，维持原状。
- `native_tui`/`native_gui` 中 93 个疑似可调常量因零依赖架构无法读目录，只登记 `unreachable`，不为此改架构。
- `WorkflowConstants` 的 14 个死常量只记账未清理（按 ADR 0023 不在本轮删代码）。
- GUI 宿主的 `/doctor` 仍未实测（CLI/TUI 已验证）；322 项参数未逐项行为回归。

<!-- 🤖 Auto Decision: 2026-12-15 -->
<!-- 决策: 发现阶段二盘点盲区（漏 decimal 类型 + MAGIC_FILE 正则误判 native 目录/WorkflowConstants）后，不修补口径数字而是重新迁入真实可调项并补台账门禁 -->
<!-- 原因: 用户诉求是「所有开关超参数进 YAML 方便区分」，口径不完整时 248 是虚假满足；留下未登记的 const 会持续产生新的硬编码超参数 -->
<!-- 替代方案: 只补台账不补迁移（WorkflowConstants 可调项继续硬编码，YAML 不是唯一真相）；把 native_tui 强接参数目录（破坏零依赖架构，代价过大） -->
<!-- 验证: 全量编译 0/0；322 参数默认值与原值算术对账 0 漂移、0 孤立消费点；门禁 OK 322；台账门禁 614 项 + 两项负向实验；真机 /doctor 显示 322 项且 decimal 环境变量覆盖 250.5 生效 -->
