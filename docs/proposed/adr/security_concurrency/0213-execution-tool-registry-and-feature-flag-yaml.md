# 0213 — 执行工具 YAML 注册与安全开关统一管理

- 状态：proposed（代码已落地；阶段一/二/三完成，待全量验收后迁移 implemented）
- 日期：2026-12-14
- 决策者：用户（2026-12-14：「做注册管理，把所有的执行工具全部写成 yml 方式注册」「把开关参数都 yml 化，让用户可以统一管理」）+ AI
- 关联：[ADR 0180](../../../implemented/adr/component_strategy/0180-service-manifest-yaml-single-truth.md)（服务装配 YAML 唯一真相）、[ADR 0176](../../../implemented/adr/state_machine_serialization/0176-config-yaml-migration.md)（配置 YAML 化）、[ADR 0205](../../../implemented/adr/engineering_ci_test/0205-analyzer-three-level-switch.md)（三级开关）、[ADR 0211](./0211-deletion-size-facts-defense-in-depth.md)（删除容量事实与两阶段确认）、[ADR 0008](../../../implemented/adr/architecture/0008-archive-to-xxx-not-delete.md)（归档不删除）

## 0. 行为流程图（先读这张图：终点为真删 / 软删 / 部分删除 / 不删）

四个终态先说清楚：

- **真删**：物理删除，不可恢复（仅当 `JCC_DELETION_SOFT_DELETE=false` 且所有闸门通过）。
- **软删**：移入 `.jcc/trash`，保留期内可恢复（默认）。
- **部分删除**：执行中部分对象已删除、部分失败/残留；必须人工复核，不能当作“不删”。
- **不删**：工具不可用、硬闸阻断、权限自动拒绝、人工拒绝/超时，统一落到此终点；细分原因写入审计。

```mermaid
flowchart TD
    classDef noDelete fill:#ffebee,stroke:#c62828,color:#b71c1c;
    classDef softDelete fill:#fff8e1,stroke:#f9a825,color:#795548;
    classDef hardDelete fill:#e8f5e9,stroke:#2e7d32,color:#1b5e20;

    U["用户触发：清理缓存 / 删除目录 / 整理文件 / 误删恢复"] --> AI["AI 生成删除请求"]

    AI --> TS{"工具状态<br/>execution_tools.yaml 已登记？<br/>工具已启用？"}
    TS -->|"未登记 / 已禁用 / 不可用"| NO1["不删：工具不可用"]
    TS -->|"已登记且启用"| CH{"执行通道"}

    CH -->|"delete_path / file_delete"| POL{"路径策略<br/>JCC_DELETION_PROTECT_SYSTEM_PATHS"}
    CH -->|"bash / powershell"| PRE{"Shell 破坏性预检<br/>rm -rf / Remove-Item？"}
    CH -->|"powershell_script"| SCAN{"脚本静态扫描<br/>含删除 cmdlet？"}
    CH -->|"execute_csharp_code / 桌面 / 远程"| NO2["不删：非删除主通道<br/>只登记、不走删除承诺"]

    PRE -->|"命中"| NO3["不删：通用危险预检拒绝<br/>引导 delete_path"]
    SCAN -->|"命中"| NO4["不删：脚本含删除指令"]
    PRE -->|"未命中"| POL
    SCAN -->|"未命中"| POL

    POL -->|"黑名单 / ReparsePoint / 枚举不完整 / ≥512MiB / >1000 文件"| NO5["不删：硬闸阻断<br/>AI 无权确认"]
    POL -->|"通过"| FACT["解析后事实回显给模型<br/>绝对路径 / 文件数 / 目录数 / 总字节 / 最大单文件 / ReparsePoint / 完整性 / 指纹"]
    FACT --> GATE{"DeletionHardGate<br/>JCC_DELETION_WARN_BYTES / MAX_FILES"}
    GATE -->|"ReparsePoint / 枚举不完整 / ≥512MiB / >1000 文件（容量只豁免编译产物）"| NO5["不删：硬闸阻断<br/>AI 无权确认"]
    GATE -->|"通过 / 编译产物"| PM{"权限模式<br/>JCC_PERMISSION_MODE"}

    PM -->|"Plan / Auto"| NO6["不删：自动拒绝"]
    PM -->|"Ask：人类确认"| HC{"人类确认<br/>JCC_DELETION_CONFIRM"}
    PM -->|"Bypass / Unattended：无人值守"| REVIEW{"AI 主管模型审核<br/>事实 + 意图 + 阈值"}
    REVIEW -->|"reject / needPreview"| NO9["不删：主管拒绝或回到 Preview"]
    REVIEW -->|"Pass"| SELF{"已预览事实？<br/>expected_fingerprint 匹配？"}
    SELF -->|"否 / 未预览 / 指纹不符"| REPREVIEW["回到 Preview：只回显事实，不执行"]
    REPREVIEW --> FACT
    SELF -->|"是"| ART

    HC -->|"拒绝 / 超时 / 无宿主"| NO8["不删：人工拒绝或中断"]
    HC -->|"批准"| ART{"编译产物？"}
    ART -->|"是"| HARD["真删：物理删除，不进入回收站（编译产物）"]
    ART -->|"否"| SD{"JCC_DELETION_SOFT_DELETE"}

    SD -->|"true（默认）"| SOFT["软删：移入 .jcc/trash<br/>manifest + JCC_DELETION_TRASH_RETENTION_DAYS"]
    SD -->|"false"| HARD["真删：逐项物理删除"]

    NO1 --> FINAL_NO
    NO2 --> FINAL_NO
    NO3 --> FINAL_NO
    NO4 --> FINAL_NO
    NO5 --> FINAL_NO
    NO6 --> FINAL_NO
    NO7 --> FINAL_NO
    NO8 --> FINAL_NO
    NO9 --> FINAL_NO

    FINAL_NO["终点：不删"]
    SOFT --> FINAL_SOFT["终点：软删（可恢复）"]
    HARD --> FINAL_HARD["终点：真删（不可恢复）"]

    class NO1,NO2,NO3,NO4,NO5,NO6,NO8,NO9,FINAL_NO noDelete;
    class SOFT,FINAL_SOFT softDelete;
    class HARD,FINAL_HARD hardDelete;
```

> 实测 shell 的 `rm -rf` / `Remove-Item` 即使目标为空也会被通用危险命令预检拦截（提示重新执行）；shell 仅作兜底，删除统一优先 `delete_path`。
>
> **Bypass / Unattended = 无人值守但不盲删**：删除由 **删除主管 AI** 审核（工具参数 + 动态事实 + 开关快照 + 项目记忆 + 审核清单），通过后直接执行（ADR 0214）。主管不可用时结构化删除（`delete_path` / `file_delete`）放行（硬闸与审计仍在），shell 删除拒绝并引导改用 `delete_path`。指纹 `expected_fingerprint` 为可选断言：提供且与事实不一致才回显新事实、不执行。
>
> **PowerShell 删除一律直拦**：Windows 裸跑无可靠沙箱，无论 5.1/7.x 都拒绝删除命令；`-File` 脚本会扫描内容，`-EncodedCommand` 直接拒绝。引导 `delete_path`。
>
> **Ask 仍走人类确认**：主管审核当前只覆盖 Bypass/Unattended；Ask 的人类确认链路不变，后续再评估是否前置主管。
>
> `mcp_call` 是宿主诊断直调，不经过 `PermissionAwareToolExecutor`；它绕过权限管道，不纳入本流程图的三态承诺，只能用于受控验收。

