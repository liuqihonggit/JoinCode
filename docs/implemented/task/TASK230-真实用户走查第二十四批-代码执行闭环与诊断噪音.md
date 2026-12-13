# TASK230 真实用户走查第二十四批 — 代码执行闭环与诊断噪音

- 起点：`w2 = 66b4ef30b`（PR #1021 合并后，`w2 == origin/main`）。
- 方式：以真实用户身份逐条执行 `/execute`、`/code-index`、`/config`、`/security-review`、`/advisor`、`/reset-config`、`/permissions`、`/analyze`、`/generate`、`/model` 等入口；先收集 15 个候选，再集中修复「命令执行了但用户看不到结果」「内部诊断倒到终端」「非法参数静默生效」三类问题。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 本轮候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `/execute System.Console.WriteLine(1+1);` | 命令只写日志，终端完全无输出，用户以为没执行 | P1 功能闭环断裂，修 |
| 2 | `/execute` 无参数 | 示例 `print('Hello World')` 是 Python 语法，照抄必编译失败 | P2 首次使用误导，修 |
| 3 | `/execute Console.WriteLine("x");` | 编译失败输出 `fail:`、内部堆栈、临时目录路径，最后还兜底成「代码不能为空」 | P1 用户可见错误污染 + 文案错误，修 |
| 4 | `/code-index`（非 Git 目录） | 先打 `warn: CodeIndexer ... 未发现 .git`，再给友好提示 | P2 重复告警，修 |
| 5 | `/code-index`（Git 仓库） | 摘要前输出 9 行 `[code-index] Phase C/D ...` 内部阶段 | P2 内部诊断污染，修 |
| 6 | `/config set bogus.key x` | 友好失败提示后仍打 `warn: 设置写入后回读不一致` | P2 重复噪音，修 |
| 7 | `/security-review`（模型不可用） | 原样输出「抱歉，我无法生成回复。」，没有下一步 | P2 通用兜底当结论，修 |
| 8 | `/advisor off extra` | 整串 `off extra` 被保存成顾问模型，关闭语义丢失 | P2 非法参数静默生效，修 |
| 9 | `/reset-config bogus` | 先弹「确认重置 bogus 配置？」，确认后才发现选项不存在 | P2 破坏性操作确认语义浪费，修 |
| 10 | `/permissions remove agent-x extra` | 多余 token 被丢弃，仍删除 `agent-x` | P2 破坏性操作吞参，修 |
| 11 | `/analyze`（模型不可用） | 只输出「分析代码失败」，无排查路径 | P2 空响应无行动，修 |
| 12 | `/generate`（模型不可用） | 只输出「生成代码失败」，无排查路径 | P2 空响应无行动，修 |
| 13 | `/model`（无可用模型） | 只列「该供应商没有可用模型」，用户不知道下一步 | P3 空状态缺引导，修 |
| 14 | `/thinkback abc/0/-1` | 非法/越界参数静默回落为默认条数 | 已有属性契约「非法默认 1」，未改 |
| 15 | `/goal` 无参数（`-p`） | 非交互下直接创建收集模式 goal | 现有测试明确的启动语义，未改 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `ExecuteCommand` 只 `LogInformation`，未写终端 | 成功结果写回终端；空输出显式提示「执行完成（无输出）」；不再重复套标题 | `Execute_Success_RendersResultToTerminal`、`Execute_SuccessWithoutOutput_ShowsExplicitCompletion` |
| `/execute` 示例沿用 Python `print` | 改为 `System.Console.WriteLine("Hello World");`，元数据声明 C# | `Execute_NoArgs_UsesCompilableCSharpExample` |
| `CodeSandboxMiddleware` 让编译异常冒泡，管道 `Continue` 打 `fail` + 堆栈，`CodeService` 兜底成「代码不能为空」 | 编译失败转为 `context.Result`，携带 `[CMP003]` 正文；命令层裁剪到 4000 字 | `Execute_CompilationFailure_ShowsDetailWithoutInternalStackTrace`；真机无 `fail:` / 调用栈 |
| `CodeIndexer` 非 Git 用 `LogWarning` | 降为 Debug，友好提示由命令层负责 | `CodeIndex.Tests` 795/795 |
| `CodeIndexer.Build` 9 处 `Console.Error.WriteLine` | 统一走 `LogPhase` → Debug 日志，默认终端不再出现 Phase | 真机 `/code-index` 只保留「正在构建 / 构建完成」 |
| `ConfigurationService` 回读不一致用 Warning | 降为 Debug；命令层已明确报告失败原因 | 真机 `/config set bogus.key x` 无 `warn:` |
| `/security-review` 直接打印 ChatService 通用兜底 | 识别兜底并输出「未生成安全审查… /status 检查模型与凭据」 | `Execute_LlmReturnsGenericFallback_ShowsActionableUnavailableHint` |
| `/advisor` 只判断整串是否等于 `off` | 含空白即拒绝，`off extra` 不再落成模型 | `Execute_MultipleTokens_RejectedInsteadOfSavedAsModel` |
| `/reset-config` 先确认后校验范围 | 范围白名单前置校验，非法值不进入确认流程 | `Execute_UnknownScope_DoesNotAskForConfirmation` |
| `/permissions remove` 只校验参数下限 | 多余参数显式拒绝，不删除任何规则 | `Execute_Remove_ExtraArgs_RejectsWithoutRemoving` |
| `/analyze` 原样打印 CodeService 兜底 | 识别空响应/兜底，提示 `/status` 检查模型与凭据 | 真机隔离 appdata（凭据失效） |
| `/generate` 同上 | 同上 | 真机隔离 appdata（凭据失效） |
| `/model` 空列表无引导 | 增补 `/status` 与 `/vendor` 两条排查路径 | 既有 `ModelCommandTest` 全通过（过滤运行 84/84 含相关类） |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `ExecuteCommand` 成功结果回显 | `/execute` | 是 | 真机 `System.Console.WriteLine(1+1);` → `执行结果: / [输出] / 2` |
| 执行示例改为 C# | `/execute` 无参、帮助 | 是 | 真机输出 `请提供要执行的 C# 代码，例如: /execute System.Console.WriteLine("Hello World");` |
| 编译失败转结果 | `/execute`、代码沙箱 | 是 | 真机 `Console.WriteLine("x");` → 仅 `代码执行失败: [CMP003] ... error CS0103`，无 `fail:`/`at Core.Skills` |
| CodeIndexer 日志分级 | `/code-index` | 是 | 非 Git：只两行；Git：摘要 + 统计，无 `[code-index]` Phase |
| 配置回读日志降级 | `/config set` | 是 | 真机无 `warn: 设置写入后回读不一致` |
| 安全审查兜底识别 | `/security-review` | 是 | 真机输出「未生成安全审查（模型或网络不可用）；请用 /status …」 |
| 顾问多 token 拒绝 | `/advisor` | 是 | 真机 `off extra` → `未知参数` + 用法，未保存模型 |
| 重置范围前置校验 | `/reset-config` | 是 | 真机 `bogus` → 只输出未知选项与可用列表，无确认提示 |
| 权限移除多余参数拒绝 | `/permissions remove` | 是 | 真机 `agent-x extra` → `未知参数: extra`，未发起删除 |
| 分析与生成兜底引导 | `/analyze`、`/generate` | 是 | 真机均输出「模型或网络不可用 / /status」 |
| 空模型清单引导 | `/model` | 是 | 真机输出 `/status`、`/vendor` 排查路径 |

