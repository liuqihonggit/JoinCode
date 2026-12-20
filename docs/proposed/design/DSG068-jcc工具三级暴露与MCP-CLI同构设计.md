# DSG068 jcc 工具三级暴露与 MCP/CLI 同构设计（定稿）

> 状态：**设计定稿 v4.0 · 已施工并验收（2026-12-20）** · 分支 `w3` · 编号 DSG068（DSG067 已被看门狗篇占用）
>
> 上游：[ADR 0157](../../implemented/adr/cli_jcc/0157-tool-exposure-data-driven-node-cli.md) · [ADR 0168](../../implemented/adr/security_concurrency/0168-cli-tool-central-authorization-and-parameter-policy.md) · [ADR 0180](../../implemented/adr/component_strategy/0180-service-manifest-yaml-single-truth.md) · [ADR 0220](../../implemented/adr/component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)
>
> 演进：v1 硬三级 → v2 MCP/CLI 同构 → v3 双旋钮 → v3.1 修订 → **v4.0 定稿**。按用户 2026-12-20 口径收敛：三级暴露 + 暴露策略全部数据驱动（唯一一份 `tool_exposure.yaml`）+ 单元测试做 YAML↔代码双向契约。原《DSG068 附：工具三级清单（待确认）》的 §1–§3 已并入本文 **附录 A**，该文件删除；本文件是 DSG068 的唯一文本。

***

## 0. 结论（先看这里）

1. **首轮 `tools` 字段恒为 4 个一级工具**：`read` `write` `edit` `bash`（MCP 原生），其他 653 个工具一个都不进。
2. **其余 653 个全部是 CLI**：首轮提示词只写「exe 路径 + 一句用途 + 工具数」，模型按 `<exe> -h` 逐层按需读；提示词里不列工具名、不列参数。
3. **谁能从 `cli` 改成 `mcp`、每个 bot 首轮提示词列哪些 CLI，只写在 `resources/tools/tool_exposure.yaml`**；C# 不硬编码任何工具名、组名或白名单（「不允许 cli→mcp」也是 yml 里的一个值）。
4. **计算收敛到一个组件 `EffectiveTools`**，四个消费方同源：三个 provider 的 `tools` 字段、`ToolsSection` 提示词、`JccMcpServer` 的 `tools/list`、控制提示词的调用通道。
5. **YAML 与代码由单元测试双向锁定**（§8）；默认态服务端断言：LLM 请求的 `request.tools` 工具名集合恰为 `{read, write, edit, bash}`，多一个即失败；`mcp_serve` 的 `tools/list` 由 yml `mcp_serve.exposure` 单独决定（默认 `all` 保持现状，不随模型面一起砍）。

## 1. 术语（唯一口径，全仓通用）

| 词 | 取值 | 含义 | 唯一出处 |
|----|------|------|----------|
| **tier** 层级 | `primary` / `secondary` / `plugin` | 一级 / 二级 / 三级 | `base.yaml` 根、13 组 `node.yaml` 根 |
| **exposure** 暴露 | `mcp` / `cli` | 进首轮 `tools` 字段 / 只进 CLI 目录 + `-h` | `tool_exposure.yaml` |
| **mode** 执行方式 | `local` / `host` / `delegate` | exe 内本地实现 / 转发宿主内核 / 委托独立 exe | `node.yaml` 每个工具条目（已有字段） |
| **工具 id** | 全局唯一字符串 | `base.yaml` 的 id ∪ 13 组 `node.yaml` 的 `tools[].id` | 共 657 个 |

约定：文档、YAML、C#、测试只用上面这组词。旧稿的 `control` 层、`internal` 层、`双旋钮` 一律废止。

## 2. 三级归属（已定）

| tier | 级别 | 数量 | 组成 | 默认 exposure | 允许范围（yml `allowed`） |
|------|------|------|------|---------------|--------------------------|
| `primary` | 一级 | **4** | `read` `write` `edit` `bash` | `mcp` | `[mcp]` 固定不可改 |
| `secondary` | 二级 | **480** | 12 个内建组去掉 4 个一级后的 480 个（含 6 个控制工具） | `cli` | `[cli, mcp]` 可升，仅 `mode: host` 成员 |
| `plugin` | 三级 | **173** | `github` 组（全部 delegate 到独立插件 exe `jcc-gh.exe`） | `cli` | `[cli]` 不允许升 mcp |

对账：

- **4 + 480 + 173 = 657 个唯一 id**（旧稿写 648 是重复计数：`read/write/edit` 也曾列在 `file` 组、`bash` 也曾列在 `shell` 组，本次删除重复登记）。
- 13 组 `node.yaml` 工具合计 **653** = 480 + 173：agent 72、code 32、file 11、git 10、github 173、mcp 25、media 60、search 47、shell 27、slash 97、system 76、tools 18、web 5。
- 注：本次全量重生成补回旧 `node.yaml` 漏列的 13 个既有源码工具（agent 12 / shell 1），并删除 `file` / `shell` 中 4 个一级重复条目，最终 657 是源码现状的唯一口径。
- 执行方式分布：`host` 270 · `local` 210 · `delegate` 173；不经宿主的隔离工具 = 210 + 173 = **383**。
- 逐组、逐工具 id 与权限档见 **附录 A**。

### 2.1 已定决策（原待确认项 + 新问题，全部拍板）

| # | 问题 | 决定 | 理由 |
|---|------|------|------|
| D1 | 三级口径：还有哪些组算三级？ | **只有 `github`**（delegate 到独立插件 exe `jcc-gh.exe`）。`code`/`media`/`git` 等 jcc 自带 exe 组都是二级。三级由 `node.yaml` 根 `tier: plugin` 显式声明，不按名字猜。 | 三级唯一边界是「实现委托给独立插件 exe」；`group_map.yaml` 的 `delegates` 是唯一判据。 |
| D2 | 一级 4 个在 file/shell `node.yaml` 的重复条目 | **删除**：`file` 组去掉 `read`/`write`/`edit`（14→11），`shell` 组去掉 `bash`（27→26）；全量重生成同时补回旧清单漏列的 13 个源码工具（agent 12 / shell 1），最终 agent 72 / file 11 / shell 27。生成器跳过集合 = `base.yaml` 的 id（现算，不写死）。 | 一个 id 只有一个归属；`jcc tool call` 对一级 id 已有明确指引（「是基础工具，不是 CLI 工具节点」）。 |
| D3 | 控制类 6 个工具放哪 | 归 `agent` 组、`tier: secondary`、`mode: host`、默认 `cli`：`enter_plan_mode` `exit_plan_mode` `goal_get` `goal_update` `goal_graph_define` `round_gate`。行为开关原样保留：`JCC_ROUND_GATE` 管闸门、profile `capabilities: goal` 管 goal、plan mode 无开关保持恒开。**不新增 control 层 / control 旋钮**。 | 用户口径：它们是二级工具，只是权限要设计。 |
| D4 | 二级权限三档 | 采用 `allow` / `ask` / `ctl`：allow 194、ask 240、ctl 46（逐工具见附录 A）；`slash` 整组 97 个按 `ask`。 | 见 §6。 |
| D5 | 谁能 cli→mcp | 写在 yml：`tiers.<tier>.allowed`。`primary`=[mcp]；`secondary`=[cli,mcp]；`plugin`=[cli]（github 显式不允许升 mcp）。二级里只有 `mode: host` 的工具能升；点名 `mode: local` 的工具 → 加载期报错；组级 `agent: mcp` = 组内所有 host 成员升 mcp，local 成员保持 cli。 | 规则不藏进代码；配置错误在加载期立刻暴露。 |
| D6 | 不同 bot 不同首轮 CLI | `profiles.<profile>.first_prompt.cli_groups`：`all` 或组 id 列表。四份 profile（base/headless/ci/sdk）都在同一个 yml 里各有条目；显式列表必须是该 profile 已启用 `tool-groups` 的子集（加载期校验）。 | 一个文件看全所有 bot 的差异。 |
| D7 | 全局回退 | feature flag `ToolExposureOverride`（env `JCC_TOOL_EXPOSURE_OVERRIDE`，default `true`）。`false` = 无视全部 `overrides` 与 `first_prompt.cli_groups`，按 tiers 默认值 → 恒 4 个。 | 线上出问题一键回退，不改 yml。 |
| D8 | 提示词要求调用的工具不在首轮 tools（afd90461e 类事故） | 提示词里的调用句式由 `EffectiveTools.InvocationHint(toolId)` 统一生成：`exposure=mcp` → 原生调用；`exposure=cli` → 用 `bash` 执行 `jcc tool call <组> <id>`。`round_gate.yml` 等不手写工具名句式。 | 工具在哪个通道，提示词就说哪个通道；同源。 |
| D9 | `mcp_serve` 的 `tools/list` 是否跟着砍到 4 个 | **不绑定**：`tool_exposure.yaml` 顶格新增 `mcp_serve.exposure: all | model`，默认 `all`（保持现状全量，外部 MCP 客户端能力不退化）；要「服务端也只给 4 个」时改 `model`。 | 模型 tools 字段与对外 MCP 服务端是两个面；不能用同一个集合。 |
| D10 | 权限三档只活在文档里会漂移 | 三档落成数据 `resources/tools/tool_permissions.yaml`（480 条全覆盖，唯一出处）；`policies/*.yaml` 的 `effect` 与 46 个 ctl 的子代理 deny 由它派生；契约测试锁覆盖、计数、ctl 清单。 | 文档和数据不分家；新增 ctl 漏登记会直接红测试。 |
| D11 | 默认值凭直觉定死 | **先测再定**：施工后跑一组基准任务（同一批任务各跑「4 + 全 CLI」与「升 mcp 候选集」两遍），比较轮次、耗时、调用失败率；数据说该升谁，就写进对应 profile 的 `overrides`（零代码）。 | 省下的是每轮固定成本，付出的是运行时探索成本；只有实测能回答净收益。 |

