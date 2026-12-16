# TASK286 真实用户走查第四十批 — 命令与 MCP 错误可见化、中文遥测可读性

- 起点：`w2` 分支（TASK282 合并后），本批修改全部未提交。
- 方式：真实 `jcc.exe` CLI/TUI（隔离 `JCC_APP_DATA_FOLDER`）+ 本地单元测试；禁止用不可读的临时日志路径作为交付证据。
- 遵循 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：错误必须让用户看到，MCP 错误必须让 AI 看到，遥测用于修 bug 必须保留可读中文。

## 1. 问题与判定

| # | 路径 | 修复前现象 | 判定 |
|---|------|------------|------|
| 1 | analytics JSONL 遥测 | 默认编码器把中文错误/标签写成 `\uXXXX`，日志像乱码，无法直接从遥测定位中文错误 | P0 诊断可读性，修 |
| 2 | TUI 原始输入/输出编码 | `Program.RunInteractiveAsync` 只设 `OutputEncoding` 未设 `InputEncoding`，非 UTF-8 控制台中文输入解码风险 | P0 中文输入可靠性，修 |
| 3 | 模态对话框 footer | 打开 `/login`、权限、问答、确认、模型选择器时底部仍显示 `esc 打断`，与对话框自己的 `Esc 取消` 冲突 | P1 误导操作，修 |
| 4 | `/help all` | 一次输出 80 条全部命令，TUI 屏尾截断，用户找不到常用项 | P1 可读性，修 |
| 5 | Slash/CLI 命令错误 | CLI 解析失败只写诊断日志不显示；未知命令/执行异常/后台任务失败未统一给用户可见输出，也无遥测 | P0 错误可见性，修 |
| 6 | MCP 调用错误 | 工具同步失败、禁用时断开失败、非法 `arguments_json`、空响应只记日志或假成功；JSON-RPC error 缺 code 信息 | P0 AI 无法知道调用失败，修 |
| 7 | MCP 持久化失败 | 认证配置、连接配置、禁用/启用状态写盘失败只记日志，工具仍向 AI 返回成功 | P0 假成功，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 遥测事件序列化走默认严格 JSON；中文被转成 `\uXXXX` | `AnalyticsFileSink` 改走 `RelaxedJsonSerializer.SerializeCompact(..., AnalyticsJsonContext.Default)`；新增 `TelemetryErrorExtensions.RecordError(category, message/exception, tags)` 统一 `errors.{category}` | `AnalyticsFileSinkTests` 中文错误事件断言原文中文且不含 `\u` |
| TUI 宿主未设置控制台输入编码 | `native_tui_host/Program.cs`、`TerminalInputProbe.cs` 在设置 UTF8 输出编码同时设置 `Console.InputEncoding`（失败降级诊断）；`--selftest-input` 验证原始输入流 UTF-8 解码链路 | `jcc.exe --selftest-input` 全链通过 |
| footer 只看模式不看模态框 | `FooterState.ModalDialogActive` + `FooterBar` 在模态框打开时隐藏 `esc 打断`，非自动模式保留模式标签；每帧由 `RenderController` 计算 | `FooterBarDynamicTests` 新增 2 个用例（30/30） |
| `/help all` 无分页 | 支持 `/help all [页码]`，每页条数走 `HelpCommand.AllPageSize` 参数（默认 20，失败安全），页尾给上一页/下一页提示，越界/非法参数明确报错；更新 Usage/ArgumentHint/Examples 与参考页、CLI 节点 | `HelpCommandTest` 13/13；`Gen-UserReferenceDocs.py --check` 通过 |
| 命令错误不可见/无遥测 | `SlashCommandRunner` 外层 try/catch 兜底 DI/节点解析异常并返回可见文本；解析/路由/未知/执行/意外错误统一写 `errors.command`；`ChatCommandErrorTelemetry` AsyncLocal 作用域覆盖 `HandleError`、服务缺失、多余参数；`CliSession` 解析失败/未知命令改为打印可见消息并写遥测，后台任务失败单独处理；`TerminalHelper.WriteLine` 检测错误色输出自动入遥测并按作用域去重 | `SlashCommandRunnerTests` 6/6 更新；真实 CLI 验证见验收表 |
| MCP 错误不可见/假成功 | `McpClientToolHandlers` 同步失败追加可见警告；禁用断开失败返回 Error；`arguments_json` 非法直接返回参数错误不调用服务器；`McpClientBase` 空响应改 `IsError=true`、JSON-RPC error 带 code；`PermissionAwareToolExecutor` 对 null handler、权限拒绝、工具结果 `IsError` 统一记 `errors.tool` | `McpClientToolHandlersConnectTests` 18/18（新增 3 个）；`Mcp.Tests` 445/445 |
| MCP 持久化失败被吞 | 认证配置/条目保存与移除、连接配置保存、禁用/启用状态持久化失败改为向上抛出或返回可见警告/Error；禁用/启用写盘失败回滚内存状态 | `Mcp.Tests` 445/445；`JoinCode.csproj` 0 警告 0 错误 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| analytics 宽松 JSON + 错误遥测扩展 | `AnalyticsFileSink`、命令/MCP/工具错误记录 | 是 | 是：隔离运行 `-p "/help all 99"` 写入 `errors.command`，Tags 中原文为 `页码超出范围: 第 99 页不存在（共 4 页）`，无 `\uXXXX` |
| TUI UTF-8 输入编码 | `native_tui_host` 交互宿主、输入探针 | 是 | 是：`jcc.exe --selftest-input` 输出 `INPUT SELFTEST OK — stdin 原始流 VT 全链（解码/前缀攒齐/paste 整块/修饰组合）全部通过` |
| 模态框 footer 隐藏 `esc 打断` | `/login`、权限、问答、确认、模型选择器 | 是 | 是：真实 TUI 打开 `/login` 供应商选择阶段底部仅保留右侧未登录提示，对话框内 `Esc 取消` 正常；`NativeTui.Tests` 3474/3474 |
| `/help all [页码]` 分页 | `HelpCommand`、TUI/CLI/MCP 斜杠节点 | 是 | 是：真实 CLI `-p "/help all 99"` 输出 `页码超出范围: 第 99 页不存在（共 4 页）`；第 1/2 页分页输出与帮助文案一致；`HelpCommandTest` 13/13 |
| 命令错误可见 + 遥测 | CLI/TUI 命令输入、斜杠执行器、命令基类 | 是 | 是：真实 CLI `-p "/nonexistent-command"` 输出 `未知命令: /nonexistent-command（输入 /help 查看可用命令）` 并写 `errors.command`（phase=unknown）；`-p "/mcp badcmd"` 输出 `未知操作: badcmd` 且自动遥测 operation=output；`-p "/"` 输出 `解析失败: 命令名称为空` |
| MCP 调用错误给 AI + 遥测 | MCP connect/call/disconnect/disable/enable、工具执行出口 | 是 | 是：定向测试覆盖同步失败可见警告、非法参数不调服务器、断开失败非假成功；`Mcp.Tests` 445/445；`Host.Tests` 1580/1580；`JoinCode.csproj` 与 `NativeTui.Host.csproj` 0 警告 0 错误 |
| 持久化失败不再假成功 | 认证配置、连接配置、禁用/启用状态 | 是 | 是：`McpServerStateManager` 写盘失败回滚并抛出，工具方法返回 Error/警告；`Mcp.Tests` 445/445 |

