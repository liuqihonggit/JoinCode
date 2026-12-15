# TASK265. Shell 统一 Ask 接入

<!-- TASK-STATUS
status: in_progress
evidence: (none)
updated: 2026-12-15
-->

- 状态：实现完成（待 PR）
- 日期：2026-12-15
- 关联：[TASK257](./TASK257-删除作业状态机与统一授权闸门.md)、[ADR 0213](../adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)

## 1. 背景

TASK257 把 `delete_path` / `file_delete` 接入了 `DeletionJob` 与 `PermissionApprovalScope`，但 shell 的 `DeletionConfirmNode` 仍保留 AI 两阶段自证：

- 第一轮返回 hash，AI 可以自己算 hash 并重发；
- `PermissionApprovalScope` 存在时提前放行，**早于**硬闸评估；
- `JCC_DELETION_CONFIRM=false` 会直接跳过确认，存在绕开 Ask 的路径；
- 结果：`Ask 是唯一闸门` 只对专用工具成立，对 shell 不成立。

本任务只做一件事：**把 shell 删除并入同一 Ask 闸门**。独立持久化 ticket/TTL 放 TASK238，不混在本任务。

## 2. 决策

1. `DeletionConfirmNode` 先执行全部 deny-only 评估（路径/容量/Reparse/不完整），**再**判断授权；不允许提前 return false。
2. `RequireConfirm` 只接受 `PermissionApprovalScope.IsApprovedOnce` 作为人类授权信号；没有 scope 一律拒绝，AI 不得自证。
3. 删除 `confirmed_command + argv_hash` 作为“批准”的语义；hash 最多保留为审计/防漂移，不再能推进到执行。
4. `JCC_DELETION_CONFIRM=false` 不再跳过 Ask；它只影响是否展示额外确认文案/是否启用 Node，不影响“必须人类授权”。
5. `mcp_call` 直调 shell 删除无 scope → 返回“需要人类授权”，目标保留。
6. 专用工具保持 TASK257 的 `DeletionJob` 路径，不破坏。

## 3. 状态流

```text
Shell 删除命令
  → Deny-only 事实/硬闸
  → 命中 Block：不删
  → 无人类 scope：不删（返回解析事实 + 请求 Ask）
  → PermissionApprovalScope（Ask 批准）：执行
```

## 4. 代码改动

- `DeletionConfirmNode.TryEvaluate`：移除提前 scope 放行与两阶段 hash 批准；
- `BuildFirstRoundMessage` / `BuildSecondRoundMessage` / hash mismatch 分支删除或降级为历史；
- `BashDefenseService` 诊断建议改为“由用户在 Ask 确认；或改用 delete_path”；
- `JCC_DELETION_CONFIRM` 文档/注释更新为“不控制 Ask”；
- 测试更新：未授权一律拒绝；`PermissionApprovalScope` 内才允许。

## 5. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|
| 硬闸先于授权 | `DeletionConfirmNode` | shell 删除 | ✅ | ✅ `WithAskScope_ShouldNotBypassHardGate` |
| 无人类 scope 不执行 | `PermissionApprovalScope` | shell 删除 | ✅ | ✅ `CorrectHash_WithoutAsk_ShouldReject` + 真机目标保留 |
| AI hash 不能自证 | 删除两阶段批准 | `TryEvaluate` | ✅ | ✅ `CorrectHash_WithoutAsk_ShouldReject`；`WithAskScope_ShouldPassAfterGates` |
| `JCC_DELETION_CONFIRM=false` 不绕过 Ask | 开关语义 | `DeletionConfirmNode` | ✅ | ✅ `FeatureDisabled_ShouldStillRequireAsk` |
| `mcp_call` shell 直调被拒 | 同上 | bash/powershell | ✅ | ✅ 真机 `find -exec` 被拒，target-kept |
| 专用工具不回退 | `DeletionJob` | `delete_path` / `file_delete` | ✅ | ✅ TASK257 |

## 6. AB 真机验收

```text
A：Ask 批准后执行（单元注入 PermissionApprovalScope；真实 TUI 待合并后走查）
→ WithAskScope_ShouldPassAfterGates：放行

B：mcp_call shell 删除无 scope
find .xxx/ab_shell_ask -name a.txt -exec rm {} ;
→ permission_required，目标保留（target-kept）

B：JCC_DELETION_CONFIRM=false + 同命令
→ 仍被拒，target-kept-after-switch-off

B：硬闸 + Ask scope
→ WithAskScope_ShouldNotBypassHardGate：硬闸阻断
```

> 独立 TTL/清单指纹 ticket、审计 ticketId 放 TASK238；本任务只完成“shell 不再 AI 自证，必须 Ask”。

## 7. 风险

- 旧测试大量断言两阶段 hash；本任务会更新为 Ask 契约，删除不再有“AI 自证成功”用例。
- 若权限管道未检测到某种 shell 删除，Node 会拒绝且没有 Ask 路径；用户应改用 `delete_path`（本任务不扩展 shell 解析）。