## 3. 唯一配置文件：`resources/tools/tool_exposure.yaml`

```yaml
# jcc 工具暴露策略 — 唯一真相源（DSG068）
# 消费方: EffectiveTools → provider tools 字段 / ToolsSection / JccMcpServer tools/list / 控制提示词通道
# 纪律: 代码不硬编码工具名、组名、「谁能升 mcp」；改这里 + 跑 ToolExposureContractTests 即可。
schema_version: 1

# ① 层级规则：默认暴露方式 + 允许取值范围
tiers:
  primary:
    exposure: mcp          # 一级：首轮 tools 字段（原生）
    allowed: [mcp]         # 固定，不可覆盖
  secondary:
    exposure: cli          # 二级：jcc 内建 CLI 工具（含控制类）
    allowed: [cli, mcp]    # 允许按 profile override 升 mcp（仅 mode: host 的成员）
  plugin:
    exposure: cli          # 三级：独立插件 exe（delegate）
    allowed: [cli]         # 插件 exe 不在宿主内核里 → 不允许升 mcp

# ② 每份 profile（bot）的差异：首轮 CLI 列表 + 升级项
profiles:
  base:
    first_prompt:
      cli_groups: all      # all = 该 profile 已启用的全部 tool-groups
    overrides: {}          # key = 组名或工具 id；value = mcp | cli；值必须在对应 tier.allowed 里
  headless:
    first_prompt:
      cli_groups: all
    overrides: {}
  ci:
    first_prompt:
      cli_groups: all
    overrides: {}
  sdk:
    first_prompt:
      cli_groups: all
    overrides: {}

# ③ jcc 作为 MCP 服务端（mcp_serve）对外 tools/list 的口径 — 与模型 tools 字段解耦
mcp_serve:
  exposure: all            # all = 保持现状（注册表全部工具，外部客户端不受影响）| model = 与模型同集合（4 + overrides）
```

> **为什么 `mcp_serve` 单独一行**：模型请求的 `tools` 字段（jcc 作为 LLM 客户端发出去）与 `mcp_serve` 的 `tools/list`（jcc 作为 MCP 服务端给 IDE / 其他 agent 用）是两个不同的面。外部 MCP 客户端不会用 bash 去发现 CLI，把服务端砍成 4 个等于功能回退。默认 `all` 保持现状；只有明确要「服务端也只暴露首轮 4 个」时才改 `model`。

某个 bot（profile）想更灵活时，只改它那一段，例如：

```yaml
  my-bot:
    first_prompt:
      cli_groups: [agent, file, git, system]   # 首轮只提示这 4 个 exe
    overrides:
      agent: mcp        # Agent 命令（组内 43 个 host 成员）升原生；29 个 local 成员保持 cli
      round_gate: mcp   # 单工具升级
```

### 3.1 加载期校验（fail-fast：配置错 = 启动时报错，不静默忽略）

1. `tiers` 恰有 `primary` `secondary` `plugin` 三个键；每层 `exposure ∈ allowed`、`allowed` 非空、取值 ∈ `{mcp, cli}`。
2. `profiles` 的键集合 == `resources/profiles/*.yaml` 的 profile 名集合（`base` `headless` `ci` `sdk`）；缺一个或多一个都报错。
3. `overrides` 每个 key：先按组名解析，不命中再按全局工具 id 解析；都不命中 → 报错。
4. override 的 value 必须 ∈ 目标 tier 的 `allowed`（例：给 `github` 写 `mcp` → 报错，因为 `plugin.allowed: [cli]`）。
5. value=`mcp`：key 是工具 id 时该工具必须 `mode: host`；key 是组名时组内至少 1 个 `mode: host` 成员（组级升级 = 只升 host 成员，local/delegate 保持 cli）。
6. `first_prompt.cli_groups`：`all` 或列表；列表每项 ∈ `cli_groups.yaml` 的组 id，且 ∈ 该 profile 已启用的 `tool-groups`。
7. `mcp_serve.exposure` 只能是 `all` 或 `model`。
8. 未知键、错误类型一律报错。解析器与 `NodeYamlParser` 同风格：手写 YamlStream 读取，AOT 兼容，不用反射绑定。

## 4. 每件事实只写一次（数据所有权）

| 事实 | 唯一出处 | 消费者 |
|------|----------|--------|
| 一级工具是哪 4 个 + 摘要/参数 | `resources/tools/base.yaml`（根 `tier: primary`，仅 4 条） | BaseToolRegistry、EffectiveTools、ToolsSection |
| 每组含哪些工具、每个工具的 mode | `modules/tools/cli_nodes/groups/<g>/node.yaml`（根 `tier: secondary|plugin`） | CliGroupIndex、EffectiveTools |
| 每组 exe / blurb / 工具数 / tool_ids | `resources/tools/cli_groups.yaml`（生成物，禁止手改） | ToolsSection、CliToolCommand、EffectiveTools |
| 分类 → 组、组 → 委托插件 | `resources/tools/group_map.yaml`（`groups` + `delegates`；删 `internal_tools` 段） | 生成器 |
| 各层默认暴露 + 允许范围 + 各 bot 首轮 CLI + 升级项 + mcp_serve 口径 | `resources/tools/tool_exposure.yaml`（新） | EffectiveTools、JccMcpServer |
| 二级三档（allow / ask / ctl）逐工具归属 | `resources/tools/tool_permissions.yaml`（新） | `Generate-CliToolPolicies.py`（派生 policy effect）、子代理 deny 集、契约测试 |
| 参数权限 effect | `resources/tools/policies/<组>.yaml`（由上一行派生 + 人工收紧） | ADR 0168 授权 broker |
| 子代理 deny 集（46 个 ctl） | `resources/tools/tool_permissions.yaml` 的 `ctl` 列表（派生登记） | 子代理工具域 |

