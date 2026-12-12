# TASK218 真实用户走查第十四批（非交互命令输出净化与诊断环境变量）

- 状态：已完成（2026-12-12）
- 走查面：`jcc -p "/help ..."` / `jcc -p "/model"` 等非交互斜杠命令的 stdout 噪声。
- 起点基线：`e279b5aac`（TASK214 斜杠命令专项合并后）。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|-----------|------|------|
| 1 | `jcc -p "/help model"` 应只输出命令结果 | 结果尾部仍打印 `[AI对话结束]` / `[EXIT]` 生命周期行，看起来像执行了一次 AI 回合 | P2（输出噪声） | 已修 §2-1 |
| 2 | `jcc -p "/model"` 启动阶段不应被模型列表 401 警告污染 | 命令前出现 `warn: [ModelListFetcher] ... deepseek(401 凭据无效或已过期)`，与命令本身无关 | P2（输出噪声） | 已修 §2-2 |
| 3 | `/doctor` 的「环境变量」应覆盖当前实际供应商 | 只列 OpenAI/Azure/Anthropic，deepseek 唯一有 Key 却不在清单里，用户无法从诊断页确认 | P2（诊断缺项） | 已修 §2-3 |

## 2. 修复明细

### 2-1 非交互斜杠命令不打印 AI 生命周期行

`NonInteractiveExecuteStep` 复用 `SlashCommandInput.IsCommandInput` 判定：斜杠命令成功完成后不再输出 `[AI对话结束]` 与 `[EXIT]`，命令结果保持干净；真实聊天回合保持不变。

### 2-2 401/403 模型目录失败降为 Information

`ModelListFetcher` 汇总失败时区分「纯凭据失败」与「网络/协议失败」：纯 401/403 用 `LogInformation`（真正的聊天请求会给出可操作错误），其他失败仍 `LogWarning`。因此 `jcc -p "/model"` / `/help` 不再被无效 Key 的目录告警刷屏。

### 2-3 `/doctor` 环境变量覆盖全部内置供应商

`DoctorCommand` 的 `[环境变量]` 增加 DeepSeek / SenseNova / Zhipu / Agnes，覆盖当前实际可能使用的供应商，避免唯一有 Key 的 deepseek 在诊断页上不可见。

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 斜杠命令生命周期行抑制 | `NonInteractiveExecuteStep` | ✅ | ✅ 真机 `jcc -p "/help model"` 无 `[AI对话结束]`/`[EXIT]`，仅输出命令详情 |
| 401 模型目录日志降级 | `ModelListFetcher` | ✅ | ✅ 真机 `jcc -p "/model"` 无 `warn: ModelListFetcher`；`ModelListFetcherTests` 10 passed |
| `/doctor` 环境变量补全 | `/doctor` 环境变量段 | ✅ | ✅ `DoctorCommandTest` 7 passed；真机 `/doctor` [环境变量] 将显示 DeepSeek API Key 状态 |
| 编译 | JoinCode / Slash | ✅ | ✅ 0 警告 0 错误 |

## 4. 残余

- 网络故障导致的模型目录失败仍保留 Warning（这是用户需要知道的环境问题）。
- `/model` 在未登录 TUI 中仍被登录门拦截（策略未改，见 TASK214 §5）。