# TASK312 — 删除保护零件化与纵深同步

- 状态：done（2026-12-19）
- 上游：ADR 0228（删除保护 YAML 规则 / 闸门策略链 / 状态机白名单 / 纵深同步）、ADR 0211 / 0213 / 0214 / 0215、ADR 0227（看门狗方法论）
- 目标：把看门狗治理沉淀出的“YAML 零件装配 + 显式顺序策略链 + 状态机白名单 + fail-closed 纵深防御”同步到删除文件保护体系，修复审计发现的双份路径口径/硬编码/PowerShell 扫描边界问题。

## 1. 审计发现（同步前）

- [x] `DeletionHardGate` 为 90 行静态 if 顺序判断，12 条规则不可拆换；路径黑名单与 `DeletionPathPolicy` 重复。
- [x] `DeletionHardGate` 与 `DeletionPathPolicy` 临时目录口径不一致：前者把 `%TEMP%` 下路径按 AppData 敏感目录阻断，后者允许。
- [x] 删除路径/数据库扩展名/敏感目录/编译产物段/PowerShell 删除词表与脚本 token 硬编码在 4 个类，未抽 YAML。
- [x] `DeletionJob` 各 `MarkXxx` 分散 if 判断，无单一迁移白名单表、无法查询允许边。
- [x] `PowerShellDeletionGuard.ScanScript` 用 `Contains(" rm ")` 等字面 token，`(rm x)` / `;ri` 标点边界会漏。
- [x] 删除保护无独立看门狗；确认通用 `ToolTaskWatchdogMonitor` 已覆盖工具执行挂死，不重复造第二循环，补齐删除链自身的 fail-closed 完整性检查与诊断。

## 2. 任务清单

- [x] 新增 `resources/guard/deletion_guard.yml`（路径黑名单、编译产物段、PowerShell 词表与脚本正则）并内嵌到 Guard.Hooks
- [x] 新增 `DeletionGuardRules`（含 `PowerShellDeletionRules`）fail-closed 加载器：version/必填映射/非空表/正则合法性校验
- [x] 新增 `DeletionProtectedPathEvaluator` 统一受保护路径判定，`DeletionPathPolicy` / `DeletionHardGate` 共用
- [x] 新增 `IDeletionGatePolicy` + 12 个显式 `Order` 策略零件 + `DeletionGateChain`（排序、首命中、缺件/异常/无决策 fail-closed）
- [x] `hooks.yaml` 注册 `service/DeletionGateChain` 与 12 个 `service/IDeletionGatePolicy` 策略；`DeletionConfirmNode` / `FileToolHandlersContext` DI 注入策略链与事实提供者
- [x] `DeletionFacts.IsBuildArtifactPath`、`DeletionHardGate`、`DeletionPathPolicy`、`PowerShellDeletionGuard` 全部改读 YAML 规则，删除重复硬编码
- [x] `DeletionJob` 收敛为 `AllowedTransitions` 白名单表 + `CanTransitTo` + 单一 `Transit` 闸门
- [x] 测试：`DeletionGateChainTests`（8 条）、`PowerShellDeletionGuardTests` 新增边界用例（5 条）、`DeletionJobTests` 新增白名单用例（1 条）
- [x] 真机验收：`jcc --dump-nodes --json` 零件检查、`delete_path` 干跑、`.git` 双通道阻断、PowerShell 直拦
- [x] 门禁：ServiceClassification 基线 `--write`、PartCatalog / StyleGate / NullForgivingBudget / LineEndings / 文档编号与诚实清单等

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `deletion_guard.yml` + `DeletionGuardRules` 单一规则源（空表/缺字段抛错） | `DeletionFacts` / `DeletionProtectedPathEvaluator` / `PowerShellDeletionGuard` | ✅ | ✅ 单测 `RulesYaml_ShouldDrivePathsAndPowerShellGuard`、`RulesYaml_MissingOrEmptyTable_ShouldThrowFailClosed`；全仓编译通过 |
| `IDeletionGatePolicy` 12 策略 + `DeletionGateChain`（Order 10~120、首命中短路） | `DeletionHardGate.Evaluate` / `FileToolHandlersContext.DeletionGateChain` / `DeletionConfirmNode` | ✅ | ✅ 单测 `DefaultChain_ShouldExposeOrderedCompletePolicies`、`CustomPolicy_ShouldJoinChainAndShortCircuitByOrder`；真机 `bash` 输出新策略原因“目标命中受保护路径：拒绝删除 .git 目录” |
| 缺必需策略 / 策略异常 / 链无决策 fail-closed | `DeletionGateChain.Evaluate` | ✅ | ✅ 单测 `MissingRequiredPolicy_ShouldFailClosedBlock`、`PolicyException_ShouldFailClosedBlock` |
| YAML 零件装配与 DI 注入（12 策略 + 1 链） | `resources/composition/services/hooks.yaml` / `ServicePartPolicy` / `FileToolHandlersContext.FromServiceProvider` | ✅ | ✅ 真机 `--dump-nodes --json` 出现 `service/DeletionGateChain` 与 12 个 `service/IDeletionGatePolicy`（`serviceCount=936`，typed=1087）；真机 `delete_path` 干跑硬闸提示正常（证明 DI 链完整非空） |
| 统一受保护路径口径（临时目录豁免、`.git`/数据库/盘根仍阻断） | `DeletionHardGate.ProtectedPathPolicy` / `DeletionPathPolicy` / `DeletionProtectedPathEvaluator` | ✅ | ✅ 单测 `UnifiedPathRules_TempAllowedButGitAndDatabaseUnderTempStillBlocked`；真机 `delete_path {"path":".git/config"}` 返回“拒绝删除 .git 目录（版本库元数据）” |
| `DeletionJob` 单一白名单状态机 | `FileToolHandlers.Delete` / `FileToolHandlers.DeletePath` | ✅ | ✅ 既有 `DeletionJobTests` 12 条 + 新增 `TransitionWhitelist_ShouldGateAllEdges` 通过 |
| PowerShell 删除词表 YAML 化 + 边界正则 | `PowerShellDeletionGuard.Validate / ScanScript / FindScriptPath` | ✅ | ✅ `PowerShellDeletionGuardTests` 17 条通过（含 `(rm x)` / `;ri` / `rd /s` / `.NET File.Delete` 命中与 `Format-Table` 不误报）；真机 `powershell` 删除命令被直拦（需 `JCC_USE_POWERSHELL_TOOL=1` 才进入守卫） |
| 看门狗职责同步 | 通用 `ToolTaskWatchdogMonitor`（ADR 0227） | ✅ | ✅ 审计确认全部工具后台准入路径由通用看门狗覆盖；ADR 0228 D6 明确不新增第二循环，删除链自身以缺件/异常 fail-closed + `[DELETION-GUARD]` 诊断保底 |