规则：**同一事实只允许出现在上表「唯一出处」一列**；其它文件只能引用或由生成器派生，派生文件由契约测试对账。

## 5. 运行时结构（统一一个入口）

### 5.1 新增文件布局

```text
modules/abstractions/abstractions_primitives_tools/src/cli_nodes/exposure/
├─ ToolExposureManifest.cs      # tool_exposure.yaml 的只读模型 + LoadDefault()/FromText() + §3.1 校验
├─ EffectiveTools.cs            # 唯一运行时解析器：Resolve(profileName) → Mcp / CliGroups / InvocationHint
└─ ToolExposureContext.cs       # 进程级当前 profile 上下文（ProfileManager 启动/切换时发布，provider 解析用）

modules/abstractions/abstractions_primitives_tools_tests/
├─ ToolExposureContractTests.cs # YAML ↔ 代码 契约（§8.1）
└─ EffectiveToolsTests.cs       # 运行时语义（§8.2）

resources/tools/tool_exposure.yaml   # 内嵌资源名 JoinCode.CliNodes.tool_exposure.yaml（与 base.yaml 同程序集）
resources/tools/tool_permissions.yaml # 内嵌资源名 JoinCode.CliNodes.tool_permissions.yaml（二级三档数据）
```

### 5.2 对外形状（命名锁定）

```csharp
public enum ToolTier { Primary, Secondary, Plugin }
public enum ToolExposure { Mcp, Cli }
public enum McpServeExposure { All, Model }

public sealed record EffectiveTool(string Id, string Name, string Summary, ToolTier Tier, ToolExposure Exposure);
public sealed record EffectiveCliGroup(string Id, string Exe, string Blurb, IReadOnlyList<string> ToolIds, int IsolatedCount);

public sealed class EffectiveTools {
    public static EffectiveTools Resolve(string profileName); // 未登记 profile → 抛错
    public static EffectiveTools Resolve(ToolExposureManifest manifest, string profileName,
        IReadOnlyList<string>? enabledGroups = null, bool? overrideEnabled = null); // 显式清单/开关（测试与组合层）
    public static EffectiveTools ResolveCurrent();            // 读 ToolExposureContext（ProfileManager 维护）
    public static string DescribeForProtocol(EffectiveTool tool, BaseToolRegistry registry,
        ToolExecutionPolicy? policy = null);                  // 三 provider 共用描述（一级描述 + 执行位；升级工具用组摘要 + 执行位）
    public IReadOnlyList<EffectiveTool> Mcp { get; }          // 默认恰 4 个：base.yaml 顺序
    public IReadOnlyList<EffectiveCliGroup> CliGroups { get; } // 只含 cli 工具；空组不出现
    public McpServeExposure McpServe { get; }                  // tool_exposure.yaml 的 mcp_serve.exposure
    public ToolExposure ExposureOf(string toolId);
    public string InvocationHint(string toolId);               // 见 D8
}

> `resources/tools/cli_groups.yaml` 每组由生成器写入 `tier`（`secondary` / `plugin`）与 `host_tool_ids`（`node.yaml` 中 `mode: host` 的成员）；`EffectiveTools` 的组级 override 只升 `host_tool_ids`，`ToolExposureContractTests.CliGroupsIndex_MatchesNodeYaml` 对账 `node.yaml ↔ cli_groups.yaml`。
}
```

计算规则（唯一实现，消费方不得自行推导）：

1. `Mcp` = 一级 4 个（tier 默认 `mcp`）∪ 当前 profile `overrides` 命中且合法的 secondary host 成员；顺序 = `base.yaml` 顺序在前，其余按 `cli_groups.yaml` 组序 + `node.yaml` 工具序。
2. `CliGroups` 组集合 = 当前 profile 已启用 `tool-groups`（`PromptToolGroupScope.Enabled`）∩ `first_prompt.cli_groups`（`all` = 不过滤）；每组 `ToolIds` = `cli_groups.yaml` 的 `tool_ids` − 已升 mcp 的 id；`ToolIds` 为空的组整组不出现；`IsolatedCount` 取 `cli_groups.yaml` 的 `local + delegate`（升级只发生在 host 成员，隔离数不变）。
3. `ToolExposureOverride=false`（D7）：跳过 1 的 overrides 与 2 的 `cli_groups`，只按 tiers 默认值 + profile 已启用组计算。
4. 子代理工具域（`CliToolScopeMatcher`）裁剪仍在本组件之后叠加，不改变本组件的输出。

### 5.3 四个消费方（改哪里、改成什么）

| 消费方 | 现状 | 改为 |
|--------|------|------|
| 三个 provider `BuildBaseTools`（`OpenAIQueryService` / `AnthropicQueryService.Request` / `ResponsesQueryService`） | 遍历 kernel 函数，`BaseToolRegistry.Get(function.Name)` 命中即进 `tools` | 仅纳入 `EffectiveTools.Mcp` 中存在的工具（name 集合来自 `Mcp`）；schema 仍取 `function.Parameters`；找不到对应 kernel 函数的 Mcp 条目跳过并记告警（契约测试保证默认态不会发生） |
| `ToolsSection.cs` + `tools.yml` | 直接渲染 `BaseToolRegistry.All`（现 4 个）+ `CliGroupIndex` 全组 | MCP 段 = `EffectiveTools.Mcp`（逐条：id/Name/Summary/执行位）；CLI 段 = `EffectiveTools.CliGroups`（逐组：id/exe/工具数/blurb）；`tool_count`/`isolated_count` 由 `CliGroups` 重算（默认 653 / 383） |
| `JccMcpServer.HandleListToolsAsync` | `_registry.GetAllToolsAsync()` 全部返回 | 按 `EffectiveTools.McpServe` 分两路：`all`（默认）**保持现状全量**；`model` 时只返回 `EffectiveTools.Mcp` 对应条目。`tools/call` 始终走 `IToolExecutionGateway` |
| 控制提示词（`RoundGateSection` / `round_gate.yml` 及任何写死工具名的提示词段） | `{{tool_name}}` 手写 `round_gate`，要求「调用 round_gate」 | 注入 `EffectiveTools.InvocationHint("round_gate")`：默认 cli → 「用 bash 执行 `jcc tool call agent round_gate --choice …`」；升 mcp 后 → 原生调用 |

辅助：`jcc tool base` 改为列 `EffectiveTools.Mcp`（4 + overrides），便于核验。

## 6. 权限（二级三档，复用 ADR 0168）

| 档 | 含义 | 落地 |
|----|------|------|
| `allow` | 只读 / 查询 / 列举 / 搜索 / 预览 / 自我规划（`todo_*`） | policy `effect: allow` |
| `ask` | 变更 / 执行 / 发送，走现有权限管线确认 | policy `effect: ask` |
| `ctl` | 控制面（代理、团队、任务、权限、规划、目标、闸门、定时器）；主代理按现有 effect 放行，**子代理工具域一律 deny** | `effect` 维持主代理现状；46 个 ctl id 登记进现有子代理工具域（ADR 0168 §6 最小权限交集 / `AgentToolRestrictions`），**不新增第四种 effect** |