### 0.1 权限矩阵（谁自动拒绝）

| 通道 / 工具 | Plan | Auto | Ask | Bypass | Unattended | `mcp_call` 直调 |
|---|---|---|---|---|---|---|
| `delete_path` | 不删（自动拒绝） | 不删（自动拒绝） | 人类确认 → 软删/真删 | **AI 主管审核 → 软删/真删（无用户）** | **同 Bypass** | 绕过权限管道（诊断边界） |
| `file_delete` | 不删（自动拒绝） | 不删（自动拒绝） | 人类确认 → 软删/真删 | **AI 主管审核 → 软删/真删（无用户）** | **同 Bypass** | 绕过权限管道（诊断边界） |
| `bash` 删除 | 不删 | 不删 | 人类确认 → Shell 预检/硬闸 | 预检 + 硬闸；无法核验范围时引导 `delete_path` | 同 Bypass | 绕过权限，但预检/硬闸仍生效 |
| `powershell` / `powershell_script` 删除 | 不删 | 不删 | **一律直拦** | **一律直拦** | **一律直拦** | 直拦仍生效 |
| `execute_csharp_code` | 不删 | 不删 | 代码安全扫描 | 不删 | 不删 | 仅登记，不是删除主通道 |
| 桌面 / 远程 / 进程工具 | 不删 | 不删 | 按原工具策略 | 不删 | 不删 | 不在删除承诺范围 |

### 0.2 工具状态（登记 / 启用 / 删除能力）

| 工具 | 登记状态 | 默认启用 | 删除能力 | 防护归属 | 流程结果 |
|---|---|---|---|---|---|
| `delete_path` | 已登记（host 转发） | 是 | dedicated-tool | 枚举 + 硬闸 + 审计 | 编译产物直删 / 软删 / 真删 / 不删 |
| `file_delete` | 已登记 | 是 | dedicated-tool | 容量硬闸 + 软删除 | 编译产物直删 / 软删 / 真删 / 不删 |
| `bash` | 已登记 | 是 | shell-pipeline | 通用预检 + DeletionConfirmNode | `rm -rf` → 不删，引导 `delete_path` |
| `powershell` | 已登记 | `JCC_USE_POWERSHELL_TOOL=false` | shell-pipeline | 任意版本一律直拦；`-File` 扫描、`-EncodedCommand` 拒绝 | 不删 |
| `powershell_script` | 已登记 | 同 PowerShell | static-scan | 脚本删除 cmdlet 扫描 | 命中 → 不删 |
| `execute_csharp_code` | 已登记 | 是 | code-scan | 代码安全黑名单 | 只登记，不承诺删除安全 |
| `mcp_call_tool` | 已登记 | 是 | remote-policy | 远端策略 | 远端不可控，不纳入承诺 |
| 桌面 / 鼠标 / 键盘 | 已登记 | 按宿主配置 | desktop-policy | 桌面自动化策略 | 间接删除，不纳入承诺 |

### 0.3 开关清单（触发点即施工点）

| 开关 | 默认 | 触发点 | 行为 |
|---|---|---|---|
| `JCC_DELETION_CONFIRM` | `true` | `DeletionConfirmNode` | 只控制首次 hash 提示文案；Ask 授权与硬闸永远保留 |
| `JCC_DELETION_WARN_BYTES` | `536870912`（512MiB） | `DeletionHardGate` / `delete_path` / `file_delete` | 达到即阻断，必须用户手动执行 |
| `JCC_DELETION_MAX_FILES` | `1000` | `DeletionHardGate` / `delete_path` | 超过即阻断，要求分拆或人工执行 |
| `JCC_DELETION_CAUTION_BYTES` | `1048576`（1MiB） | `DeletionConfirmNode` | 超过软阈触发确认 |
| `JCC_DELETION_SCAN_MAX_FILES` | `200000` | `DeletionFactsProvider` / `delete_path` | 枚举文件数上限；触顶标记不完整并阻断 |
| `JCC_DELETION_SCAN_BUDGET_MS` | `1500` | `DeletionFactsProvider` / `delete_path` | 枚举时限；超时标记不完整并阻断 |
| `JCC_DELETION_PROTECT_SYSTEM_PATHS` | `true` | `DeletionPathPolicy` / `DeletionHardGate` | 关闭后系统路径黑名单不再生效（危险，仅供受控场景） |
| `JCC_DELETION_SOFT_DELETE` | `true` | `delete_path` / `file_delete` | 默认移入隔离区；显式 `false` 才物理删除 |

| `JCC_DELETION_TRASH_RETENTION_DAYS` | `7` | `DeletionTrashService` | 隔离区保留天数；下次软删除时惰性清理过期条目 |
| `JCC_PERMISSION_MODE` | 宿主配置 | `DangerousCommandProtectionMiddleware` | Ask 人类确认；Bypass/Unattended 结构化删除由工具层主管审核，shell 删除由硬闸/Ask 处理 |
| `JCC_USE_POWERSHELL_TOOL` | `false` | PowerShell 工具网关 | 未启用时 PowerShell 工具整体不可用 |
| `JCC_POWERSHELL_PATH` | 自动探测 | `PowerShellSystemActuator` | PowerShell 删除一律直拦（含 -File 脚本扫描与 -EncodedCommand 拒绝） |

> 开关默认值的唯一真相：`resources/config/feature_flags.yaml`；`/doctor` 的 `[安全开关]` 节展示当前生效值。

### 0.4 可直接删除清单（不走回收站）

| 路径段 | 判定 | 行为 |
|---|---|---|
| `bin/` | 编译输出 | 直接物理删除，不进入 `.jcc/trash` |
| `obj/` | 中间产物 | 直接物理删除，不进入 `.jcc/trash` |
| `build/` | 构建目录 | 直接物理删除，不进入 `.jcc/trash` |
| `artifacts/` | 构建产物 | 直接物理删除，不进入 `.jcc/trash` |
| `TestResults/` | 测试输出 | 直接物理删除，不进入 `.jcc/trash` |
| `coverage/` | 覆盖率输出 | 直接物理删除，不进入 `.jcc/trash` |
| `dist/` | 分发产物 | 直接物理删除，不进入 `.jcc/trash` |

限制：仍先返回解析后的绝对路径、容量、文件数与指纹；命中 ReparsePoint、枚举不完整或路径黑名单时仍然“不删”。

对应模型提示词：`resources/prompts/sections/tools/tools.yml` 的 `delete_safety` 段；核心要求是“先解析后删除、编译产物直删、拒绝时优先改走软删除”。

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
| Bypass / Unattended 删除委托下层 | `DangerousCommandProtectionMiddleware` | `file_delete` / `delete_path` / shell | ✅ | ✅ 单测 `Bypass_*_ShouldDelegateToDownstream`、`Unattended_FileDelete_ShouldDelegateToDownstream` |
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
- 旧执行工具（未登记）需要一次性盘点，本文档附全量清单（见 TASK264 §2）。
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

## 8. 阶段四：native 域可调常量收口与死常量清理（2026-12-15，TASK234）

阶段三把 `native_tui`/`native_gui` 174 个常量一刀切登记 `unreachable` 后，复核发现它们并非同类：有真正可调的动画/时序/容量/评权参数，也有 Win32 控制台魔数、演示夹具与布局契约；14 个死常量只记账未清理。

