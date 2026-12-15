# TASK251 真实用户走查第二十三批 — 配置持久化与错误噪音

- 起点：`w2 = 4cba6fea0`（PR #1019 合并后，`w2 == origin/main`）。
- 方式：真实用户路径逐条执行 `/vim`、`/config`、`/session`、`/insights`、`/falv`、`/room`、`/bridge`、`/permissions` 等命令；先收集 20+ 个入口，再集中在配置读写、用户可见错误和空状态三类修复。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 本轮候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `/vim` | 输出 `设置写入后回读不一致: editor.mode（期望 vim，实际 <null>）`；重启后模式可能回退 | P1 配置键错位，修 |
| 2 | `/vim off` | 输出 `editorMode（期望 normal，实际 default）`，Normal 被写成未注册值 | P1 配置值不规范，修 |
| 3 | `/config get editorMode` | 已注册键未赋值时报「配置项不存在」，与拼错键无法区分 | P2 语义错误，修 |
| 4 | `/config remove editorMode` | 未赋值时同样报「不存在」 | P2 语义错误，修 |
| 5 | `/insights`（凭据失效） | 输出 40+ 行 `fail:` / `[DIAG-ERR] CrashStore` 堆栈；还把 `[系统提示: 已注入...]` 当成洞察正文 | P1 用户可见错误污染，修 |
| 6 | `/insights` 上游失败 | `ChatService.SendMessageAsync` 返回通用兜底「抱歉，我无法生成回复。」，命令原样打印 | P2 无下一步，修 |
| 7 | 普通对话（凭据失效） | 已有一行「错误: ...」和三条排查建议，但前面仍打 `fail:` 与 CrashStore 快照 | P2 错误噪音，修 |
| 8 | `/session` 残稿收编 | 成功自愈后打 Warning，`/session` 列表出现「warn: ... 收编中断回合残稿」 | P2 误报告警，修 |
| 9 | `/falv --status` | 无数据时只留 `=== 所有数据项 ===` 空标题 | P3 空状态误导，修 |
| 10 | `/session` / `/resume` 非交互列表 | 只有编号和时间，没有列表标题/项目范围 | P3 首次使用缺上下文，修 |
| 11 | `/worktree status extra` | `extra` 被当作代理名，返回该代理状态 | 合法用法（`status [name]`），未改 |
| 12 | `/resume foo bar` | 两段被当作带空格的会话名 | 合法用法，未改 |
| 13 | `/tag add a b` | 标签允许空格 | 合法用法，未改 |
| 14 | `/statusline format extra` | 自定义模板原样保存 | 合法用法，未改 |
| 15 | `/permissions workspace add` | 明确提示仅本次会话；`/add-dir --remember` 已验证可跨进程持久化 | 合法行为，未改 |
| 16 | `/config set editorMode bogus` | 按注册表 Options 拒绝并列出 `default/vim` | 已有校验，保持 |
| 17 | `/config set showTurnDuration false` → `/config get` | 写入/回读一致 | 正常，未改 |
| 18 | `/add-dir <dir> --remember` → 新进程 `/add-dir` | 目录仍在 | 正常，未改 |
| 19 | `/doctor`、`/status`、`/usage`、`/context` | 空凭据/空数据下均给出可读状态 | 正常，未改 |
| 20 | `/room`、`/bridge`、`/workflows` 帮助与空状态 | 均有下一步提示 | 正常，未改 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `EditorModeService.ConfigKey` 使用未注册的 `editor.mode`，而 `/vim` 写 `editorMode` | 统一为 `ConfigKeys.EditorMode` | `Initialize_ReadsRegisteredEditorModeKey_WrittenByVimCommand`、`SetMode_PersistsRegisteredEditorModeKey` |
| `EditorModeService` 把枚举名 `normal` 落盘，注册表只认 `default` | `FormatConfigValue` 显式映射 `Normal→default`、`Vim→vim` | `SetMode_PersistsRegisteredEditorModeKey`、`SetMode_Vim_PersistsVimValue` |
| `ConfigCommand` 把「已注册但未赋值」与「键不存在」合并 | 已注册键显示 `(未设置)` + 描述 + 可选值；未知键给拼写建议 | `Execute_GetKnownButUnsetKey_ShowsUnsetWithOptions`、`Execute_RemoveKnownButUnsetKey_ShowsUnsetNotMissing` |
| `PreChatMiddleware` 对 `SendMessageAsync`（`chat.send.sync`）也执行用户关键词/同义词工作流 | 只对用户发起的流式/事件路径执行；同步内部提示词返回空预处理结果 | `InvokeAsync_SyncSlashCommand_SkipsUserPromptKeywordInjection`、`InvokeAsync_UserEventChat_StillAppliesKeywordInjection` |
| `SendMessageAsync` 失败返回通用兜底，`/insights` 原样打印 | 识别通用兜底并输出「未生成洞察（模型或网络不可用）；可用 /insights stats 查看本地统计」 | `Execute_DefaultMode_ChatFailure_ShowsFriendlyWarningWithoutThrowing`、`Execute_DefaultMode_ChatFallbackText_ShowsFriendlyWarning` |
| 管道对 `HttpRequestException` 一律 `LogError` 并打完整堆栈 | 预期上游失败只 `LogDebug`，未知异常仍 `LogError` | `DefaultOnError_HttpRequestException_LogsDebugWithoutError`、`DefaultOnError_UnknownException_StillLogsError` |
| `CrashSnapshotMiddleware` 与 `SessionController` 对预期上游失败也保存崩溃快照 | 用统一分类跳过 HTTP/超时，未知异常仍保存 | `InvokeAsync_HttpRequestException_DoesNotRecordSnapshot`、`StreamResponseAsync_HttpRequestException_DoesNotRecordCrashSnapshot`、`StreamResponseAsync_UnknownException_StillRecordsCrashSnapshot` |
| `ResilientHttpExecutor` 最终失败一律 `LogError` | 预期 HTTP/超时失败降为 Debug；调用方仍输出面向用户的错误 | 现有重试/熔断测试全部通过；真机普通对话不再出现 `fail:` |
| `/session` 残稿成功收编使用 Warning | 成功路径降 Debug，失败路径保留 Warning | `TranscriptServiceStreamingTests` 10/10 通过 |
| `/falv --status` 空数据无提示 | 显式输出 `(暂无数据)` | `Execute_Status_EmptyItems_ShowsExplicitNoData` |
| 非交互会话列表没有标题 | 在纯文本列表前输出选择器同源标题与项目范围 | `ResumeCommandTests` 18/18 通过 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `EditorModeService` 统一配置键与值映射 | `/vim`、启动时编辑器模式、`/config` | 是 | 真机 `/vim on` → 新进程 `/vim status` = Vim；`/vim off` → 新进程 = Normal；两次均无回读告警 |
| `ConfigCommand` 区分未设置/未知键 | `/config get`、`/config remove` | 是 | 真机 `/config get editorMode` 返回 `editorMode = vim`；未赋值场景由单测固定 |
| `PreChatMiddleware` 按 `SpanName` 隔离用户输入工作流 | 所有 `/insights`、`/compact` 等同步内部调用 | 是 | 真机 `/insights` 不再出现 `[系统提示: 已自动注入...]`；普通用户事件路径仍注入（单测） |
| `/insights` 失败降级 | `/insights`、`/insights --deep` | 是 | 隔离 appdata + 失效 Hub 凭据：只输出 3 行进度 + 1 行可执行建议，无堆栈 |
| 预期上游失败分类 | 聊天主链路、管道、崩溃快照 | 是 | 真机普通对话：`错误: ...` + 3 条排查建议，无 `fail:` / CrashStore 行 |
| `/falv --status` 空状态 | `/falv --status` | 是 | 真机输出 `=== 所有数据项 ===` 后接 `(暂无数据)` |
| 会话纯文本列表标题 | `/session`、`/resume` 非交互模式 | 是 | `ResumeCommandTests` 18/18；有可恢复会话时走同一 `title` 变量 |
| 残稿成功收编日志降级 | `/session` 列表、诊断日志 | 是 | 代码路径与 `TranscriptServiceStreamingTests` 10/10；成功收编不再产生 Warning |

