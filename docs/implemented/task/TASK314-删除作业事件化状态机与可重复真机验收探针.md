# TASK314 — 删除作业事件化状态机与可重复真机验收探针

- 状态：done（2026-12-19）
- 上游：TASK312（删除保护零件化与纵深同步）、ADR 0228（删除保护 YAML 规则 / 策略链 / 状态机白名单）、ADR 0215（状态机必须有回退/取消/恢复评审）、ADR 0040（企业级状态机使用 `TransitionKey<TState, TEvent>`，禁止元组 key）、ADR 0171（单次执行票据）、ADR 0227（看门狗零件化/链式边界）
- 目标：把 `DeletionJob` 从“目标状态白名单”升级为按语义操作查询的事件化状态机（可读、可观察轨迹），并把 TASK312 的手工 YAML/策略链/真机验收固化为一条可重复运行的真机探针脚本。

## 1. 设计决定

1. **状态机事件化（ADR 0040 / 0215）**：`DeletionJob` 的边改为 `DeletionJobTransitionKey(State, Operation) -> NextState` 冻结查找表；所有 `MarkXxx` 统一走单一 `Apply(operation, reason)` 入口，非法迁移抛出包含目标状态、操作与当前轨迹的诊断。
2. **状态轨迹可观察**：每次成功迁移追加 `DeletionJobTransition(From, Operation, To, Reason, At)`；暴露 `History` 与 `StateTrail`，并写入待授权诊断（`stateTrail`），让 AI/用户能看到作业走过哪些状态。
3. **保留全部既有语义**：Backtrack（回到 `Preview`）、Cancel、Expire、终态不可迁出，以及 `CanTransitTo` 兼容查询全部保留；现有调用点与消息文案（除新增状态轨迹行）不变。
4. **跨通道票据边界**：结构化删除的审批票据就是 `DeletionJob`（本次事件化统一）；shell 删除的一次性人类授权票据由 `PermissionApprovalScope` 承担，`DeletionConfirmNode` 的硬闸/确认码只做防漂移，不再造第二套持久票据存储，避免出现第二条可绕过的授权来源（ADR 0171）。跨进程持久化票据留作后续独立 ADR。
5. **真机探针脚本**：新增 `non_deliverables_tools/scripts/task314_deletion_guard_probe.py`，自动建立忽略目录夹具（不执行任何真实删除），逐条调用 `jcc.exe mcp_call` 验证 YAML 路径/数据库/敏感目录/临时豁免/编译产物/PowerShell 守卫/策略链/装配/状态机可观察路径，并输出可核对结果；失败以非零退出。

## 2. 任务清单

- [x] `DeletionJob` 新增 `DeletionJobOperation` + `DeletionJobTransitionKey` + 冻结操作迁移表
- [x] `DeletionJob` 新增 `DeletionJobTransition` / `History` / `StateTrail`，所有迁移统一走 `Apply`
- [x] 待授权消息与诊断加入状态轨迹；保持既有错误文案关键字兼容
- [x] `DeletionJobTests` 补事件表/轨迹/重复审批拒绝/终态轨迹断言（3 条新增）
- [x] 新增 `task314_deletion_guard_probe.py` 并覆盖 YAML 全条目 + 策略链 + PowerShell 守卫 + 装配 + 状态机轨迹
- [x] 编译受影响项目 + 相关单测
- [x] 真机运行探针脚本并逐项打勾（60/60）
- [x] 文档回写（TASK314 + ADR 0228 / 0215），提交（不创建 PR）

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `DeletionJob` 事件化迁移表（`DeletionJobOperation` / `DeletionJobTransitionKey`） | `FileToolHandlers.Delete.cs` / `FileToolHandlers.DeletePath.cs` 的 `MarkXxx` 调用 | ✅ | ✅ 编译 0 警告 0 错误；`Hands.ToolHandlers.Tests` 过滤 `Deletion` 25 passed；真机探针状态机 3 项通过 |
| `History` / `StateTrail` 轨迹 | `BuildApprovalRequiredMessage` 诊断与消息（`stateTrail`）、`DeletionJobTests` | ✅ | ✅ 单测 `History_ShouldRecordOperationTrail_ForHappyPath`、`Backtrack_ShouldRecordBackToPreviewOperation`、`DuplicateApprove_ShouldThrowWithTrail_AndKeepHistoryUnchanged`；真机 `delete_path` 未授权输出 `- 状态轨迹：Draft -> Evaluated -> AwaitingApproval` 且 `details[stateTrail]` 一致 |
| `task314_deletion_guard_probe.py` 真机探针 | 本地真机验收（`jcc.exe` + `mcp_call`，无需模型） | ✅ | ✅ 运行 exit=0、60 passed / 0 failed / 0 skipped、约 23.3s（并发 6 路；逐条结果见 §5） |

