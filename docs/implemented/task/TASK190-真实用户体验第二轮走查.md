# TASK190 真实用户体验第二轮走查

- 状态：已实施（2026-12-10；对话完整成功受本地 Mock 上游超时限制，见残余风险）
- 起点基线：`208a58cc1`；开始时 `git status --short --branch` 为 `## w1...origin/w1`，无未提交变更；备份 `.xxx/ux-20261210-baseline.bundle` 已 `git bundle verify`。
- 用户中途将 main rebase 到本分支，当前基线 `01b922c64`（TASK189 续批已覆盖中文化/多标签去重）。五处重叠文件逐一融合，保留新版主干且冲突标记/未合并索引已清零；本批不重复改那组文件。
- 依据：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（可用性 → 统一结构 → 易用性/审美）、[ADR 0080](../adr/engineering_ci_test/0080-manual-exe-testing-guide.md)、[ADR 0185](../adr/engineering_ci_test/0185-defense-in-depth-acceptance-method.md)。
- 范围：本批先走 `jcc` 的帮助、非交互提示词、子命令入口及前置参数，再检查可达的斜杠命令输出；不把未操作的全部工具和 GUI 标为通过。

## 任务清单与排序

1. [x] 制定可复用的严格准绳（ADR 0201）：真实入口、原始输出、退出码、失败/边界、诚实披露。
2. [x] 用真实 exe 走首跑与参数/命令入口，按 P0/P1/P2/P3 记录实际症状。
3. [x] 修 P0：提示词误路由、`jcc rg` 找不到卫星 exe；修 P1：共享子命令的前置参数被丢弃，同时保留 tool/rg/gh 的原参数形状。
4. [x] Debug 编译、关键点回归、真实 exe 成功/失败/边界复验；外部 Mock 上游超时单列未验收，不冒充对话成功。

## 走查事实与问题台账

| 顺序 | 真实用户输入/预期 | 当前实际 | 等级 | 处置 |
|------|-------------------|----------|------|------|
| 1 | `jcc -p schema --await 5` 应将 `schema` 作为用户提问，走非交互对话；如无模型也应给配置错误 | 输出了 `{"ok":true,"data":{"properties":[...]},"schema_version":"1"}`，退出码 `0`，把参数值当 `schema` 子命令，提示词没有提交 | P0 | 已修误路由；首个位置参数才识别子命令；完整回合超时未验收 |
| 2 | `jcc --format text mcp_search schema --await 5` 与 `jcc mcp_search schema --format text --await 5` 应等价 | 前置选项版输出 JSON `{"ok":true,"data":[],...}`（exit=0）；后置选项版输出 `搜索 'schema' 结果 (0/373):`（exit=0）；前置 `--format text` 被丢弃 | P1 | 已修共享子命令前置选项；两种形式真实输出已一致 |
| 3 | `jcc -p mcp_search --await 5` 应把 `mcp_search` 当普通提示词 | 实际执行了 `mcp_search` 子命令，stderr `用法: jcc mcp_search <query> [--json]`、退出码 `1`；连错误都指向错误任务 | P0 | 与 #1 同根因，修一个入口边界 |
| 4 | `jcc mcp_search schema --bad-flag` 应拒绝未知选项 | stderr 带 `error: 未知选项 '--bad-flag'` 和 hint，exit=1；原路径已有门禁 | 基线 | 修复后须保留 |
| 5 | `jcc rg 'CliArg' modules/apps/cli/core/services/CliArg.cs --head-limit 1` 应搜索源码 | stderr `错误: 找不到 jcc-rg.exe: D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc-rg.exe`，exit=1；实际 satellite 在 `artifacts/bin/rg/Debug/net10.0/` | P0 | 已修 `JoinCode.csproj` 构建依赖与复制；真机返回 `CliArg.cs:7`、exit=0 |
| 6 | `jcc --trust tool help` 等价 `jcc tool help --trust` | 初步透传全部选项会把 `--trust` 当 tool 动作、stderr `未知动作 '--trust'`，exit=2（修入口过程发现） | P1 | 已修按子命令消费契约保留原形状；真机输出工具用法、exit=0 |
| 7 | 非交互多标签输出和中英混排 | TASK189 #9/#10 曾记为待修；用户 rebase 带来 `01b922c64`，TASK189 续批已记载真机验收：/help 表头去重、/cost 等中文化 | P2/P3 | 已由新版主干解决；本轮保留主干实现，不重复提交同类修改 |

