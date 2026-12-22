# 感知能力与开关

> jcc 在完成任务时不仅看当前这一句话，还会通过**感知工厂**观察环境、流程和后台任务，把真正有用的变化压缩成一段有边界的摘要交给 AI。本文说明当前能力、开关和验收方式。

## 1. 感知工厂做什么

- **唯一入口**：所有环境、流程、后台任务与系统事件感知都从感知工厂装配，统一产出句柄、事件、条件评估和推荐；不会在各个工具里各自偷偷采集。
- **有界注入**：每轮只注入一段 `<perception>` 摘要，零内容不注入；单个感知源超时或失败只降级为“不可用”，不会拖慢或中断主任务。
- **主动 + 被动**：
  - **主动查看**：后台任务句柄带查看入口（如 `tool_task_list` / `tool_task_output`），AI 可按需查看状态与输出；
  - **被动推送**：每轮自动汇总运行中的后台任务，失联等关键事件走必达提示；开启推荐时 AI 可回填 `PERCEPTION_DECISION` 选择查看、等待、继续或忽略。
- **可追溯**：条件是否达标、推荐是否送达、AI 如何决策、工具是否执行，均可写入只追加的感知台账（JSONL）。

## 2. 当前版本的分层

| 层级 | 当前状态 | 说明 |
|---|---|---|
| L0 即时应答快路径 | 设计约束（查看工具已有直接读取） | 同步、毫秒级，不依赖后台进程；查看工具直接读取已就绪状态，快路径不得等待慢源 |
| L1 查询级感知工厂 | 当前默认 | 每次查询创建感知 Session，轮首并行采集各感知源，按单源超时与总预算降级后注入 |
| L2 独立进程实时感知 | 当前默认（子开关 `PerceptionDaemon`） | 独立进程 `jccperception.exe`（与 `jcc` 不同 PID）承接 AI 存入的持续观察任务（watch），按间隔只读评估文件/进程/Git 条件；查询端 `daemon` provider 每轮短超时读取快照，把 watch 句柄、达标必达事件与 `daemon.watches_active` 条件评估映射回感知工厂；daemon 不可达时显式 `[降级] 感知源 daemon`，不阻塞快路径 |

> 当前默认同时运行 L1 与 L2：本地快路径不等待 daemon 启动或网络，daemon 启动由 provider 构建期一次性尝试（带预算），失败只降级并继续主任务；`JCC_PERCEPTION_DAEMON=0` 时工厂不装配 daemon provider、不拉起进程、不注入或记台账。

## 3. 开关（环境变量）

全部感知开关都是二值开关（`1`=开，`0`=关），默认值如下：

| 开关 | 环境变量 | 默认 | 作用 |
|---|---|---|---|
| 总开关 `Perception` | `JCC_PERCEPTION` | 开 | 关闭后不创建感知 Session、不注入、不写感知台账 |
| `SituationPerception` | `JCC_SITUATION_PERCEPTION` | 开 | 流程/环境/意图状态机感知 |
| `BackgroundPerception` | `JCC_BACKGROUND_PERCEPTION` | 开 | 后台任务统一感知（运行中句柄、失联必达、查看入口） |
| `PerceptionDaemon` | `JCC_PERCEPTION_DAEMON` | 开 | L2 独立进程实时感知（自动拉起 `jccperception.exe`、watch 达标必达事件与条件评估）；依赖总开关 `Perception` |
| `PerceptionRecommendations` | `JCC_PERCEPTION_RECOMMENDATIONS` | 关 | 结构化推荐卡与 `PERCEPTION_DECISION` 决策协议；关闭退回纯文本事件 |
| `PerceptionLedger` | `JCC_PERCEPTION_LEDGER` | 开 | 感知条件/投递/决策/执行台账 |
| `PerceptionExperiments` | `JCC_PERCEPTION_EXPERIMENTS` | 关 | 推荐卡 A/B 实验分流与曝光 |