### D14：按「零项目依赖」边界分两条路收口

- **NativeTui.Core**：不引用任何域项目，改走本地参数目录 `native_tui/resources/tui_params.yml`（73 key），新增 `TuiParams`（YamlDotNet 解析，fail-closed，环境变量 `JCC_TUI_PARAM_<KEY>` 覆盖）；沿 `PrimaryInputData` 同款内嵌资源模式，保持「目录可整体搬离仓库独立编译」。布局/对话框结构、Win32 控制台 API、VT 协议、演示时间线、哨兵值等 87 项归 `internal`（真实原因写入台账）。
- **NativeGui**：已引用 `Guard → Abstractions.Configuration`，直接接入主 `feature_flags.yaml`（13 项，`group: native_gui`）；`SessionListLimit` 两处别名改引用 `DshSessionStore.MaxSessions`，不重复占 key。
- `ToolFoldingPolicy.MaxToolOutputLines` 被 `ToolResultItem` 构造器默认参数值引用（CS1736），保持 `const`，台账归 `compiletime`。

### D15：TUI 参数也做双向对账

`Verify-FeatureFlagCatalog.py` 增 `verify_tui_params()`：`tui_params.yml` 声明的 key 必须有 `TuiParams.Get*("key")` 消费点；读取了未声明的 key 同样判红（否则运行期 `[TUI-PARAM-UNKNOWN]` 才暴露）。输出合并为 `10 开关 / 6 阈值 / 335 参数 / 73 TUI 参数`。

### 边界与诚实记录

- 死常量清理后 `WorkflowConstants` 不再含零引用项；台账从 614 收敛到 511 项（compiletime=178 / local=19 / unreachable=21 / internal=293），`unreachable` 仅代码量边界（独立工具节点 / 上游程序集）。
- `TuiParams` 未接 `/doctor params`（TUI 无该命令）；GUI 宿主 `/doctor` 仍未实测；迁移项默认值逐一保留，行为回归依赖测试套件而非逐项手工验证。

<!-- 🤖 Auto Decision: 2026-12-15 -->
<!-- 决策: native 域不一刀切——TUI 走本地 tui_params.yml 保零项目依赖，GUI 接入主 feature_flags.yaml，其余按真实原因归 internal -->
<!-- 原因: 阶段三把 174 个 native 常量全标 unreachable，既掩盖了真正可调项（动画/时序/容量/评权）又把 Win32 魔数与演示夹具混在一起；用户诉求是所有超参数可 YAML 区分 -->
<!-- 替代方案: 继续维持 unreachable（可调项永远硬编码）；把 NativeTui.Core 强接主参数目录（破坏零依赖与可搬离设计，违反架构约束）；把 Win32 魔数也塞进 YAML（语义错误，只增噪音） -->
<!-- 验证: 全量编译 0/0；TUI Host / GUI Host 单独编译 0/0；门禁 10 开关/6 阈值/335 参数/73 TUI 参数 + 孤立项负向判红；台账 511 项（unreachable 仅余 modules 21）；TuiParamsTests 5 项全绿 -->

## 9. 阶段五：彻底全量 YAML 化——剩余可调常量 + 全部生产时长字面量（2026-12-15，TASK235）

用户追问「PR 合并后大头是不是迁完了，能不能彻底全面迁 YAML」。复核确认：声明的 `const` 已扫完，但有三类逃逸形态——仍被归入 `internal` 的可调 `const`、`static readonly TimeSpan` 字段（不是 const，台账从未覆盖）、以及生产代码内联的 `TimeSpan.From*` / `Task.Delay` / `CancelAfter` 字面量（§7 曾明确划在口径外）。本轮推翻 §7 的「TimeSpan 不在口径内」边界。

### D16：时长类型进目录，`GetTimeSpan` 统一入口
- `FeatureFlagCatalog.GetTimeSpan(key)` = `TimeSpan.FromMilliseconds(GetLong(key))`；YAML 时长参数统一 `type: long`、单位毫秒、key 以 `Ms` 结尾，`/doctor` 现有 `FormatThreshold` 自动显示 `N ms`，无需新增类型。
- 内联处直接调用 `GetTimeSpan`；`Task.Delay(N, ct)` / `CancelAfter(N)` 借 TimeSpan 重载完成替换，不改调用链。

### D17：全部生产时长字面量脚本化迁移
- 按工程引用图算出可触及参数目录的 176 个工程；对其中 237 个文件的 408 处 `TimeSpan.From*` 与 43 处 `Task.Delay`/`CancelAfter` 字面量做正则迁移，生成 450 个 parameters + 3 个 TUI 参数（`tui_params.yml` 73→76）。
- 4 处「字面量基数 × 公式」参数化基数（`AttentionFatigueDetector.CumulativeWindowMs`、`RemoteAgentTask` / `WorkflowTaskExecutor` / `BackpressureWriter` 的 `BackoffBaseMs`）；算法公式本体（指数/线性放大、`Math.Clamp` 上下界）保留。
- 误伤：`PluginErrors` 文案字符串里的 API 示例被正则命中，构建报错后回退并删除对应项；说明纯正则迁移必须配编译与门禁双重兜底。
- 其余 33 个可调 `const`（IO 令牌消耗、搜索 top_k/过采样、PDF 渲染质量、7 个搜索提供方优先级、退避倍数、预览行数、上下文摘要长度等）同步进主目录。

### D18：裸写时长门禁
`Verify-FeatureFlagCatalog.py` 增加 `verify_time_literals()`：生产代码（跳过测试工程）出现 `TimeSpan.From*(数字)` 或 `Task.Delay(数字)` / `CancelAfter(数字)` 即 FAIL。15 个文件白名单：10 个独立 CLI 工具节点 + 4 个上游原语程序集（依赖边界拿不到目录，与 TASK232 一致）+ `PluginErrors.cs`（运维文案示例字符串）。负向实验：可达工程临时写入 `TimeSpan.FromSeconds(5)` 判红 1 处，删除后恢复 OK。

### 边界与诚实记录

- 结果：`feature_flags.yaml` 参数 335 → 822，TUI 73 → 76；台账 511 → 478（33 项迁出；compiletime=178 / local=19 / unreachable=21 / internal=260）。
- 仍不迁的三类：① 15 个白名单文件的 27 行裸写时长（依赖边界 + 文案示例）；② 182 处非字面量 `TimeSpan.From*(变量/公式)`，绝大多数已读上游配置对象，纯算法公式保留；③ 非时长的内联数值字面量（协议码、布局、算法结构、部分默认回退值）。
- 验收：slnx 0 警告 0 错误；4 个 native 工程各 0/0；门禁 10 开关 / 6 阈值 / 822 参数 / 76 TUI 参数（2.95s）；台账 478 项；Abs.Core FeatureFlags 26、Composition Doctor 10、Host Doctor 4、NativeTui 3468、NativeGui.Core 438、NativeGui.Host 68 全绿。
- 未逐项做行为回归；参数数量已近千，`/doctor params` 分页页数随之增长（20/页）。