- `effect` 仍只有 `allow` / `ask` / `deny` 三值（ADR 0168 不动）；`deny` 表示不可用。
- **三档数据化（D10）**：`resources/tools/tool_permissions.yaml` 是 480 个二级工具档位的唯一出处（`secondary: { allow: [...], ask: [...], ctl: [...] }`，合计 194 / 240 / 46）；`Generate-CliToolPolicies.py` 据此把 `ask` 落成各 `policies/<组>.yaml` 的 `effect: ask`（人工收紧的 `deny` 保留），46 个 ctl id 的子代理 deny 集合同样由它派生；契约测试锁覆盖、计数与 ctl 清单。
- **MCP 与 CLI 同权同审**：升为 mcp 的工具也走 `IToolExecutionGateway`，CLI 走 `bash → jcc tool call → broker`，同策略、同审计；「降级为 CLI」不是权限绕过。
- 分布（共 480）：**allow 194 · ask 240 · ctl 46**。

| 来源 | allow | ask | ctl | 小计 |
|------|-------|-----|-----|------|
| agent | 25 | 11 | 30 | 66 |
| code | 19 | 13 | 0 | 32 |
| file | 4 | 7 | 0 | 11 |
| git | 3 | 7 | 0 | 10 |
| mcp | 12 | 13 | 0 | 25 |
| media | 30 | 30 | 0 | 60 |
| search | 39 | 8 | 0 | 47 |
| shell | 10 | 17 | 0 | 27 |
| slash | 0 | 97 | 0 | 97 |
| system | 42 | 23 | 11 | 76 |
| tools | 6 | 12 | 0 | 18 |
| web | 3 | 2 | 0 | 5 |
| 控制类 6（agent 组） | 1 | 0 | 5 | 6 |
| **合计** | **194** | **240** | **46** | **480** |

46 个 ctl 的完整清单与逐工具档位见附录 A.2.4 / A.2。

## 7. 服务端验收（三面，集合断言而非只数个数）

| 面 | 默认（四份 profile 均 `overrides: {}`） | 覆盖 profile（如 `round_gate: mcp` / `agent: mcp`） | `ToolExposureOverride=false` |
|----|------------------------------------------|----------------------------------------------------|------------------------------|
| ① LLM 请求 `request.tools`（OpenAI / Anthropic / Responses） | name 集合 == `{read, write, edit, bash}`，数量 4 | 4 + 合法 mcp overrides，集合精确相等 | 恒 4 |
| ② `mcp_serve` 的 `tools/list` | `mcp_serve.exposure: all`（默认）→ 保持现状全量，与改造前一致；改成 `model` → name 集合 == `{read, write, edit, bash}` | `model` 时随 overrides 变化 | `model` 时恒 4 |
| ③ `--dump-prompts` 的 ToolsSection | MCP 段 4 条；CLI 段 13 组（653 工具 / 383 隔离），每组只有 exe + 一句用途 + 工具数，无工具名 | 升 mcp 的工具从 CLI 段消失；空组不出现；MCP 段随配置 | 4 条 / 全部组 |

真机：`jcc.exe` 指向 mock 服务端跑一轮抓 `[WIRE]`（看 `tools` 数组）+ `mcp_serve --await` 看 `tools/list` + `--dump-prompts` 看 ToolsSection，输出原样贴验收表。

**基准（D11，先测再定默认值）**：同一批代表性任务各跑两遍——A 组「base 默认（4 + 全 CLI）」，B 组「候选集升 mcp（如 `overrides: {agent: mcp}` 或逐个 `todo_*` / `round_gate`）」。记录：轮次、总耗时、工具调用失败/重试次数、`-h` 探索次数。A 组明显吃亏的工具 → 写进 `base.overrides`；两组持平则保持极简默认。基准记录附在本文末尾「验收记录」。

## 8. 单元测试契约（YAML ↔ 代码，双方统一）

### 8.1 `ToolExposureContractTests`（新增，锁 YAML 数据）

| 测试 | 断言 |
|------|------|
| `Base_HasExactlyFourPrimaryTools` | `base.yaml` 根 `tier: primary`；恰 4 条，id 顺序 == `read, write, edit, bash` |
| `NodeGroups_TierMatchesDelegates` | 13 组 `node.yaml` 根 `tier ∈ {secondary, plugin}`；`tier == plugin` ⇔ 组名在 `group_map.delegates`；github=plugin，其余 12=secondary |
| `ToolIds_AreGloballyUnique_657` | base ids ∪ 13 组 `tools[].id` 无重复；总数 657；按 tier 汇总 4 / 480 / 173 |
| `PrimaryIds_NotListedInAnyCliGroup` | `read` `write` `edit` `bash` 不出现在任何 `node.yaml` 的 `tools[]` |
| `ControlTools_LiveInAgentGroup` | 6 个控制工具都在 agent 组 `node.yaml` 且 `mode: host`，且不在 `base.yaml` |
| `Exposure_TiersAreWellFormed` | `tiers` 键 == 三层；每层 `exposure ∈ allowed`；primary=(mcp,[mcp])、secondary=(cli,[cli,mcp])、plugin=(cli,[cli]) |
| `Exposure_ProfilesCoverAllProfiles` | `profiles` 键集合 == `resources/profiles/*.yaml` 的 4 个 profile 名 |
| `Exposure_OverridesAreResolvable` | 每个 override：key 命中组或工具 id；value ∈ 目标 tier.allowed；mcp 目标为 host（组级至少 1 个 host 成员） |
| `Exposure_CliGroupsAreDeclaredAndEnabled` | 每个 profile 的 `first_prompt.cli_groups` 每项 ∈ `cli_groups.yaml` 组 id，且 ∈ 该 profile 已启用 `tool-groups` |
| `Exposure_McpServeIsDeclared` | `mcp_serve.exposure` ∈ `{all, model}`；当前默认值 == `all` |
| `CliGroupsIndex_MatchesNodeYaml` | `cli_groups.yaml` 每组 `tools`/`local`/`delegate`/`tool_ids` 与 `node.yaml` 现算一致（生成物不漂移） |
| `Secondary_CoversEveryNonPluginCliTool_ExactlyOnce` | `tool_permissions.yaml` 三档并集 == 全部 480 个二级 id，两两不交；计数 194 / 240 / 46 |
| `Ctl_MatchesLockedControlPlaneSnapshot` | `ctl` 恰为附录 A.2.4 的 46 个 id；每个 ctl 都登记在子代理 deny 来源中（漏一个即红） |
| `PolicyFiles_ToolLevelAskMatchesAskBandExactly` | `policies/*.yaml` 工具级 `effect: ask` 集合 == `tool_permissions.yaml` 的 ask 档 240 个（slash 组按去前导 `/` 匹配），其余 413 个为 allow |

### 8.2 `EffectiveToolsTests`（新增，锁运行时语义；覆盖用 `FromText` 内联 yml）

