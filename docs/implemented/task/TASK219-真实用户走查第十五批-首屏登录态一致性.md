# TASK219 真实用户走查第十五批 — 首屏登录态一致性

- 走查面：合并 #998/#1000/#1001/#1003/#1004/#1005 之后，核验上一批凭据链路是否回归 + 首屏登录态一致性。
- 起点基线：`4bafa1087`（#1005）；工作区干净，w1 == origin/main。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真机、无复现不修、一次一个根因、P0→P3 排序、不删文件、不自动 pull。

## 1. 环境真值（2026-12-13 重新抓取，不沿用上一批结论）

| 项 | 真机状态 |
|----|----------|
| 分支/基线 | `w1` = `4bafa1087`，与 `origin/main` 同点，工作区干净 |
| 供应商环境变量 | 仅 `DEEPSEEK_API_KEY` 有值（35 字符）；上游返回 401 invalid |
| Hub 冷启动后 `/config/default` | `loggedIn=false`、`credentialHint=凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY）` |
| `/status` TUI 帧 | `API密钥: 凭据已被上游拒绝…`（折行完整，可读性正常） |
| 提问 `hi` | 被登录门拦截：`消息未发送：未登录，请先处理下方状态栏提示` |

结论：TASK213 的凭据链路在合并后**无回归**，冷启动 401 标记、`loggedIn=false`、401 建议、错误折行全部保持。

## 2. 问题台账

| # | 现象（真机帧） | 预期 | 级别 | 结论 |
|---|---------------|------|------|------|
| 1 | 首屏 banner `deepseek/deepseek-v4-pro · API 按量计费`（dim 小字，读起来"可用"）；同一屏 footer `未登录 · 更新 DEEPSEEK_API_KEY 后重启 jcchub` | 首屏不应给出与登录态矛盾的可用性暗示 | P2（认知冲突） | 已修 §3 |
| 2 | 输入 `/model` 被拦，输入框残留 + 补全弹窗 | 提交后输入行清空 | — | **撤销**：原始流证实是走查脚本 ESC 转义写错导致状态污染，非产品缺陷 |

## 3. 修复：banner 计费字段跟随登录态

根因：`BannerItem.Billing` 注释自认"无真实登录态可查，模拟配置"，恒为 `API 按量计费`；而 `SessionInfo` 已携带 `LoggedIn`/`LoginShortHint`，`ApplySessionInfo` 只把登录态写给了 footer，banner 第二行未消费 → 同屏两个相反信号。

修法：`BannerItem` 增加可写 `LoggedIn`（默认 true，兼容既有构造与测试）；渲染时仅当未登录把 `· {Billing}` 段替换为 `· 未登录`。完整原因已在启动 `SystemNotice`、短提示在 footer，banner 只做中性状态陈述，不重复长文案。

### 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|----------|--------|--------|----------------|
| `BannerItem.LoggedIn` 可写属性 + 渲染分支（默认 true） | `ReplBridgeDriver.ApplySessionInfo` 赋值 `loggedIn` | `BannerItem.cs` | run53-banner 帧：`deepseek/deepseek-v4-pro · 未登录`；footer 同屏一致 |
| 单测：默认仍显示计费、未登录显示"未登录" | `BannerItemTests` | 新增 `Render_NotLoggedIn_ShowsNeutralStatus` | 4 项全绿（含既有 3 项默认态 golden 未回归） |

## 4. 未验证与残余

- 权限确认对话框（P0 同类形态）：`--selftest` 只覆盖权限**模式**回执，不含确认对话框；真实工具调用需消耗额度，本批仍未实操。
- GUI（NativeGui.Host）：未走查。
- `/model` 未登录被拦：连续 5 批记录"策略未改"；本批真机确认登录门拦截是明确提示（非死胡同），策略暂不改。

<!-- 🤖 Auto Decision:
决策: banner 未登录时把计费后缀替换为「未登录」，而不是搬 footer 短提示或整行隐藏。
原因: 完整原因已在 SystemNotice、短提示已在 footer；banner 只需消除「按量计费=可用」的误导，重复长文案会二次截断。
替代方案: ①banner 显示 loginShortHint（否决：与 footer 同屏重复同一句）；②隐藏模型行（否决：丢失「当前模型是什么」这一中性事实）。
验证: run53-banner 真机帧首屏 `deepseek/deepseek-v4-pro · 未登录` 与 footer 一致，无同屏矛盾；BannerItemTests 4 绿（既有 3 项默认态 golden 未回归）；Bridge 组测试绿；dotnet build 0 错。
-->
