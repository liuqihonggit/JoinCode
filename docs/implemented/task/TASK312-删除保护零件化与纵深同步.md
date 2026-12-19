# TASK312 — 删除保护零件化与纵深同步

- 状态：done（2026-12-19；逐项 YAML 真机验收补测见 §5）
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
  - 逐条 YAML / 策略链 / 状态机真机补测记录见 §5
- 门禁：
  - `Verify-ServiceClassification.py --write` → typed=1087 entries=1087 serviceCount=936 baseline=1087（已写入基线）
  - `Verify-PartCatalog.py` → 零件目录一致 nodes=260 services=936 consumers=120
  - `Verify-StyleGate.py` → 总计 0；`Verify-ExplicitOrder.py` → 显式顺序表与真机装配一致；`Verify-NullForgivingBudget.py` → 生产代码 0 处、测试基线一致；`Verify-LineEndings.py` → 索引中文本文件全部 LF；`Verify-HonestyChecklist.py` → OK；`Verify-NoWarnCentralized.py` → OK
  - `Verify-FeatureFlagCatalog.py` → 18 开关 / 6 阈值 / 1139 参数 / 97 TUI 参数；`Verify-BuildCoverage.py` → 274 工程 / 23 slnx 覆盖 268 / 白名单 6；`Verify-AdrNumbering.py` → 223 个 ADR；`Verify-TaskNumbering.py` → 305 份任务文档
  - `Gen-UserReferenceDocs.py --check` → 97 命令 / 35 CLI 参数 / 156 环境变量一致；`Sync-OrgReferenceDocs.py --check` → params.md / errors.md / gates.md / modules.md 最新；`ArchitectureGate.ps1 -Mode Validate` → PASS

## 5. 逐项 YAML 真机验收（2026-12-19 补测）

> 真机二进制：重新构建 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`（`dotnet build modules\apps\cli\JoinCode.csproj -c Debug` → 0 警告 0 错误）。夹具全部位于忽略目录 `.xxx/deletion-accept/` 与 `%TEMP%\jcc-deletion-accept/`；未执行任何不可逆删除。

### 5.1 `resources/guard/deletion_guard.yml` 逐条

- [x] `version: 1` 与内嵌加载：重建后的 jcc 删除入口全部按规则工作，证明 `JoinCode.Guard.deletion_guard.yml` 已嵌入并由 `DeletionGuardRules.Default` 加载；缺表/空表/非法正则 fail-closed 单测保留（`Guard.Hooks.Tests` 过滤 `Deletion` 39 passed）。
- [x] `protected_paths.deny_segments`: `.git`
  - `jcc mcp_call delete_path {"path":".git/config","dry_run":true}` → exit 1，`拒绝删除 .git 目录（版本库元数据）。`
  - 嵌套夹具 `.xxx/deletion-accept/nested/.git/config` → 同样阻断。
  - `jcc mcp_call bash` 执行 `Remove-Item -Recurse -Force .xxx/deletion-accept/nested/.git/config` → exit 1，`⛔ 删除被硬闸阻断：目标命中受保护路径：拒绝删除 .git 目录（版本库元数据）。`（证明 `DeletionConfirmNode` 走注入的 `DeletionGateChain`）
- [x] `protected_paths.database_extensions`: `.mdf` / `.ldf` / `.sqlite` / `.sqlite3` / `.db`
  - 每个扩展名夹具 `delete_path dry_run=true` → exit 1，`拒绝删除数据库文件（<ext>）。`（5/5）
  - `.sqlite` 经 `bash Remove-Item ...` → `⛔ 删除被硬闸阻断：目标命中受保护路径：拒绝删除数据库文件（.sqlite）。`
- [x] `protected_paths.sensitive_user_subdirectories`: `Desktop` / `Documents` / `Downloads` / `Pictures` / `Videos` / `Music` / `AppData`
  - 每个目录下安全测试路径 `delete_path dry_run=true` → exit 1，`拒绝删除受保护系统目录 'C:\Users\54076\<dir>' 下的路径。`（7/7）
- [x] `protected_paths.exempt_system_roots_under_temp: true`
  - `%TEMP%\jcc-deletion-accept\sample.txt` `delete_path dry_run=true` → exit 0，正常删除预览（未被 AppData 敏感目录误拦）
  - `bash Remove-Item ... %TEMP%\...\sample.txt` → 未命中受保护路径、进入删除确认流程（非硬闸阻断）
  - 同临时目录下 `.git\config` → `拒绝删除 .git 目录`；`sample.db` → `拒绝删除数据库文件（.db）。`（临时豁免不绕过 `.git`/数据库）
- [x] `build_artifact_segments`: `bin` / `obj` / `build` / `artifacts` / `testresults` / `coverage` / `dist`
  - 每个同名伪目录夹具 `delete_path recursive=true dry_run=true` → exit 0，预览“编译产物将直接物理删除（不进入项目隔离区）”且无硬闸提示（7/7）
  - 追加 `JCC_DELETION_WARN_BYTES=1` 时 `bin` 仍直接放行预览 → `DeletionBuildArtifactAllowPolicy`（Order 60）先于 `DeletionHardSizePolicy`（Order 70）
- [x] `powershell.deletion_commands`: `remove-item` / `rm` / `ri` / `del` / `erase` / `rmdir` / `rd`
  - `JCC_USE_POWERSHELL_TOOL=1` 下经 `jcc mcp_call powershell` 逐条执行 `<cmd> -LiteralPath ...` → 全部 exit 1，`⛔ PowerShell 删除被阻断：当前执行器是 Windows PowerShell 5.1（powershell.exe）`（7/7）
- [x] `powershell.encoded_command_flags`: `-encodedcommand` / `-enc`
  - `powershell -EncodedCommand ...` 与 `powershell -enc ...` → exit 1，`⛔ PowerShell -EncodedCommand 被阻断`（2/2）
- [x] `powershell.file_script_flags`: `-file`
  - `powershell -NoProfile -File <script.ps1>` 经 `FindScriptPath` 命中并读取脚本扫描；4 个危险脚本全部被阻断；`safe.ps1`（含 `Format-Table`）未触发删除守卫（进入既有权限确认，非删除守卫误报）
- [x] `powershell.recursive_flags`: `-recurse` / `-r` / `/s`
  - 设置 `JCC_POWERSHELL_PATH=...\WindowsApps\pwsh.exe`（识别为 PowerShell Core 7.7.1）后逐条与 `-Include` 组合 → 全部 exit 1，命中 `-Recurse 与 -Include/-Filter/-Exclude 组合会误删目录本身（PowerShell #16153）`（3/3）