## 4. 统一验证

```text
dotnet build modules/apps/cli/JoinCode.csproj -m:1 -v:q --nologo
→ 0 警告 0 错误

Composition.Tests   Config/Falv/Insights/Vim        → 113/113
Brain.Context.Tests PreChat/ChatServiceMiddleware   → 13/13
Host.Tests          SessionController/Resume/Vim    → 61/61
Vault.Memdir.Tests  EditorModeService               → 6/6
Vault.Other.Tests   TranscriptServiceStreaming      → 10/10
Pipelines.Tests     PipelineBuilderExtensions       → 3/3
Infra.Services.Tests CrashSnapshotMiddleware       → 11/11
```

真机探针（隔离 `JCC_APP_DATA_FOLDER`，逐条 `jcc -p`）：

```text
/insights（Hub 凭据失效） → 正在分析… / 正在生成… / 未生成洞察（模型或网络不可用）…
普通对话「你好」          → 错误: HTTP 400 ... / 请检查 1.API Key 2.网络 3.服务状态
/vim on → /vim status    → Vim 模式: 已启用 / 编辑模式: Vim（新进程）
/vim off → /vim status   → Vim 模式: 已禁用 / 编辑模式: Normal（新进程）
/falv --status           → === 所有数据项 === / (暂无数据)
/config get editorMode   → editorMode = vim
```

- 本批不在本地跑全量；PR CI 跑全量。

## 5. 残余

- `/insights` 仍会在上游失败时输出一行 `fail: Infrastructure.Http.ResilientHttpExecutor`？本轮最终复验已降为 Debug，CLI 默认输出只剩面向用户的错误；若开启 `JCC_DEBUGLOG=1` 仍可看到完整诊断。
- `/session` 纯文本列表标题只在存在可恢复会话时出现；本轮隔离环境每次 `-p` 未留下可恢复会话，标题分支由代码与既有测试覆盖，待真实多会话环境补一次截图/输出。
- `/worktree status <name>`、`/resume <name with spaces>`、`/tag add <multi-word>` 为已确认的合法用法，不作为缺陷处理。