## 4. 验收记录（2026-12-19）

- 编码：
  - `dotnet build modules\cognition\hands_tool_handlers_tests\Hands.ToolHandlers.Tests.csproj -c Debug --nologo -v minimal` → `已成功生成。0 个警告 0 个错误`（1:52）
  - `dotnet build modules\apps\cli\JoinCode.csproj -c Debug --nologo -v minimal` → `已成功生成。0 个警告 0 个错误`（58.82s，产出 `artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`）
- 单测：
  - `dotnet test modules\cognition\hands_tool_handlers_tests\Hands.ToolHandlers.Tests.csproj -c Debug --no-build --filter "FullyQualifiedName~Deletion"` → `已通过! - 失败: 0，通过: 25，已跳过: 0，总计: 25，持续时间: 183 ms`
- 真机探针：
  - `python non_deliverables_tools\scripts\task314_deletion_guard_probe.py` → `[DONE] passed=60 failed=0 skipped=0`，exit=0，约 23.3s；完整输出保存在 `.xxx/logs/task314-probe.log`（忽略目录）。
- 门禁：
  - `Verify-StyleGate.py` → 总计 0；`Verify-LineEndings.py` → 全部 LF；`Verify-TaskNumbering.py` → 307 份任务文档唯一；`Verify-AdrNumbering.py` → 223 个 ADR；`Verify-HonestyChecklist.py` → OK；`Verify-NullForgivingBudget.py` → 生产代码 0 处，基线一致。

## 5. 真机探针逐项结果（60/60）

- [x] 装配：`--dump-nodes --json` 含 `service/DeletionGateChain` + `serviceCount`；12 个 `IDeletionGatePolicy` 策略零件全部出现（2 项）
- [x] `protected_paths.deny_segments`：根 `.git`、嵌套 `.git` 均被 `delete_path` 阻断（2 项）
- [x] `protected_paths.database_extensions`：`.mdf` / `.ldf` / `.sqlite` / `.sqlite3` / `.db` 全部阻断（5 项）
- [x] `protected_paths.sensitive_user_subdirectories`：`Desktop` / `Documents` / `Downloads` / `Pictures` / `Videos` / `Music` / `AppData` 全部阻断（7 项；仅检测不存在路径，不创建文件）
- [x] `protected_paths.exempt_system_roots_under_temp`：临时目录普通文件可预览、bash 删除进入确认流程而非硬闸/受保护路径阻断、同临时目录下 `.git` 与 `.db` 仍阻断（4 项）
- [x] `build_artifact_segments`：`bin` / `obj` / `build` / `artifacts` / `testresults` / `coverage` / `dist` 均预览为编译产物直删；`JCC_DELETION_WARN_BYTES=1` 下 `bin` 仍先命中 `build-artifact-allow`（8 项）
- [x] 策略链阈值：`hard-size`（`硬阈 1 B`）、`hard-file-count`（`文件数 1 > 硬阈 0`）、`caution-size`（`超过软阈 1 B`）、`non-empty`（`删除目标非空`）、`empty-target-allow`（空目录无硬闸提示）、`incomplete-scan`（`枚举不完整`）（6 项）
- [x] 策略链 reparse：junction 目标阻断、含 junction 子树硬闸提示（2 项）
- [x] 状态机真机轨迹：未授权 `delete_path` 返回 `del-...` + `状态轨迹：Draft -> Evaluated -> AwaitingApproval` 且文件未删；错误 `expected_fingerprint` 返回删除自确认且文件未删；`file_delete dry_run` 预览成功（3 项）
- [x] `powershell.deletion_commands`：`remove-item` / `rm` / `ri` / `del` / `erase` / `rmdir` / `rd` 全部阻断（7 项）
- [x] `powershell.encoded_command_flags`：`-EncodedCommand` / `-enc` 阻断（2 项）
- [x] `powershell.script_deletion_patterns`：4 个危险脚本全部阻断，`safe.ps1` 不误报（5 项）
- [x] `powershell.recursive_flags` / `filter_flags`：`-Recurse` / `-r` / `/s` 与 `-Include` / `-Filter` / `-Exclude` 6 种组合全部命中 #16153 守卫（6 项；使用 `pwsh.exe` + `JCC_POWERSHELL_PATH`）
- [x] `bash` 的 `DeletionConfirmNode` 命中注入策略链：受保护 `.git` 输出硬闸阻断（1 项）

## 6. 后续（不在本任务范围）

- 跨进程持久化删除审批票据状态机（若确需跨调用 TTL/防重放，另行 ADR 并接入真实权限管道，避免在 shell/结构化通道之外再造授权源）。
- `verify-...` 门禁与 CI 不包含本真机探针；需要模型/真机环境时手动运行。
- 未改审批/主管/软删/审计语义，未创建 PR（遵循用户“不要 PR”约束）。