# TASK272 — 删除主管 AI 审核、PowerShell 直拦与状态机回退

<!-- TASK-STATUS
status: in_progress
evidence: (none)
updated: 2026-12-16
-->

- 状态：实施中（复核修复完成，主管真机待模型可用）
- 日期：2026-12-16
- 关联：[ADR 0214](../adr/security_concurrency/0214-deletion-supervisor-ai-review.md)、[ADR 0215](../adr/architecture/0215-state-machine-backtrack-cancel-resume.md)、[ADR 0213](../adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、TASK257

## 1. 目标

把「删除是否允许」从中间件的硬编码 if 链改为**主管 AI 判定**：开关、审核提示词、动态事实、项目记忆一起交给主管；代码只保留不可协商硬闸与 PowerShell 直拦。

## 2. 任务清单

| # | 任务 | 落点 |
|---|------|------|
| 1 | 主管接口与 DTO | `modules/abstractions/guard/security/core/IDeletionSupervisor.cs` |
| 2 | 审核规范 YAML（开关 + 提示词 + 审核清单 + 记忆上限） | `resources/guard/deletion_supervisor.yml` |
| 3 | 规则加载器 | `modules/guard/guard_security/services/supervisor/DeletionSupervisorData.cs` |
| 4 | 项目记忆（决策 JSONL + 备注 MD） | `DeletionSupervisorMemory.cs` |
| 5 | 主管实现（事实 + 开关 + 记忆 + 模型 + 解析） | `DeletionSupervisor.cs` |
| 6 | 服务装配与嵌入资源 | `guard_security.yaml`、`Guard.Security.csproj` |
| 7 | 权限模式作用域（工具层判断无人值守） | `PermissionModeScope.cs` |
| 8 | 中间件：Bypass/Unattended 删除放行到下层 | `DangerousCommandProtectionMiddleware.cs` |
| 9 | 工具层：主管审核 + 指纹可选 | `FileToolHandlers.DeletePath.cs`、`FileToolHandlers.Delete.cs` |
| 10 | PowerShell 删除一律直拦 | `PowerShellDeletionGuard.cs` |
| 11 | 状态机回退/取消 | `DeletionJob.cs` |
| 12 | 提示词（通道优先级 / 混合工程 / 主管） | `resources/prompts/sections/tools/tools.yml` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `IDeletionSupervisor` + 请求/决策 DTO | 工具层 `FileToolHandlers`、`DeletionSupervisor` | ✅ | ✅ 单测（stub 主管） |
| `deletion_supervisor.yml` + 加载器 | `DeletionSupervisorData.Default` | ✅ | ✅ `DeletionSupervisorDataTests` 3 项 |
| 主管记忆 `.jcc/supervisor/` | `DeletionSupervisor.ReviewAsync` | ✅ | ⚠️ 未找到 `DeletionSupervisorMemory` 单测；真机模型不可用未跑 |
| 中间件放行到下层 | Bypass/Unattended 删除 | ✅ | ✅ `DangerousCommandProtectionMiddlewareTests` 40 项 |
| 工具层主管审核 | `delete_path` / `file_delete` | ✅ | ✅ `DeletePathApprovalTests` 8 项（delete_path 6 + file_delete 2，stub） |
| 指纹可选 | `expected_fingerprint` | ✅ | ✅ 匹配/不匹配两用例 |
| PowerShell 直拦 | `PowerShellToolHandlers` | ✅ | ✅ `PowerShellDeletionGuardTests` 12 项（含 ri / -EncodedCommand / -File 路径） |
| 状态机回退/取消 | `DeletionJob` | ✅ | ✅ `DeletionJobTests` 11 项（含 Expired 终态 / Channel / ApprovalKind） |
| 提示词通道优先级 | 所有代理 | ✅ | ⚠️ 文本变更，真机行为待模型可用后复验 |

## 4. 真机验收记录

| 场景 | 命令 | 结果 |
|---|---|---|
| 无授权删除 | `jcc mcp_call delete_path {"path":".xxx/abtest/a.txt"}` | 拒绝：`删除需要人类授权`，文件仍在 |
| 只读预览 | `jcc mcp_call delete_path {"path":".xxx/abtest/a.txt","dry_run":true}` | 返回事实与指纹，文件仍在 |
| 主管审核通过 | 需要 Bypass/Unattended 真机 + 可用模型 | ❌ 本机 DeepSeek Key 401，未跑通（stub 覆盖 approve/reject/needPreview） |
| PowerShell 删除（任意版本） | `JCC_USE_POWERSHELL_TOOL=1 jcc mcp_call powershell {"command":"Remove-Item .xxx/abtest/a.txt"}` | 直拦：`PowerShell 删除被阻断`，文件仍在；`-File` 脚本内容与 `-EncodedCommand` 单测覆盖 |
| PowerShell 非删除命令 | 同上，`Get-ChildItem` | 放行（单测覆盖） |
| 状态机回退/取消 | `DeletionJobTests.Backtrack_*` / `Cancelled_*` | 回退后可重新批准；执行后回退抛错；取消后终态 |

## 5. 未完成 / 风险

- 主管审核链路的**真机**验证依赖可用模型；本机 Key 失效，只能以 stub 覆盖决策分支。
- shell 删除在无人值守下仍由 `DeletionConfirmNode` 硬闸处理（不做主管审核：无法携带结构化事实），被拒时引导 `delete_path`。