## 4. 验收记录（2026-12-19）

- 编码相关：
  - `dotnet build modules\guard\guard_hooks\Guard.Hooks.csproj -c Debug` → 成功，0 警告 0 错误
  - `dotnet build modules\cognition\hands_shell\Hands.Shell.csproj -c Debug` → 成功，0 警告 0 错误
  - `dotnet build modules\apps\cli\JoinCode.csproj -c Debug` → 成功（`jcc.dll`），0 警告 0 错误
  - `pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1 -Full` → `通过：239 个项目，用时 02:38.98`（0 错误 0 警告）
- 单测：
  - `Guard.Hooks.Tests` 过滤 `Deletion` → `39 passed, 0 failed`（原 31 + 新增 8）
  - `Hands.ToolHandlers.Tests` 过滤 `DeletionJob` → `12 passed, 0 failed`；过滤 `Deletion|DeletePath|FileDelete` → `30 passed, 0 failed`
  - `Hands.Shell.Tests` 过滤 `PowerShellDeletionGuard` → `17 passed, 0 failed`
- 真机：
  - `jcc.exe --dump-nodes --json`：`serviceCount=936`，`service/DeletionGateChain` 1 条 + `service/IDeletionGatePolicy` 12 条（`DeletionReparsePointTargetPolicy` / `Subtree` / `ProtectedPath` / `IncompleteScan` / `UnverifiableScan` / `BuildArtifactAllow` / `HardSize` / `HardFileCount` / `CautionSize` / `NonEmpty` / `TruncationOrAncestor` / `EmptyTargetAllow`）
  - `jcc.exe mcp_call delete_path '{"path":".xxx/deletion-accept/sample.txt","dry_run":true}'` → 返回删除预览（1 文件 / 17 B）+ 硬闸提示“删除目标非空，需二次确认”
  - `jcc.exe mcp_call delete_path '{"path":".git/config","dry_run":true}'` → `ok:false`，“拒绝删除 .git 目录（版本库元数据）”
  - `jcc.exe mcp_call bash '{"command":"Remove-Item -Recurse -Force .git/config",...}'` → `PR002`，“⛔ 删除被硬闸阻断：目标命中受保护路径：拒绝删除 .git 目录（版本库元数据）”（证明 `DeletionConfirmNode` 已走注入的 YAML 策略链）
  - `JCC_USE_POWERSHELL_TOOL=1 jcc.exe mcp_call powershell '{"command":"Remove-Item -LiteralPath .xxx/deletion-accept/not-exist.txt -Force",...}'` → `execution_failed`，“⛔ PowerShell 删除被阻断：当前执行器是 Windows PowerShell 5.1（powershell.exe）”
- 门禁：
  - `Verify-ServiceClassification.py --write` → typed=1087 entries=1087 serviceCount=936 baseline=1087（已写入基线）
  - `Verify-PartCatalog.py` → 零件目录一致 nodes=260 services=936 consumers=120
  - `Verify-StyleGate.py` → 总计 0；`Verify-ExplicitOrder.py` → 显式顺序表与真机装配一致；`Verify-NullForgivingBudget.py` → 生产代码 0 处、测试基线一致；`Verify-LineEndings.py` → 索引中文本文件全部 LF；`Verify-HonestyChecklist.py` → OK；`Verify-NoWarnCentralized.py` → OK
  - `Verify-FeatureFlagCatalog.py` → 18 开关 / 6 阈值 / 1139 参数 / 97 TUI 参数；`Verify-BuildCoverage.py` → 274 工程 / 23 slnx 覆盖 268 / 白名单 6；`Verify-AdrNumbering.py` → 223 个 ADR；`Verify-TaskNumbering.py` → 305 份任务文档
  - `Gen-UserReferenceDocs.py --check` → 97 命令 / 35 CLI 参数 / 156 环境变量一致；`Sync-OrgReferenceDocs.py --check` → params.md / errors.md / gates.md / modules.md 最新；`ArchitectureGate.ps1 -Mode Validate` → PASS

## 5. 未验证/后续说明

- `DeletionCoordinator` 仍未从 `FileToolHandlers` 拆出（TASK257 阶段二遗留）；本轮通过策略链/规则/路径判定收敛完成“同一套安全策略单一真相源”，后续如需统一审批编排可继续在策略链之上抽协调器。
- 删除主管 AI 审核真机仍依赖模型 Key（TASK272 记录的 401 环境限制未在本轮重测）；本轮未改 supervisor 协议与提示词。
- `DeletionTrashService.PurgeExpired` 是 `.jcc/trash` 内部过期清理，不属于用户删除入口；本轮未纳入用户删除策略链，仍按原 7 天保留策略运行。