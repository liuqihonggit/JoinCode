# CLI 参数全表

> ⚠️ 本文件由 `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` 从源码生成，**不要手改**；改命令/参数请改源码特性后重新生成。

`[CliOption]` 共声明 **39** 个参数（声明源：`modules/apps/cli/core/services/CliArg.cs`，参数串常量在 `JccCliArg` 枚举）。

jcc 真正接受的 token = 枚举主值（长名）+ `[CliOption]` 声明的短名；枚举里挂的其它别名不会生成解析分支。（与 `CliArgParser.g.cs` 分派表的交叉核对是生成器的本地自检——CI 门禁在无编译产物的干净检出上运行，本页文案不能随产物是否存在而变；发现漂移才会把清单写进文末。）

## 会话

| 参数 | 别名 | 取值 | 说明 | 环境变量 | 示例 |
|---|---|---|---|---|---|
| `--continue` | -c | 开关 | 继续最近的会话（自动选择上次会话） | — | jcc -c |
| `--resume` | -r | `<值>` | 恢复指定会话（按 session-id 或标题关键字） | — | jcc -r abc123 |

## 基础

| 参数 | 别名 | 取值 | 说明 | 环境变量 | 示例 |
|---|---|---|---|---|---|
| `--effort` | — | `<值>` | 设置推理力度 (low/medium/high/max/xhigh/auto/unset) | JCC_EFFORT_LEVEL | jcc --effort high -p "hello" |
| `--file` | — | `<值>` | 从 UTF-8 文本文件读取提示词（多行/含中文，自动去除 BOM） | — | jcc --file prompt.txt |
| `--help` | -h | 开关 | 显示帮助信息 | — | — |
| `--model` | -m | `<值>` | 指定模型 | JCC_MODEL_ID | jcc -m <model-id> -p "hello" |
| `--pipe` | — | `<值>` | 命名管道通信 | — | — |
| `--profile` | — | `<值>` | 指定运行时 Profile（如 base/headless/sdk/ci） | JCC_NODE_PROFILE | — |
| `--prompt` | -p | `<值>` | 非交互模式提示词 | — | jcc -p "解释这段代码" |
| `--reasoning-summary` | — | `<值>` | 设置推理摘要详略 (auto/concise/detailed/none) | JCC_REASONING_SUMMARY | jcc --reasoning-summary auto -p "hello" |
| `--vendor` | — | `<值>` | 切换供应商（自动匹配 settings.json vendor 预设中的同名配置） | JCC_VENDOR | jcc --vendor test-provider -p "hello" |
| `--verbosity` | — | `<值>` | 设置回复详略程度 (low/medium/high) | JCC_VERBOSITY | jcc --verbosity low -p "hello" |
| `--version` | -v | 开关 | 显示版本信息 | — | — |

## 提示词

| 参数 | 别名 | 取值 | 说明 | 环境变量 | 示例 |
|---|---|---|---|---|---|
| `--append-system-prompt` | — | `<值>` | 追加系统提示词（在默认/已加载系统提示词后附加，不覆盖） | — | — |
| `--system-prompt` | — | `<值>` | 替换系统提示词（完全覆盖默认系统提示词） | — | — |

## 权限

| 参数 | 别名 | 取值 | 说明 | 环境变量 | 示例 |
|---|---|---|---|---|---|
| `--allowed-tools` | — | `<值>` | 工具白名单（逗号分隔，如 'Read,Edit,Bash(git:*)'），仅这些工具可用 | — | — |
| `--bypass` | — | 开关 | 跳过所有权限检查（等价于 --permission-mode bypass，仅在受信任环境使用） | — | — |
| `--disallowed-tools` | — | `<值>` | 工具黑名单（逗号分隔），这些工具被禁用 | — | — |
| `--dry-run` | — | 开关 | 试跑模式：只显示将要执行的操作，不实际执行 | — | jcc --dry-run -p "删除文件" |
| `--force` | — | 开关 | 强制执行：跳过权限检查和确认（等价于 --permission-mode bypass） | — | — |
| `--no-confirm` | — | 开关 | 跳过所有确认提示（AI 驱动用，走交互模式但不弹确认框） | — | — |
| `--permission-mode` | — | `<值>` | 设置权限模式 (plan/auto/ask/bypass) | JCC_PERMISSION_MODE | — |
| `--trust` | — | 开关 | 自动信任工作目录 | — | jcc --trust -p "hello" |
| `--yes` | -y | 开关 | 跳过所有确认提示（等价于 --no-confirm，对齐架构指南 AX 模式） | — | jcc -y -p "hello" |

## 诊断

| 参数 | 别名 | 取值 | 说明 | 环境变量 | 示例 |
|---|---|---|---|---|---|
| `--await` | — | `<值>` | 超时自动关闭秒数（超时返回 AwaitTimeout=1234，用于测试诊断卡死） | — | jcc --await 20 -p "hello" |
| `--debuglog` | -d | 开关 | 启用调试日志输出（[WIRE] [STEP] [READY] 等，等效于 JCC_DEBUGLOG=1） | JCC_DEBUGLOG | — |
| `--dump-nodes` | — | 开关 | 输出所有已注册节点列表（诊断用） | — | — |
| `--dump-profile` | — | `<值>` | 输出指定 Profile 的解析结果（诊断用） | — | jcc --dump-profile sdk |
| `--force-interactive` | — | 开关 | 强制交互模式（即使stdin重定向也启用REPL，用于E2E测试） | — | — |

## 输出

| 参数 | 别名 | 取值 | 说明 | 环境变量 | 示例 |
|---|---|---|---|---|---|
| `--format` | — | `<值>` | 输出格式 (text/json/ndjson)；默认由各命令决定 | — | jcc mcp_list --format text |
| `--include-partial-messages` | — | 开关 | 启用部分消息流式输出（仅在 --format ndjson 模式下生效） | — | — |
| `--input-format` | — | `<值>` | 输入格式（stream-json = stdin 逐行读 NDJSON 用户消息） | — | — |
| `--json` | — | 开关 | 结构化 JSON 输出模式（子命令和非交互模式生效，交互模式保持彩色输出） | — | jcc mcp_list --json |
| `--json-schema` | — | `<值>` | 结构化输出的 JSON Schema（会创建 StructuredOutput 工具） | — | — |
| `--non-interactive` | — | 开关 | 强制非交互模式 | — | — |
| `--output-format` | — | `<值>` | 输出格式（SDK 方言别名，等价 --format；stream-json = ndjson） | — | — |
| `--quiet` | -q | 开关 | 静默模式：只输出错误信息，抑制正常输出 | — | — |
| `--replay-user-messages` | — | 开关 | 回显用户消息到 stdout（bridge 会话标题派生用） | — | — |

## 配置

| 参数 | 别名 | 取值 | 说明 | 环境变量 | 示例 |
|---|---|---|---|---|---|
| `--settings` | — | `<值>` | 从文件或内联 JSON 加载 flag settings（优先级高于项目/本地设置，低于 managed policy） | — | jcc --settings ./settings.json -p "hello" |

## 枚举里挂着但 jcc 不解析的名字

下列短名在 `JccCliArg` 枚举中登记为别名，`CliArgParser.g.cs` 却没有分派条目——**文档写它们就是说谎**（TASK185 C1 因此从 README 删掉了 `--force / -f` 的 `-f`）：

- `--force`：`-f` 不会被接受
