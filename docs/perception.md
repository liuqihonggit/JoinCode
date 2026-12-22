# 感知能力与开关

> jcc 在完成任务时不仅看当前这一句话，还会通过**感知工厂**观察环境、流程和后台任务，把真正有用的变化压缩成一段有边界的摘要交给 AI。本文说明当前能力、开关和演进方向。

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
| L2 独立进程实时感知 | 演进方向 | 常驻进程持续实时采集事件；AI 可以把需要持续观察的感知任务存入工厂，由事件流按需唤醒/推送；接入时仍只走感知工厂与统一开关 |

> 当前版本默认运行在 L1；L2 是后续升级方向，尚未作为开箱默认能力。无论哪一层，快路径都不得等待慢源。

## 3. 开关（环境变量）

全部感知开关都是二值开关（`1`=开，`0`=关），默认值如下：

| 开关 | 环境变量 | 默认 | 作用 |
|---|---|---|---|
| 总开关 `Perception` | `JCC_PERCEPTION` | 开 | 关闭后不创建感知 Session、不注入、不写感知台账 |
| `SituationPerception` | `JCC_SITUATION_PERCEPTION` | 开 | 流程/环境/意图状态机感知 |
| `BackgroundPerception` | `JCC_BACKGROUND_PERCEPTION` | 开 | 后台任务统一感知（运行中句柄、失联必达、查看入口） |
| `PerceptionRecommendations` | `JCC_PERCEPTION_RECOMMENDATIONS` | 关 | 结构化推荐卡与 `PERCEPTION_DECISION` 决策协议；关闭退回纯文本事件 |
| `PerceptionLedger` | `JCC_PERCEPTION_LEDGER` | 开 | 感知条件/投递/决策/执行台账 |
| `PerceptionExperiments` | `JCC_PERCEPTION_EXPERIMENTS` | 关 | 推荐卡 A/B 实验分流与曝光 |

父开关关闭时子开关自动失效：例如 `JCC_PERCEPTION=0` 时，即使 `JCC_BACKGROUND_PERCEPTION=1`、`JCC_PERCEPTION_RECOMMENDATIONS=1` 也不会生效；`JCC_PERCEPTION_RECOMMENDATIONS=0` 时 `JCC_PERCEPTION_EXPERIMENTS=1` 不会生效。

> `EnvironmentInbox`、`LongTaskPump`、`ToolWatchdog` 也影响环境/长任务/看门狗感知 provider，但它们同时控制感知工厂之外的功能，因此保留独立开关；完整定义见 [reference/params.md](reference/params.md)。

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
  - 常规编译与单测同时覆盖开关父级级联和推荐/决策/台账链路。