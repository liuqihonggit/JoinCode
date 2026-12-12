# TASK221 真实用户走查第十七批 — 权限对话框路径重复

- 走查面：TASK220 留下的 **P3 观察项**——文件类权限确认框中同一路径出现两次。
- 起点基线：`w1 = origin/main = c4d8693a5`（#1007 已合入），工作区干净。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真机、无复现不修、一次一个根因、P0→P3 排序、不删文件、不自动 pull。
- 相关记录：[TASK220](TASK220-真实用户走查第十六批-权限确认对话框真机链路.md)（首轮观察项）。

## 1. 为什么这次能修

TASK220 里路径重复被判为「探针自造文案，无复现不修」。本批追踪到真实生产链路后，前提被推翻：

1. `PathPermissionChecker.CheckReadPermission` 在 ask 规则下生成 `读取路径 {path} 需要用户确认。`；
2. `PermissionCheckMiddleware` → `ToolExecutionContext.RequireConfirmation` → `PermissionAwareToolExecutor` → `TuiPermissionBridge.Confirm` 把该句原样传给对话框；
3. `PermissionRequestItem` 先画完整 description，再由 `ToolPermissionForms.DeriveFile.ExtractPath(description)` 抽出同一路径单独画一行。

即：**只要 description 含路径（文件类提示必然如此），独立路径行就是冗余**。这不是探针文案问题，是生产渲染问题。

## 2. 任务清单

1. [x] 把诊断探针的 Read 案例文案改为生产真实句式 `读取路径 {path} 需要用户确认。`，拿到修复前真机帧。
2. [x] 修复：描述已含路径时不再重复画独立路径行；patch 摘要行保留。
3. [x] 编译 0 错 0 警告；权限对话框测试组与 TUI 全量不回归。
4. [x] 修复后真机逐帧复验：路径只出现一次，三档按键与主循环恢复仍正常。
5. [x] 回填四列验收表 + Auto Decision，提交。

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|----------|--------|--------|----------------|
| 探针使用真实 ask 提示句式 | `TuiPermissionProbe.Cases` → 真实 `TuiPermissionBridge` | Read 案例改为 `读取路径 C:\jcc-probe\sample.txt 需要用户确认。` | `.xxx/ux-tui/run56-pathdup/01-before.txt`：第 8、9 行同一路径连续出现两次，复现成立 |
| 描述含路径时抑制独立路径行（patch 摘要保留） | `PermissionRequestItem.NeedsSeparatePathRow` 同时驱动 `Render` 与 `MeasureHeight` | `FormRows` / `RenderFormRegion` 共用同一判定；patch 摘要上移一行且保留 | `.xxx/ux-tui/run57-pathdup/01-after.txt` 第 8 行只有一次路径；`02/03` 帧 patch 与原因区布局正常 |
| 修复前/后逐帧对比 | `.xxx/ux-tui/run56-pathdup/` / `run57-pathdup/` | run56 反例、run57 正例 | run57 五帧：三档按键 `1`/`2`/`Esc` → Allow / AlwaysAllow / Deny，`/status` 正常上屏，收尾 `/exit` 后进程正常退出（`存活=False` 是优雅退出，非锁死） |
| 编译 + 测试 | `dotnet build build/sln/JoinCode.slnx` + 显式构建 `NativeTui.Tests.csproj` + 全量 | 新增 1 项回归断言；更新 3 项 File 形态布局断言 | 主工程 0 错 0 警告；测试工程显式编译 0 错 0 警告；权限组 98/98；TUI 全量 3462/3462（首次全量出现 1 项解释缓存时序抖动，单跑与复跑均过）；Host 193/193；行尾/裸 TCS/参考页门禁均绿 |

证据目录：`.xxx/ux-tui/run56-pathdup/`（修复前）、`run57-pathdup/`（修复后）；日志 `.xxx/logs/build-task221*.log`、`.xxx/logs/test-task221-*.log`。

**额外发现（记入避坑）**：`build/sln/JoinCode.slnx` 不包含 `native_tui` 测试工程（PR CI 也不构建 UI 域）。只跑主解决方案构建后执行 `dotnet test --no-build` 会使用旧 DLL，产生“假绿”；必须显式 `dotnet build native_tui/tests/NativeTui.Tests/NativeTui.Tests.csproj`。

## 4. 未验证与残余

- 真实工具调用触发的确认与 GUI 确认对话框仍未走查（沿用 TASK220 结论）。
- `PermissionExplanationFlowTests.HideThenShowAgain_ReusesCacheWithoutNewRequest` 在全量并行时出现过一次 `Ready→Unavailable` 抖动，单跑与复跑全量均通过；与本次改动无调用关系，按“无复现不修”不纳入本批。

<!-- 🤖 Auto Decision:
决策: 文件类权限对话框在描述已含路径时省略独立路径行，patch 摘要保留；判定函数 NeedsSeparatePathRow 同时驱动渲染与高度计算。
原因: run56 用 PathPermissionChecker 的真实 ask 句式复现路径连续两次；DeriveFile 的路径就是从 description 抽取，生产文案必然命中，TASK220 的「自造文案」前提不成立。
替代方案: ①从描述行删掉路径、保留独立路径行（否决：要改中文文案的正则裁剪，风险高于收益）；②两行都留（否决：已复现的视觉冗余）；③只改探针文案掩盖问题（否决：违反无复现不修）。
验证: run56 反例 → run57 五帧正例；显式编译测试工程后权限组 98 绿、TUI 全量 3462 绿、Host 193 绿；编译与行尾/TCS/参考页门禁均绿。
-->
