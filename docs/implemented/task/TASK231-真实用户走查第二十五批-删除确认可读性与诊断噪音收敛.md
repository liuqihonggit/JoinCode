# TASK231 真实用户走查第二十五批 — 删除确认可读性与诊断噪音收敛

- 起点：`w2 = ca3dd13f4`（#1023「删除命令二阶段确认与容量事实闸」合并后，`w2 == origin/main`）。
- 方式：以真实用户身份用 `jcc -p '/命令'` 逐条执行，先扫 #1023 新面（删除二阶段确认），再扫 Toggle 家族、`/statusline`、`/sandbox-toggle`、`/trust`、`/review`、`/execute`；共 17 条候选，集中修复「预期结果被当成故障上报」「内部诊断倒到终端」「命令拒绝后不给下一步」「文案与真实行为不符」四类问题。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)、[ADR 0156](../adr/architecture/0156-tool-error-unified-json-no-throw.md)。

## 1. 本轮候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `/execute int x = "not-int";` | 8 行 `dotnet build` 噪音：还原行、`[Sandbox.csproj]` 尾部、`csharp_sandbox_*` 临时目录、`已用时间`，同一条 `error CS0029` 重复两遍 | P1 用户可见错误污染，修 |
| 2 | `/review`（模型流式返回） | 只打「正在审查...」，模型产出的审查正文被丢弃 | P1 功能闭环断裂，修 |
| 3 | 删除确认第一轮（bypass） | 文案只说「需要二阶段确认」，没说明命令是否已执行、目标是否还在 | P2 破坏性操作语义不明，修 |
| 4 | 删除确认消息（19 行） | 被 15 行展示上限截断，丢掉「更安全做法」「禁止」两段 | P1 关键安全提示被砍，修 |
| 5 | 删除确认结果 | 预期中的确认被记成崩溃：`[DIAG-ERR] [CrashStore] 快照已捕获` + 整段 JSON 再打印一遍 | P1 预期结果误报为故障，修 |
| 6 | 删除确认结果 | 终端直出 `{"type":"execution_failed","message":"..."}` 原始 JSON（多行转义） | P1 内部协议泄漏到界面，修 |
| 7 | 确认/拒绝后 | `warn: 工具 bash 连续失败 3 次，评分 -45` —— 用户主动取消也算失败 | P2 误判影响工具健康度，修 |
| 8 | 权限拒绝路径 | 3 条 `warn:`（PermissionManager / PermissionCheckingInterceptor / McpToolRegistry）带 RequestId GUID | P2 内部诊断污染，修 |
| 9 | 权限拒绝结果 | 策略拒绝没有错误码，落成 `execution_failed` 而不是 `permission_denied` | P2 分类错误连带 #5/#7，修 |
| 10 | 工具失败结果 | 整段 JSON 原文糊到终端（含 `Error: ` 前缀导致 JSON 识别失败） | P1 错误信息不可读，修 |
| 11 | `/brief on extra`、`/simple extra`、`/vim bogus`、`/assistant bogus`、`/fast bogus`、`/proactive bogus`、`/voice bogus` | 先报「未知参数」，紧接着又打印一遍状态块，像是参数生效了 | P2 非法参数语义混淆，修 |
| 12 | `/fast`（未设主模型） | 只输出「快速模式: 已禁用 (当前模型: 未设置)」，不说怎么办 | P3 空状态缺引导，修 |
| 13 | `/trust remove D:\other` | 「未知参数: D:\other」——像参数写错，实际是该命令只认当前工作区 | P2 文案与真实行为不符，修 |
| 14 | `/statusline off` 后 `/statusline format <模板>` | 提示「格式已保存」，但状态栏仍禁用，用户以为坏了 | P2 缺生效条件提示，修 |
| 15 | `/sandbox-toggle status`（Windows） | 列表末尾仍写「使用 /sandbox-toggle on 启用沙箱」，照做必然失败 | P2 指引不可执行，修 |
| 16 | `/tag add a b` | `a b` 被存成一个标签 | 既有语义（标签允许含空格），未改 |
| 17 | `/statusline format {{cwd}}` | 报「未知变量: {{cwd}」 | 排除：输入本身带双花括号，不是截断 bug |
| 18 | `rm -rf ./probe-delete`（Auto 模式） | 被 `DangerousCommandProtectionMiddleware` 硬拒绝，二阶段确认在主路径不可达 | 安全边界观察项，未改（见 §5） |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 预期结果没有「不算故障」的统一判据 | `ToolErrorCode.IsExpectedOutcome`（PD* / PR001-002 / CNL001-003）；管道崩溃快照选择器、健康评分中间件都改判为预期结果 | `ToolErrorCodeTests`（新增 14 例）、`DeletionConfirmNodeTests` |
| 删除确认沿用 `execution_failed` | `BashDefenseService` 改 `PermissionRequired` + `PermissionRequiredPendingConfirmation`（JSON `permission_required` / PR002） | `DeletionConfirmNodeTests` |
| 策略拒绝不带错误码 | `ToolExecutionContext.Deny()` 在缺码且 `PermissionDenied` 时补 `PermissionDeniedByPolicy`（PD001） | `ToolErrorCodeTests` |
| 错误格式器只会原样透传 | 重写 `ToolErrorFormatter`：`<tool_use_error>` 标签 + 统一 JSON（源生成反序列化）；只输出 message 与去重建议；剥离 `Error: ` 传输前缀；`Suggestions` 空安全 | `ToolErrorFormatterTests`（9 例，含前缀与 null 建议） |
| 命令层不裁剪工具结果 | `ConsolePresentationAdapter.ShowToolResult` 接格式器，成功 10 行 / 失败 25 行，尾部标注「共 N 行」 | 真机删除确认 19 行完整输出 |
| 错误展示上限 15 行 | `CliEventConsumer` 提到 25 行 | 真机 `after-del4` |
| 确认首轮文案缺状态 | 改「删除操作需要二阶段确认（第一轮）— 命令未执行，目标仍在。」 | `DeletionConfirmNodeTests` |
| 三处权限拒绝用 Warning | `PermissionManager`、`PermissionCheckingInterceptor`、`PermissionCheckMiddleware` 降为 Debug | 真机 `after-denied2` 无 `warn:` |
| Toggle 子类拒绝参数后仍由基类打印状态 | `ToggleCommandBase.OnDefaultAsync` 改 `Task<bool>`，拒绝返回 false；7 个子类（brief/simple/vim/assistant/fast/proactive/voice）同步 | `SimpleCommandTest`、`BriefCommandTest`、`FastCommandTest`、`VoiceCommandTest`、`AssistantCommandTest` |
| `/fast` 空模型无引导 | 无主模型时提示「先设置主模型: /model <model-id>；之后再 /fast on」 | `FastCommandTest` |
| `/trust remove` 文案误导 | 改「/trust remove 不接受参数（收到: X）—— 它只操作当前工作区: <cwd>」+ 换目录提示 | `TrustCommandTest` |
| `/statusline format` 未提示生效条件 | 保存后若 `statusline.enabled != true`，追加「状态栏当前已禁用，格式已保存；/statusline on 后生效」 | `StatuslineCommandTest` |
| 平台不支持仍给启用指引 | `SandboxToggleCommand` 改为「本平台无法启用沙箱（{原因}）；以下为跨平台保留能力」 | `SandboxToggleCommandTest` |
| `/review` 丢弃流式输出 | 聚合 `SendMessageStreamAsync` 文本一次性打印；空/兜底输出提示 `/status` 排查 | `Execute_StreamEmitsChunks_PrintsReviewText`、空流用例 |
| `/execute` 编译失败正文原样打印 | `FormatDetail` 只留首行 `[CMPxxx]` 摘要 + 含 `": error "` 的行，去重、去 `[proj.csproj]` 尾、去沙箱临时目录；成功/异常两条返回路径都走它 | `Execute_CompilationFailure_DropsMsBuildNoise`、`Execute_CompilationFailureReturnedAsResult_StillDropsMsBuildNoise` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 预期结果判定 `IsExpectedOutcome` | 管道崩溃快照、工具健康评分 | 是 | 真机删除确认与策略拒绝均无 `[CrashStore]`、无「连续失败 N 次」 |
| 删除确认错误类型/错误码 | `/bash` 删除二阶段确认 | 是 | 真机 `after-del4`：19 行完整确认消息，含 ✅ 确认码 / ❌ 拒绝 / ⚠️ 更安全做法 |
| 二阶段确认闭环 | 同上 | 是 | 真机 `after-del5`：第二轮带 `argv_hash` 原样重试 → exit 0，`probe-delete` 已删除（`Test-Path` False） |
| 策略拒绝补 PD001 | `/bash` 危险命令拦截 | 是 | 真机 `after-denied2`：单行「文件删除操作已被阻止（Shell rm 命令）…Move-Item…」，无 JSON、无 warn |
| 错误格式器统一入口 | CLI 工具结果展示、事件消费 | 是 | 真机失败结果只显示 message + 建议，不再出现原始 JSON |
| 删除确认文案 | 同上 | 是 | 真机首轮含「命令未执行，目标仍在」 |
| 权限拒绝日志降级 | 权限中间件 | 是 | 真机拒绝路径 0 条 `warn:` |
| Toggle 家族拒绝不打印状态 | 7 个开关命令 | 是 | 真机 `m01..m05`：仅「未知参数 + 用法」；`/vim bogus`、`/assistant bogus` 同 |
| `/fast` 空模型引导 | `/fast` | 是 | 真机 `m03`：「先设置主模型: /model <model-id>」 |
| `/trust remove` 新文案 | `/trust` | 是 | 真机 `m06`：说明只操作当前工作区并给出 cwd |
| `/statusline format` 生效提示 | `/statusline` | 是 | 真机 `n01`/`n02`：`off` 后保存模板追加「状态栏当前已禁用…/statusline on 后生效」 |
| 沙箱平台分支文案 | `/sandbox-toggle` | 是 | 真机 `n03`：「本平台无法启用沙箱（Windows 不支持原生沙箱…）；以下为跨平台保留能力」 |
| `/review` 输出回显 | `/review` | 是 | 真机 MockServer 剧本：输出模型审查正文；空流提示「未生成审查结论（模型或网络不可用）」 |
| `/execute` 编译失败裁剪 | `/execute` | 是 | 真机 `o01`：`代码执行失败: [CMP003] 编译失败:` + 单行 `Program.cs(1,9): error CS0029…`，无还原行/耗时/临时目录/重复行 |

## 4. 统一验证

```text
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1
→ [build] 通过：239 个项目，用时 00:14.48
→ 全量日志 0 条 error / 0 条 warning
```

> 首次全跑被本机残留的 `JoinCode.OpenAI.MockServer`（走查时启动）锁住 DLL，只报 `MSB3021/MSB3027` 文件锁；结束该进程后重跑通过，无任何编译错误。

```text
Abs.Ai.Tests                  → 113/113
Hands.ToolHandlers.Tests      → 736/736
Guard.Hooks.Tests             → 676/676
Composition.Tests             → 1487/1487
```

> `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 首跑失败，根因是本机 `jcchub` 进程在跑：`HubCredentialProbe` 如实拿到「deepseek 凭据已被上游拒绝」。结束该进程后该用例通过，与本次改动无关。

真机探针（隔离 `JCC_APP_DATA_FOLDER`，模型侧走 OpenAI MockServer 剧本）：

```text
/execute int x = "not-int";   → 代码执行失败: [CMP003] 编译失败: / Program.cs(1,9): error CS0029…（2 行）
/review                       → 模型审查正文（不再只有「正在审查...」）
rm -rf ./probe-delete（bypass）→ 19 行确认消息，含确认码 #BCCCD6、拒绝方式、更安全做法，无 [CrashStore]、无 warn、无 JSON
   第二轮带 argv_hash 重试        → exit 0，目录已删除
rm -rf ./probe-delete（Auto）  → 单行「文件删除操作已被阻止（Shell rm 命令）…Move-Item…」，无 warn
/brief on extra               → 仅「未知参数: on extra / 用法」，不打印状态
/simple extra                 → 同上
/vim bogus                    → 仅「未知参数: bogus / 用法」
/assistant bogus              → 同上
/fast                         → 「先设置主模型: /model <model-id>；之后再 /fast on」
/trust remove D:\other        → 「不接受参数（收到: D:\other）—— 它只操作当前工作区: <cwd>」+ 换目录提示
/statusline off → format      → 保存成功并追加「状态栏当前已禁用，格式已保存；/statusline on 后生效」
/sandbox-toggle status        → 「本平台无法启用沙箱（Windows 不支持原生沙箱…）；以下为跨平台保留能力」
```

## 5. 残余

- **删除二阶段确认在默认路径不可达**：`--trust`/Auto 模式下 `DangerousCommandProtectionMiddleware` 先一步硬拒绝 `rm -rf`，用户永远见不到确认流程；只有 `bypass` 或 Ask 模式批准后才触发。这是安全边界问题，需产品拍板「默认是否允许进入确认流程」，本轮只记录不改策略。
- `/tag add a b` 把 `a b` 存成单个标签：标签允许含空格是既有语义，未改。
- `/execute` 裁剪规则基于 `": error "` 行匹配；若将来 `dotnet build` 输出格式变化（如 `error CSxxxx` 无位置前缀），需要同步调整。
- 走查用的 OpenAI MockServer 与 `jcchub` 会在本机留下进程，跑全量测试前必须先结束，否则会出现假失败（本轮已踩）。
- 本轮顺手修掉两颗 CI 地雷：`Host.Tests` 里断言 `/trust remove` 旧文案的用例（改文案必须同步）、`SubAgentOutputTruncatorTests` 里写死日期 `20261207` 当「未过期」样本的用例（保留期 7 天，恰在 12-14 当天翻成过期，属存量定时炸弹）。
- 本地未跑全量测试集（按交接约定交给 PR CI），因此这两颗地雷是 CI 首次暴露后才修的；后续改命令文案请先 `Grep` `test/unit/host.tests` 里的旧字符串。