| 8 | `jcc hello`、`jcc -p hi extra` 应说明参数写错 | 修复前 `hello` 静默进入 TUI（等到 `--await` 超时 210），`extra` 被直接丢弃 | P1 | 解析成功后仍有裸位置参数即 `ARG_PARSE_ERROR`、exit=3；结构化模式返回 JSON 错误 |
| 9 | `jcc gh pr edit` 成功后再 `pr view` 读到旧值 | 写入已生效；普通 `pr view` 命中本地 LSM 缓存是预期行为，`--no-cache` 即显示新值（首次编辑本身已成功） | 撤回 | 非缺陷：本地缓存就是设计行为，问题在验证方式，不在 gh/jcc gh |

## 拟议实现面（以调用链实测为准）

```text
docs/implemented/adr/architecture/0201-real-user-experience-priority-and-evidence.md
docs/implemented/task/TASK190-真实用户体验第二轮走查.md
modules/apps/cli/core/commands/core/Program.cs                 # 入口参数/命令边界
modules/apps/cli/core/commands/core/FlatSubCommandRouter.cs    # 仅在需要共用扫描器时
modules/apps/cli/JoinCode.csproj                          # jcc-rg 卫星产物随主构建/发布
test/unit/host.tests/cli/CliEntryRoutingTests.cs           # 已出 bug 的路由回归
```

不改未证实故障的配置、注册表或整个 TUI/GUI。若新走查发现不同根因，先更新台账再扩展到最小消费点。

## 四列验收表（真实结果填写，不能用测试代替真机）

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| 参数值与子命令位置边界 | `jcc -p schema` / `--model mcp_list` | ✅ 首个真正位置参数才当子命令 | ✅ `-m schema --version` 返回 `JoinCode v1.0.0.0`；`-p schema --json --await 25` 返回 `TIMEOUT_AWAIT_DIAGNOSTIC`（exit=210），**不再假成功返回 CLI schema**；完整对话仍未验收 |
| 全局参数前后位置一致 | `--format text mcp_search` / `mcp_search --format text` | ✅ 前置选项给共享子命令透传；tool/卫星保持原位 | ✅ 两种位置均输出 `搜索 'nonexistentquery' 结果 (0/373):`、exit=0；`--trust tool help` 输出用法 exit=0 |
| `jcc-rg` 卫星复制 | `jcc rg` 真正搜索 | ✅ csproj 增项目依赖与 Debug/发布复制 | ✅ 正常 `dotnet build` 后目标目录存在 `jcc-rg.exe/.dll/.deps.json/.runtimeconfig.json`；`jcc rg 'public enum CliArg' ... -n --content` 返回 `...CliArg.cs:7:public enum CliArg {`、exit=0 |
| 已出缺陷处回归守卫 | Host.Tests 中 CLI 路由 | ✅ CliEntryRoutingTests | ✅ Host 聚焦 57/57（含旧 CostCommandFormatTests 兼容新版主干）；`mcp_search query --bad-flag` exit=1；`--bad-option schema` exit=3 |
| 多余位置参数明确失败 | `jcc hello` / `-p hi extra` | ✅ 解析成功后检查残留裸位置参数 | ✅ 均 exit=3；`--json hello` 返回 `ARG_PARSE_ERROR` JSON；`--version` 与 `mcp_search --format text` 零回归 |
| 可用性与输出结构准绳 | 下一轮走查排序/证据 | ✅ ADR 0201 | ✅ 输入—预期—实际—修复—复验台账齐备；未验收路径独立列出 |

## 真机命令与原始关键输出（Debug / Windows / 受控超时）

