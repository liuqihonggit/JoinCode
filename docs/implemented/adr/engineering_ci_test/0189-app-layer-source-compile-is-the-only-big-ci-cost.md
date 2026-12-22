# 0189 - app 层源码编译是 CI 唯一的大成本：按需求拆 job，不跨 job 串行编

> 根因：ADR 0188 落地后，编排串行（246s 空等）被解决，但 run 1584（cache 命中、全绿 27/27、墙钟 373s）的 step 级数据暴露了第二层成本：几乎所有剩余耗时都是"从源码编译 app 层"。
> 触发条件：涉及「app 层源码编译是 CI 唯一的大成本：按需求拆 job，不跨 job 串行编」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-08 文档治理核对：工作流在线运行）
- 日期：2026-12-07
- 类别：engineering_ci_test
- 相关：ADR 0187（组件增量打包）、ADR 0188（Contract Compile 解耦）、PR #888

## 背景

ADR 0188 落地后，编排串行（246s 空等）被解决，但 run 1584（cache 命中、全绿 27/27、墙钟 373s）
的 step 级数据暴露了第二层成本：**几乎所有剩余耗时都是"从源码编译 app 层"**。

| job | 关键 step | 实测 |
|---|---|---|
| `E2E - Mock Server C` | `Build E2E test assembly` / `E2E Tests` | **134s** / 140s |
| `E2E - Mock Server B` | 同上 | 135s / 119s |
| `E2E - Mock Server A` | 同上 | 99s / 74s |
| `Module order (CLI + GUI)` | `Build jcc and the GUI session probe` | **154s** |
| `E2E - MCP + CodeIndex + Smoke` | `Build CLI + MockServer (for smoke test)` | **100s** |

原因不是编译器慢，而是 `app` 层工程（`modules/apps/cli`、`native_tui`、`JoinCode.Engine`、`Hub`、`gh`、
`GitHubClient`）全部 `IsPackable=false`：**没有包可还原，谁需要它谁就得源码编译，而且引用入口工程会把
它的整条依赖链一起拖进来**。`MockServer.E2E.Tests` 只为了 2 个引擎类型 + 3 个 spawn jcc 的用例，
就把 CLI 整条链（`native_tui` 227 `.cs`、`gh` 75、`NativeTui.Host`、`Hub`、`GitHubClient`）编了 **四遍**。

闭包实测（`artifacts/ci-timing/analyze-e2e-closure.py`，packed 模式只算 ProjectReference 边）：

| 入口 | 工程数 | `.cs` 数 |
|---|---|---|
| E2E → CLI（改前） | 16 | **677** |
| E2E → Engine（改后） | 5 | **90** |

## 决策

两条互不依赖的措施，都不改打包模型：

1. **收窄 E2E 的源码引用面**：`MockServer.E2E.Tests` 的 `ProjectReference` 从 CLI 宿主改为
   `JoinCode.Engine`。实际用到的三个类型（`EngineAgentFactory` / `SessionController` /
   `EngineSessionFactory`）全在 Engine 工程内，`TurnDiffService` 经 `Composition → Slash` 的包依赖传递；
   CLI 自身零类型被使用（`global using JoinCode.Entry` 全仓无使用点，一并删除）。
   需要 jcc.exe 的 3 个 spawn 用例改由新增的 `CopyJccHostOutput` 目标从 `artifacts/bin/JoinCode/Debug/net10.0`
   同步进测试输出目录（CI 由 build job 的 `e2e-exes` artifact 提供，本地由 CLI 构建提供），
   `SkipUnchangedFiles=true` 只搬 CLI 独有文件。

2. **一个 job 只编一个宿主**：`Module order (CLI + GUI)` 拆成 `Module order (CLI)`（编 CLI + 4 个
   `--live` 门禁）与 `Module order (GUI probe)`（编探针 + 真机启动核对），两段并行，由 job 名为
   `Module order (CLI + GUI)` 的聚合闸门收口（名称不变，兼容分支保护按名匹配必需状态检查）。
   探针只引用 Engine，CLI 段与 GUI 段产物互不消费 —— 它们串在一个 job 里本来就没有理由。

3. **产物已在 artifact 里就不再编一遍**：`E2E - MCP + CodeIndex + Smoke` 的
   `Build CLI + MockServer (for smoke test)`（实测 100s）纯属重复劳动 —— `setup-test-env`
   已把 `e2e-exes` 解到 `artifacts/bin/{JoinCode,OpenAI.MockServer}`，而 smoke 两步正是在该目录里
   找 `jcc` 与 `JoinCode.OpenAI.MockServer`；`mockserver_smoke.json` 也随产物拷进输出目录。删掉这一步。

## 放弃的备选

