# TASK196 真实用户走查第八批（配置与文件会话命令）

- 状态：进行中（2026-12-12）
- 起点基线：`85c407c9f`（#993 合入后的 main，分支 `w2` 与其同步）。
- 规矩继承 [TASK194](./TASK194-真实用户走查第六批.md) §1 与 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（命令 + stdout/stderr + 退出码）、无复现不修、一次一个根因、P1→P3 排序、不删文件、不自动 pull、不并行提交。
- 本批边界：配置档（`/profile`、`/vendor`、`/config`）、状态栏（`/statusline`）、信任目录（`/trust`）、文件与会话类（`/files`、`/diff`、`/summary`、`/share`）；不重复 #986–#993 已修项。

## 1. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | `/statusline format "{bogus}"` 该拒绝未知占位符 | 静默写入，状态栏最终只显示字面量，用户以为模板生效 | P3 | 已修：未知变量报错并列出可用变量，不覆盖原模板 |

## 2. 修复落点映射

| # | 落点（文件 / 组件） | 说明 |
|---|---------------------|------|
| 1 | `StatuslineCommand.HandleFormatAsync` / `FindUnsupportedPlaceholder` | 保存前扫描 `{…}`，只接受 model/tokens/cost/mode/time |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| 状态栏模板变量校验 | `/statusline format "{bogus}"` | ✅ | 输出 `未知变量: {bogus}。可用变量: {model}, {tokens}, {cost}, {mode}, {time}`；随后 `format` 查询仍为上一个合法值 `{model}`；`StatuslineCommandTest` 15 项通过（新增 1 个用例） |

