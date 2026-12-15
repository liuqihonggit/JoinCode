# TASK257. 删除作业状态机与统一授权闸门

<!-- TASK-STATUS
status: in_progress
evidence: (none)
updated: 2026-12-15
-->

- 状态：阶段一完成（阶段二由 ADR 0214/0215 接手）
- 复核（2026-12-16）：`DeletionCoordinator` 未落地，评估/授权/执行仍在 `FileToolHandlers`；§4.6 的 Auto/Plan/Unattended 与 Bypass 自批准规则已被 ADR 0214 取代。
- 日期：2026-12-15
- 关联：[ADR 0213](../adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK264](./TASK264-删除防御结构化执行与注册管理.md)、[ADR 0211](../adr/security_concurrency/0211-deletion-size-facts-defense-in-depth.md)

## 1. 背景

TASK264 把删除收口到 `delete_path` + shell 兜底，但流程仍由多段 if/guard 串联：路径策略、枚举、硬闸、软删、审计、权限中间件各自判断。用户指出的核心问题：

1. 删除流程不直观：执行顺序与允许条件散在多个方法；
2. 存在穿透 Ask 的路径：`mcp_call` 直调、shell 的 AI 两阶段自证、工具内部直接调用文件系统；
3. 长 ReAct 需要“作业”概念：累计删除量、等待人类审批、执行/校验/残留可追踪。

结论：**删除需要一个状态机，但状态机只覆盖“授权 + 执行”生命周期；路径/容量/黑名单等仍是纯 deny-only 校验，不能作为放行条件。**

## 2. 目标与非目标

### 目标
- 一次删除对应一个 `DeletionJob`，状态可审计、可解释。
- **Ask 是唯一放行闸门**：没有人类授权 ticket，任何工具不得进入执行态。
- 旧的多层 guard 保留，但只能 `Reject`，不能 `Approve`。
- 状态机可嵌套：外层作业状态、内层评估/执行子状态，避免一个巨大状态表。
- `dry_run` 是只读 `Preview` 终态，可以无 ticket。
- 关闭 `mcp_call` 直调删除旁路；`delete_path` / `file_delete` 必须先经权限管道 Ask。

### 非目标（本切片不做）
- 不重写所有 shell 解析；shell `DeletionConfirmNode` 的人类审批迁移放阶段二。
- 不引入持久化作业队列/断点续删（阶段三）。
- 不把路径枚举、容量计算写成状态；它们是纯函数。

## 3. 状态机

### 3.1 外层作业状态

```mermaid
stateDiagram-v2
    [*] --> Draft
    Draft --> Evaluated: 解析意图/规范化路径
    Evaluated --> Rejected: 路径黑名单/硬闸/工具不可用
    Evaluated --> Preview: dry_run / 只预览
    Evaluated --> AwaitingApproval: Ask 需要人类授权
    Evaluated --> AwaitingApproval: Bypass/Unattended 主管审核通过（无用户）
    Evaluated --> Rejected: 主管拒绝 / 需预览
    AwaitingApproval --> Approved: 人类 ticket 或主管通过
    AwaitingApproval --> Preview: 回退重新查看事实（Backtrack）
    AwaitingApproval --> Cancelled: 中断（Cancel）
    Evaluated --> AwaitingSelfConfirm: 提供了 expected_fingerprint
    AwaitingSelfConfirm --> Approved: 指纹匹配（可选断言）
    AwaitingSelfConfirm --> Preview: 指纹不符（回到事实）
    Preview --> AwaitingApproval: Ask 用户确认 / 无人值守主管审核
    Preview --> Cancelled: 用户取消 / 只预览结束
    Approved --> Executing: 只消费不可变 DeletionPlan
    Executing --> Verified: 执行后残留=0
    Executing --> Partial: 有失败/残留
    Executing --> Failed: 执行异常
    Verified --> [*]
    Partial --> [*]
    Failed --> [*]
    Rejected --> [*]
    Cancelled --> [*]
    Expired --> [*]
```

允许迁移白名单（ADR 0215：状态机必须有回退、取消与恢复）：

