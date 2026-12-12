# TASK220 真实用户走查第十六批 — 权限确认对话框真机链路

- 走查面：交接文档列出的 **P0 同类形态**——权限确认对话框真机走查（渲染 → 按键允许/拒绝 → 主循环不锁死）。
- 起点基线：`w1` 本地两笔提交（`572748638` TASK219 + `320c13467` 交接文档），`origin/main = 4bafa1087`。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真机、无复现不修、一次一个根因、P0→P3 排序、不删文件、不自动 pull。
- 相关决策：[ADR 0142](../adr/interaction/0142-permission-confirm-async-unified-cli-tui-gui.md) 确认接口异步化、[ADR 0200](../adr/security_concurrency/0200-taskcompletion-source-async-continuations.md) TCS 续体异步化。

## 1. 为什么需要诊断触发入口

| 约束 | 事实 |
|------|------|
| 真实工具调用 | 由 LLM 回合发起，本机上游 key 401，无法稳定触发；且消耗额度 |
| `--selftest` | 只覆盖权限**模式**回执（plan/ask 等），不触及 `TuiPermissionBridge.Confirm` → 对话框渲染 → 按键闭环 |
| 单测 | `TuiPermissionConfirmationTests` / `CommandDialogTests` 覆盖桥与 TCS，但不覆盖真实终端逐帧与主循环恢复 |
| 目标链路 | `TuiPermissionBridge.Confirm` → `ReplShell.BeginPermissionRequest` → `PermissionRequestItem` 渲染 → 模态按键 → `PermissionCoordinator.Complete` → 桥返回 → 主循环继续 |

结论：补一个**仅诊断用**的环境变量开关，在真实宿主、真实桥、真实渲染上连续触发三次确认（Allow / AlwaysAllow / Deny），用逐帧证据验收上述链路，全程不调 LLM。

## 2. 任务清单

1. [x] 新增诊断开关 `JCC_TUI_PERMISSION_PROBE=1`（默认关闭，不影响任何正常路径）。
2. [x] 探针在引擎绑定完成后从后台线程调用真实 `TuiPermissionBridge.Confirm`，三次结果经 `SystemNotice` 回显。
3. [x] 编译通过（0 错），单测不回归。
4. [x] ConPTY 逐帧走查：三次对话框渲染、数字键选档、Esc 取消、主循环仍可提交命令。
5. [x] 无复现不修 → 真机复现缺陷 → 定位根因 → 修复 → 复验。
6. [x] 回填验收表 + Auto Decision，提交。

## 3. 真机复现与根因（先证据后修复）

首轮走查 `.xxx/ux-tui/run54-permission/01-dialog.txt`：三行 `[probe] … → Deny` 在对话框出现前就全部上屏，对话框一帧都没渲染。

调用链定位（不猜入口）：

1. `TuiPermissionBridge.Confirm` 已 `Bind(shell)`，排除「未绑定降级 Deny」；
2. `PermissionCoordinator.Begin` 正常建立 TCS，排除「Wait 返回 CompletedDeny 占位」；
3. 命中 `ReplShell.cs:894-898`——主循环**每次** `DrainEngine` 都执行：
   `if (!_driver.IsBusy && _hostState.Permission.IsPending) CompletePermission(Deny)`。

根因：把「当前不忙」等同于「回合已结束」。真实工具调用在回合内发起（`IsBusy=true`）所以一直没暴露；任何**回合外**权限请求（诊断探针、未来后台收件箱确认）会在下一帧被静默 Deny，用户看不到对话框、等待方只收到拒绝。

修法（一次一个根因）：`PermissionCoordinator` 记录 `StartedDuringTurn`（发起时是否在回合中，由 `CommandFlowController.BeginPermissionRequest` 传 `host.IsBusy`）；主循环清理条件加 `&& StartedDuringTurn`。回合内请求保持原语义，回合外请求留给用户按键。

