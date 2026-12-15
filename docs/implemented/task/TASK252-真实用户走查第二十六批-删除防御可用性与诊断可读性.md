# TASK252 真实用户走查第二十六批 — 删除防御可用性与诊断可读性

- 起点：`w2 = b29909bf4`（#1025「执行工具 YAML 注册与结构化删除防护」合并后，`w2 == origin/main`）。
- 方式：以真实用户身份用 `jcc -p '<prompt>'` + 本地 MockServer 剧本（`.xxx/ux26/run-mock.ps1`）驱动真实工具调用，扫 #1025 新面：`delete_path`、`delete_path` 的 `dry_run` 预览、`powershell` 内的 `Remove-Item`、`/doctor` 的 `[执行工具]` / `[安全开关]`、删除阈值。共 12 条候选，全部带真机日志。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)、[ADR 0156](../adr/architecture/0156-tool-error-unified-json-no-throw.md)、[ADR 0194](../adr/engineering_ci_test/0194-test-only-key-points-policy.md)。

## 1. 本轮候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `delete_path` + `dry_run: true`（Auto / 非交互） | 最安全的「只看会删什么」被三层拦截（删除防护 → 危险操作 → 敏感工具审批）依次拒绝，用户永远看不到删除清单 | P1 安全路径不可达，修 |
| 2 | `delete_path` 真删除（Auto 模式） | 被拒文案让用户「用 Shell 工具 `Move-Item` 到 `.xxx/`」，而该工具本身就是软删到 `.jcc/trash` | P1 需产品拍板，本轮只给等价指引（见 §5） |
| 3 | `powershell` 内 `Remove-Item -Recurse -Force` | 拒绝文案写「请使用 **Shell 工具** 移动到 .xxx/」，用户就在 shell 工具里，指代错误 | P2 文案自指，修 |
| 4 | `delete_path` 确认文案（Ask） | 「工具 'delete_path' 请求文件删除操作 './probe-del'（delete_path 工具）」括号重复 | P3 冗余，修 |
| 5 | 非交互环境自动拒绝 | 报「**用户拒绝**工具执行: delete_path」——用户没有被问过 | P2 归因错误，修 |
| 6 | 同上 | `warn: McpToolRegistry.PermissionAwareToolExecutor[0] 用户拒绝工具执行` 内部诊断倒到终端 | P2 噪音，修 |
| 7 | 权限拒绝结果 | 状态显示 `[FAIL]`，与上一批「预期结果不算故障」的结论不一致 | P2 语义不一致，修 |
| 8 | `/doctor` `[执行工具]` | 逐条列 19 个工具 + 英文 guard 名（shell-pipeline / dedicated-tool / code-scan…），占 21 行无中文解释 | P2 不可读，修 |
| 9 | `/doctor` `[安全开关]` | 布尔值与阈值混排，阈值裸数字（`DeletionCautionBytes: 1048576` 实际 1 MiB），`DebugLog` 混进安全区 | P2 分区错乱，修 |
| 10 | `/doctor` `[.NET 运行时]` | 「版本: 10.0.9」与「框架: .NET 10.0.9」重复 | P3 重复，修 |
| 11 | `/doctor` 整体 | 本机 100+ 行，关键问题（工作目录未信任、凭据被拒）埋在中间 | P3 结论不前置，未改（见 §5） |
| 12 | `rm -rf` / `Move-Item`（Auto） | `rm` 被硬拒、`Move-Item` 放行 | 设计如此，非 bug |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 删除防护按工具名一刀切，未区分只读预览 | `PermissionCheckContext.IsDeletePathPreview`（唯一判据）；`DangerousCommandProtectionMiddleware`、`DangerousOperationMiddleware` 命中即放行 | `DangerousCommandProtectionMiddlewareTests.DeletePathPreview_ShouldPassThrough_AnyMode`（Auto/Ask/Plan 三例） |
| 敏感工具审批同样按工具名一刀切 | `AutoModeClassifier` 在只读判定之后加预览分支（Safe / AutoApprove），真删除仍走原审批 | `AutoModeClassifierDeletePreviewTests`（预览放行 + 真删除仍需审批两例） |
| 预览结果一句话挤 64 位指纹 | `BuildPlanSummary` 分四行：目标 / 规模 / 指纹 / 下一步；标题独占一行 | 真机 `v6-dryrun-auto` |
| 拒绝后只给「另一条路」，不说那条路其实就是本工具的默认行为 | `DeletionRiskHandlerBase.BuildAdvice`：保留可回滚（`Move-Item` 到 `.xxx/`）+ 真要删除（`--permission-mode ask` 后本人批准） | `Guard.Hooks.Tests` 删除类 27 例通过 |
| 确认文案重复工具名 | 括号内容等于 `"{toolName} 工具"` 时不再拼 | 真机 `delpath-ask` |
| 非交互拒绝被记成「用户拒绝」 | `PermissionConfirmResult.AutomaticDenial` 贯穿 `CliPermissionConfirmationHandler` → `PermissionAwareToolExecutor`，文案改「当前是非交互环境（-p / 管道输入），无法弹出确认，已自动拒绝…」 | 真机 `v3-dryrun-auto`（改前）/ `v6-dryrun-auto`（预览放行后） |
| 权限拒绝仍用 Warning | `LogWarning` → `LogDebug` | 真机拒绝路径 0 条 `warn:` |
| 拒绝显示成故障 | `ToolExecutionStatus.Denied`（`[DENIED]`，黄色）；`CliEventConsumer.OnToolEnd` 按 `isPermissionDenial` 分流状态与颜色 | 类型由枚举值生成器产出，编译期即校验 |
| `/doctor` 执行工具区块逐条罗列 | 改「已登记 N 个工具，其中 M 个具备删除能力」+ 按 `DeletionGuard` 分组一行一类，`DescribeDeletionGuard` 给中文解释，非 verbose 提示 `JCC_DOCTOR_VERBOSE=1` | `Composition.Tests` DoctorCommand 7 例通过 |
| `/doctor` 布尔与阈值混排 | 拆 `[安全开关]` 与 `[删除阈值]`；`FormatThreshold` 把字节换 KiB/MiB/GiB 并附原始字节数，毫秒标 ms、保留期标「天」 | 同上 |
| `/doctor` 运行时版本重复 | `FrameworkDescription` 已含 `RuntimeVersion` 时省略版本行 | 真机 `/doctor`：只剩「框架: .NET 10.0.9」 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `PermissionCheckContext.IsDeletePathPreview` | 删除防护、危险操作、Auto 分类三处 | 是 | 真机 `v6-dryrun-auto`：`[OK] delete_path` + 四行预览，未被拦截 |
| 预览分支（`AutoModeClassifier`） | Auto / Ask / Plan 权限链 | 是 | 同上；改前 `v3-dryrun-auto` 为 `[DENIED]`「需要审批: 敏感工具操作」 |
| 预览结果分块排版 | `delete_path` 返回值 | 是 | 真机 `v6-dryrun-auto`：目标 / 规模 3 文件 2 目录 9 B / 指纹 / 下一步 |
| 软删除通路 | `delete_path` 默认行为 | 已有 | 真机 `delpath-bypass`：`已移入隔离区（保留 7 天）…残留：0` |
| `PermissionConfirmResult.AutomaticDenial` | CLI 确认处理器 → MCP 派发 | 是 | 真机 `delpath1`（旧文案）→ `[DENIED]`「当前是非交互环境…」 |
| 拒绝日志降级 | `PermissionAwareToolExecutor` | 是 | 真机拒绝路径无 `warn:` |
| `ToolExecutionStatus.Denied` | CLI 工具状态行 | 是 | 真机 `[DENIED] delete_path`（黄色） |
| `/doctor` 执行工具 / 安全开关 / 删除阈值 / 运行时 | `DoctorCommand` | 是 | 真机 `/doctor`：「已登记 25 个工具，其中 19 个具备删除能力」+ 分组中文 + `1 MiB（1048576 字节）` |