| 测试 | 断言 |
|------|------|
| `Resolve_DefaultBase_McpIsExactlyFour` | `Resolve("base").Mcp` 的 id 集合 == `{read, write, edit, bash}`，顺序同 `base.yaml` |
| `Resolve_DefaultBase_NoMcpToolInCliGroups` | `CliGroups` 的 `ToolIds` 不含任何 `Mcp` 成员；13 组，合计 653 工具 |
| `Resolve_OverrideTool_PromotesToMcp` | 内联 `round_gate: mcp` → `Mcp` = 4 + `round_gate` |
| `Resolve_OverrideGroup_PromotesOnlyHostMembers` | 内联 `agent: mcp` → 升 43 个 host 成员（Mcp 共 47）；29 个 local 成员仍在 `CliGroups["agent"]` |
| `Resolve_OverrideLocalTool_Throws` | 内联 `todo_write: mcp`（local）→ 抛错，消息含 `todo_write` |
| `Resolve_OverridePluginGroup_Throws` | 内联 `github: mcp` → 抛错（plugin.allowed 无 mcp） |
| `Resolve_UnknownOverrideKey_Throws` | 内联 `no_such_tool: mcp` → 抛错 |
| `Resolve_KillSwitchOff_IgnoresOverridesAndCliGroups` | flag=false + 有 overrides/cli_groups → `Mcp` 恰 4；`CliGroups` 按 profile 全部启用组 |
| `Resolve_CliGroupsFollowFirstPrompt` | 内联 `cli_groups: [agent, git]` → `CliGroups` 仅 agent、git |
| `Resolve_EnabledGroups_IntersectsCliGroups` | 传入 profile 已启用组集合时，`CliGroups` 与启用组取交集 |
| `Resolve_UnknownProfile_Throws` | `Resolve("no-such-bot")` → 抛错 |
| `InvocationHint_MatchesExposure` | cli → 含 `jcc tool call agent round_gate`；mcp → 原生工具名 |
| `Resolve_McpServeFollowsManifest` | 默认 `McpServe == All`；内联 `mcp_serve.exposure: model` → `Model` |

### 8.3 既有测试调整

| 文件 | 改动 |
|------|------|
| `BaseToolRegistryTests` | Count 10→4；删 `Skip(4)` 控制工具断言；`ToToolDefinitions` 断言 4 条；`round_gate` 已迁出 → 移到 8.1/8.2 |
| `ToolsSectionTests` | 断言对齐 `EffectiveTools.Mcp`（4 条）与 `EffectiveTools.CliGroups`（13 组 / 653 / 383）；受限/空域裁剪用例保持通过 |
| `OpenAIQueryServiceTests` / `AnthropicQueryServiceTests` / `ResponsesQueryServiceTests` | 既有 `BuildBaseTools_*` 测试通过（provider 已改为按 `EffectiveTools.Mcp` 过滤 kernel 函数）；默认四工具集合由 `EffectiveToolsTests` 与真机验收锁定 |
| `JccMcpServerGatewayTests` | 既有 4 条通过；`all` / `model` 两路由真机 stdio `tools/list` 验收（all=387，model=4） |
| `CliGroupIndexTests` | 计数更新：agent 72、file 11、shell 27、合计 653 |

## 9. 施工清单（确认后按序执行，每步编译 + 测试）

| 序 | 文件 | 改动 |
|----|------|------|
| 1 | `resources/tools/tool_exposure.yaml`（新） | §3 全文（四 profile 全 `cli_groups: all`、`overrides: {}`；`mcp_serve.exposure: all`） |
| 1b | `resources/tools/tool_permissions.yaml`（新） | 二级 480 三档数据（allow 194 / ask 240 / ctl 46，逐 id） |
| 2 | `resources/tools/base.yaml` | 根加 `tier: primary`；只留 4 条一级 |
| 3 | 13 组 `node.yaml` + `help.txt` | 根加 `tier:`（github=plugin，其余=secondary）；file 删 read/write/edit、shell 删 bash；agent 增 6 个控制工具（`mode: host`）与 help 条目；全量重生成补齐 13 个漏列工具并重算 `tool_count`（agent 72 / file 11 / shell 27） |
| 4 | `resources/tools/group_map.yaml` | 删 `internal_tools` 段（控制工具已是 agent 组普通成员）；`delegates` 保留（plugin 判据） |
| 5 | `scripts/migrate_mcp_tools_to_cli_nodes.py` | 跳过集合改为读 `base.yaml` id；写出根 `tier:`（在 `delegates` 里=plugin，否则 secondary）；不再读 `internal_tools` |
| 6 | `resources/tools/cli_groups.yaml` | 用生成器重生成（13 组 / 653 工具） |
| 7 | `resources/config/feature_flags/flags.yaml` + `JccFeatureFlags.cs` | 新增 `ToolExposureOverride`（`JCC_TOOL_EXPOSURE_OVERRIDE`，default true，fail_safe true，group behavior）；更新 flags 计数注释 |
| 8 | `cli_nodes/exposure/ToolExposureManifest.cs`（新） | 解析 + §3.1 校验；csproj 声明内嵌资源 |
| 9 | `cli_nodes/exposure/EffectiveTools.cs`（新） | §5.2 计算规则 |
| 10 | 三个 provider `BuildBaseTools` | 改为按 `EffectiveTools.Mcp` 过滤 kernel 函数 |
| 11 | `ToolsSection.cs` + `resources/prompts/sections/tools/tools.yml` | MCP 段 / CLI 段改由 `EffectiveTools` 驱动 |
| 12 | `RoundGateSection.cs` + `resources/prompts/sections/workflow/round_gate.yml`（及任何写死控制工具名的提示词段） | 调用句式改由 `InvocationHint` 注入 |
| 13 | `JccMcpServer.HandleListToolsAsync` | 按 `EffectiveTools.McpServe` 分两路：`all` 全量、`model` 仅 `EffectiveTools.Mcp` |
| 14 | `CliToolCommand.cs`（`jcc tool base`） | 列 `EffectiveTools.Mcp` |
| 15 | `resources/tools/policies/*.yaml`（经 `Generate-CliToolPolicies.py`，数据源 `tool_permissions.yaml`）+ 子代理 deny 来源 | 三档落地：ask 落 `effect: ask`；46 个 ctl id 登记子代理默认不可用；契约测试锁覆盖/计数/ctl |
| 16 | 测试 | §8 全部 + 服务端验收（§7） |
| 17 | 基准（D11） | 按 §7「基准」跑 A/B 两组并在文末附「验收记录」，据数据决定是否调整 `overrides` |

## 10. 不做的事（边界）

- **不新增** control 层、control 旋钮、第四种权限 effect、第二套权限引擎；行为开关维持现状（`JCC_ROUND_GATE` / `capabilities: goal` / plan 恒开）。
- **不改** `jcc-tool-*` exe 内部实现代码：file/shell exe 里 read/write/edit/bash 的本地实现保留但不再登记进 `node.yaml`，`jcc tool call` 不会路由到它们；一级工具走宿主原生。
- **不把** `github` 插件组升 mcp（yml `plugin.allowed: [cli]` 已声明）。
- 「默认 cli 下 `round_gate` 经 bash 间接调用是否稳定」用真机验收观察；不稳时只改 yml：`overrides: {round_gate: mcp}`，零代码。

## 11. 验收记录（2026-12-20）