## 4. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|----------|--------|--------|----------------|
| `JCC_TUI_PERMISSION_PROBE` 诊断开关（默认关） | `Program.RunInteractiveAsync` 绑定桥后启动探针 | `JccEnvVar.TuiPermissionProbe` + `TuiPermissionProbe.Enabled` | `.xxx/ux-tui/run55-permission/`：设置 `=1` 三次对话框全出；未设置的既有走查（run53）无任何探针输出 |
| `TuiPermissionProbe` 三次 Confirm（Allow/AlwaysAllow/Deny）+ 结果回显 | 真实 `TuiPermissionBridge` → `PermissionCoordinator` → `PermissionRequestItem` | `TuiPermissionProbe.cs`（warmup 2.5s，后台线程） | run55：`Read file` / `Tool use` / `Write file` 三帧；结果 `[probe] Read → Allow`、`Bash → AlwaysAllow`、`Write → Deny` |
| 回合外请求不被主循环误 Deny | `StartedDuringTurn` + `ReplShell.DrainEngine` 清理条件 | `PermissionCoordinator` / `CommandFlowController` / `ReplShell` | run54（修复前）三帧瞬间 Deny 可复现；run55（修复后）对话框停留等按键，逐帧对比成立 |
| 主循环不锁死 | 按键解除 TCS 后提交 `/status` | 既有链路，无改动 | run55 `05-alive.txt`：`/status` 概览完整上屏（供应商 hub、MCP 工具 385 个、错误提示折行正常）；收尾 `/exit` 生效，进程正常退出 |
| 编译 + 单测 | `dotnet build build/sln/JoinCode.slnx`、`PermissionDialogTests` + 全量回归 | 修复 + 新增 1 项回归测试 | 编译 0 警告 0 错误；`PermissionDialogTests` 24/24 通过（含新增 `Shell_OutsideTurn_PermissionStaysPendingUntilKey`，并修正旧测试的回合内前提）；全量 `NativeTui.Tests` 3460/3460、`NativeTui.Host.Tests` 193/193 通过 |

证据目录：`.xxx/ux-tui/run54-permission/`（修复前反例）、`.xxx/ux-tui/run55-permission/`（修复后正例）；日志 `.xxx/logs/build-task220b.log`、`.xxx/logs/test-task220-permission.log`、`.xxx/logs/tui-run55.log`。

## 5. 未验证与残余

- **P3 观察项：路径重复显示**。run55 `01-dialog.txt` 中描述行与独立路径行都含 `C:\jcc-probe\sample.txt`。`ToolPermissionForms.DeriveFile` 的路径是从 `description` 正则提取的，真实引擎提示也可能重复。但本次探针描述是自造文案，按「无复现不修」不改渲染层；拿到真实工具确认提示的逐帧证据后再定。
- 真实工具调用触发的确认（消耗额度）：未用；本批只替换「谁发起 Confirm」一环，渲染/按键/TCS/主循环恢复均为生产代码。
- GUI（NativeGui.Host）确认对话框：未走查。
- `/model` 未登录策略、Hub agents 计数残留：沿用交接文档结论，本批未动。

<!-- 🤖 Auto Decision:
决策: 回合外权限请求记录 StartedDuringTurn，只有回合内发起的挂起请求才在「当前不忙」时自动 Deny；并加默认关闭的诊断开关 JCC_TUI_PERMISSION_PROBE 做真机验收。
原因: 真机 run54 复现了「三次 Confirm 瞬间 Deny、对话框一帧不出」；根因是主循环把「当前不忙」误当「回合已结束」。真实工具调用在回合内所以长期掩盖，后台收件箱类请求同样会中招。
替代方案: ①让探针伪造回合忙状态（否决：污染真实状态、掩盖产品缺陷）；②每帧无条件移除挂起对话框（现状，否决：用户看不到对话框且等待方收到错误拒绝）；③探针直接调 PermissionCoordinator 绕过桥（否决：丢掉要验收的链路）。
验证: run54 反例 → run55 五帧正例（三档渲染/按键/结果回显/`/status` 恢复）；PermissionDialogTests 24 绿；JoinCode.slnx 编译 0 错 0 警告。
-->
