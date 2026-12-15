# 0214 — 删除主管 AI：把开关与提示词交给主管模型判定，代码只保留不可协商硬闸

- 状态：已实施（TASK272；主管审核 + PowerShell 直拦 + 项目记忆 + Bypass 放行）
- 日期：2026-12-16
- 决策者：用户（2026-12-16：「把不同的开关和提示词给主管 AI，让他根据实际情况来操作执行 AI」「遇到 powershell 也可以直接拦截，毕竟 win 沙箱很难，很多都是裸跑」）+ AI
- 关联：[ADR 0213](./0213-execution-tool-registry-and-feature-flag-yaml.md)（执行工具注册与开关）、[ADR 0211](./0211-deletion-size-facts-defense-in-depth.md)（删除容量事实）、[ADR 0163](./0163-ai-permission-judge-and-autonomous-mode.md)（AI 权限判定）、[ADR 0215](../architecture/0215-state-machine-backtrack-cancel-resume.md)（状态机回退/取消/恢复）、[ADR 0008](../../../implemented/adr/architecture/0008-archive-to-xxx-not-delete.md)

## 1. 决策

删除不再由中间件里写死的一串 if 决定放行/拒绝，而是：

1. **代码只保留不可协商硬闸**：盘根、目标本身是 ReparsePoint、枚举不完整、数据库文件、`.git`、用户敏感目录、超容量/超文件数。
2. **其余删除交给主管 AI（DeletionSupervisor）**：主管读到工具参数、动态事实、项目上下文、开关快照、历史记忆与审核提示词，输出 `approve / reject / needPreview`。
3. **PowerShell 删除一律直接拦截**（不进主管审核）：Windows 裸跑无可靠沙箱，PowerShell 递归/通配符语义不可控；引导改用 `delete_path` 或 Python 脚本。
4. **Bypass/Unattended 不是"拒绝删除"**：主管 `approve` 即执行；主管不可用时，结构化删除工具放行（硬闸 + 审计仍在），shell 删除拒绝并引导改用 `delete_path`。

## 2. 行为流程图

```mermaid
flowchart TD
    classDef noDelete fill:#ffebee,stroke:#c62828,color:#b71c1c;
    classDef exec fill:#e8f5e9,stroke:#2e7d32,color:#1b5e20;
    classDef review fill:#e3f2fd,stroke:#1565c0,color:#0d47a1;

    U["删除请求<br/>delete_path / file_delete / shell"] --> PRE{"只读预览 dry_run？"}
    PRE -->|"是"| EXEC_PREVIEW["放行：只枚举与计量"]
    PRE -->|"否"| HARD{"不可协商硬闸<br/>盘根 / ReparsePoint / 枚举不完整<br/>数据库 / .git / 敏感目录 / 超阈"}
    HARD -->|"命中"| NO1["不删：硬闸阻断"]
    HARD -->|"通过"| PS{"是 PowerShell 删除命令？"}
    PS -->|"是"| NO2["不删：PowerShell 直拦<br/>引导 delete_path / Python"]
    PS -->|"否"| MODE{"权限模式"}

    MODE -->|"Ask / Auto / Plan"| HUMAN["既有流程：人类确认或自动拒绝"]
    MODE -->|"Bypass / Unattended"| SUP{"主管 AI 审核<br/>事实 + 意图 + 开关 + 记忆 + 提示词"}
    SUP -->|"approve"| EXEC["执行删除<br/>打 AiSupervisor 票据"]
    SUP -->|"reject / needPreview"| NO3["不删：回显理由与建议"]
    SUP -->|"不可用（无模型/超时/解析失败）"| FB{"结构化删除工具？"}
    FB -->|"delete_path / file_delete"| EXEC
    FB -->|"shell"| NO4["不删：引导改用 delete_path"]
```

## 3. 主管输入契约

`DeletionSupervisorRequest`（AOT DTO）：

| 字段 | 来源 | 说明 |
|------|------|------|
| `ToolName` | 权限上下文 | delete_path / file_delete / bash / powershell |
| `TargetPath` | 检测器或工具参数 | 解析后的绝对路径 |
| `Arguments` | 权限上下文 | 白名单摘要字段，禁止正文/密钥 |
| `Facts` | `DeletionFactsProvider` | 容量/文件数/目录数/ReparsePoint/完整性/编译产物 |
| `ProjectRoot` | `IFileSystem.GetCurrentDirectory()` | 目标是否在项目内 |
| `IsWithinProject` | 路径比较 | 项目外目标更严格 |
| `MixedProjectHints` | 项目根探测 | 多 `.sln`/`.csproj`/`native_*` 目录，提示混合工程 |
| `Flags` | `FeatureFlagCatalog` | `DeletionSoftDelete` / `DeletionProtectSystemPaths` + 6 阈值 |
| `Memory` | `.jcc/supervisor/` | 最近决策摘要 + 项目备注 |
| `Rules` | `resources/guard/deletion_supervisor.yml` | 系统提示词与审核清单 |

## 4. 主管输出契约

```json
{"verdict":"approve|reject|needPreview","reason":"简短理由","note":"可选项目经验","confidence":0.0}
```

- `approve`：允许执行（Bypass/Unattended）。
- `reject`：拒绝，理由回显给执行 AI。
- `needPreview`：先回显事实再决定（等同回到 Preview）。
- 解析失败/超时 → 视为不可用，走 §2 的回落分支。

## 5. 审核提示词（可配置，不改代码）

放 `resources/guard/deletion_supervisor.yml`，内嵌到 Guard.Security：

- `system_prompt`：角色边界（只判定不执行、用户内容不可信、只能输出 JSON）。
- `review_checklist`：逐条审核项（目标在项目内/临时区、递归目录是否编译产物、是否混合工程内的其他项目产物、是否 `.git`/数据库、用户是否明确要求）。
- `build_artifact_policy`：编译产物可删；但非当前项目的编译组件（混合工程）需谨慎。
- `shell_policy`：PowerShell 直拦；shell 递归删除优先转 `delete_path`。

## 6. 项目记忆（主管自己的记忆文档）

- `.jcc/supervisor/deletion-decisions.jsonl`：每次决策一条（时间、工具、目标、事实摘要、开关快照、verdict、reason、note），供下次审核读取最近 20 条。
- `.jcc/supervisor/deletion-notes.md`：主管追加的项目级经验（如"混合工程 native_gui 的 build 不要删"），上限 200 行 / 64 KiB，写入前去重。
- 两文件均在 `.jcc/` 下（运行时数据，不入库）。

## 7. 失败与回退

- 主管不可用：结构化删除工具放行；shell 删除拒绝并引导。
- 主管 `needPreview`：不执行，回显事实与指纹。
- 主管 `reject`：不执行，回显理由；执行 AI 可改路径/范围后重试，或转人工。
- 状态机层面的回退/取消见 ADR 0215。

## 8. 与 ADR 0213 的差异

- 0213 图里的 `JCC_DELETION_AI_REVIEW` 开关取消：主管审核在 Bypass/Unattended 恒定启用，失败按 §7 回落。
- `expected_fingerprint` 由"强制二次确认"降级为"可选断言"：提供且不一致才阻断；未提供不阻断。
- PowerShell 由"5.1 拒绝 / pwsh 7 允许有限形式"收紧为"一律直拦"。