## 4. 统一验证

- 编译：`JoinCode.csproj` 0 警告 0 错误；`NativeTui.Host.csproj` 0 警告 0 错误；`Build-AllDomains.ps1 -Mode Fast` **239/239** 工程通过。
- 测试：Composition.Tests **1523/1523**、NativeTui.Tests **3474/3474**、NativeTui.Host.Tests **195/195**、Mcp.Tests **445/445**、Host.Tests **1580/1580**、Infra.Services.Tests **443/443** 通过。
- 真机命令：隔离 `JCC_APP_DATA_FOLDER` 运行 `jcc.exe -p` 验证 `/help all 99`、`/nonexistent-command`、`/mcp badcmd`、`/` 输出与 analytics JSONL；TUI 真机探针验证 `/login` footer、`/help all 99`、`/help model` 中文显示。
- 门禁：`Verify-NoLockPrimitives.py`（28 文件 / 64 处存量，零新增）、`Verify-ConstClassification.py`（327 项）、`Verify-FeatureFlagCatalog.py`（10 开关 / 6 阈值 / 1118 参数 / 97 TUI 参数）、`Verify-ExplicitOrder.py`、`Verify-SlashCommandPolicies.py`、`Verify-TaskNumbering.py`、`Gen-UserReferenceDocs.py --check`、`git diff --check` 通过。
- 文档清理：TASK282 台账中指向临时走查日志的路径引用已移除，改用可复验的真实界面行为描述，避免交付文档出现看似乱码的临时文件名。

## 5. 残余

1. 真实外部模型 API Key 不可用，登录后的真实模型对话仍依赖本地 mock，不影响本批命令错误/MCP 错误/遥测修复的验证。