<!-- 🤖 Auto Decision: 2026-12-15 -->
<!-- 决策: 推翻 ADR 0213 §7「TimeSpan 字面量不在口径内」的边界，把时长类型与全部可达工程的内联时长字面量纳入 YAML，并加裸写门禁；仍拒绝迁 Win32/协议/算法结构常量 -->
<!-- 原因: 用户要求彻底全面迁移；仅迁 const 会留下两类明显漏洞（static readonly TimeSpan 与内联 TimeSpan/Delay），"YAML 唯一真相"不成立；内联时长正是超时/轮询/缓存 TTL 等最常调的值 -->
<!-- 替代方案: 只迁 static readonly TimeSpan（仍漏 400+ 内联字面量）；全仓所有数字字面量进 YAML（把协议码/布局/算法结构变成外部契约，违反 ADR 0023 减法原则，噪音淹没真正可调项） -->
<!-- 验证: slnx 0/0 + 4 native 工程 0/0；门禁 822 参数/76 TUI（约 3s）+ 裸写时长负向判红；台账 478 项；六组相关测试 4014 项全绿 -->

## 10. 阶段六：参数目录下沉 Shared + 清空时长字面量白名单（2026-12-15，TASK236）

PR #1035 合入后用户要求 reset main 继续迁移。TASK235 仍留 15 个文件白名单（10 个独立 CLI 工具节点、4 个上游原语程序集、1 处错误文案示例字符串），根因是 `FeatureFlagCatalog` 放在 `Abstractions.Primitives.Configuration`：工具节点只允许引用 `Tools`，上游原语（`Tools`/`Http`/`Clock`）不能反向引用配置层。本轮把目录下沉到零项目依赖的 `Abstractions.Primitives.Shared`，并把白名单清零。

### D19：目录下沉 Shared，靠传递引用打破依赖墙
- `FeatureFlagCatalog.cs` 移入 `abstractions_primitives_shared/shared/`，命名空间保持 `JoinCode.Abstractions.Configuration.FeatureFlags`；Shared 内嵌 `resources/config/feature_flags.yaml` 并引入 YamlDotNet（逻辑资源名不变）；Configuration 移除内嵌资源与 YamlDotNet 包，仍通过引用 Shared 暴露类型。
- `Abstractions.Primitives.Tools` / `Http` / `Clock` 增加 Shared 的源码/打包组件条件引用对（ADR 0187）；CLI 工具节点保持只引用 Tools，经 Tools → Shared 传递获得目录；`Verify-ComponentReferences.py` 通过。
- 代价：每个 CLI 工具节点输出多 1 个 `Abstractions.Primitives.Shared.dll`（5 → 6 DLL），不引入 Infrastructure/DI/引擎；工具节点首次使用参数时懒加载解析内嵌 YAML。

### D20：白名单清零，门禁不设例外
- 26 处真实时长字面量（`WebCommands`、各 `*Llm`、`MediaStateCommands`、`ToolSkillCommands`、`SystemCommands`、`SystemConfigCommands`、`LspConnection`、`CliAuthorizationBroker`、`CliToolAuthorizationClient`、`SocketsHttpHandlerFactory`、`ActiveRuntimeClock`）迁入主目录；表达式内联兜底/边界（gh 等待默认与上下界 7 项、`EnvironmentToolHandlers`、`GitHubCommandRunner`、3 个 LLM 查询服务空闲下限）同步参数化；共 36 项，参数 822 → 858。
- `PluginErrors.cs` 文案示例字符串不迁代码；改为门禁扫描前剥离注释与字符串/字符字面量（含 `$`/`@`/逐字/`"""` 原始字符串），`TIME_LITERAL_ALLOWLIST` 整体删除。
- 负向实验：向 `WebCommands.cs` 注入 `TimeSpan.FromSeconds(3)` 判红 1 处，恢复后 OK。

### 边界
- 不迁：纯算法系数（`Math.Pow(2, retry)`、`2`/`30` 倍率、`Math.Max(0, ...)` 夹逼）；`PluginErrors` 文案示例字符串；非时长的内联数值（重试次数、协议码、布局等，ADR 0023）。
- 结果：门禁 `10 开关 / 6 阈值 / 858 参数 / 76 TUI 参数`，0 白名单；台账 481 项不变。
- 验收：slnx 0/0（2m47s）；Shared/Configuration/Tools/Http/Clock 与 5 个受影响 CLI 工具节点各 0/0；Abs.Core FeatureFlags 26、CliNodes.Tests 172、Gh.Tests 42、Infra.IO 26、Composition Doctor 10 全绿。

<!-- 🤖 Auto Decision: 2026-12-15 -->
<!-- 决策: 将 FeatureFlagCatalog 从 Abstractions.Primitives.Configuration 下沉到零依赖的 Abstractions.Primitives.Shared，Tools/Http/Clock 条件引用 Shared，CLI 工具节点经 Tools 传递获得；删除时长字面量白名单并对字符串/注释做剥离 -->
<!-- 原因: 白名单根因是目录位置过高，导致 14 个可迁文件被依赖边界挡在门外；继续保留白名单会让「裸写时长」门禁形同虚设。Shared 是被所有原语引用的叶子，下沉不产生环也满足组件打包约束 -->
<!-- 替代方案: 给 CLI 节点逐个加 Configuration 引用（违反依赖墙、每个 exe 多带配置程序集与 Yaml）；把 FeatureFlagCatalog 源码链接进每个工具节点并内嵌 YAML（13 份重复资源、双份编译）；保留白名单（留 27 行逃逸） -->
<!-- 验证: slnx 0/0；5 个 CLI 节点与 3 原语工程 0/0；Verify-ComponentReferences 通过；门禁 858 参数 0 白名单（8.6s）+ 原白名单文件注入字面量判红；受影响定向测试 276 项全绿 -->

## 11. 阶段七：台账收口——已可达未迁项、局部超参数与 WorkflowConstants 编译期常量（2026-12-16，TASK268）

PR #1038（TASK236）把参数目录下沉 Shared 并把时长字面量白名单清零后，用户追问「是不是可以继续清?」。按常量台账 + 作用域扫描复核，剩余 484 项里仍有三种可清的逃逸：TASK236 后已可达但仍标 `unreachable` 的 CLI 节点常量、散落在方法内的可调局部 `const`、以及因 C# 编译期约束滞留 `compiletime` 的 `WorkflowConstants` 时间/上限超参数。

### D21：已可达未迁项与局部超参数全量迁入目录
- 迁入主目录 37 项（858 → 895 参数），TUI 1 项（76 → 77）：9 项 CLI 节点（`CliToolSearch`、`LspCommands`、`FilePatchCommands`、`MediaCommands.MoveSteps`、`SearchCommands`、`SystemCommands.MaxSleepSeconds`、`WebCommands.MinChunkBytes`）、15 项局部/输出/性能超参数（`CliToolCommand`、`CompactCommand`、`CodeIndexer`、`GitHubRunLogFetcher`、`SleepToolHandlers`、`CodeIndexToolHandlers`、`InsightsCommand`、`ExecuteCommand`、`LspToolHandlers`、`EmbeddingIndex`、`GitHubToolHandlers.RunWait`、`GitHubRunLogFilterRunner`）、12 项 `WorkflowConstants` 编译期常量、1 项 `PowerShellToolPrompt` 内联默认（`PowerShellMaxTimeoutMs = 600000`）。
- `file`/`search` 两个 CLI 分组补 `JoinCode.Abstractions.Configuration.FeatureFlags` 全局 using；其余被改工程均已具备。
- NativeTui 保持零项目依赖：`MessageRenderer.Tool` 两处闪烁周期共用 `tui_params.yml` 的 `MessageRenderer.ToolBlinkIntervalMs`（`TuiParams.GetInt`）。