## 4. 统一验证

- 分域编译：`Guard.csproj`、`Slash.csproj`、`JoinCode.csproj` 均 0 警告 0 错误。
- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Mode Fast` → 239 个项目，0 error 0 warning（`02:15.18`）。
- 定向测试：`Guard.Security.Tests` 预览相关 38 例、`Guard.Hooks.Tests` 删除类 27 例、`McpToolDispatch.Tests` 派发 39 例、`Composition.Tests` Doctor 7 例，全绿。
- 真机走查脚本与剧本：`.xxx/ux26/run-mock.ps1`、`mock-delpath.json`、`mock-ps.json`、`mock-dryrun.json`；日志在 `.xxx/ux26/logs/`（`delpath1`、`ps1`、`dryrun1`、`delpath-ask`、`delpath-bypass`、`v2`~`v6-dryrun-auto`）。

## 5. 残余与拍板项

1. **Auto 模式是否放行 `delete_path` 真删除**：当前 Auto 一律要求审批（敏感工具），非交互即自动拒绝，用户只能用 `Move-Item` 自己拼路径；而该工具本身是软删到 `.jcc/trash`（保留 7 天）+ 审计 + 硬闸。本轮只把拒绝文案改成两条可执行路径，未改边界。
2. **`/doctor` 结论不前置**：本机输出 100+ 行，关键结论仍埋在中间。想做成顶部「结论摘要」，需要先定义哪些项算失败/警告，属于信息架构决策，留待下一批。
3. **敏感工具审批对只读预览的通用例外**：本轮只对 `delete_path.dry_run` 开了口子；若后续出现其它「写入类工具的只读模式」，应复用 `PermissionCheckContext` 的判定口径，而不是各中间件各写一份。