| From | To | 触发 |
|---|---|---|
| Draft | Evaluated | `Evaluate` 完成事实与计划 |
| Evaluated | Rejected | 路径策略/容量硬闸/Reparse/枚举不完整 |
| Evaluated | Preview | `dry_run=true` / 只预览 |
| Evaluated | AwaitingApproval | Ask 等待人类；Bypass/Unattended 主管审核通过后直接批准（同态） |
| Evaluated | Rejected | 主管 Reject / NeedPreview |
| Evaluated | AwaitingSelfConfirm | 提供了 `expected_fingerprint`，等待事实比对 |
| AwaitingApproval | Approved | 人类 ticket 或主管通过 |
| AwaitingApproval | Preview | **Backtrack**：重新查看事实（回退不产生副作用） |
| AwaitingApproval | Cancelled | **Cancel**：用户/AI 中断 |
| AwaitingSelfConfirm | Approved | 指纹匹配 |
| AwaitingSelfConfirm | Preview | 指纹不符/未预览（掉头，不执行） |
| Preview | AwaitingApproval | Ask 用户确认 / 无人值守主管审核 |
| Preview | Cancelled | 用户取消 / 只预览结束 |
| Approved | Executing | 只消费不可变 DeletionPlan |
| Executing | Verified / Partial / Failed | 残留校验/失败/异常 |
| 任意非终态 | Cancelled | **Cancel**：中断后不得再进入 Executing |

> shell 删除不走本状态机：由 `DeletionConfirmNode` 硬闸 + 引导 `delete_path` 处理；PowerShell 删除一律直拦（ADR 0214）。
> `expected_fingerprint` 为可选断言：提供且不一致才回到 Preview；未提供不阻断。

### 3.2 评估子状态机（纯函数，deny-only）

```text
Normalize → Policy → Enumerate → Measure → Gate
```

- `Normalize`：`Path.GetFullPath`、沙箱解析、UNC 拒绝；
- `Policy`：`DeletionPathPolicy`（系统目录/.git/数据库/编译产物判定）；
- `Enumerate`：逐层枚举、跳过 ReparsePoint、扫描预算；
- `Measure`：文件数/目录数/总字节/最大单文件/完整性/指纹；
- `Gate`：`DeletionHardGate` / `EvaluateDeletionPlan`；
- 任一步返回 `Reject(reason)`，状态机只能进入 `Rejected`，不能进入 `Approved`。

### 3.3 执行子状态机（按类型分流）

```text
SoftDelete   → DeletionTrashService（.jcc/trash + manifest）
Physical     → 逐项文件/目录删除
BuildArtifact→ 直接物理删除（不进隔离区）
NoOp         → 空目标
```

- `SoftDelete` / `Physical` / `BuildArtifact` 互斥；
- 只允许 `Executing` 状态调用文件系统删除；
- 执行失败进入 `Partial`/`Failed`，禁止回退到“再试一次物理删除”。

### 3.4 Ticket（阶段一用现有 one-shot，阶段二独立）

阶段一复用 `PermissionApprovalScope`（Ask 重试时由 `PermissionAwareToolExecutor` 进入）作为一次性 ticket：

```text
canExecute = job.State == Approved
          && PermissionApprovalScope.IsApprovedOnce
          && job.Plan.OptionalFingerprint == evaluation.Fingerprint
          && toolState.Allowed
```

阶段二扩展为独立 `DeletionTicket`：绑定 `jobId + planFingerprint + commandHash + policyVersion + TTL + oneShot + humanIdentity`。

## 4. 统一授权闸门规则

1. **Deny-only guard 不能 Approve**：路径/事实/容量/工具状态只能拒绝；
2. **只有 Ask 或 Bypass 自确认能 Approve**：Ask 由 `PermissionApprovalScope` 证明；Bypass 必须由第二次调用携带与 Preview 一致的指纹，不允许盲重发；
3. **执行态唯一**：只有 `DeletionJob.Executing` 分支可调用 `IFileSystem.DeleteFile/DeleteDirectory`；
4. **预览免票**：`dry_run` 只进入 `Preview`，不执行；Bypass 首次调用也只进入 Preview；
5. **`mcp_call` 不再豁免**：无 ticket/指纹时 `delete_path` / `file_delete` 返回 `AwaitingApproval`；
6. **Auto/Plan/Unattended**：不得批准删除；Bypass 可自批准但必须先 Preview + 指纹；Auto 的预授权仅限签名策略；
7. **shell 旧路径**：迁移到同一 `DeletionJob` 前保持现有多层护栏；当前 shell Bypass 仍不删。

