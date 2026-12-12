# TASK196 真实用户走查第八批（配置与文件会话命令）

- 状态：进行中（2026-12-12）
- 起点基线：`85c407c9f`（#993 合入后的 main，分支 `w2` 与其同步）。
- 规矩继承 [TASK194](./TASK194-真实用户走查第六批.md) §1 与 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（命令 + stdout/stderr + 退出码）、无复现不修、一次一个根因、P1→P3 排序、不删文件、不自动 pull、不并行提交。
- 本批边界：配置档（`/profile`、`/vendor`、`/config`）、状态栏（`/statusline`）、信任目录（`/trust`）、文件与会话类（`/files`、`/diff`、`/summary`、`/share`）；不重复 #986–#993 已修项。

## 1. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | `/statusline format "{bogus}"` 该拒绝未知占位符 | 静默写入，状态栏最终只显示字面量，用户以为模板生效 | P3 | 已修：未知变量报错并列出可用变量，不覆盖原模板 |
| 2 | `/mcp add srv npx foo -t`（选项缺值） | 把 `-t` 当服务器参数写进配置，命令变成 `npx foo -t`，且回执说添加成功 | P3 | 已修：`-t/-s/-e` 缺值直接报错不写配置 |
| 3 | `/mcp add srv npx foo -e API_KEY`（无等号） | 环境变量被静默丢弃，用户以为服务端拿到了 Key | P3 | 已修：要求 `KEY=VALUE`，不合法直接报错 |
| 4 | `/mcp remove nope -s bogus` | 去名为 `bogus` 的配置分区查找，回执「在 bogus 配置中未找到」，把人引向错误方向 | P3 | 已修：作用域白名单校验，`-s` 缺值同样报错 |
| 5 | `/vendor openai`（全新配置、尚无主模型） | 直接致命错误 `The value cannot be an empty string... (Parameter 'modelId')`，exit 1，用户无法切换供应商 | P2 | 已修：无主模型时不同步快速模式台账 |
| 6 | 全新配置切换后回执 `已切换供应商:  → anthropic` | 当前供应商位置是空白，像配置坏了 | P3 | 已修：空值显示「未设置」 |
| 7 | `/fast on`（尚无主模型） | 回执 `已启用 (使用 )`，实际没有模型可用，用户以为快速模式生效 | P3 | 已修：无主模型拒绝启用并提示先 `/model` |
| 8 | `/effort max`（尚无主模型） | 提示 `模型  不支持 max effort`，模型名位置空白 | P3 | 已修：空模型名显示「未设置」 |
| 9 | `/doctor` 的 `供应商:  — API 密钥未设置`（全新配置 Vendor 为空串） | 供应商名空白，诊断面板像坏了 | P3 | 已修：空 Vendor 依次回退环境变量 → profile → openai |
| 10 | `/status` 概览的 `供应商:     -`（全新配置 Vendor 为空串） | 运行时实际回落到 openai，面板却只给一个破折号，用户不知道在用谁 | P3 | 已修：空 Vendor 继续走环境变量与默认 openai，显示真实供应商 |
| 11 | `/config set bogus.key 1` 的失败原因 | 回执「未能写入配置文件，原因见上方日志」，但 CLI 上方没有任何日志，用户拿不到原因 | P3 | 已修：未知键直接说明「不在已知配置项清单，未写入」并指向 `/config list` |

## 2. 修复落点映射