```text
# 起点版本，修复前
jcc.exe -p schema --await 5
{"ok":true,"data":{"properties":[...]},"schema_version":"1"}
prompt_schema_exit=0          # 错把问题值当 schema 命令；中间对象按有界省略

jcc.exe --format text mcp_search queryunlikelyz --await 5
{"ok":true,"data":[],"meta":{"total_count":0},"schema_version":"1"}
prefix_text_exit=0
jcc.exe mcp_search queryunlikelyz --format text --await 5
搜索 'queryunlikelyz' 结果 (0/373):
suffix_text_exit=0

jcc.exe rg 'CliArg' modules/apps/cli/core/services/CliArg.cs --head-limit 1
错误: 找不到 jcc-rg.exe: D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc-rg.exe
rg_prefix_exit=1

# 用户 rebase 01b922c64 后修复并重编
$ dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore -v:q
已成功生成。
    0 个警告
    0 个错误

$ dotnet test test/unit/host.tests/Host.Tests.csproj -c Debug --no-restore --filter 'FullyQualifiedName~CliEntryRoutingTests|FullyQualifiedName~FlatSubCommandRouterTests|FullyQualifiedName~CostCommandFormatTests' -v:q
已通过! - 失败:     0，通过:    57，已跳过:     0，总计:    57，持续时间: 98 ms - JoinCode.Host.Tests.dll (net10.0)

jcc.exe -m schema --version
JoinCode v1.0.0.0
运行时: .NET 10.0.9

jcc.exe --format text mcp_search nonexistentquery --await 5
搜索 'nonexistentquery' 结果 (0/373):
prefix_search_exit=0
jcc.exe mcp_search nonexistentquery --format text --await 5
搜索 'nonexistentquery' 结果 (0/373):
suffix_search_exit=0

jcc.exe rg 'public enum CliArg' modules/apps/cli/core/services/CliArg.cs -n --content
D:/project/w1/modules/apps/cli/core/services/CliArg.cs:7:public enum CliArg {
rg_success_exit=0

jcc.exe mcp_search query --bad-flag
error: 未知选项 '--bad-flag'
  | mcp_search query --bad-flag
  |                  ^^^^^^^^^^ 未知选项 '--bad-flag'
hint: 可用选项见 jcc --help
mcp_bad_flag_exit=1

jcc.exe --bad-option schema --await 3
错误: Unknown option: --bad-option
使用 --help 查看可用选项。
unknown_prefix_exit=3

# 带真实 Mock 上游的完整对话探针：未通过，不虚报
JCC_ENDPOINT=http://127.0.0.1:18127/v1 JCC_VENDOR=openai JCC_MODEL_ID=gpt-4o OPENAI_API_KEY=<本地模拟值> JCC_DTOT=0 JCC_BACKGROUND_DRAIN_MS=0 jcc.exe --json -p schema --await 25
{"ok":false,"error":{"code":"TIMEOUT_AWAIT_DIAGNOSTIC","message":"--await 25s 诊断超时，进程强制退出","hint":"请增加 --await 的值，或检查是否有卡死操作","retryable":true},"schema_version":"1"}
mock_prompt_schema_exit=210
```

本批验证**成功路径**：子命令输出格式一致、真正搜索文件、`-m schema --version` 不误路由；**失败路径**：未知选项非零退出；**边界路径**：空标准输入搜索无路径报错 exit=1、`--trust tool help` 输出用法 exit=0、带 Mock 对话回合超时 exit=210（见缺口）。

## 未验证路径与残余风险

- 本地 MockServer 在 18127 启动（启动日志 `Server started`），但对话未返回且模型拉取报 `HttpRequestException`；在 25 秒 `--await` 前完整对话未成功，不能声称已核验 LLM 回复或真实请求计数。可能与本机 loopback/Hub/模型目录有关，本批只证明不会走错 schema 子命令。
- NativeAOT/ReadyToRun 发布产物与 Linux/macOS 的 `jcc-rg` 同包路径尚未实测；`CopyJccRgRuntimeFilesToPublish` 仅沿用既有 gh 的 ReadyToRun 复制模式，不代表发布验收完成。
- 交互 TUI、GUI、所有 MCP 工具未做本批全面实际操作，不能由 CLI 焦点验证外推。
- TASK189 续批已在主干完成中文化/多标签去重；本轮融合保留该版，没有重复提交那组文件。
