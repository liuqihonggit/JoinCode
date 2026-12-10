# TASK194 体验问题评分与 mcp_call 参数修复

- 状态：进行中（2026-12-11）
- 评分规则：严重度 S(1–5) + 频次 F(1–3) + 确定性 C(1–2)，满分 10；先评分后处理。

## 候选评分（处理前）

| 候选问题 | S | F | C | 总分 | 结论 |
|----------|---|---|---|------|------|
| `mcp_call` 参数别名通过校验但执行仍用原始参数（`path` 未落到 `file_path`，工具报缺参） | 4 | 3 | 2 | **9** | 先修 |
| `mcp_schema` 未命中工具时无相近建议（前缀 `rea` 也无） | 2 | 2 | 1 | 5 | 根因未定位，暂缓 |
| 交互 TUI 内 `/doctor` 输出观感 | 2 | 3 | 1 | 6 | 需人工操作，单独批次 |
| 帮助页脚/示例文案 | 1 | 2 | 2 | 5 | 已多轮收口，优先级低 |

## 处理

修复第 1 项：参数校验使用“别名修复后的参数”，执行也必须使用同一份修复结果，保证校验与执行口径一致。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 校验/执行共用修复结果 | `jcc mcp_call <tool> <alias>=<value>` | ✅ `ValidateArgumentsAsync` 返回修复后字典，执行使用该字典 | `jcc mcp_call read path=README.md` → `{"ok":true,...}` 实际读到 README；修复前工具报 `Missing required parameter: file_path` |
| 未知参数仍拒绝 | `jcc mcp_call read nope=1` | ✅ | `{"ok":false,...}`，提示可用参数 `--file_path, --offset, --limit, --pages`，exit=1 |
| 回归锁 | `McpToolArgumentBinderTests` | ✅ 新增 `RepairAgainstSchema_ReturnsNormalizedArgsForExecution` | Host.Tests 聚焦运行结果见提交记录 |
