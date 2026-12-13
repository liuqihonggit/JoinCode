# TASK227：豁免归零 — 规则判定合法模式，替代人写例外标记

- 状态：implemented
- 关联：ADR 0209、ADR 0208、ADR 0207

## 1. 起点

ADR 0208 认定 JCC11003 的 1745 处 `[SuppressMessage]` 是「规则设计好的出口」。用户否决：

> 「我希望代码变得严格，不要有东一块西一块的豁免和例外，我最讨厌就是例外。」

复查后确认 ADR 0208 的结论错误：1745 处的 Justification 只有 6 种变体、全模板化；1732 处集中在测试代码（生产仅 13 处），说明它是「测试整体豁免」伪装的点豁免；另有 540 行 `// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复` 借口注释作为第三种载体。

## 2. 做了什么

| 动作 | 数量 | 落点 |
|------|------|------|
| 删除 `[SuppressMessage]` 豁免 | 1745 处 / 513 文件 | 脚本 `Migrate-DropJcc11003Suppressions.py` |
| 删除「借口注释」 | 540 行 / 533 文件 | 脚本 `Migrate-DropJcc11003Comments.py` |
| 删除 `#pragma warning disable JCC11003` | 10 处 | 手工（保留分析器自测字符串内 1 处） |
| 规则内置合法模式判定 | 3 种模式 | `NullForgivingOperatorRule` |
| 修真实 `!` 违规 | 52 处 → 0 | 逐个改为 `?? throw` / `Is` 模式 / `[NotNullWhen]` |
| 作用域策略 | 1 处声明 | `.editorconfig`（生产 error / 测试 suggestion） |
| 存量棘轮 | 1909 处 / 529 文件 | `Verify-NullForgivingBudget.py` + `null-forgiving-baseline.txt` |
| CS1591 字符串手术收敛 | 58 个 csproj（3 行 → 1 行） | `Directory.Build.targets` 的 `<RequireXmlDocs>` |

## 3. 关键判断

**判断一：点豁免过百即规则设计失败。** 一条需要 1745 个例外的规则不是被遵守的规则。正确做法不是给豁免「上治理」，而是让规则认识语言层面的合法模式。三种放行模式（故意违约实参、断言守卫、延迟初始化字段）均语法可判、零语义查询，且比旧的成员级豁免**更严格**（旧豁免豁免整个方法内所有 `!`）。

**判断二：测试代码的 `!` 是承重的，必须实测而非揣测。** 实验：抽一个文件删 26 个 `!`，立刻 26 个 CS8602 —— 编译器确证必需。故不逐个改写（会引入 699 处 `?? throw` 噪音），而按 Rust 的 `clippy::unwrap_used` 在 `#[cfg(test)]` 下允许的先例，声明一处作用域策略。这是把被遮住的真实作用域显式化，不是新增例外。

**判断三：`suggestion` 不等于可以新增。** 用棘轮脚本守住「只减不增 + 基线诚实 + 无僵尸条目」，纪律与 `Verify-NoLockPrimitives.py` 一致。

## 4. 过程中修掉的规则 bug

- **语句尾分号**：`StatementSyntax.ToString()` 带 `;`，导致 `EndsWith(".NotBeNull()")` 全部失配 —— 这是首轮「模式已实现但仍报 700+」的主因。
- **断言带参数**：`Should().NotBeNull("原因")` 使后缀匹配失效，改为包含匹配。
- **out 变量跨语句**：`var ok = Try(...); Assert.True(ok)` 与 `out var` 不在同一条语句，改为回看窗口内累计「见过 out var + 见过 bool 断言」。

## 5. 顺带发现的盲区

`modules/tools/cli_nodes/groups/agent/private/AgentStateCommands.cs` 的 `S(p!, "Description")` 没有任何构建报出它 —— 该文件所属 `jcc_tool_agent.csproj` 不在 `build/sln/JoinCode.slnx` 内。门禁按文件系统扫描补上了这个盲区（已改为 `S(p, ...)`）。

## 6. 验收

- 全量 `dotnet build build/sln/JoinCode.slnx -t:Rebuild`：0 警告 0 错误。
- 分析器测试：333/333（新增 5 条覆盖三种放行模式与无守卫负面用例）。
- `Verify-NullForgivingBudget.py`：生产 0 处，测试 1909 处与基线一致。
- 全仓 JCC11003 的 `[SuppressMessage]` = 0、`#pragma` = 0。