### D22：把「C# 编译期约束」与「业务不可调」分开
- `WorkflowConstants` 12 项改 `static readonly = FeatureFlagCatalog.GetInt(...)`；消费点把编译期依赖改成运行期解析：
  - 默认参数值 → 可空参数 + 方法内 fallback（`ServiceMessageBus` ctor、`BridgeUI.GenerateQRDataAsync`、`IAnalyticsService/AnalyticsService.GetEventHistory`、`CronCreateToolPrompt.GetPrompt`、`PowerShellToolPrompt.GetPrompt`）；
  - 关系模式 `is < 1 or > 常量` → 布尔比较（`PlanModeToolHandlers`）；
  - 链式 `const` → `static readonly`（`McpResultCollapseClassifier` 4 别名、`DreamTaskState.MaxTurns`）。
- 结论：此前标 `compiletime` 的项目中，只有真正需要编译期常量语义的才应保留（特性参数/数组尺寸/链式声明）；默认参数与模式匹配可以先改 API 形态再进目录。

### D23：台账按作用域校准，`unreachable` 缩到真正无依赖程序
- `--write` 清 42 条已迁移过期项；`unreachable` 21 → 3：9 项迁入目录，9 项已可达但结构性常量按真实原因重归 `internal`（CLI 退出码协议 4 + 排版宽度 1 + Win32 NULL_BRUSH/准星几何 2 + MSYS 参数解析护栏 2）；仅 `simd_vector_verify/Program.cs` 3 项（零项目引用独立基准程序）保留。
- 9 项误标 `compiletime` 的局部常量：6 项迁入目录，3 项重归（`DictEntry`/`Step` → `internal`，`NodeServiceResolver.MaxSuggestions` → `local`）；另把剩余 `local` 原因细化为显示/算法/生成器契约。
- 结果：台账 484 → 442 项（compiletime=151 / local=11 / unreachable=3 / internal=277）。

### 边界与诚实记录
- 不迁：剩余 151 项 `compiletime` 中多数仍是特性参数/数组尺寸/接口默认值/模式匹配；非时长内联数值与纯算法系数（`Math.Pow(2, retry)`、倍率、夹逼）按 ADR 0023 保持；`simd_vector_verify` 独立基准程序无依赖链。
- 验收：门禁 `10 开关 / 6 阈值 / 895 参数 / 77 TUI 参数`（8.1s，负向孤立 key 判红）；台账 `442 项在册`；slnx 0 警告 0 错误；NativeTui.Core/Host 0/0；定向单测 4838 项全绿（含 NativeTui 3468，首次 1 项偶发 `RepeatedQuery_ReplyRoutesToLatestOnly` 单跑通过后全量重跑全绿）；真机 `/doctor params composition` 显示 27 项新参数且 `JCC_PARAM_COMPACT_COMMAND_MAX_PT_RETRIES=7` 覆盖生效。

<!-- 🤖 Auto Decision: 2026-12-16 -->
<!-- 决策: 把 TASK236 后已可达的 CLI 节点常量、15 项局部超参数与 12 项 WorkflowConstants 编译期超参数迁入 YAML；默认参数改可空 fallback、关系模式改布尔比较；台账按作用域校准，unreachable 收缩到仅独立基准程序 3 项 -->
<!-- 原因: 用户要求继续清；目录下沉后旧 unreachable 分类已过期，部分 local/compiletime 归类与真实作用域不符，且 WorkflowConstants 中的缓存容量/worktree 天数/QR TTL/折叠阈值/搜索上限都是典型可调超参数，不能因 C# const 语法永久硬编码 -->
<!-- 替代方案: 停在 858 参数（留下 37 项可调硬编码并对用户谎称已清完）；直接全量改 151 项 compiletime（大量特性/数组尺寸/接口签名无收益且高风险）；把台账当静态文档只改计数不做作用域核对（分类语义失真） -->
<!-- 验证: 门禁 895 参数/77 TUI + 孤立 key 负向判红；台账 442 项（compiletime=151/local=11/unreachable=3/internal=277）；slnx 与 NativeTui 工程 0/0；定向单测 4838 全绿；真机 /doctor 参数展示与环境变量覆盖生效 -->


## 12. 阶段八：默认参数值的可空 fallback 批量迁移（2026-12-16，TASK269）

TASK268 收口后用户再问「是不是可以继续清?」。台账 442 项里 `compiletime=151` 仍有 93 项理由为「默认参数值（C# 要求编译期常量）」——它们不是不能调，而是签名用了编译期默认值。本轮选其中 34 项业务可调阈值（超时/容量/次数/置信阈值）迁入目录。

### D24：默认参数值改用「可空参数 + 方法内 fallback」
- 类级常量多方法引用 → `static readonly = FeatureFlagCatalog.GetInt/GetLong/GetDouble("key"); // yaml默认 V`（29 项）。
- 方法默认参数 → 参数类型改可空（`int?`/`long?`/`double?` = null）+ 方法内 `?? FeatureFlagCatalog.GetX("key")`（`MessageHealer.Heal`、`InteractiveHandler.ShouldAutoApprove`、`JwtUtils.GenerateToken/RefreshToken`、`FileStateCache` ctor、`StructuredPatchGenerator.Generate`、`NameNormalizer.NormalizeForMcp`）。调用点零改动；显式传值语义不变（含 `<= 0` 回落默认值的原逻辑）。
- `guard_danger_classification` 补 `JoinCode.Abstractions.Configuration.FeatureFlags` 全局 using；跨 slnx 外的 `jcc_tool_file`、`NativeTui.Host` 单独编译 0/0。

### D25：只迁业务可调值，协议/版本/特性/测试模拟保持
- 迁入 34 项（895 → 929 参数）：`MemoryRecallMiddleware.MaxMemories`、`MessageHealer.DefaultMaxToolResultChars`、`QueryEngine.LoopIntervention.MaxLoopWarnings/MaxRepeatedToolCalls`、`PreRequestBudgetGuardMiddleware.PreventiveThreshold`、`LongRunningTaskRegistry.MaxRetries`、`ShellToolHandlers.DefaultTimeoutMs`、`ShellImageOutputDetector.MaxImageFileSizeBytes`、`BashSystemActuator.MaxSnapshotCount`、`WebFetchCache.MaxCacheSizeBytes/MaxDomainCheckEntries`、`ToolCapabilityGate.SampleLimit`、`CommandDangerClassifier.MaxIndirectDepth`、`InteractiveHandler.AutoApproveConfidenceThreshold`、`PsAstParser.MaxCacheSize`、`RemoteClientManager.MaxReconnectAttempts`、`MultiFieldAnalyzer.FieldThreshold`、`CronToolHandlers.MaxTasks`、`BridgePointer.MaxWorktreeFanout`、`JwtUtils.DefaultExpirationSeconds`、`ClusterPlanValidator.MaxFileOverlap`、`GoalEngine.Runtime.StagnationMaxTurnsThreshold`、`GoalRetryPolicy.AcceptThreshold/MaxRetryWithPatch`、`TranscriptFileWriter.MaxPastedContentLength`、`FilePatchCommands.MaxDiagnosticDiffs`、`RgEngine.LineParallelThresholdLines/MmapThresholdBytes`、`HistorySeeder.MaxProjectSessions`、`NotebookReader.LargeOutputThreshold`、`FileStateCache.DefaultMaxEntries/DefaultMaxSizeBytes`、`StructuredPatchGenerator.DefaultContextLines`、`NameNormalizer.DefaultMaxNameLength`。
- 不迁：`ValueCodec` 标志位、`Manifest` 魔数与版本、`GraphPersistence.CurrentVersion`、`McpToolAttribute` 默认值、数组尺寸/特性参数；`LlmAutoModeClassifier` 11 项（缓存护栏边界与内联字面量模式匹配）留下一批。
- 台账 442 → 408 项（compiletime=151 → 117）。

