# TASK224 真实用户走查第二十批 — 一次性扫 14 项，集中修与测试

- 起点：`w2 = df5e5b319`（第十九批 PR #1012 已创建且 CI 通过）。
- 执行方式调整：按用户要求，先只做走查不改代码，一次攒够 14 个候选；再集中修改、补测试、统一编译与跑测；失败只返工一次。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 本轮扫到的 14 个候选

| # | 输入 | 现象 | 判定 |
|---|------|------|------|
| 1 | `/clear extra` | 仍然清空历史并释放上下文 | P1 误执行，修 |
| 2 | `/compact extra` | 空会话只提示无可压缩；有会话时 `extra` 是自定义摘要指令 | 正常语义，不修 |
| 3 | `/config list extra` | 静默忽略 `extra`，仍列出配置 | P2 参数边界，修 |
| 4 | `/config unset foo` | `unset` 报未知操作，提示只写 `remove` | P2 自然写法被拒，修 |
| 5 | `/workflows list extra` | 报“未知操作：list extra” | P2 子命令吞参，修 |
| 6 | `/plugin list extra` | 报“未知操作: list extra” | P2 子命令吞参，修 |
| 7 | `/hooks list extra` | 报“未知操作: list extra” | P2 子命令吞参，修 |
| 8 | `/ide status|detect|connect|disconnect extra` | 静默忽略 `extra` 并执行 | P3 参数边界，修 |
| 9 | `/desktop extra` | 静默忽略 `extra`，继续检测桌面应用 | P3 参数边界，修 |
| 10 | `/mcp reconnect foo extra` | 静默忽略 `extra`，仍尝试连接 `foo` | P3 参数边界，修 |
| 11 | `/agent` | 报未知命令，只提示 `/agents` | P2 单数入口缺失，修 |
| 12 | `/release-notes extra` | 无服务数据时看不出参数含义；有数据时按版本过滤 | 正常语义，不修 |
| 13 | `/sandbox` 的报错 | 用法文案统一指向 `/sandbox-toggle` | 别名指向规范名，保留 |
| 14 | `/checkpoint` 的报错 | 用法文案统一指向 `/rewind` | 别名指向规范名，保留 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `/clear` 无参却直接换代清空 | 入口先校验 `GetSplitArgs`，有参数直接拒绝 | `NoArgCommandBoundaryTest.Clear_WithExtraArguments_DoesNotClearHistory`，验证 `ClearHistoryAsync` 从未调用 |
| `/ide` 除 open 外都是无参操作 | 非 `open/o` 且带第二段参数时拒绝 | `IdeStatus_WithExtraArguments_RejectedWithoutQueryingIde`，验证不触发 IDE 检测 |
| 三个 list 子命令用整串匹配 | 改用 `TryTakeSubCommand` 拆出 rest，rest 非空即拒绝 | `Workflows/Plugin/Hooks` 各一条“拒绝且不读取列表” |
| `/config list` 无参 | `args.Length > 1` 拒绝，不读取配置 | `Execute_ListWithExtraArgs_RejectedWithoutReadingConfig` |
| `/config unset` 缺失 | `unset` 映射到 remove 分支 | `Execute_UnsetAlias_RemovesConfig` |
| `/desktop` 无参 | 入口参数守卫，先于服务检测 | `Execute_WithExtraArguments_RejectedWithoutHandoff` |
| `/mcp reconnect` 只取 args[1] | `args.Length > 2` 拒绝，先于注册表访问 | `Execute_ReconnectWithExtraArgs_RejectedWithoutRegistryAccess` |
| `/agents` 只有复数入口 | 增加运行时别名 `agent` | 元数据测试断言 `Aliases` 含 `agent` |

## 3. 验证

- 统一编译：`dotnet build modules/apps/cli/JoinCode.csproj -m:1 -v q --nologo` → 0 警告 0 错误。
- 统一测试：`Composition.Tests` 过滤 8 个测试类 → **155/155 通过**。
- 真机批量复验（同一进程外逐条 `jcc -p`）：

```text
/clear extra                      → 未知参数: extra。用法: /clear
/config list extra                → 未知参数: extra。用法: /config list
/config unset nonexistent         → 配置项 'nonexistent' 不存在（不再报未知操作）
/workflows list extra             → 未知参数: extra。用法: /workflows list
/plugin list extra                → 未知参数: extra。用法: /plugin list
/hooks list extra                 → 未知参数: extra。用法: /hooks list
/ide status extra                 → 未知参数: extra。用法: /ide [...]
/desktop extra                    → 未知参数: extra。用法: /desktop
/mcp reconnect foo extra          → 未知参数: extra。用法: /mcp reconnect <server-name>
/agent                            → 正常进入代理列表
```

- 文档门禁：`generate_slash_cli_node.py` 刷新 help/node；`Gen-UserReferenceDocs.py` 重生成；`Verify-SlashCommandPolicies.py` 97 命令 / 100 参数通过。

## 4. 提交

1. `/clear` 与 `/ide` 无参操作拒绝多余参数。
2. workflows/plugin/hooks 的 list 不再吞掉多余参数。
3. `/config list` 拒绝多余参数并支持 unset 别名。
4. `/desktop` 拒绝多余参数。
5. `/mcp reconnect` 拒绝多余参数。
6. `/agents` 增加单数 `/agent` 别名。
7. 同步 `/agent` 别名与命令参考。
8. 本台账。

## 5. 残余

- 本批未跑全量，PR CI 跑全量。
- `/compact` 的 `extra`、`/release-notes` 的版本号是真实参数，不按“多余参数”处理。
- `/agent` 别名会同时出现在 help 与参考页；若未来有独立 `/agent` 命令需另起名。
