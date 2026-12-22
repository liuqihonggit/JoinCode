# 0200. TaskCompletionSource 一律异步续体：生产代码禁止裸构造（统一 TcsFactory / 显式 RA option）

> 根因：TaskCompletionSource.SetResult/TrySetResult 默认会在调用线程上同步内联执行等待者续体（TaskCreationOptions.None 时不经调度器）。FIX006 实证后果。
> 触发条件：涉及「TaskCompletionSource 一律异步续体：生产代码禁止裸构造（统一 TcsFactory / 显式 RA …」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-09；FIX006 真机根因取证后定规，同批完成全仓 86 处迁移）
- 日期：2026-12-09
- 决策者：项目负责人（FIX006 根因复盘：裸 TCS 续体内联劫持 Actor 消费线程）
- 关联：[FIX006](../../fix/FIX006-插件加载续体内联劫持插件管理器消费线程.md)（根因取证）、[0060](0060-asynclock-sync-trylock-fireandforget-deadlock.md)（锁内 SetResult 局部规则）、[0155](0155-unified-fire-and-forget-infrastructure.md)（in-flight 守卫）
- 影响面：全仓生产代码（37 文件 86 处已迁移）；门禁 `non_deliverables_tools/scripts/Verify-NoBareTaskCompletionSource.py`

## 1. 背景

`TaskCompletionSource.SetResult/TrySetResult` 默认会**在调用线程上同步内联执行等待者续体**（`TaskCreationOptions.None` 时不经调度器）。FIX006 实证后果：

- `PluginManager` 的 Reply 裸 TCS 在 Actor Handle（串行消费栈）上 `SetResult` → AskAwait 续体被内联 → `WhenAll` → `ConfigureAsync` 后续 → 下一模块启动 → 插件 bootstrap 依次内联到同一调用栈；
- 整条应用启动链**劫持了 Actor 消费循环**，mailbox 停止消费 25s+，dream/code-index 插件 Ask 固定 10s 超时（`ActorAskDeadlockException`），线程池却全程健康（counters 队列恒 0）——诊断极难。

ADR 0060 已有局部规则（锁作用域内禁止 `TrySetResult`），但未覆盖"Actor 串行上下文 / IO 完成回调 / 关键路径上的 Reply TCS"。项目已存在 `TcsFactory`（`JoinCode.Abstractions.Utils`，创建即带 `RunContinuationsAsynchronously`，此前 64 处在用），但无 ADR 载体、无门禁，新代码持续引入裸构造。

## 2. 决策

### D1 生产代码禁止裸 `new TaskCompletionSource(...)`

所有作为异步信号的 TCS（命令 Reply、事件通道、请求-响应配对、单次等待信号）：

- **优先** `TcsFactory.Create<T>()` / `TcsFactory.Create()`（`JoinCode.Abstractions.Utils`，工程已在 `GlobalUsings.cs` 引入该命名空间）；
- 工程无法引用 utils 时（如 `AsyncLock` 基础库）：显式 `new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously)`。

### D2 门禁零容忍

`Verify-NoBareTaskCompletionSource.py` 扫描生产 C# 源文件（排除测试、生成器、工具、构建产物），发现裸构造即失败（JCC 门禁红线）。测试代码不在门禁范围（见 D4）。

### D3 规则理由：正确性优先于微优化

- 续体内联会把**任意等待者的后续逻辑**塞进 SetResult 的调用栈——等待者数量与内容不可控，等同于把调用方的执行上下文借给未知代码；
- Actor/邮箱/串行管道场景下，直接后果是消费循环停摆或死锁（FIX006、ADR 0060 双重实证）；
- 代价仅一次线程池调度（微秒级），与正确性风险不成比例。

### D4 测试代码不强制（但推荐）

测试内 TCS 多为单线程等待信号（SetResult 与 await 在同一测试上下文），内联无害；门禁不扫 `*_tests/`、`tests/`。测试基建跨用例共享的信号（如 TestProbe 类）按生产代码标准执行。

## 3. 替代方案

| 方案 | 放弃原因 |
|------|----------|
| 只在锁/ Actor 场景局部加 RA（0060 思路扩展到场景清单） | 场景清单不可穷举——任何调用方都可能引发内联劫持；统一规则才能门禁化 |
| 依赖 `ConfigureAwait(false)` 防内联 | 无效：`ConfigureAwait` 控制续体的上下文捕获，不控制 TCS 完成时的同步内联调度 |
| 保留裸构造 + 评审把关 | 评审不可靠且无回归防线；门禁（D2）让规则可执行 |
| 全仓 TCS 统一封装成自定义类型 | 过度设计：BCL 类型足够，工厂 + 门禁已覆盖规则 |

## 4. 落地记录

- 全仓 86 处裸构造迁移（37 文件，7 域）：abstractions 4、cognition 46、llm 20、mcp/perception/services/storage 16；
- 唯一例外（D1 第二条）：`GatewayActor`（AsyncLock 不引用 utils）显式 RA option；
- 门禁脚本默认即检查语义（零参数，命中原样打印文件:行号并非零退出），已接入
  `ci-unit-tests.yml` 静态检查 job（ADR 0197 D2）；
- 历史存量：测试代码 115 处按 D4 保留。