| 项 | 结果 |
|----|------|
| 提交链 | `f6bb41f55`（清单三级收敛）→ `7016607dc`（权限三档）→ `6c04a4e41`（EffectiveTools/tool_exposure/开关）→ `172b6ac43`（四个消费方改接）→ `69696489e`（ask 落 policy）→ 本文档回填提交 |
| 全仓编译 | `Build-AllDomains.ps1 -Full`：239 个项目通过，零警告（日志 `20261220-225928-full.log`） |
| 门禁脚本 | `Verify-FeatureFlagCatalog.py`（23 开关）、`Verify-ToolGroupNodes.py`（13 组）、`Verify-ToolExecutionPolicy.py`（primary 4 条）、`Verify-ToolParamNames.py`、`Verify-ToolSurface.py`、`Verify-PromptYamlConsistency.py`（88 yml）全部 `[OK]` |
| 契约/单测 | Tools 223/223（含 `ToolExposureContractTests`、`EffectiveToolsTests`、`ToolPermissionsContractTests`、新的 policies↔ask 单测）；Prompts 232/232；Llm 633/633；Mcp 445/445；McpToolDispatch 552/552；CliPermission.Analyzer 13/13；Host 1590/1591（唯一失败 `OnText_InsideQueryScope_StampsQueryId` 单跑通过，并行时序抖动）；Agents 759/760（唯一失败 `BuildTeamNotFoundDiagnostic_ReturnsCorrectStructure` 单跑通过，并行时序抖动）；Composition 1749/1750（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 与本次工具暴露改动无关，为环境 hub 配置差异，单跑同样失败） |
| 工具清单 | 657 唯一 id = primary 4 + secondary 480 + plugin 173；13 组合计 653（agent 72 含 6 控制工具、file 11、shell 27、github 173）；mode host 270 / local 210 / delegate 173；isolated 383 |
| 权限三档 | `tool_permissions.yaml`：allow 194 / ask 240 / ctl 46；`policies/*.yaml` 工具级 effect：ask 240 / allow 413（0 个人工 deny 被覆盖，slash 组 97 条按 ask 落盘）；ctl 46 个已合并进子代理 deny 工具域 |
| `jcc tool base` 真机 | profile=base 输出 4 条：`read(FileRead) / write(FileWrite) / edit(FileEdit) / bash(Bash)`，均 `[Primary/Mcp]` |
| `jcc prompt --section tools` 真机 | MCP 段「始终注册的工具（共 4 个）」逐条列出 read/write/edit/bash；CLI 段「13 个独立 exe（共 653 个工具，其中 383 个不经过宿主直接执行）」，仅组 exe/数量/执行位分布/用途 |
| `mcp_serve` 真机 stdio `tools/list` | 默认 `exposure: all`：387 个注册表工具全量返回；临时改 `exposure: model` 重编译：恰 4 个 `{write, read, edit, bash}`；验证后已恢复 `all` |
| `RoundGateSection` | 改由 `EffectiveTools.InvocationHint("round_gate")` 注入（默认 cli → 「用 bash 执行 `jcc tool call agent round_gate`」；升 mcp → 原生调用）；`round_gate.yml` 参数改为 `invocation`，提示词门禁通过；该段 `InjectOn = AgentMode`，`jcc prompt --section` 不提供直接 dump |
| 基准（D11） | **未跑**：本机无可用模型凭据（状态输出显示 `DEEPSEEK_API_KEY` 被上游拒绝），无法无人值守跑 A/B 两组真实模型任务；默认保持四 profile `overrides: {}`，待有凭据后按 §7 基准流程补测并据数据决定是否升级个别工具 |

***

## 附录 A 全量工具清单（657 个唯一 id）

> 口径同正文 §1–§2：一级 `primary` 4、二级 `secondary` 480、三级 `plugin` 173。权限档（allow / ask / ctl）是二级的定稿值，施工时按 §6 落进 `policies/*.yaml` 与子代理工具域。
>
> 说明：`agent` 组在附录 A.2.2 列 66 个（不含 A.2.1 的 6 个控制工具）；两者合起来即 agent 组 `node.yaml` 的 72 个。

### A.1 一级 primary（4 个）

| id | 运行时名 | 说明 |
|----|----------|------|
| `read` | FileRead | 读取指定路径的文件内容，可按行偏移与行数限制截取 |
| `write` | FileWrite | 创建或整体覆写指定路径的文件内容 |
| `edit` | FileEdit | 在文件中按精确文本查找替换，用于局部修改而非整体覆写 |
| `bash` | Bash | 在 shell 中执行命令，用于系统操作与探索 CLI 工具目录树 |

首轮 `request.tools` 与服务端 `mcp_serve` 的 `tools/list` 只能出现这 4 个（服务端断言，多一个即失败）。

### A.2 二级 secondary 清单（480 个）

#### A.2.0 权限档（定稿）

- **allow** — 只读或无副作用的低风险工具（查询/列举/搜索/预览/自我规划类 `todo_*` 等）：自动放行。
- **ask** — 会变更状态、写文件、执行命令、发消息的工具：需确认（走现有权限管线）。
- **ctl** — 控制面工具（行为控制、子代理/团队编排、权限与配置、定时任务等）：主代理按现有策略可用，**子代理一律 deny**。
- 落地复用 ADR 0168：写进各组 `resources/tools/policies/*.yaml` 的 `effect`（`allow` / `ask` / `deny`），不造第二套引擎；**MCP 与 CLI 两条路径同权同审**，CLI 暴露不是权限绕过。
- 下列档位为**定稿**：按名称语义初判；边界项已拍板——`evaluate_expression` / `send_user_file` 归 `allow`，`slash` 整组归 `ask`。

#### A.2.1 控制类 6 个（原 base.yaml 条目，现归 `agent` 组 · `mode: host`）

| id | 权限档 | 说明 / 现有开关 |
|----|--------|-----------------|
| `enter_plan_mode` | ctl | 进入 plan mode；plan 分类当前不受 capability 治理，无独立开关（恒 on） |
| `exit_plan_mode` | ctl | 退出 plan mode 并提交审批；同上 |
| `goal_get` | allow | 读取目标状态（只读） |
| `goal_update` | ctl | 更新目标状态；受 profile `capabilities: goal` 开关治理 |
| `goal_graph_define` | ctl | 定义目标执行图；受 `goal` capability 治理 |
| `round_gate` | ctl | 轮次闸门；受 `JCC_ROUND_GATE`（on/off/auto）开关治理 |

#### A.2.2 分组清单（474 个）

##### agent 组（66 个；另有 A.2.1 控制类 6 个 → 全组 72 个）｜`jcc-tool-agent.exe`｜plan 模式与步骤编排、子代理控制、worktree 管理

- **allow（只读放行）**（25）：

```text
  get_plan_status, get_plan_history, list_agents, team_get, team_list, team_get_messages
  worktree_list, worktree_status, worktree_find_git, worktree_list_all, task_output, task_list_running
  verify_plan_execution, cron_list, cron_validate, task_list, task_get, task_get_dependencies
  task_can_execute, todo_write, todo_list, todo_update, team_get_speaking_mode, team_get_budget
  team_budget_check
```

- **ask（变更询问）**（11）：

```text
  add_plan_step, approve_plan_step, reject_plan_step, execute_plan_steps, modify_plan_step, remove_plan_step
  complete_step, task_create, task_update, task_set_dependency, task_remove_dependency
```

- **ctl（控制面 · 子代理 deny）**（30）：

```text
  subagent_control, plan_agent, explore_agent, verification_agent, general_agent, guide_agent
  team_create, team_delete, team_add_member, team_remove_member, team_send_message, team_send_direct_message
  team_broadcast, worktree_create, worktree_remove, worktree_cleanup, worktree_merge, task_stop
  task_stop_batch, cron_create, cron_delete, team_set_speaking_mode, team_advance_round, team_speech_choice
  team_mark_offline, team_top_up, team_rejoin_member, team_set_member_model, meeting_apply, team_run_turn
```

注：原 control 六件套中 `round_gate` 等见 A.2.1，不重复列在这里。

##### code 组（32 个）｜`jcc-tool-code.exe`｜notebook 单元格读写/移动/执行、AI 代码工作流

- **allow（只读放行）**（19）：

```text
  notebook_get_cell, notebook_read, mcp_ai_workflow_workflow_analyze_code, recall_list, recall_read, recall_search
  analyze_csharp_code, find_bugs, security_audit, lsp_goto_definition, lsp_find_references, lsp_hover
  lsp_completion, lsp_document_symbols, lsp_workspace_symbol, lsp_goto_implementation, lsp_prepare_call_hierarchy, lsp_incoming_calls
  lsp_outgoing_calls
```

- **ask（变更询问）**（13）：

