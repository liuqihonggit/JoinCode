# ADR 0174: 功能开关门面分层 — 跨层开关下沉 abstractions，TUI 显示开关留在渲染宿主

> 根因：DSG055 把「JccFeatureFlags 门面迁移」登记为待决策：既有门面位于 native_tui/src/NativeTui.Core，而 NativeTui.Core.csproj 刻意保持零 ProjectReference（自研渲染框架自包含）。跨层开关（如 JCC_DTOT）的消费方在 modules/，不能反向依赖 TUI 程序集，于是出现了「开关无处安放」的僵局。
> 触发条件：涉及「功能开关门面分层 — 跨层开关下沉 abstractions，TUI 显示开关留在渲染宿主」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态: **accepted**（2026-12-01 落地：跨层门面 + 枚举、TUI 显示开关更名、D-ToT 改走统一门面）
- 日期: 2026-12-01
- 决策者: AI
- 上游: [DSG055 §8.5](../../../proposed/design/DSG055-D-ToT确定性前置检查与提示词yml化设计.md)
- 影响面: `Abstractions.Primitives.Configuration`（新增门面）、`NativeTui.Core`（显示开关更名）、`NativeTui.Host`（诊断行）、D-ToT 前置检查中间件

## 0. 要解决的问题

DSG055 把「`JccFeatureFlags` 门面迁移」登记为待决策：既有门面位于 `native_tui/src/NativeTui.Core`，而 `NativeTui.Core.csproj` 刻意保持**零 ProjectReference**（自研渲染框架自包含）。跨层开关（如 `JCC_DTOT`）的消费方在 `modules/`，不能反向依赖 TUI 程序集，于是出现了「开关无处安放」的僵局。

## 1. 备选方案

| 方案 | 做法 | 结论 |
|---|---|---|
| A. 链接源文件 | `NativeTui.Core` 用 `<Compile Include=...>` 链接 abstractions 里的门面文件 | **否决**：同名类型会同时存在于 `NativeTui.Core` 与 `Abstractions.Primitives.Configuration` 两个程序集，`NativeTui.Host` 同时引用二者时必然 CS0433 类型二义 |
| B. Core 引用 abstractions | `NativeTui.Core` 加 ProjectReference | **否决**：破坏「零 ProjectReference」的刻意设定，让渲染框架被配置层绑架 |
| C. 按层次拆分（采纳） | 跨层开关门面 + 枚举放 abstractions；TUI 显示开关改名 `TuiDisplayFlags` 留在 Core | **采纳**：零依赖不变、无同名类型、职责边界与「跨层 vs 渲染局部」一致 |

## 2. 决策

1. **跨层门面唯一真相源**：`JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags` + `JccFeatureFlag` 枚举。枚举只登记跨层开关（当前 `DToT`、`DebugLog`），每项的默认值与正/反环境变量集中在门面内，禁止散落 ad-hoc `GetEnvironmentVariable` 布尔判定。
2. **TUI 显示开关降级为局部配置**：原 `NativeTui.Core.JccFeatureFlags` 更名 `TuiDisplayFlags`，只保留鼠标追踪 / hover / 点击展开三项——它们只影响渲染与输入泵，不构成跨层能力，明确不属于 AGENTS.md「功能开关」所指的跨层开关。
3. **消费方归位**：D-ToT 中间件改用 `JccFeatureFlags.DToTEnabled`（原内部 `DToTFeatureSwitch` 归档）；`NativeTui.Host` 的诊断行用 `JccFeatureFlags.DebugLogEnabled` + `TuiDisplayFlags.*`。
4. **fail-open 语义保留**：`JCC_DTOT` 未设置=启用，显式 `0/false/no/off` 才关闭；无法识别的值按默认处理，避免拼错误杀功能。

## 3. 后果

- 新增跨层开关只需在 `JccFeatureFlag` 加成员 + 门面加一行映射，消费方不再各自解析环境变量。
- `NativeTui.Core` 保持零 ProjectReference；两个门面名字不再冲突，Host 侧 `JccFeatureFlags` 与 `TuiDisplayFlags` 各司其职。
- 验证：`JccFeatureFlagsTests` 18 项（默认值 / 真假值矩阵 / 非法值 fail-open / 未知开关抛错）；`NativeTui.Tests` 3399 项全绿（显示开关行为不变）；D-ToT 51 项、Clock 管道 7 项绿。