| 备选 | 为什么放弃 |
|---|---|
| 新增 Windows job 产出 `windows-exes` artifact，两个 Windows job 下载复用 | 当前两处 Windows 编译是**并行**的（墙钟只付 max(154,100)=154s）；串行成"先编后分发"变成 154+100，反而更慢 |
| 把 Module order 的静态门禁迁到 `Static gates`（少 40s） | 14 个门禁里 6 个真调 `jcc.exe`（`Verify-NodeConsistency` / `PartCatalog` / `ServiceClassification` / `NodeFactoryCoverage` / `Capabilities` / `SlashCommandPolicies`），只有 8 个是纯静态、合计约 8s，搬迁的 diff 风险不值这点收益 |
| 让 E2E 各片下载预编译的测试程序集 artifact | 需要新增一个串行 build job，把这段编译挪到**所有人**前面等，E2E 只是最后一个消费者 |
| 把 app 层（CLI/Engine/native_tui）纳入组件打包体系 | 方向正确、收益最大（约 −790s 机时），但包内没有 apphost、版本恒 1.0.0 无法增量，属独立架构决策，先做本 ADR 的两条 |

## 预期影响

| 指标 | 改前 | 改后（预期） |
|---|---|---|
| E2E 每片 `Build` | 99~135s | 30~40s（× 4 片，机时省约 6min） |
| E2E 分片总时长 | 211~309s | 约 150s（4 片重分桶后） |
| `Module order` 段 | 243s（单 job） | CLI 段约 189s / GUI 段约 87s（并行） |
| `MCP + CodeIndex + Smoke` | 173s（内含 100s 重复编译） | 约 73s |
| 墙钟（run 1584 基线 373s） | — | **约 244s（−35%）** |

## 验收

1. `Module order (CLI + GUI)` 仍出现在检查列表；任一段红时该检查红（聚合闸门语义）
2. E2E 各片 `Build E2E test assembly` ≤ 60s，且 `E2E - Mock Server (sharded)` 仍全绿
3. 3 个 spawn jcc 的 E2E 用例（`ReadOnlySubAgent` / `WriteSubAgent` / `NestedLauncher`）仍绿
4. 普通 PR 墙钟不劣化（"只准更快不准更慢"约束）
5. 槽位数 +1（28 个 job），窗口 job 从 3 个变 4 个，需实测有无排队

## 本地复刻 CI 代码路径的实测（2026-12-07，无法开 PR 时的替代验证）

按 CI 的真实命令在本地跑了一遍（含 `UsePackedComponents=true` + local-feed + 清空陈旧包缓存，
即 `setup-test-env` 的 purge 语义）：

| 验证项 | 结果 |
|---|---|
| 全量打包（`JoinCode.Pack.slnx` build + pack） | 0 错 0 警，129 个 nupkg 刷新到 `artifacts/nuget` |
| 归档 124 个陈旧 `joincode.*` 缓存目录后用 local-feed 还原 | 还原成功（复刻 CI 的 purge 行为） |
| **packed 模式 E2E 构建实际编译的工程** | **7 个**：`Engine` / `PithosDB.Core` / 3 个源生成器 / `Testing.Common` / E2E 本体 —— `native_tui`(227 `.cs`)、`CLI`(119)、`gh`(75)、`NativeTui.Host`、`Hub`、`GitHubClient` **全部消失** |
| `CopyJccHostOutput` | 464 个文件从 `artifacts/bin/JoinCode` 同步进输出目录 |
| Module order 两段构建命令（CLI / GuiSessionProbe） | 各自 exit=0 |
| 4 个 `--live` 门禁真机跑（`Verify-ExplicitOrder` / `CliNodeInheritance` / `ToolGroupNodes` / `ToolSurface`） | 全部 exit=0（三处清单一致、18 组工具、叠加生效） |
| `GuiSessionProbe.exe` 真机启动 | exit=0，`[PROBE] gui 会话建立成功` + 三条中间件顺序链完整打印 |
| packed 产物上复跑 5 个含 spawn jcc 的 E2E 用例 | **5/5 通过**（58~70s） |

结论：CI 侧只剩"实际耗时"这一个未知量，正确性路径已逐段本地跑通。**仍需一次真实 CI 运行**来确认
第 2/5 条（分片耗时、槽位排队）的量化收益。

## 回退

- E2E：把 `MockServer.E2E.Tests.csproj` 的 `ProjectReference` 改回 CLI 并删掉 `CopyJccHostOutput` 目标、
  恢复 `GlobalUsings.cs` 的 `global using JoinCode.Entry`
- Module order：三段 job 合回一个，删除聚合闸门；`ci.yml`/`ci-e2e.yml` 未改动，无需回退
