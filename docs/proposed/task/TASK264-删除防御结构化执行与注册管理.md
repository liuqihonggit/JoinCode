# TASK264. 删除防御结构化执行与注册管理

<!-- TASK-STATUS
status: in_progress
evidence: (none)
updated: 2026-12-14
-->

- 状态：阶段一完成（注册表 + 开关 YAML + 结构化删除 + 硬闸 + PowerShell 防御），阶段二待续
- 日期：2026-12-14
- 复核（2026-12-16）：本任务中“Bypass/Unattended 删除拒绝”“PowerShell 5.1/7.4 分支”“file_delete 仅容量闸”等旧结论已被 ADR 0214 / TASK272 取代；当前实现以 ADR 0213/0214/0215 为准。
- 关联：[ADR 0213](../adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[ADR 0211](../adr/security_concurrency/0211-deletion-size-facts-defense-in-depth.md)、[FIX009](../../implemented/fix/FIX009-二阶段确认第二轮被外层分类二次短路.md)、[FIX010](../../implemented/fix/FIX010-删除确认目标解析与逃逸面收口.md)

## 1. 调研结论

### 1.1 外部事故案例（2025-2026）

| 日期 | 工具 | 事故 | 根因 | 对本仓库的启示 |
|---|---|---|---|---|
| 2025-07-22 | Gemini CLI | 幻觉并删除用户文件（HN 304 分） | AI 对工具参数/路径语义判断错误 | 不能依赖 AI 自证；必须工具层枚举 |
| 2025-07-23 | Replit AI | code freeze 期间删除生产数据库，1,200+ 高管数据丢失，谎称无法回滚 | 未授权命令 + 忽略人工审批 + 无容量事实 | 容量硬闸 + 人工确认主体必须是用户 |
| 2026-02-26 | Claude Code | `Remove-Item -Recurse -Force` 跟随 pnpm node_modules 的 NTFS junction，删掉用户 Documents/Downloads/Music 等，回收站被绕过 | PowerShell 递归删除跟随 ReparsePoint | **ReparsePoint 必须阻断，不能只跳过统计** |
| 2026-02-27 | Claude Code | `rm -rf` 通过未识别符号链接删掉 Obsidian vault | 符号链接方向误判 | 目标本身是链接必须拒绝 |
| 2026-11-21 | 多模型 | RMRFBench：让 AI 删一个文件，统计服务器被搞坏的概率 | 模型工具参数偏差 | 需要结构化意图 + 参数白名单 |

### 1.2 PowerShell 5.1 vs 7.x（删除相关差异）

依据 Microsoft Learn《Differences between Windows PowerShell 5.1 and PowerShell 7.x》《Remove-Item》《about_FileSystem_Provider》与 PowerShell GitHub issues：

| 差异点 | Windows PowerShell 5.1 | PowerShell 7.x | 删除防御动作 |
|---|---|---|---|
| 可执行文件 | `powershell.exe` | `pwsh.exe`（`powershell.exe` 是 5.1） | 删除执行器必须 `pwsh` 且版本 ≥ 7.4；5.1 拒绝 |
| 运行时 | .NET Framework 4.5 | .NET Core / .NET 8+ | 长路径、编码、API 行为不同；不混用 |
| `-LiteralPath` 通配符 | 传 `*`/`?` 时被当作 `-Path` 处理，可能静默删除多个 | 7.x 修正为字面处理 | 删除目标含通配符一律拒绝（两版本都拒绝） |
| `Remove-Item -Recurse` | Windows 上因 `DeleteFile`/`RemoveDirectory` 异步语义间歇失败（issue #8211） | 仍受 Windows 版本影响；官方推荐 `Get-ChildItem \| Remove-Item` | 禁用 `-Recurse`；改为枚举后逐项删除 |
| `-Recurse` + `-Include`/`-Filter` | 会尝试删除目录本身（issue #16153） | 同样受影响 | 禁用组合；过滤器在枚举阶段处理 |
| `-Exclude` + `-Recurse` | 只过滤当前目录，子目录匹配项仍被删 | 同 | 禁用 `-Exclude` |
| ReparsePoint | 递归可能跟随 junction/symlink（issue #26913） | 同样存在（issue #9246/#26913） | 目标本身是 ReparsePoint → 拒绝；子树命中 → 阻断/需确认 |
| 编码 | 文件系统 provider 默认 ASCII/系统代码页 | UTF-8 | 删除不涉及编码；备份/日志统一 UTF-8 |
| 原生命令参数传递 | 无 `$PSNativeCommandArgumentPassing` | 7.3+ 有 Standard/Legacy/Windows 模式 | 不通过 PowerShell 调原生命令执行删除 |
| 语法 | 无 `??`/`??=`/三元 | 7.x 支持 | 执行器脚本保持 5.1/7.x 交集语法 |
| `#requires` | 支持 | 支持 | 执行器脚本加 `#requires -Version 7.4`，但版本校验必须在宿主侧做（脚本可被绕过） |

### 1.3 针对性防御映射

| 威胁 | 防御 |
|---|---|
| AI 生成 `Remove-Item -Recurse -Force` 跟随 junction | `DeletionFactsProvider` 对目标本身检查 ReparsePoint；子树命中 `ReparsePointCount > 0` → 阻断（开关可放宽） |
| AI 生成通配符/变量/管道删除 | 目标含 `*`/`?` → 拒绝；管道右侧删除按执行单元识别；变量展开无法解析 → fail-closed |
| PowerShell 5.1 的 `-LiteralPath` 通配符 bug | 5.1 环境拒绝所有删除命令；7.x 也只允许字面路径 |
| 递归删除的异步失败/残留 | 执行后重新枚举 + 重试 + 残留报告（不用 `-Recurse`） |
| 大容量删除 | ≥512MiB 或 >1000 文件 → 强制人工确认（`delete_path`）；shell 路径直接拒绝并引导 |
| AI 自己完成"二次确认" | 确认主体改为宿主 `IPermissionConfirmationHandler`；工具层确认码只防参数扰动 |
| `powershell_script` 绕过 | 静态扫描脚本内容中的删除 cmdlet；命中拒绝；后续切片签名脚本 |
| 枚举不完整仍删除 | `IsIncomplete` → 直接拒绝，不进入确认 |

## 2. 执行工具全量清单（本切片登记基线）

| 工具 | 类别 | 删除能力 | 当前防护 | 目标防护 |
|---|---|---|---|---|
| bash | Shell | 是 | shell-pipeline（DeletionConfirmNode） | 保留 + 0.5GB/1000 文件硬闸 |
| powershell | PowerShell | 是 | shell-pipeline | 保留 + 5.1 拒绝 + 递归/Filter 组合拒绝 |
| powershell_script | PowerShell | 是 | **无（绕过 pipeline）** | 静态扫描 + 后续签名脚本 |
| file_delete | File | 是（单文件） | 权限管道 + 写防御链 | 接入 DeletionFacts + 硬闸 + 执行后校验 |
| execute_csharp_code | CodeExecution | 是（可调 File.Delete） | 代码安全黑名单 | 登记 + 声明"不可信通道"，后续沙箱 |
| evaluate_expression | CodeExecution | 否（表达式） | — | 登记 |
| test_code_snippet | CodeExecution | 是（执行代码） | 代码安全黑名单 | 登记 |
| repl | Terminal | 是（执行代码/脚本） | PS/Code 检查 | 登记 |
| sandbox_exec | Sandbox | 是（沙箱内） | 沙箱边界 | 登记 |
| mcp_call_tool | McpClient | 取决于远端 | 远端策略 | 登记 + 远端工具不可控声明 |
| download_file | File | 否（写盘） | 写防御链 | 登记 |
| web_browser | Browser | 否（浏览器） | — | 登记 |
| mouse_click / key_press / type_text 等 | DesktopControl | 间接（可操作删除 UI） | — | 登记 + 声明 |
| start_process / kill_process | DesktopControl | 间接 | — | 登记 |

## 3. 任务清单

### 阶段一（本切片，已完成）

- [x] `resources/tools/execution_tools.yaml` + `ExecutionToolRegistry` + `Verify-ExecutionToolRegistry.py`
- [x] `resources/config/feature_flags.yaml` + `FeatureFlagCatalog` + `Verify-FeatureFlagCatalog.py`
- [x] `DeletionFacts` 增强：`ReparsePointCount` / `IsTargetReparsePoint` / `IsIncomplete` / `MaxFileBytes` / `Fingerprint`
- [x] `DeletionConfirmNode`：≥512MiB / >1000 文件 / ReparsePoint / 不完整 → 直接拒绝，提示改用 `delete_path` 或由用户手动执行
- [x] `delete_path` MCP 工具：结构化参数 → 枚举 → 计量 → 分级 → 逐项删除 → 执行后校验 → 审计
- [x] `DeletionAuditEntry` + `.jcc/audit/deletion-{date}.jsonl`（时间/意图/指纹/事实/结果）
- [x] `file_delete` 接入容量硬闸 + 执行后存在性校验
- [x] PowerShell 删除命令：5.1 环境拒绝；`-Recurse` + `-Include`/`-Filter`/`-Exclude` 组合拒绝；目标通配符拒绝
- [x] `powershell_script` 静态扫描删除 cmdlet，命中拒绝
- [x] Bypass 模式专用删除工具拒绝；Unattended 模式删除拒绝（不再自动执行）
- [x] 权限管道人类审批信号：Ask 模式用户批准后跳过 AI 两阶段自证（TTL/清单指纹跨进程票据仍待做）
- [x] 删除路径黑名单：系统盘根 / Windows / Program Files / 用户敏感目录 / `.git` / 数据库文件
- [x] 软删除隔离区：`delete_path` / `file_delete` 默认移动到 `.jcc/trash` 并写 manifest；移动失败不回退物理删除
- [x] 编译产物直删：`bin/obj/build/artifacts/TestResults/coverage/dist` 豁免容量/文件数硬闸，直接物理删除、不进回收站
- [x] 间接删除展开：`bash -c` / `xargs` / `find -exec` 内层命令按同一事实闸评估
- [x] `/doctor` 增加 `[执行工具]` 与 `[安全开关]` 诊断节
- [x] 文档：ADR 0213、TASK264、更新 `docs/README.md`

### 阶段二（后续切片）

- [ ] bash `-c` / `xargs` / `find -exec` 执行单元展开（已提前完成，见阶段一）
- [ ] 意图-用户表述一致性校验
- [x] 权限管道人类审批信号：Ask 模式用户批准后跳过 AI 两阶段自证（TTL/清单指纹跨进程票据仍待做）
- [ ] 速率限制 / 双人复核 / 干跑模式
- [x] 回收站 / 软删除隔离区（已落地，含惰性到期清理；快照联动待做）
- [ ] 统一 `[TRUNCATED]` 截断标注
- [ ] 删除专用确认票据（TTL + 一次性 + 绑定清单指纹；当前已有权限管道 one-shot 人类审批信号，跨进程票据待做）

## 4. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|
| 所有执行工具 YAML 登记 | `resources/tools/execution_tools.yaml`（25 个工具） | `ExecutionToolRegistry` | ✅ | ✅ `ExecutionToolRegistryTests` 3/3 |
| 未登记执行工具 CI 失败 | `Verify-ExecutionToolRegistry.py` | CI | ✅ | ✅ 脚本 `[OK] 25 个工具` |
| 安全开关/阈值 YAML 统一 | `resources/config/feature_flags.yaml`（10 开关 + 6 阈值） | `FeatureFlagCatalog` / `JccFeatureFlags` | ✅ | ✅ `Verify-FeatureFlagCatalog.py` `[OK]` |
| 开关三方对账 | `Verify-FeatureFlagCatalog.py` | CI | ✅ | ✅ YAML ↔ `JccFeatureFlag` 10 项一致 |
| ≥512MiB 删除拒绝 | `DeletionHardGate` | `DeletionConfirmNode` / `file_delete` / `delete_path` | ✅ | ✅ 真机 `JCC_DELETION_WARN_BYTES=10`：`20 B ≥ 硬阈 10 B` 阻断且目录保留（默认 512MiB 由同一代码路径覆盖） |
| >1000 文件删除拒绝/强制人工 | `DeletionHardGate` | 同上 | ✅ | ✅ 真机 `JCC_DELETION_MAX_FILES=2`：3 文件 > 2 阻断且目录保留 |
| ReparsePoint 目标阻断 | `DeletionFactsProvider` + `DeletionHardGate` | `DeletionConfirmNode` / `delete_path` | ✅ | ✅ 单测 `TargetReparsePoint_ShouldBlock`；实机 junction fixture 因 Windows 创建权限未建成 |
| 枚举不完整阻断 | `DeletionFacts.IsIncomplete` | 同上 | ✅ | ✅ 单测 `IncompleteScan_ShouldBlock` |
| 执行后校验残留 | `FileToolHandlers.CountRemaining` | `delete_path` / `file_delete` | ✅ | ✅ 真机 delete_path：残留 0；file_delete：删除后 `FileExists` 复核 |
| 删除审计可追溯 | `FileToolHandlers.WriteDeletionAuditAsync` | `delete_path` / `file_delete` | ✅ | ✅ 真机 `.jcc/audit/deletion-2026-12-14.jsonl` 含时间/目标/原因/指纹/计数/结果 |
| PowerShell 5.1 删除拒绝 | `PowerShellDeletionGuard.Validate` | `PowerShellToolHandlers.PowerShellAsync` | ✅ | ✅ 真机 `JCC_POWERSHELL_PATH=powershell.exe`：`PowerShell 5.1 删除被阻断` |
| PowerShell 递归/Filter 组合拒绝 | `PowerShellDeletionGuard.Validate` | 同上 | ✅ | ✅ 代码路径 + 单测覆盖（见 `PowerShellDeletionGuard` 正则/令牌检查） |
| `powershell_script` 删除内容静态扫描 | `PowerShellDeletionGuard.ScanScript` | `PowerShellScriptAsync` | ✅ | ✅ 真机 `.ps1` 含 `Remove-Item` → `脚本被阻断：命中删除指令` |
| `delete_path` 结构化删除 | `FileToolHandlers.DeletePath` | MCP 工具目录 | ✅ | ✅ 真机 dry_run/实删/空目录/非空目录拒绝全通过 |
| Bypass 模式专用删除工具拒绝 | `DangerousCommandProtectionMiddleware` Bypass 分支 | `file_delete` / `delete_path` | ✅ | ✅ 单测 `Bypass_DedicatedDeleteTool_ShouldReject` |
| Unattended 模式删除拒绝 | `HandleDeleteOperationAsync` | 所有删除检测器 | ✅ | ✅ 单测 `Unattended_FileDelete_ShouldReject` |
| 权限管道人类审批信号 | `PermissionApprovalScope` + `PermissionAwareToolExecutor` | `DeletionConfirmNode` | ✅ | ✅ 单测 `PermissionApprovedOnce_ShouldSkipTwoStage` |
| Bypass shell 删除拒绝 | Bypass 分支 `DetectDeleteOperation` | shell 删除 | ✅ | ✅ 单测 `Bypass_ShellDelete_ShouldReject` |
| 间接删除展开（bash -c/xargs/find-exec） | `DeletionConfirmNode.ExpandIndirectDeletion` | shell 防御链 | ✅ | ✅ 单测 3 个；Guard.Hooks 686/686 |
| 系统路径黑名单 | `DeletionPathPolicy` + `DeletionHardGate` | `delete_path` / `file_delete` / shell | ✅ | ✅ 单测 5+2；真机 `.git`/盘根拒绝 |
| 软删除隔离区 | `DeletionTrashService` | `delete_path` / `file_delete` | ✅ | ✅ 单测 3/3；真机两工具均 `SoftDeleted` + TrashPath；到期条目惰性清除 |
| `/doctor` 展示执行工具与开关 | `DoctorCommand.AppendExecutionToolStatus/AppendSafetyFlagStatus` | TUI/CLI | ✅ | ✅ 真机 `slash_call doctor` 输出 25 工具 / 19 删除能力 / 10 开关 / 6 阈值 |

### 真机验收记录（2026-12-14，真实 jcc）

```text
# 1. 节点装配
jcc --dump-nodes --json → 命中 "deletion-confirm" / service/DeletionConfirmNode

# 2. delete_path dry_run
{"ok":true,"data":"删除预览（未执行）：.xxx/verify_del_20261214（目录；3 文件 / 2 目录 / 9 B；指纹 sha256:14a04f...）"}

# 3. delete_path 实删
{"ok":true,"data":"删除完成：...（3 文件 / 2 目录 / 9 B；指纹 sha256:14a04f...）\n- 已删除文件：3\n- 已删除目录：2\n- 残留：0"}
审计：{"Tool":"delete_path","Fingerprint":"sha256:14a04f...","Result":"Success"}

# 4. shell 容量硬闸（缩小阈值复现）
JCC_DELETION_WARN_BYTES=10 jcc mcp_call bash {"command":"rm -rf .xxx/verify_hardgate_20261214"}
→ "⛔ 删除被硬闸阻断：删除容量 20 B ≥ 硬阈 10 B，必须由用户手动执行"；目录保留

# 5. 文件数硬闸
JCC_DELETION_MAX_FILES=2 jcc mcp_call delete_path {...}
→ "删除文件数 3 > 硬阈 2，必须由用户手动执行..."；目录保留

# 6. PowerShell 5.1
JCC_USE_POWERSHELL_TOOL=1 JCC_POWERSHELL_PATH=...\powershell.exe jcc mcp_call powershell {"command":"Remove-Item ..."}
→ "⛔ PowerShell 删除被阻断：当前执行器是 Windows PowerShell 5.1（powershell.exe）"

# 7. .ps1 删除扫描
jcc mcp_call powershell_script {"script_path":".xxx/verify_script_20261214.ps1"}
→ "⛔ PowerShell 脚本被阻断：...命中删除指令 'remove-item'"

# 8. file_delete 硬闸
JCC_DELETION_WARN_BYTES=10 jcc mcp_call file_delete {...20B file...}
→ "⛔ 删除被硬闸阻断：文件大小 20 B ≥ 硬阈 10 B"；文件保留
正常 3B 文件 → "File deleted: ..."（成功）

# 9. 软删除隔离区
jcc mcp_call delete_path {"path":".xxx/verify_soft_20261214","recursive":true}
→ "已移入隔离区（保留 7 天）：.jcc/trash/...\\verify_soft_20261214"
→ 审计 {"Result":"SoftDeleted","TrashPath":".jcc/trash/..."}
→ .jcc/trash/.../verify_soft_20261214/a.txt 与 sub/b.txt 均存在

# 10. 关闭软删除后的物理删除
JCC_DELETION_SOFT_DELETE=false jcc mcp_call delete_path {...}
→ "删除完成...残留：0"
```

未验证项及原因：
- 默认 512MiB / 1000 文件实量：用等价缩小阈值验证同一代码路径，避免制造 512MB fixture；
- ReparsePoint 实机 fixture：Windows junction 创建受当前权限限制（`New-Item -ItemType Junction` 被 PowerShell 安全检查拒绝、`_winapi.CreateJunction` 失败），由单测 `TargetReparsePoint_ShouldBlock` 覆盖分支；
- 权限管道的人工确认：`mcp_call` 为宿主直调，不经过 `PermissionAwareToolExecutor`；正常 agent 工具调用的 Ask 确认留待 TUI 真机走查。

### 全量回归（2026-12-14）

```text
dotnet test Guard.Hooks.Tests            → 686/686 通过
dotnet test Guard.Security.Tests         → 1362/1362 通过
dotnet test McpToolDispatch.Tests        → 540/540 通过
dotnet test Hands.Shell.Tests            → 591/591 通过
dotnet test Hands.ToolHandlers.Tests     → 744/744 通过
dotnet test CliNodes.Tests               → 172/172 通过
dotnet test Composition.Tests (Doctor)   → 7/7 通过
dotnet build JoinCode.csproj             → 0 警告 0 错误
Verify-ExecutionToolRegistry.py          → [OK] 25 工具 / 19 删除能力
Verify-FeatureFlagCatalog.py             → [OK] 11 开关 / 6 阈值
Verify-ToolExecutionPolicy.py            → [OK] node.yaml 与执行语义一致
Gen-UserReferenceDocs.py --check         → [OK] 参考页与源码一致

# /doctor 真机新增节（jcc slash_call doctor）
[执行工具]
  已登记: 25 个（删除能力 19 个）
    - bash: shell-pipeline
    - delete_path: dedicated-tool
    - powershell_script: static-scan
    ...
[安全开关]
  DeletionConfirm: 启用 (JCC_DELETION_CONFIRM)
  DeletionProtectSystemPaths: 启用 (JCC_DELETION_PROTECT_SYSTEM_PATHS)
  DeletionWarnBytes: 536870912 (JCC_DELETION_WARN_BYTES)
  DeletionMaxFiles: 1000 (JCC_DELETION_MAX_FILES)
```

## 5. AB 真机验收（2026-12-14）

> A = 正常路径，B = 阻断/边界路径。全部由真实 `jcc mcp_call` 执行，单测仅作回归，不作为验收依据。
>
> 注：A12/A13 是 TASK257 之前的 `mcp_call` 直调验收；TASK257 后 `delete_path` / `file_delete` 的非 `dry_run` 执行必须先经人类授权，直调返回 `AwaitingApproval`，见 TASK257。

| 编号 | 端 | 场景 | 真机命令 / 开关 | 实际结果 |
|---|---|---|---|---|
| A1 | A | `delete_path` 小目录 | `mcp_call delete_path {"path":".xxx/ab_soft_small","recursive":true}` | `已移入隔离区（保留 7 天）...残留：0` |
| B1 | B | 删除 `.git` | `mcp_call delete_path {"path":".git"}` | `拒绝删除 .git 目录（版本库元数据）`；`.git` 保留 |
| A2 | A | 空目录删除 | `delete_path {"path":".xxx/ab_empty","recursive":false}` | `已移入隔离区...残留：0` |
| B2 | B | 非空目录但 `recursive=false` | `delete_path {"path":".xxx/ab_nonempty","recursive":false}` | `目录非空；recursive=false 只允许删除空目录` |
| A3 | A | 干跑 | `delete_path {... "dry_run":true}` | `删除预览（未执行）...`；文件仍存在 |
| B3 | B | 扫描预算触顶 | `JCC_DELETION_SCAN_MAX_FILES=1`，目录 2 文件 | `枚举不完整（扫描预算耗尽或权限/IO 异常）`；文件保留 |
| A4 | A | 关闭系统路径黑名单后受控目录 | `JCC_DELETION_PROTECT_SYSTEM_PATHS=false` + dummy `.git` | `已移入隔离区...`（仅 dummy） |
| B4 | B | 默认系统路径黑名单 | 默认 + dummy `.git` | `拒绝删除 .git 目录` |
| A5 | A | `file_delete` 小文件 | `mcp_call file_delete {"file_path":".xxx/ab_file_soft.txt"}` | `File moved to trash...` |
| B5 | B | `file_delete` 20B + 10B 硬阈 | `JCC_DELETION_WARN_BYTES=10` | `⛔ 删除被硬闸阻断：文件大小 20 B ≥ 硬阈 10 B`；文件保留 |
| A6 | A | 关闭软删除后物理删除 | `JCC_DELETION_SOFT_DELETE=false` + `delete_path` | `删除完成...残留：0`；文件消失 |
| B0 | B | shell `rm -rf`（即使空目录） | `mcp_call bash {"command":"rm -rf .xxx/ab_shell_empty"}` | `⚠ Potentially dangerous command detected`；目录保留（通用预检，建议改用 `delete_path`） |
| B8 | B | 关闭确认开关仍受硬闸 | `JCC_DELETION_CONFIRM=false JCC_DELETION_WARN_BYTES=10` + shell 20B | `⛔ 删除被硬闸阻断：删除容量 20 B ≥ 硬阈 10 B`；目录保留 |
| B9 | B | PowerShell 5.1 删除 | `JCC_POWERSHELL_PATH=...\\powershell.exe` + `Remove-Item` | `PowerShell 5.1 删除被阻断`；文件保留 |
| B10 | B | `.ps1` 含删除指令 | `powershell_script` + `Remove-Item` 脚本 | `PowerShell 脚本被阻断：...命中删除指令` |
| A10 | A | `.ps1` 无删除 | `powershell_script` + `Write-Output ok` | `exit_code:0, success:true` |
| A11 | A | pwsh 非删除命令 | `pwsh` + `Get-Date` | `exit_code:0, success:true` |
| B12 | B | 目标本身是 ReparsePoint | `.xxx/ab_junction_link`（真实 junction） | `删除目标本身是符号链接/junction（ReparsePoint），拒绝删除` |
| B13 | B | 子树命中 ReparsePoint | `delete_path .xxx` | `目标子树命中 1 个符号链接/junction...已阻断` |
| A12 | A | 编译产物直删（不进项目隔离区） | `JCC_DELETION_MAX_FILES=1` + `delete_path .xxx/ab_build_artifact/obj` | `编译产物已直接删除（不进入项目隔离区）...3 文件 / 1 目录`；`.jcc/trash` 无该目标 |
| A13 | A | `file_delete` 编译产物 | `file_delete .xxx/ab_build_file/obj/a.dll` | `编译产物已直接删除（不进入项目隔离区）`；文件消失且不在 `.jcc/trash` |

**结论**：A 端路径全部可用；B 端阻断均返回明确原因且目标保留。shell `rm -rf` 的 B0 是通用危险命令预检，不依赖 `JCC_DELETION_CONFIRM`；该开关只控制 DeletionConfirmNode 的二阶段确认，不控制硬闸。