```text
  notebook_add_cell, notebook_delete_cell, notebook_edit_cell, notebook_move_cell, notebook_change_cell_type, notebook_clear_outputs
  notebook_edit, notebook_create, mcp_ai_workflow_workflow_generate_code, optimize_code, generate_csharp_code, generate_unit_test
  generate_api_controller
```

##### file 组（11 个）｜`jcc-tool-file.exe`｜读写删文件、行级与正则编辑、apply_patch、目录列举、发送文件给用户

> 已扣除 `read` / `write` / `edit` 3 个一级工具（原组 14 → 这里 11）。

- **allow（只读放行）**（4）：

```text
  directory_list, file_snip_lines, file_snip_preview, send_user_file
```

- **ask（变更询问）**（7）：

```text
  file_delete, delete_path, file_edit_regex, file_insert_lines, file_delete_lines, file_batch_edit
  apply_patch
```

##### git 组（10 个）｜`jcc-tool-git.exe`｜status/add/commit/push/pull/log/diff/branch/clone/submodule

- **allow（只读放行）**（3）：

```text
  git_status, git_log, git_diff
```

- **ask（变更询问）**（7）：

```text
  git_add, git_commit, git_push, git_pull, git_branch, git_clone
  git_submodule_update
```

##### mcp 组（25 个）｜`jcc-tool-mcp.exe`｜MCP 连接与认证状态、配置读写、工具列举

- **allow（只读放行）**（12）：

```text
  auth_get_status, mcp_auth_status, mcp_list_tools, list_mcp_resources, read_mcp_resource, mcp_list_prompts
  mcp_remote_list_resources, mcp_remote_read_resource, mcp_remote_list_prompts, mcp_get_prompt, mcp_list_clients, monitor
```

- **ask（变更询问）**（13）：

```text
  auth_refresh, auth_logout, mcp_auth_apikey, mcp_auth_bearer, mcp_auth_basic, mcp_auth_oauth2
  mcp_auth_refresh, mcp_auth_remove, mcp_connect, mcp_disconnect, mcp_disable_server, mcp_enable_server
  mcp_call_tool
```

##### media 组（60 个）｜`jcc-tool-media.exe`｜鼠标键盘与桌面自动化、截图、图像处理

- **allow（只读放行）**（30）：

```text
  look_at_cursor, desktop_detect, desktop_look, desktop_scene_status, desktop_zoom, get_environment_state
  wait_for_idle, get_operation_history, list_macros, list_processes, detect_ui_elements, find_element
  list_windows, screenshot, voice_transcribe, voice_status, vcr_status, image_describe
  image_drill_down, measure_length, measure_depth, measure_ratio, quadtree_to_screen_rects, quadtree_build
  quadtree_zoom, quadtree_render, quadtree_neighbor, screen_indicate, temporal_aggregate, temporal_stable_contour
```

- **ask（变更询问）**（30）：

```text
  right_click_menu, drag_with_hover, multi_click, mouse_click, mouse_move, mouse_drag
  key_press, type_text, show_desktop_overlay, show_desktop_pulse, desktop_click, desktop_scene_menu
  undo_last_action, start_recording, stop_recording, play_macro, start_observation, learn_from_observation
  optimize_steps, reproduce_from_logic, kill_process, start_process, focus_window, move_window
  close_window, voice_start_recording, voice_stop_recording, vcr_record, vcr_playback, quadtree_paint
```

##### search 组（47 个）｜`jcc-tool-search.exe`｜glob、grep、全文与符号搜索、代码库索引查询

- **allow（只读放行）**（39）：

```text
  glob, grep, search_code, search_text, search_files, search_codebase
  code_search, symbol_search, search_symbol, search_comprehensive, search_definition, search_references
  search_callers, search_callees, search_call_chain, search_impact_scope, search_inheritors, search_dependencies
  search_affected_files, search_stats, search_explore, search_semantic, search_project_deps, search_project_dependents
  search_affected_projects, search_project_nugets, search_nuget_projects, search_all_projects, search_document, graph_detect_communities
  graph_get_hub_nodes, graph_detect_dead_code, search_subgraph, graph_analyze_change_impact, graph_load, search_graph
  search_path, search_explain, graph_repos
```

- **ask（变更询问）**（8）：

```text
  create_index, update_index, graph_save, graph_export_dot, graph_export_html, graph_export_wiki
  graph_register, graph_unregister
```

##### shell 组（27 个）｜`jcc-tool-shell.exe`｜bash、powershell、C# 代码沙箱、构建队列

> 已扣除 `bash` 1 个一级工具；并补回旧清单漏列的既有工具 `shell_background_extend`，全组 27。

- **allow（只读放行）**（10）：

```text
  evaluate_expression, build_output, build_queue_status, powershell_version, powershell_execution_policy, shell_background_get
  shell_background_list, shell_background_output, terminal_capture, sandbox_status
```

- **ask（变更询问）**（17）：

```text
  execute_csharp_code, test_code_snippet, build_cancel, powershell, powershell_script, powershell_set_execution_policy
  shell_background_cancel, shell_background_kill_all, mcp_ai_workflow_workflow_execute, mcp_ai_workflow_plan_create_and_execute, repl, sandbox_enter
  sandbox_exit, sandbox_switch, sandbox_exec, sandbox_exec_continue, shell_background_extend
```

##### slash 组（97 个）｜`jcc-tool-slash.exe`｜斜杠命令（会话、代理、配置、助手模式）

> slash 整组 97 个暂按 **ask** 统一档（现有 slash 策略 + 参数白名单）；逐工具细分留待确认后按 help 校准。

- **ask（变更询问）**（97）：

```text
  add-dir, advisor, agents, analyze, ask, assistant
  bridge, bridge-kick, brief, btw, buddy, chrome
  clear, code-index, commit, compact, config, context
  copy, cost, debuglog, desktop, diag, diff
  doctor, effort, env, execute, exit, export
  extra-usage, falv, fast, feedback, files, fork
  generate, goal, heapdump, help, history, hooks
  ide, init, insights, install, install-github-app, login
  logout, mcp, memory, mobile, model, oauth-refresh
  peers, permissions, plan, plugin, privacy-settings, proactive
  profile, rate-limit-options, release-notes, rename, reset-config, resume
  review, rewind, room, sampling, sandbox-toggle, security-review
  session, share, simple, skills, stats, status
  statusline, stickers, summary, switch, tag, tasks
  theme, thinkback, tools, trust, ultraplan, upgrade
  usage, vendor, version, vim, voice, workflows
  worktree
```

##### system 组（76 个）｜`jcc-tool-system.exe`｜配置读写、代理消息与生命周期、诊断、cron 与遥测

- **allow（只读放行）**（42）：

```text
  config_get, config_list, agent_list, agent_status, agent_running, agent_get_messages
  diagnose_error, permission_list_rules, permission_check_tool, permission_check_path, permission_get_agent_rule, policy_check
  policy_list, model_search, tool_search, mcp_ai_workflow_workflow_get_history, get_process_info, analytics_report
  analytics_tools, analytics_events, brief_status, send_user_message, ctx_inspect, sleep
  sleep_until, list_peers, ask_user_question, confirm_action, agent_system_stats, agent_list_stats
  agent_stats, agent_history, agent_running_stats, agent_execution_detail, memory_daily_log_get, memory_search_history
  memory_team_status, memory_health, memory_list_team_paths, tool_task_output, tool_task_wait, tool_task_list
```

- **ask（变更询问）**（23）：