### 边界与验收
- 上次 #1041/#1042 同号合入导致的 TASK267 重号在合并后本地复核时由 `Verify-TaskNumbering.py` 发现；台账任务先合入方保留、后合入方按先到先得改名 TASK268，同步 ADR §11 与 README，门禁恢复通过。
- 验收：门禁 `10 开关 / 6 阈值 / 929 参数 / 77 TUI 参数`；台账 `408 项在册（compiletime=117 / local=11 / unreachable=3 / internal=277）`；slnx 0/0、`jcc_tool_file` 0/0、`NativeTui.Host` 0/0；受影响 19 个测试工程 **11919** 项全绿（`Composition.Tests` 1 项 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 因本机 `DEEPSEEK_API_KEY` 凭据被上游拒绝而红，与阈值改动无关）；真机 `/doctor params composition 2` 显示 `能力门禁诊断展示的被裁工具名样本数: 6`，`JCC_PARAM_TOOL_CAPABILITY_GATE_SAMPLE_LIMIT=11` 时显示 `11`。

<!-- 🤖 Auto Decision: 2026-12-16 -->
<!-- 决策: 把 93 项「默认参数值」中 34 项业务可调阈值用「可空参数 + 方法内 fallback」迁入 YAML，其余协议/版本/特性/模拟器保留 compiletime；同步把 #1041/#1042 导致的 TASK267 重号修正为 TASK268 -->
<!-- 原因: 默认参数值只是 C# 语法限制，不是不可调；这些超时/容量/次数/置信度阈值是运维最常需要按环境调的项。重号是 main 上不跑 CI 的盲区，合并后必须本地复核 -->
<!-- 替代方案: 把默认参数重载成两个方法（API 膨胀）；给所有 93 项强行迁（大量协议/版本/测试常量无业务收益）；把重号留在库里等下一次 CI 红 -->
<!-- 验证: 门禁 929 参数/77 TUI；台账 408 项；slnx + jcc_tool_file + NativeTui.Host 0/0；19 个受影响测试工程 11919 项全绿；真机 /doctor params 展示与 JCC_PARAM_* 覆盖生效 -->


## 13. 阶段九：编译期常量与模式匹配阈值批量迁移（2026-12-16，TASK271）

用户要求「一次做一批再 PR，不要高频 PR」。台账 408 项中 `compiletime=117` 分解为：默认参数值 56、特性参数 47、模式匹配 11、链式 const 2、ToolResultItem 构造器默认参数 1。本轮一次性迁移 82 项业务可调值（主目录新增 61、TUI 新增 19），把「剩余可迁编译期常量」一次清完。

### D26：默认参数用可空 fallback，模式匹配用布尔比较
- 类/静态方法内常量：`const` → `static readonly = FeatureFlagCatalog.GetX("key")`（TUI 走 `TuiParams.GetInt`）。
- 默认参数：`int? x = null` / `long? x = null`，方法内 `x ?? FeatureFlagCatalog.GetX("key")`（显式传 0/负数仍按原 `<= 0`/`> 0` 回落语义处理）。
- 模式匹配（`is >= X and <= Y`、`is < 2 or > X`、`is { Length: > 0 and <= X }`）改为布尔比较或拆成独立长度判断，避免编译期常量约束。
- 受影响 27 个测试工程 16060 项通过；`GlobalSearchDialogTests.NewDialog` 的默认参数同步改可空。

### D27：新增参数的 env 命名与独立打包组件边界
- 新增条目 env 名 = `JCC_PARAM_` + 按 `.` 分段、段内 CamelCase 插入下划线后全大写、单下划线拼接（如 `LlmAutoModeClassifier.DefaultTimeoutMs → JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_DEFAULT_TIMEOUT_MS`），与既有条目一致。批量脚本首次生成的双下划线已修正，误改的 47 条既有 env（如 `JCC_DTOT`）已从备份还原。
- `PithosDB.Core` 是独立可打包组件（ADR 0187），不得引入 JoinCode 项目引用：`LruBlockCache/S3FifoBlockCache.EvictionSampleSize` 回退为 `const`，不迁入主目录。
- 余下 `compiletime=37` 为特性参数（`McpToolAttribute`/`ContentHash.HexLength`/`PkceGenerator` 数组尺寸）、协议/版本（`ValueCodec` 标志位/`Manifest.Magic+Version`/`GraphPersistence.CurrentVersion`）、存储格式常量（`SSTableWriter.BlockSize`、归档时间戳位数、`DshTurnRunner.Step`、TUI 模拟器常量）及 `ToolFoldingPolicy.MaxToolOutputLines`（仍被 `ToolResultItem` 构造器默认参数引用），按 ADR 0023 保持。

### 边界与验收
- 计数：参数 929 → **990**（+61），TUI 参数 77 → **96**（+19）；台账 408 → **328** 项（compiletime=37 / local=11 / unreachable=3 / internal=277）。
- 门禁：`10 开关 / 6 阈值 / 990 参数 / 96 TUI 参数`；台账 `328 项在册`；任务编号与文档状态门禁通过。
- 编译：slnx 0 警告 0 错误（4m37s）；slnx 外 9 个工程（`Abstractions.Primitives.Tools.Tests`、`jcc_tool_code/file/web`、`NativeTui.Host`、`NativeTui.Core`、`NativeTui.Tests`、`NativeGui.Core`、`NativeGui.Core.Tests`）全部 0/0。
- 单测：27 个受影响测试工程 **16060** 项通过；`Composition.Tests` 1 项 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 因本机 `DEEPSEEK_API_KEY` 凭据被上游拒绝而红（与改动无关，连续第三轮同项）。
- 真机：`/doctor params abstractions 7` verbose 显示 `PresencePolicy.DefaultErrorThreshold → JCC_PARAM_PRESENCE_POLICY_DEFAULT_ERROR_THRESHOLD`（默认 3），设 `JCC_PARAM_PRESENCE_POLICY_DEFAULT_ERROR_THRESHOLD=9` 后显示 9；`guard 2` 显示 `LlmAutoModeClassifier.DefaultTimeoutMs → JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_DEFAULT_TIMEOUT_MS`（2500 ms）；`native_gui 1` 显示 `DshTerminalService.MaxCols → JCC_PARAM_DSH_TERMINAL_SERVICE_MAX_COLS`（500）；`llm` 显示 `SubAgentOutputEnvelope.MaxSummaryChars`（100）。

