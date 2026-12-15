# TASK278. 删除护栏复核修复（P0/P1 收敛）

<!-- TASK-STATUS
status: implemented
evidence: PR#1053
updated: 2026-12-16
-->

- 状态：已完成（PR #1053 已合并）
- 日期：2026-12-16
- 关联：[ADR 0213](../adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[ADR 0214](../adr/security_concurrency/0214-deletion-supervisor-ai-review.md)、[ADR 0215](../adr/architecture/0215-state-machine-backtrack-cancel-resume.md)、TASK272

## 1. 目标

按 2026-12-16 删除工具护栏审核报告收口：
1. 多目标 shell 删除合并事实不能丢失 ReparsePoint/枚举不完整等安全信号；
2. 编译产物豁免必须晚于受保护路径检查，且只适用于项目根内构建输出；
3. `delete_path` / `file_delete` 统一走 `DeletionHardGate`，`dry_run` 只预览、不被硬闸阻断；
4. `file_delete` 接入 `DeletionFacts`、ReparsePoint、预览与“先授权后备份”；
5. 主管 `needPreview` 回到 Preview、不可用有独立原因；补齐参数/开关/指纹上下文；
6. PowerShell `ri` 别名、`-File` 脚本扫描与 `-EncodedCommand` 拒绝；
7. 状态机增加 Channel/ApprovalKind/RejectionKind，接线 Backtrack/Expired 并清理死代码。

## 2. 改动清单

| 改动 | 落点 |
|---|---|
| 多目标事实合并补齐 ReparsePoint/IsIncomplete/MaxFileBytes/指纹/编译产物 | `DeletionConfirmNode.CombineFacts` |
| 编译产物判定要求项目根内；受保护路径优先 | `DeletionFacts.IsBuildArtifactPath`、`DeletionPathPolicy` |
| `delete_path` 改用统一 `DeletionHardGate`，编译产物先查枚举不完整；dry_run 先于硬闸返回预览 | `FileToolHandlers.DeletePath` |
| `file_delete` 接入 `DeletionFactsProvider` + `DeletionHardGate`，新增 `reason`/`dry_run`，备份移到 Approved 后 | `FileToolHandlers.Delete` |
| 主管 `needPreview → Preview`、不可用独立原因、ArgumentsSummary/全量开关/指纹/临时目录 | `FileToolHandlers.DeletePath`、`DeletionSupervisor`、`IDeletionSupervisor` |
| 主管记忆上限 65536 字符；决策记录增加 FlagsSnapshot/Confidence | `resources/guard/deletion_supervisor.yml`、`DeletionSupervisorMemory` |
| PowerShell `ri`、`-File` 内容扫描、`-EncodedCommand` 拒绝 | `PowerShellDeletionGuard`、`PowerShellToolHandlers` |
| 人类 Ask 批准后，Shell 分类中间件不再二次拦截 Destructive 删除 | `ShellClassificationMiddleware` |
| DeletionJob 增加 Channel/ApprovalKind/RejectionKind；指纹不符走 Backtrack；Expired 终态 | `DeletionJob` |
| 清理重复预览分支、Unattended 僵尸拒绝分支、AiSupervisor 死枚举、评估子状态/NoOp 死状态 | `DangerousCommandProtectionMiddleware`、`PermissionApprovalScope`、`DeletionJob` |
| 注册表/开关/提示词/ADR 同步 | `execution_tools.yaml`、`feature_flags.yaml`、`tools.yml`、ADR 0213/0214/0215、TASK257/264/272 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 多目标合并保留安全字段 | `DeletionConfirmNode.CombineFacts` | ✅ | ✅ `DeletionConfirmNodeTests` 31 项（新增 ReparsePoint/Incomplete 多目标用例） |
| 编译产物限定项目根内 + 受保护路径优先 | `DeletionFacts.IsBuildArtifactPath` / `DeletionPathPolicy` | ✅ | ✅ `DeletionPathPolicyTests`：Documents\build 拒绝、项目内 bin 放行 |
| delete_path 统一硬闸 + dry_run 预览 | `FileToolHandlers.DeletePath` | ✅ | ✅ `DeletePathApprovalTests` 8 项（含 file_delete 2 项） |
| file_delete 事实/预览/授权后备份 | `FileToolHandlers.Delete` | ✅ | ✅ `DeletePathApprovalTests.Unattended_FileDelete_*` 2 项 |
| needPreview 回 Preview / 不可用原因 | `ReviewUnattendedDeletionAsync` | ✅ | ✅ `DeletePathApprovalTests` 主管拒绝/预览路径 |
| PowerShell 别名/脚本/编码命令 | `PowerShellDeletionGuard` | ✅ | ✅ `PowerShellDeletionGuardTests` 12 项 |
| Shell 人类批准后退让 | `ShellClassificationMiddleware` | ✅ | ✅ `ShellClassificationMiddlewareTests` 9 项（含 HumanApproved 退让） |
| 状态机 Channel/Approval/Rejection/Expired | `DeletionJob` | ✅ | ✅ `DeletionJobTests` 11 项（含 Expired 终态/Channel/ApprovalKind） |
| 配置/注册表/主管 YAML | `execution_tools.yaml` / `feature_flags.yaml` / `deletion_supervisor.yml` | ✅ | ✅ `Verify-ExecutionToolRegistry.py`、`Verify-FeatureFlagCatalog.py`、`DeletionSupervisorDataTests` |
| 全量跨域编译与真机主管审核 | CI / 可用模型 | ⚠️ | ⚠️ 本机未跑全量；主管真机仍依赖可用模型 |

## 4. 验证记录（真实输出）

```text
Guard.Hooks.Tests DeletionConfirmNodeTests: 通过 31 / 失败 0
Guard.Security.Tests DangerousCommandProtectionMiddlewareTests: 通过 40 / 失败 0
Hands.ToolHandlers.Tests DeletePathApproval/DeletionPathPolicy/DeletionJob: 通过 26 / 失败 0
Hands.Shell.Tests PowerShellDeletionGuard/ShellClassificationMiddleware: 通过 21 / 失败 0
Guard.Config.Tests DeletionSupervisorDataTests: 通过 3 / 失败 0
Verify-ExecutionToolRegistry.py: [OK] 25 个工具，19 个删除能力，20 个绕过 shell 管道
Verify-FeatureFlagCatalog.py: [OK] 10 开关 / 6 阈值 / 1117 参数 / 97 TUI 参数
```

## 5. 遗留 / 风险

- 主管链路的真机模型审核仍需可用模型；本机 Key 失效，stub 已覆盖 approve/reject/needPreview/unavailable 分支。
- `MarkCancelled` / `MarkExpired` 仍缺宿主 UI/ticket 入口；`Resume` 未做持久化作业（TASK257 阶段三）。
- 全量跨域编译与 CI 已随 PR #1053 流水线执行并合并（`d79c3dbdd`）。