```text
  config_set, fix_shell_error, fix_file_error, fix_merge_conflict, mcp_ai_workflow_workflow_chat, mcp_ai_workflow_workflow_clear_history
  push_notification, shake_window, flash_taskbar, analytics_export, analytics_clear, brief_mode
  snip, agent_clear_history, memory_daily_log_append, memory_team_sync, memory_scan, memory_age
  memory_cleanup, memory_add_team_path, memory_remove_team_path, memory_scan_team, tool_task_cancel
```

- **ctl（控制面 · 子代理 deny）**（11）：

```text
  agent, agent_send_message, forward_user_input, agent_stop, resume_timed_out_task, continue_long_running_task
  stop_long_running_task, permission_add_rule, permission_remove_rule, permission_clear_rules, remote_trigger
```

##### tools 组（18 个）｜`jcc-tool-tools.exe`｜技能搜索与加载、工具创建、代码简评与验证

- **allow（只读放行）**（6）：

```text
  skill_verify, tool_show_template, skill_search, skill_recommend, discover_skills, skill_list
```

- **ask（变更询问）**（12）：

```text
  test_tool, skill_simplify, skill_debug, skill_batch, skill_stuck, tool_create
  tool_list_templates, skill, skill_execute, tool_score, tool_hypergraph, tool_score_reset
```

##### web 组（5 个）｜`jcc-tool-web.exe`｜网页抓取与转 Markdown、文件下载、浏览器、网页搜索

- **allow（只读放行）**（3）：

```text
  web_fetch, web_to_markdown, web_search
```

- **ask（变更询问）**（2）：

```text
  download_file, web_browser
```

#### A.2.3 二级分档汇总

| 来源 | allow | ask | ctl | 小计 |
|------|-------|-----|-----|------|
| agent | 25 | 11 | 30 | 66 |
| code | 19 | 13 | 0 | 32 |
| file | 4 | 7 | 0 | 11 |
| git | 3 | 7 | 0 | 10 |
| mcp | 12 | 13 | 0 | 25 |
| media | 30 | 30 | 0 | 60 |
| search | 39 | 8 | 0 | 47 |
| shell | 10 | 17 | 0 | 27 |
| slash | 0 | 97 | 0 | 97 |
| system | 42 | 23 | 11 | 76 |
| tools | 6 | 12 | 0 | 18 |
| web | 3 | 2 | 0 | 5 |
| 控制类 6（agent 组） | 1 | 0 | 5 | 6 |
| **合计** | **194** | **240** | **46** | **480** |

#### A.2.4 ctl（控制面 · 子代理 deny）完整清单

共 46 个：

```text
  subagent_control, plan_agent, explore_agent, verification_agent, general_agent
  guide_agent, team_create, team_delete, team_add_member, team_remove_member
  team_send_message, team_send_direct_message, team_broadcast, worktree_create, worktree_remove
  worktree_cleanup, worktree_merge, task_stop, task_stop_batch, cron_create
  cron_delete, agent, agent_send_message, forward_user_input, agent_stop
  resume_timed_out_task, continue_long_running_task, stop_long_running_task, permission_add_rule, permission_remove_rule
  permission_clear_rules, remote_trigger, enter_plan_mode, exit_plan_mode, goal_update
  goal_graph_define, round_gate, team_set_speaking_mode, team_advance_round, team_speech_choice
  team_mark_offline, team_top_up, team_rejoin_member, team_set_member_model, meeting_apply, team_run_turn
```

### A.3 三级 plugin 清单（173 个）

- 组：`github` ｜ 独立插件 exe：`jcc-gh.exe`（`jcc-tool-github.exe` 只做转发 delegate）
- 权限：沿用现有 `resources/tools/policies/github.yaml` 参数白名单；工具组白名单走 profile `tool-groups`。
- 暴露：默认整组 cli（首轮提示词只列 exe 路径 + `-h`）；`plugin.allowed: [cli]` 不允许升 mcp。

全量 173 个 id：

```text
  subscribe_pr, gh_api, gh_auth_status, gh_auth_login, gh_auth_token, gh_auth_refresh
  gh_auth_logout, gh_auth_setup_git, gh_config_list, gh_config_get, gh_config_set, gh_branch_sync_protection
  gh_branch_audit_protection, gh_branch_list, gh_branch_view, gh_branch_create, gh_branch_delete, gh_branch_rename
  gh_gist_list, gh_gist_view, gh_gist_create, gh_gist_delete, gh_gist_edit, gh_gist_rename
  gh_gist_clone, gh_issue_list, gh_issue_view, gh_issue_create, gh_issue_close, gh_issue_comment
  gh_issue_reopen, gh_issue_edit, gh_issue_delete, gh_issue_lock, gh_issue_unlock, gh_issue_status
  gh_issue_develop, gh_issue_pin, gh_issue_unpin, gh_issue_transfer, gh_label_list, gh_label_view
  gh_label_create, gh_label_delete, gh_label_edit, gh_label_clone, gh_milestone_list, gh_milestone_view
  gh_notification_list, gh_team_list, gh_collaborator_list, gh_org_list, gh_org_view, gh_ssh_key_list
  gh_ssh_key_add, gh_ssh_key_delete, gh_ssh_key_view, gh_gpg_key_list, gh_gpg_key_add, gh_gpg_key_delete
  gh_gpg_key_view, gh_browse, gh_cache_list, gh_cache_delete, gh_cache_clear_log, gh_ruleset_list
  gh_ruleset_view, gh_ruleset_check, gh_status, gh_codespace_list, gh_codespace_create, gh_codespace_delete
  gh_codespace_code, gh_codespace_ssh, gh_discussion_list, gh_discussion_view, gh_discussion_create, gh_discussion_edit
  gh_discussion_comment, gh_project_list, gh_project_view, gh_project_create, gh_project_delete, gh_project_edit
  gh_project_close, gh_alias_list, gh_alias_set, gh_alias_delete, gh_extension_list, gh_extension_install
  gh_extension_upgrade, gh_extension_remove, gh_licenses, gh_pr_view, gh_pr_list, gh_pr_diff
  gh_pr_checks, gh_pr_wait, gh_pr_merge, gh_pr_checkout, gh_pr_close, gh_pr_reopen
  gh_pr_create, gh_pr_comment, gh_pr_edit, gh_pr_review, gh_pr_lock, gh_pr_unlock
  gh_pr_status, gh_pr_ready, gh_pr_revert, gh_pr_update_branch, gh_release_list, gh_release_view
  gh_release_create, gh_release_download, gh_release_upload, gh_release_delete, gh_release_delete_asset, gh_release_edit
  gh_release_verify, gh_release_verify_asset, gh_repo_view, gh_repo_clone, gh_repo_create, gh_repo_fork
  gh_repo_list, gh_repo_edit, gh_repo_delete, gh_repo_archive, gh_repo_unarchive, gh_repo_rename
  gh_repo_sync, gh_repo_set_default, gh_repo_set_default_branch, gh_repo_autolink_list, gh_repo_autolink_view, gh_repo_autolink_create
  gh_repo_autolink_delete, gh_repo_deploy_key_list, gh_repo_deploy_key_add, gh_repo_deploy_key_delete, gh_repo_gitignore_list, gh_repo_gitignore_view
  gh_repo_license_list, gh_repo_license_view, gh_run_list, gh_run_view, gh_run_rerun, gh_run_cancel
  gh_run_wait, gh_run_download, gh_run_delete, gh_run_watch, gh_ci_alerts, gh_search_repos
  gh_search_issues, gh_search_prs, gh_search_code, gh_search_commits, gh_search_users, gh_secret_list
  gh_secret_set, gh_secret_delete, gh_variable_list, gh_variable_get, gh_variable_set, gh_variable_delete
  gh_workflow_list, gh_workflow_view, gh_workflow_run, gh_workflow_enable, gh_workflow_disable
```