<!-- 🤖 Auto Decision: 2026-12-16 -->
<!-- 决策: 一次性迁移 82 项剩余可迁编译期常量（主目录 +61 / TUI +19），默认参数改可空 fallback、模式匹配改布尔比较；env 命名按既有单下划线规则并还原误改的 47 条既有 env；PithosDB 独立打包组件两项保持 const -->
<!-- 原因: 用户明确要求攒一批再 PR 避免高频 PR；台账 compiletime 中 56 默认参数 + 11 模式匹配 + 若干截断/容量常量都可运行期调，只剩 37 项真正属于协议/特性/数组尺寸约束 -->
<!-- 替代方案: 只迁上轮点名的 LlmAutoModeClassifier 11 项（又变成高频小 PR）；把 117 项全部强迁（协议/特性/数组尺寸无法或不应迁）；给 PithosDB 加 JoinCode 项目引用（破坏 ADR 0187 可独立打包边界） -->
<!-- 验证: 门禁 990 参数/96 TUI 参数；台账 328 项（compiletime=37/local=11/unreachable=3/internal=277）；slnx 与 9 个 slnx 外工程 0/0；27 个测试工程 16060 项通过；真机 /doctor params verbose 展示单下划线 env 且覆盖生效 -->

## 14. 阶段十：Options 默认值与硬编码阈值批量迁移（2026-12-16，TASK275）

前九个阶段清的是 `const` 与默认参数（编译期常量），但 **Options / Config 属性默认值**（`public int X { get; init; } = 4000;`）与**方法体内联阈值**从未进台账——它们不是 `const` 声明，却是业务最常调的阈值。本轮从「扫描全部生产代码非 const 阈值字面量」入手，一次性迁移 128 项（主目录 127 + TUI 1）。

### D28：属性默认值直读目录，默认参数一律可空 fallback
- Options/Config/Builder 属性与私有字段默认值：`= V` → `= FeatureFlagCatalog.GetInt("key")`（静态方法调用合法出现在属性初始化器），`set;` 访问器同样处理；保留 `// yaml默认 V` 注释便于对照。
- 构造内联配置（`V1ReplBridgeTransport` / `V2ReplBridgeTransport` 的 `SerialBatchUploaderOptions`、退避参数、LSP 上限、容器超时、内存目录扫描/预览上限）改读目录；event 与 delivery 同字段用不同 key 前缀区分。
- 方法默认参数（`ActorBackpressure` 构造、`IHousekeepingService`/`HousekeepingService` 7 个清理方法、`OutputLoopDetector` 构造 6 参数、`MemorySearchHistory` 接口与实现、`DockerSandboxProvider.ExecuteInContainerAsync`、`MessageItems.ToolResultItem` 构造）改为 `int? x = null` + `x ?? FeatureFlagCatalog.GetInt("key")`；显式传值语义不变。
- TUI 唯一剩余编译期项 `ToolFoldingPolicy.MaxToolOutputLines` 改 `static readonly = TuiParams.GetInt(...)`，`ToolResultItem` 构造器默认参数同步改可空 fallback，解掉上一轮的编译期依赖。
- 需补 FeatureFlags 全局 using 的两个工程：`Brain.ContextCollapse`、`Abstractions.Brain`。

### 边界与验收
- 计数：参数 990 → **1117**（+127），TUI 参数 96 → **97**（+1）；台账 328 → **327** 项（compiletime=36 / local=11 / unreachable=3 / internal=277）。
- 门禁：`10 开关 / 6 阈值 / 1117 参数 / 97 TUI 参数`；台账 `327 项在册`；任务编号与文档状态门禁通过。
- 编译：slnx 0 警告 0 错误（3m27.81s）；slnx 外 `NativeTui.Core`、`NativeTui.Tests`、`NativeTui.Host.Tests` 全部 0/0。
- 单测：18 个受影响测试工程 **10428** 项通过（Reasoning 385、Abs.Ai 113、AsyncLock 546、Transport.Impl 218、Bridge 639、Dream 220、Vault.Memdir 493、Brain.Context 981、Brain.Other 680、McpToolDispatch 540、Abs.Core 518、Abs.Hands 65、Abs.Guard 125、NativeTui 3468、Hub 66、Hands.Shell 591、Infra.IO 338、Infra.Services 442）。
- 真机：`/doctor params llm 3` 显示「推理引擎 DAG 最大节点数: 100  [ReasoningOptions.MaxNodes → JCC_PARAM_REASONING_OPTIONS_MAX_NODES]」，设 `JCC_PARAM_REASONING_OPTIONS_MAX_NODES=120` 后显示 120；`abstractions 1` 显示 `ActorBase.AskTimeoutMs → JCC_PARAM_ACTOR_BASE_ASK_TIMEOUT_MS`（10000 ms），覆盖为 15000 后显示 15000；`services 5` 显示 `V2BridgeConfig.HttpTimeoutMs → JCC_PARAM_V2_BRIDGE_CONFIG_HTTP_TIMEOUT_MS`（10000 ms），覆盖为 12000 后显示 12000。

<!-- 🤖 Auto Decision: 2026-12-16 -->
<!-- 决策: 一次性迁移 128 项 Options/Config 默认值与硬编码阈值（主目录 +127 / TUI +1）；属性默认值直读 FeatureFlagCatalog；同类重名属性 key 带类名前缀；默认参数统一可空 fallback；TUI 剩余编译期项转 static readonly -->
<!-- 原因: 前 9 阶段只覆盖 const 与默认参数，属性默认值和方法体内联阈值因不是 const 被台账遗漏，却是推理/压缩/SSH/桥接/做梦/清理最常调的业务阈值；攒一批一次 PR 符合用户要求 -->
<!-- 替代方案: 只迁几个显眼 Options（又变成高频小 PR）；把属性默认值保留字面量只在构造里覆盖（默认值仍写死且不可观测）；把重名属性合并成共享 key（跨类语义不同，易互相污染） -->
<!-- 验证: 门禁 1117 参数/97 TUI 参数；台账 327 项（compiletime=36/local=11/unreachable=3/internal=277）；slnx 与 3 个 slnx 外 UI 工程 0/0；18 个测试工程 10428 项通过；真机 /doctor params llm/abstractions/services 展示新参数且环境变量覆盖生效 -->
## 15. 阶段十一：组织层可读性——参数分域、错误词典与门禁索引（2026-12-16，TASK277）

用户提出「yml 是为了组织，代码是为了零件化，组织要直观好看，上下文被 AI 读取时候方便」，并要求一次做完。盘点已有 278 份 YAML 与 `docs/reference/` 生成物后确认：环境变量（156）与斜杠命令（97）已有源码生成的 `env-vars.md` / `slash-commands.md`，再建手写 YAML 会成第二份真相；真正缺的是参数目录的域索引、错误码词典、门禁选跑索引。本轮一次补齐。

### D29：参数目录按 group 分域 + 加载器合并
- 原 `resources/config/feature_flags.yaml`（7945 行 / 1117 参数）按段/分组拆为 16 个文件：`flags.yaml`、`thresholds.yaml`、`params-<group>.yaml` ×14（abstractions/cognition/services/async_primitives/apps/tools/llm/guard/storage/mcp/native_gui/composition/perception/plugins），保留每条原始字段文本，计数不变。
- Shared csproj 以 `LogicalName="JoinCode.Configuration.feature_flags.%(Filename).yaml"` 嵌入整个目录；`FeatureFlagCatalog.Load()` 合并所有内嵌分域资源，`ParseFragment` 允许单文件仅含部分段，跨文件重复 key 抛错；公开 `Parse()` 单文档语义保持不变。
- `Verify-FeatureFlagCatalog.py` 改为聚合目录读取，校验规则（跨文件 key/env 唯一、消费点存在、时长字面量、TUI 对账）不变；Doctor 与错误提示改为指向 `resources/config/feature_flags/` 分域目录。