父开关关闭时子开关自动失效：例如 `JCC_PERCEPTION=0` 时，即使 `JCC_BACKGROUND_PERCEPTION=1`、`JCC_PERCEPTION_DAEMON=1`、`JCC_PERCEPTION_RECOMMENDATIONS=1` 也不会生效；`JCC_PERCEPTION_RECOMMENDATIONS=0` 时 `JCC_PERCEPTION_EXPERIMENTS=1` 不会生效。

> `EnvironmentInbox`、`LongTaskPump`、`ToolWatchdog` 也影响环境/长任务/看门狗感知 provider，但它们同时控制感知工厂之外的功能，因此保留独立开关；完整定义见 [reference/params.md](reference/params.md)。

### 独立进程与 AI 感知任务投递（L2）

```powershell
# 查看独立进程健康（未启动会自动拉起 jccperception.exe）
jcc perception daemon status

# 投递持续观察任务（文件出现 / 文件变化 / 文件包含文本 / 指定进程存活 / Git HEAD 变化 / 工作区变脏）
jcc perception watch add --kind file_exists --target D:\work\build\done.flag --subject "等待构建完成" --session "*"
jcc perception watch add --kind file_contains --target D:\work\build.log --value "BUILD SUCCESS" --interval-ms 1000 --ttl-ms 600000
jcc perception watch list [--session <sessionId>]
jcc perception watch remove --id <watchId>
```

- **状态机与清理**：watch 生命周期 `armed → triggered`；TTL 到期自动清理、`remove` 立即清理；daemon 状态持久化到 `{JccDirectory}/perception/daemon/state.json`，重启后恢复未到期 watch；空闲且无活动 watch 时自动退出。
- **只读边界**：条件类型限定为上述六种只读探测，不接受任意 shell 命令；达标事件 `MustDeliver`，条件评估规则 `daemon.watches_active` 写入感知台账。
- **端口与隔离**：默认端口由 `PerceptionDaemon.Port`（43000）与当前 `JccDirectory` 的稳定哈希推导，健康响应携带 `appDataHash`；可用 `JCC_PERCEPTION_DAEMON_URL=http://localhost:<port>` 覆盖端点（测试/手工启动）。

### 常用操作

```powershell
# 关闭全部感知
$env:JCC_PERCEPTION = "0"; jcc -p "检查项目状态"

# 只关闭后台任务感知，其余感知保留
$env:JCC_BACKGROUND_PERCEPTION = "0"; jcc -p "检查项目状态"

# 打开推荐与 A/B 实验（总开关保持开启）
$env:JCC_PERCEPTION = "1"
$env:JCC_PERCEPTION_RECOMMENDATIONS = "1"
$env:JCC_PERCEPTION_EXPERIMENTS = "1"
jcc -p "检查项目状态"

# 排查接线：打印感知诊断日志（关键行以 [PERCEPTION] 开头）
$env:JCC_DEBUGLOG = "1"; jcc -p "检查项目状态"
```

完整参数表见 [reference/params.md](reference/params.md)。

## 4. 为什么可以放心接线

- **每个功能都有开关**：新增感知行为必须挂到 `Perception` 总开关下（或作为带子开关的总开关），写在 `resources/config/feature_flags/flags.yaml`，并有默认值与失败安全值。
- **逐个二值真机验收**：带开关的行为变更必须由 AI 用同一输入分别执行「关闭 → 开启」两次真机，保留两次原始输出/请求/台账并逐项打勾；只测一侧不算验收。
- **静态门禁防遗忘**：
  - `Verify-PerceptionCatalog.py`：YAML 目录、强类型 ID、内嵌资源、工厂构建器映射与“禁止裸写目录字面量”一次性校验；
  - `Verify-FeatureFlagCatalog.py`：开关层级合法（父子无环、父关子不生效、存量单级开关只减不增）；
  - `Verify-JccaRegulation.py`：项目风格条例与架构边界；
  - 常规编译与单测同时覆盖开关父级级联和推荐/决策/台账链路；
  - `Verify-PerceptionDaemonFlow.py`：真机二值验收（关闭→开启、父开关级联、独立 PID、自动拉起、watch 达标注入与台账、降级与清理）；
  - `PerceptionDaemonContractTests`：端口/哈希推导确定性、watch 类型与目录/开关接线属性测试。