## 4. 统一验证

```text
dotnet build modules/composition/composition_tests/Composition.Tests.csproj --no-incremental
→ 0 警告 0 错误

dotnet build modules/apps/cli/JoinCode.csproj --no-incremental
→ 0 警告 0 错误

Composition.Tests  相关命令过滤（Execute/Advisor/SecurityReview/ResetConfig/Permissions/CodeIndex）
→ 84/84

CodeIndex.Tests    CodeIndex 过滤
→ 795/795
```

真机探针（隔离 `JCC_APP_DATA_FOLDER`）：

```text
/execute                                      → 示例为 C#，不再出现 print
/execute System.Console.WriteLine(1+1);       → 执行结果: / [输出] / 2
/execute Console.WriteLine("x");              → 代码执行失败: [CMP003] ... error CS0103（无堆栈）
/code-index（非 Git）                          → 正在构建代码索引... / 未生成代码索引...
/code-index（Git）                             → 正在构建代码索引... / 代码索引构建完成 (1548ms)
/config set bogus.key x                       → 注意... / 设置失败...（无 warn）
/security-review                              → 未生成安全审查（模型或网络不可用）；请用 /status ...
/advisor off extra                            → 未知参数: off extra / 用法
/reset-config bogus                           → 未知选项: bogus / 可用选项
/permissions remove agent-x extra             → 未知参数: extra / 用法
/analyze let x = 1;                           → 未生成分析结果（模型或网络不可用）...
/generate hello world                         → 未生成代码（模型或网络不可用）...
/model                                        → （该供应商没有可用模型）/ /status、/vendor 提示
```

- 本批不在本地跑全量；PR CI 跑全量。

## 5. 残余

- `/execute` 编译失败正文仍包含 `dotnet build` 的还原行与临时目录路径；已去掉内部调用栈，下一步可只保留 `error CSxxxx` 行。
- `/brief on extra`、`/simple extra` 在拒绝参数后仍会打印当前状态（非切换）；文字有歧义但状态未被修改，留待统一 `ToggleCommandBase` 状态输出时处理。
- `/review` 无参数在凭据失效时只有「正在审查...」而无结论，根因在流式 ChatService 的上游失败路径，本轮未改。