## 5. 代码落点

| 组件 | 职责 |
|---|---|
| `DeletionJobState` / `DeletionJob` | 外层状态与迁移白名单 |
| `DeletionEvaluationState` | Normalize/Policy/Enumerate/Measure/Gate 子状态 |
| `DeletionExecutionState` | SoftDelete/Physical/BuildArtifact/NoOp 子状态 |
| `DeletionPlan` / `PlannedFile` | 从 `FileToolHandlers` 抽出的不可变计划 |
| `DeletionCoordinator` | 统一评估、授权检查、执行、状态迁移 |
| `FileToolHandlers.DeletePath` | 只负责参数校验 → coordinator |
| `FileToolHandlers.Delete` | 单文件 → coordinator（file_delete） |
| `PermissionApprovalScope` | 阶段一 ticket 信号 |

## 6. 迁移切片

### 阶段一（本任务）
- 抽出 `DeletionPlan` / `PlannedFile`；
- 新增 `DeletionJob` 状态机与 `DeletionCoordinator`；
- `delete_path` / `file_delete` 接入状态机；
- 非 `dry_run` 且无 `PermissionApprovalScope` → `AwaitingApproval`，不执行；
- 审计结果/诊断写入 `jobId`；审计条目 `jobId` 字段留待阶段二；
- AB 真机验证：预览放行、`mcp_call` 直调两个删除工具均返回待授权、目标保留。

### 阶段二（后续）
- shell `DeletionConfirmNode` 接入 coordinator；删除 AI 两阶段自证，统一 Ask；
- 独立 `DeletionTicket`（TTL/一次性/指纹/策略哈希）；
- 会话累计账本（bytes/files/ops/rate）；
- 持久化作业（断点续删/UI 进度）。

## 7. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|
| 删除作业状态机 | `DeletionJob` | `delete_path` / `file_delete` | ✅ | ✅ `DeletionJobTests` 4/4；Hands 748/748 |
| 评估/执行子状态 | `DeletionEvaluationState` / `DeletionExecutionState` | `DeletionCoordinator` | ✅ | ✅ 评估子状态阶段一合并为 `Gated`；执行子状态已枚举 |
| 无 ticket 不执行 | `AwaitingApproval` + `PermissionApprovalScope` | 两个删除工具 | ✅ | ✅ 真机 `mcp_call` 两工具均返回“需要人类授权”，目标保留 |
| `dry_run` 只读预览 | `Preview` 状态 | `delete_path` | ✅ | ✅ 真机预览四行事实，目标未改动 |
| `mcp_call` 直调被拒 | 同上 | 两个删除工具 | ✅ | ✅ 真机 `jobId` + 待授权结果 |
| 审计含 jobId/最终状态 | `DeletionAuditEntry` | `DeletePath` / `FileDelete` | ☐ | ☐ 结果/诊断已有 jobId；审计字段阶段二 |
| shell 统一 Ask | 阶段二 | `DeletionConfirmNode` | ☐ | ☐ |

### 7.1 AB 真机验收（2026-12-15）

```text
# A：预览无 ticket
mcp_call delete_path {"path":".xxx/ab_state.txt","dry_run":true}
→ 删除预览（未执行，未改动任何文件）
  - 目标：.xxx/ab_state.txt（文件）
  - 规模：1 文件 / 0 目录 / 5 B
  - 指纹：sha256:57b6...
  - 下一步：...默认先移入项目隔离区 .jcc/trash（保留 7 天，可恢复）

# B：真删无 ticket（delete_path）
mcp_call delete_path {"path":".xxx/ab_state.txt"}
→ ⛔ 删除需要人类授权（当前未获批准）
  - 作业：del-80ea427afc1c
  - 目标/规模/指纹...
→ target-kept

# B：真删无 ticket（file_delete）
mcp_call file_delete {"file_path":".xxx/ab_state.txt"}
→ ⛔ 删除需要人类授权（当前未获批准）
  - 作业：del-712a40de6e87
→ file-kept
```

## 8. 风险

- 直接调用 CLI 文件工具的用户会被要求先走 Ask；这是安全优先的有意变化，需要在 README/doctor 解释。
- 旧集成测试可能断言 `.xxx` 文案；统一软删后改为 `.jcc/trash` 契约。
- 状态机不要膨胀成 20 个状态；外层最多 10 个，子状态独立枚举。