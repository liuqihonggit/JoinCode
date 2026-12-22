# 0196. 安全关键路径 fail-closed：SSRF 双闸 + 重定向复检 + 拦截器故障拒绝执行

> 根因：两条安全不变量长期在代码中执行，但没有 ADR 载体，代码注释只能挂了一个与内容无关的编号（"ADR 0140"，该号实为 TUI 渲染与 WebFetch 集成，均无 SSRF/拦截器内容）。
> 触发条件：涉及「安全关键路径 fail-closed：SSRF 双闸 + 重定向复检 + 拦截器故障拒绝执行」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-08 补记：两条不变量早已在代码落地，此前无 ADR 载体，代码注释曾误挂不存在的 ADR 编号）
- 日期：2026-12-08
- 决策者：项目负责人（文档治理核对时发现 8 处代码引用无效 ADR 编号，补规范收口）
- 关联：[0036](../platform_transport/0036-defense-in-depth-l1-l10.md)（纵深防御 L1-L10）、[0039](../state_machine_serialization/0039-command-interception-state-machine.md)（命令拦截）、[0113](../data_core_selection/0113-mtp-perturbation-bash-defense.md)（Bash 纵深防御）、[0133](../state_machine_serialization/0133-json-dto-typed-conversion-ban-concat.md)（错误 JSON）
- 影响面：`modules/cognition/hands_web/`（SSRF / WebFetch）、`modules/guard/guard_hooks/`（拦截器调度）

## 1. 背景

两条安全不变量长期在代码中执行，但没有 ADR 载体，代码注释只能挂了一个与内容无关的编号（"ADR 0140"，该号实为 TUI 渲染与 WebFetch 集成，均无 SSRF/拦截器内容）：

1. **Web 抓取的 SSRF 防护**：`PrivateNetworkGuard.ValidateHost` 是唯一判定数据源；"双闸"（初始请求 + 重定向链每一跳）都复用该入口；DNS 解析失败或解析结果不可验证时 **fail-closed 拒绝**。
2. **命令拦截器的故障语义**：安全关键拦截器（默认拦截器）执行异常时，调度器必须 **fail-closed 拒绝命令**，禁止静默放行。

## 2. 决策

### D1 SSRF 判定单一数据源 + 双闸 + 逐跳复检

- `PrivateNetworkGuard.ValidateHost(hostOrAddressList)` 是唯一 SSRF 判定入口（唯一数据源）；
- 初始请求与重定向链**每一跳**都经双闸校验（TOCTOU 窗口仅剩 HttpClient 内部二次解析）；
- DNS 解析失败、空结果、不可验证一律拒绝（fail-closed）。

### D2 拦截器故障 fail-closed

- 安全关键拦截器抛异常 → `CommandInterceptionDispatcher` 返回 Deny，不得以 Allow 兜底；
- "异常" ≠ "无规则匹配"，两者语义必须分开。

### D3 拒绝必须可诊断

- 拒绝原因（SSRF 命中/解析失败/拦截器故障）写入错误消息与审计，便于定位与自愈。

## 3. 替代方案

| 方案 | 放弃原因 |
|------|----------|
| DNS 失败放行（可用性优先） | SSRF 是安全边界，fail-open 等于无防护，与纵深防御总纲冲突 |
| 拦截器异常按"无匹配"放行 | 异常不等于无规则，放行会让安全关键拦截器故障隐身 |
| 各中间件各自实现校验 | 判定口径分叉，重定向/双闸场景难以保证一致，违背单一数据源 |

## 4. 后果

- 正面：故障时安全侧倾倒；判定逻辑单点演化，可测试、可审计。
- 负面：DNS 瞬时故障时抓取失败（可重试）；拦截器 bug 时命令被拒（暴露为明确错误，而非静默绕过）。

## 5. 代码证据与验收

| 消费点 | 位置 |
|--------|------|
| SSRF 唯一入口 | `modules/cognition/hands_web/web/services/PrivateNetworkGuard.cs`（`ValidateHost`） |
| SSRF 双闸中间件 | `modules/cognition/hands_web/web/middleware/WebSsrfGuardMiddleware.cs` |
| 重定向逐跳复检 | `modules/cognition/hands_web/web/middleware/WebFetchMiddleware.cs` |
| 拦截器故障 fail-closed | `modules/guard/guard_hooks/execution/interception/core/CommandInterceptionDispatcher.cs`、`ICommandInterceptor.cs` |
| 回归测试 | `modules/cognition/hands_api_tests/web/PrivateNetworkGuardTests.cs`、`WebSsrfGuardMiddlewareTests.cs` |
| 验收 | `dotnet build -c Debug` 三工程全绿；SSRF 双闸/重定向复检用例通过（2026-12-08，提交记录见 TASK184 §6.6） |