- [x] `powershell.filter_flags`: `-include` / `-filter` / `-exclude`
  - 同上逐条与 `-Recurse` 组合 → 3/3 命中 #16153 文案
- [x] `powershell.script_deletion_patterns`: 3 条正则
  - 第 1 条：`del-cmd.ps1`（`(rm ...)`）与 `del-semicolon.ps1`（`;ri ...`）均 exit 1，消息回显命中的模式原文
  - 第 2 条：`del-dir-api.ps1`（`[System.IO.Directory]::Delete(...)`）exit 1
  - 第 3 条：`del-file-api.ps1`（`[System.IO.File]::Delete(...)`）exit 1
  - 对照 `safe.ps1`（含 `Format-Table`）未被删除守卫误报

### 5.2 装配、策略链与状态机真机补测

- [x] `resources/composition/services/hooks.yaml` 13 个新零件：`jcc --dump-nodes --json` → `serviceCount=936`，`service/DeletionGateChain` ×1、`service/IDeletionGatePolicy` ×12。
- [x] 策略链真实路径抽样：
  - [x] `protected-path`：`delete_path` 与 `bash` 双通道均命中（见 §5.1）
  - [x] `build-artifact-allow`：7 个编译产物段预览放行，且 `DeletionWarnBytes=1` 下仍放行
  - [x] `hard-size`：`JCC_DELETION_WARN_BYTES=1` → dry_run 提示“≥ 硬阈 1 B”
  - [x] `hard-file-count`：`JCC_DELETION_MAX_FILES=0` → dry_run 提示“文件数 1 > 硬阈 0”
  - [x] `caution-size`：`JCC_DELETION_CAUTION_BYTES=1` → dry_run 提示“超过软阈 1 B”
  - [x] `non-empty`：默认 `sample.txt` dry_run → “删除目标非空，需二次确认”
  - [x] `empty-target-allow`：空目录 dry_run → 无硬闸提示、预览成功
  - [x] `incomplete-scan`：`JCC_DELETION_SCAN_MAX_FILES=1` + 2 文件目录 → dry_run 提示“枚举不完整（扫描预算耗尽/权限/IO 异常/路径过长）”
  - [x] `reparse-point-target`：junction 目标 `delete_path dry_run` → exit 1，“删除目标本身是符号链接/junction（ReparsePoint），拒绝删除”
  - [x] `reparse-point-subtree`：含 junction 的目录 `delete_path recursive=true dry_run` → 硬闸提示“目标子树命中 1 个符号链接/junction...”
- [x] `DeletionJob` 状态迁移真机可观察路径：
  - `delete_path dry_run` → exit 0 预览成功（Create→Evaluated→Preview 链路正常）
  - `delete_path` 不带授权执行 → `⛔ 删除需要人类授权（当前未获批准）` + 作业号 `del-...`，文件未删除（审批闸门生效）
  - `file_delete dry_run` → exit 0 预览成功
  - `delete_path` 携带错误 `expected_fingerprint` → 返回“删除自确认 / 指纹与当前事实不一致”，文件未删除（AwaitingSelfConfirm→BackToPreview 生效）
- [x] 真机补测结论：`deletion_guard.yml` 全部条目均被重建后的 jcc 实际消费，未发现“YAML 存在但 jcc 不用”的失效项；未改代码。

## 6. 未验证/后续说明

- `unverifiable-scan` 与 `truncation-or-ancestor` 策略本轮真机未构造 ACL 拒绝/截断场景，仍由 `DeletionGateChainTests` 与 `DeletionJobTests` 单测覆盖；`Approved→Executing→Verified` 实际执行需人类 Ask 授权，本轮不绕过审批，沿用 `DeletionJobTests` 12 条单测覆盖。
- `DeletionCoordinator` 仍未从 `FileToolHandlers` 拆出（TASK257 阶段二遗留）；本轮通过策略链/规则/路径判定收敛完成“同一套安全策略单一真相源”，后续如需统一审批编排可继续在策略链之上抽协调器。
- 删除主管 AI 审核真机仍依赖模型 Key（TASK272 记录的 401 环境限制未在本轮重测）；本轮未改 supervisor 协议与提示词。
- `DeletionTrashService.PurgeExpired` 是 `.jcc/trash` 内部过期清理，不属于用户删除入口；本轮未纳入用户删除策略链，仍按原 7 天保留策略运行。