| # | 落点（文件 / 组件） | 说明 |
|---|---------------------|------|
| 1 | `StatuslineCommand.HandleFormatAsync` / `FindUnsupportedPlaceholder` | 保存前扫描 `{…}`，只接受 model/tokens/cost/mode/time |
| 2 | `McpCommand.AddServerAsync`（选项循环） | `-t/-s/-e` 缺值分支直接返回，不进入写入 |
| 3 | 同上 | `-e` 要求 `KEY=VALUE`，无等号报错返回 |
| 4 | `McpCommand.RemoveServerAsync` | 作用域白名单校验 + `-s` 缺值提前返回 |
| 5 | `ProviderSwitchService.ApplyFastMode` | 空 modelId 直接返回，不调用 `SetPrimaryModel("")` |
| 6 | `VendorCommand.ExecuteAsync` | 当前供应商为空时回执显示「未设置」 |
| 7 | `FastCommand.OnEnabledAsync` | 主模型为空时拒绝启用并提示 `/model` |
| 8 | `EffortCommand.ExecuteAsync` | 空主模型名归一为「未设置」再拼提示 |
| 9 | `DoctorCommand.AppendApiConnectionAsync` | 空 Vendor 逐级回退，不再短路成空白 |
| 10 | `StatusCommand.ExecuteAsync` / `FirstNonBlank` | 空 Vendor 不再挡住环境变量与默认 openai；显示名空白时回退原始标识 |
| 11 | `ConfigCommand.SetConfigAsync`（失败分支） | 未知键给出「不在已知配置项清单」；已知键给 `JCC_DEBUGLOG=1` 可操作提示 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| 状态栏模板变量校验 | `/statusline format "{bogus}"` | ✅ | 输出 `未知变量: {bogus}。可用变量: {model}, {tokens}, {cost}, {mode}, {time}`；随后 `format` 查询仍为上一个合法值 `{model}`；`StatuslineCommandTest` 15 项通过（新增 1 个用例） |
| MCP 选项缺值校验 | `/mcp add srv npx foo -t` | ✅ | 输出 `选项 -t 缺少取值（可选: stdio, http, websocket）`，仓库根未生成 `.mcp.json`；`McpCommandTest` 24 项通过（新增 2 个用例） |
| MCP 环境变量格式校验 | `/mcp add srv npx foo -e API_KEY` | ✅ | 输出 `环境变量需 KEY=VALUE 形式: API_KEY`，不写配置 |
| MCP remove 作用域校验 | `/mcp remove nope -s bogus` | ✅ | 输出 `不支持的作用域: bogus，支持: user, project, local`；`-s` 缺值输出 `选项 -s 缺少取值（可选: user, project, local）`；`McpCommandTest` 25 项通过（新增 1 个用例） |
| 无主模型切换供应商不崩 | `/vendor anthropic`（全新隔离配置、无任何模型） | ✅ | 修复前 `✖ 致命错误 … (Parameter 'modelId')` exit 1；修复后成功切换 + API Key 缺失提示 + 端点描述，exit 0；`ProviderSwitchServiceTests` 22 项通过（新增 1 个用例，桩改为空串即抛） |
| 空供应商回执 | `/vendor anthropic`（`.xxx\ux20` 全新 appdata） | ✅ | 输出 `已切换供应商: 未设置 → anthropic`；`VendorCommandTest` 17 项通过（新增 1 个用例） |
| 无主模型拒绝快速模式 | `/fast on`（无模型） | ✅ | 输出 `快速模式需要先设置主模型：/model <model-id>`，随后状态仍为已禁用；`FastCommandTest` 18 项通过（新增 1 个用例） |
| 空模型名提示 | `/effort max`（无模型） | ✅ | 输出 `模型 未设置 不支持 max effort，已降级为 high`；`EffortCommandTest` 21 项通过（新增 1 个用例） |
| doctor 供应商回退 | `/doctor`（`.xxx\ux21` 全新 appdata） | ✅ | 修复前 `供应商:  — API 密钥未设置`；修复后 `供应商: openai — API 密钥未设置` |
| status 供应商回退 | `/status`（`.xxx\ux21` 全新 appdata） | ✅ | 修复前 `供应商:     -`；修复后 `供应商:     openai`；`StatusCommandTest` 14 项通过（新增 1 个用例） |
| config 未知键失败原因 | `/config set bogus.key 1`（`.xxx\ux21`） | ✅ | 修复后 `设置失败: bogus.key（该键不在已知配置项清单，未写入；用 /config list 查看可写键）`；`ConfigCommandTest` 33 项通过（新增 1 个用例） |