### D30：错误词典与生成式组织参考页
- 新增 `resources/errors/catalog.yaml`：`error_codes` 33 条对应 `ErrorCode`、`tool_error_codes` 23 条对应 `ToolErrorCode`，每条 `code/name/title/cause/next_step`；`Verify-ErrorCatalog.py` 对账枚举 `[EnumValue]`（缺项/多项/名称漂移判红），接入 `ci-unit-tests.yml`。
- 新增 `Sync-OrgReferenceDocs.py` 生成 `docs/reference/params.md`（域导航 + 全表）、`errors.md`、`gates.md`（38 个 `Verify-*.py` 的脚本头摘要 + CI 接线），`--check` 接入 `ci-architecture.yml` 防过期。
- 不把已有源码生成物改手写 YAML：环境变量/斜杠命令继续由 `Gen-UserReferenceDocs.py --check` 守护。

### 边界与验收
- 计数：分域文件 16（flags 10 / thresholds 6 / parameters 1117 / TUI 97）；错误词典 33 + 23；门禁索引 38。
- 门禁：`Verify-FeatureFlagCatalog.py`（`分域 16 文件`）、`Verify-ErrorCatalog.py`、`Sync-OrgReferenceDocs.py --check`、`Verify-TaskNumbering.py`、`Check-TaskDocStatus.py --scope all` 全通过。
- 编译：`dotnet build build/sln/JoinCode.slnx -m:1` 0 警告 0 错误（3m04.65s）。
- 单测：`Reasoning.Tests` 385 通过；`Composition.Tests` 1513 通过 + 1 已知环境失败（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`，本机 `DEEPSEEK_API_KEY` 被上游拒绝）。
- 真机：`/doctor params llm 3` 显示 63 项且页头改法指向分域目录；`JCC_PARAM_REASONING_OPTIONS_MAX_NODES=120` 覆盖后显示 120。
- 未做：模块地图（需生成骨架 + 人工补职责）、语言/LSP 映射迁移（消费方少），留作后续候选。

<!-- 🤖 Auto Decision: 2026-12-16 -->
<!-- 决策: 参数目录按 group 拆 16 个分域文件并由加载器合并读取；新增错误词典 catalog.yaml 与枚举对账门禁；新增 Sync-OrgReferenceDocs 生成 params/errors/gates 三页并 --check 防过期；已有 env/命令生成文档不重复造 YAML -->
<!-- 原因: 用户要求组织层直观好看、方便 AI 读上下文并一次做完；7945 行单文件对 AI 不友好，错误码与门禁缺可读索引，env/slash 已有生成物若再造表会成双真相 -->
<!-- 替代方案: 只加一份索引文档不拆文件（AI 仍需打开大文件）；把 env/命令也做成手写 YAML（与源码生成物重复且必漂移）；直接把错误说明写进 C# 枚举（文案与指引仍不可检索） -->
<!-- 验证: 门禁 10 开关/6 阈值/1117 参数/97 TUI 参数（分域 16 文件）；错误词典 33+23 通过；38 门禁索引生成物 --check 通过；slnx 0/0（3m04s）；Reasoning 385、Composition 1513 通过（1 已知环境失败）；真机 doctor params 分域后仍正常且覆盖 120 生效 -->

## 16. 阶段十二：环境变量语义词典与模块地图（2026-12-16，TASK280）

阶段十一把参数目录、错误码、门禁索引收进组织层，同时明确把「环境变量只有读取点没有语义」「模块只有 README 项目表没有域级总览」留作候选。本轮一次补齐这两块，仍然遵守「能生成的不手写第二份」：读取点/工程元数据从源码与 csproj 生成，人只维护无法推导的语义。

### D31：环境变量分类/受众/说明入 YAML 词典，读取点仍从源码扫描
- 新增 `resources/config/env_catalog.yaml`（156 条）：`name` / `category` / `audience`（user·diagnostic·internal·test）/ `description`；只登记「变量是什么、给谁用、干什么」，不登记读取点。
- `docs/reference/env-vars.md` 由 `Gen-UserReferenceDocs.py` 合并两份真相：读取点用原有 `GetEnvironmentVariable` / `[CliOption(EnvVar=...)]` / 常量与枚举间接引用扫描；语义读 `env_catalog.yaml`，表格扩展为 `变量 | 分类 | 受众 | 说明 | 读取点`。
- 新增 `Verify-EnvCatalog.py`：字段完整、name 唯一、audience 枚举合法，并导入 `Gen-UserReferenceDocs.load_env_vars()` 与词典双向精确对账（源码新增或删除读取点未同步词典即红），接入 `ci-unit-tests.yml`。

### D32：模块地图完全由 README 标题 + csproj + 参数分域文件生成
- `Sync-OrgReferenceDocs.py` 增加 `render_modules()` → `docs/reference/modules.md`：18 个域（`modules/*` 16 + `native_tui`/`native_gui`）、231 个工程。
- 域定位取 `modules/<domain>/README.md` 首行标题（UI 域固定文案）；工程说明取 csproj `<Description>`；角色按路径/命名/`<OutputType>` 归类（库 / 可执行入口 / 测试 / 测试运行器 / 源码生成器 / 示例·探针）；依赖域从 `<ProjectReference>` 去重反推；参数目录按同名 `params-<domain>.yaml` 统计并链接。
- 页面结构：域总览表（定位 / 工程数 / 可执行入口 / 依赖域 / 参数目录）+ 每域工程明细表；`--check` 与 params/errors/gates 共用 `ci-architecture.yml` 校验，防 csproj/目录漂移。
- 边界：语言/LSP 映射仅 71 行、3 消费方，仍留代码（迁 YAML 引入运行时解析与失败路径，收益不足）；孤儿参数审计需精确排除 `native_gui` 与枚举间接引用，留独立批次。

<!-- 🤖 Auto Decision: 2026-12-16 -->
<!-- 决策: 环境变量语义收敛到 resources/config/env_catalog.yaml 并由 Verify-EnvCatalog.py 双向对账；模块地图由 Sync-OrgReferenceDocs.py 从 README 标题/csproj/参数分域文件生成 docs/reference/modules.md；语言/LSP 映射与孤儿参数审计留后 -->
<!-- 原因: env-vars.md 只有读取点、用户与 AI 无法知道开关含义；csproj 的 Description/ProjectReference 与 README 标题已包含完整模块事实，可零手工维护生成总览；另建手写架构文档会产生第二真相 -->
<!-- 替代方案: 把读取点也写进 env_catalog.yaml（与源码双写必漂移）；为模块地图手写 modules.yaml（新增第二份分类数据）；把 LanguageMapCatalog 硬迁 YAML（运行时解析风险大于 71 行静态表的收益） -->
<!-- 验证: Verify-EnvCatalog.py 156 项（用户 111/诊断 23/内部 16/测试 6）；Gen-UserReferenceDocs --check 97 命令/35 CLI 参数/156 变量；Sync-OrgReferenceDocs --check 含 modules.md（18 域/231 工程/39 门禁）通过；Verify-FeatureFlagCatalog 1117 参数/97 TUI 参数；任务编号与文档状态门禁通过 -->
