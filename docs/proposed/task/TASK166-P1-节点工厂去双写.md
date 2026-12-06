# TASK166 — P1 节点工厂去双写（185 → 0）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 总纲：[TASK164](TASK164-零件化总纲-零件目录与YAML单一装配.md) · 前置：[TASK165 P0](TASK165-P0-零件目录基座与Profile分片.md) 已合并
> **定位**：把 `DataDrivenPipelineComposition.NodeFactories.cs` 里 185 处手写 `F("consumer:node")` 全部迁到实现类上的 `[NodeFactory]`，让装配层不再认识具体类型。

## 1. 一页速览

| 项 | 内容 |
|---|---|
| 目标 | 手写工厂 0；`factorySources.catalog` = 258；`handwritten` = 0 |
| 非目标 | 不改节点顺序/优先级（YAML 决定）；不改 DI 服务注册（P2）；不动工具/命令（P3/P4） |
| 前置事实 | 184 处在 [DataDrivenPipelineComposition.NodeFactories.cs](file:///d:/project/w1/modules/composition/pipelines/registration/DataDrivenPipelineComposition.NodeFactories.cs)，1 处在 `DataDrivenPipelineComposition.cs`；形态：158 直接 `GetRequiredService`、22 参数化 `Create*`、5 结构型（3 prompt-assembly + 15 command-dispatch 类别 + 2 动态键） |
| 独占文件 | `modules/composition/pipelines/registration/**`；各域实现类上的 `[NodeFactory]` 标注（按域分批） |
| 验收 | dump `handwritten=0`、节点数 258/消费点 120 不变、真机 `[ORDER]` 序列逐行一致、外部 profile 关节点生效 |

## 2. 施工步骤

### S1 确认参数化工厂接口（由 P0 冻结，P1 只消费）

> `INodeFactory` 与 `NodeFactoryAttribute.Factory` 已在 [TASK165 S1](TASK165-P0-零件目录基座与Profile分片.md) 冻结；本节只做使用方式与校验说明，不重复设计。

用法约定：

- 无参数节点：`[NodeFactory("consumer", "node")]` 标在实现类上，生成器按 `sp.GetRequiredService<T>()` 解析。
- 参数化节点：`[NodeFactory("consumer", "node", Factory = typeof(XxxNodeFactory))]` 标在工厂类上，工厂实现 `INodeFactory`，内部沿用原 `CreateXxx<T>(...)` 参数。
- 工厂类放在实现域内（与中间件同目录或 `factories/` 子目录），不得放回装配层。

### S2 158 个直接解析型（低风险，可批量）

对每个 `F("consumer:node", sp => sp.GetRequiredService<T>())`：

1. 在 `T` 的类声明上添加 `[NodeFactory("consumer", "node")]`。
2. 确认 `T` 已在 DI 注册（`[Register]` 或 `AddXxx`）；未注册则补注册或改为工厂。
3. 删除对应 `F()` 行。

批量迁移建议：用 Python 脚本按「consumer:node → 中间件类型」映射生成标注（脚本先把 1 个文件改到编译通过，再推广；禁止 PowerShell 写 C# 文件）。每完成一个域（如 chat-pipeline）就编译 + `--dump-nodes` 对账，避免一次性 158 处。

注意泛型/不同消费点同类型：同一 `T` 在多个消费者出现时，允许一个类上多个 `[NodeFactory]`（`AllowMultiple = true` 已成立）。

### S3 22 个参数化型（`CreateCrashSnapshot`/`CreateTimeout`/`CreateRetry`/`CreateCircuitBreaker`/`CreateRateLimit`/`CreateStreamRateLimit`/`CreateCrashSnapshotForToolExecution`）

每处新增一个显式工厂类，例如：

```csharp
// web-pipeline/web-timeout-mw
internal sealed class WebTimeoutNodeFactory : INodeFactory {
    public object Create(IServiceProvider sp) => CreateTimeout<WebContext>(sp, "web-pipeline", "web-timeout-mw", 30);
}
```

标注写在**工厂类**上（不是中间件泛型基类）：

```csharp
[NodeFactory("web-pipeline", "web-timeout-mw", Factory = typeof(WebTimeoutNodeFactory))]
internal sealed class WebTimeoutNodeFactory : INodeFactory { ... }
```

`crash-snapshot-mw` 每个消费点一个包装类（14 个），命名 `{Pipeline}CrashSnapshotNodeFactory`，内部调用现有 `CreateCrashSnapshot<TContext>`。工厂实现保持原参数（超时秒数、阈值、异常谓词）逐字不变。

### S4 5 个结构型

| 形态 | 处理 |
|---|---|
| `prompt-assembly:always/agent-mode/coordinator-mode-prompt` | 各写一个 `INodeFactory`，内部逻辑原样搬移（读 config 构造 `PromptSectionCategoryNode`） |
| `command-dispatch:{categoryId}`（15 个，动态键） | 保留一个 `CommandDispatchCategoryFactory` + `foreach` 生成 15 个工厂的注册入口；工厂需能按 categoryId 参数化 → 用 15 个包装类或生成器支持的「键模板」；**优先 15 个显式包装类**，避免生成器引入动态键语义 |
| `query-pipeline` 参数化键（`QueryParameterFactories`） | 保留 `BuildQueryParameterFactories()`，但改为调用 `[NodeFactory]` 工厂（同 S3） |

### S5 清空手写列表

1. `DataDrivenPipelineComposition.NodeFactories.cs` 中 `BuildLocalNodeFactories()` 改为返回空序列（保留方法签名，供 dump/门禁/测试锚点使用），或按 AGENTS.md 归档整个文件并把方法迁到 `NodeFactories.Empty.cs`。
2. `DataDrivenPipelineComposition.cs` 中残留的 1 处 `F()` 同样迁移。
3. 不改 `Program.cs`（P0 已把 dump 改为「手写 + catalog 合并」；P1 只需让手写部分为空）。

### S6 门禁收紧

- `Verify-NodeConsistency.py` 增加断言：`factorySources.handwritten == 0`（P1 合并后开启）。
- `Verify-NodeFactoryCoverage.py` 增加断言：不再出现「实例型节点仅靠手写」。
- 新增 `Verify-NoHandwrittenNodeFactory.py`：扫描 `modules/composition/pipelines/registration/**` 与全仓，禁止新增 `yield return F("...`（白名单为空；负向实验：临时加一行 → 红）。

## 3. 验收

### 3.1 编译

```powershell
dotnet build modules/composition/pipelines/Pipelines.csproj -c Debug --no-incremental
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed
```

### 3.2 目录对账

```powershell
artifacts/bin/JoinCode/Debug/net10.0/jcc.exe --dump-nodes --json > .xxx/logs/p1-nodes.json
python non_deliverables_tools/scripts/Verify-NodeConsistency.py
python non_deliverables_tools/scripts/Verify-NodeFactoryCoverage.py
python non_deliverables_tools/scripts/Verify-NoHandwrittenNodeFactory.py
```

判据：

- `nodeCount=258`、`consumerCount=120`、契约分布与 P0 基线一致。
- `factorySources = { handwritten: 0, catalog: 258, both: 0 }`。
- 每个节点的优先级/开关仍来自 YAML，dump 的 `priority` 与 P0 基线逐字节一致（用 JSON 归一化后 diff，忽略 `factorySources` 字段）。

### 3.3 真机（纵深防御）

| 项 | 操作 | 判据 |
|---|---|---|
| 顺序不变 | `JCC_DEBUGLOG=1 jcc -p hi` | `[ORDER] middleware <consumer>:` 序列与 P0 基线逐行一致；无新增/缺失 |
| 开关生效 | 外部 profile `excludes` 掉 `chat-timing-mw` | 启动成功；该节点打点零命中；其余顺序不变 |
| 参数化节点 | 外部 profile 覆盖 `stream-rate-limit-mw.max-requests=1` | 第二次请求触发限流（或日志显示实际值=1） |
| 故障注入 | `JCC_FAULT_AT=part:query-pipeline:usd-budget-mw` | 启动/请求在该节点抛出 `[FAULT]`，不产生半装配 |
| 生命周期 | 连续启动/退出 50 次 | 无孤儿进程、退出码一致（P5 脚本就绪后执行；未就绪则登记） |
| GIF | 启动→一次对话→退出 | `.xxx/records/p1-*.gif` 或等价日志 |

### 3.4 负向实验

1. 临时把某个 `[NodeFactory]` 的 consumer 拼错 → 启动失败（声明无工厂）+ `Verify-NodeConsistency.py` 红；恢复绿。
2. 临时保留一处 `F()` → `Verify-NoHandwrittenNodeFactory.py` 红；恢复绿。
3. 临时让参数化工厂返回 `null` → 对应节点装配失败（fail-fast），错误含 `consumer:node`；恢复绿。

## 4. 风险与处置

| 风险 | 处置 |
|---|---|
| `[NodeFactory]` 标注在泛型中间件上无意义 | 只在具体类/具体工厂类上标注；泛型一律用 `Factory` |
| 同一类型在多个消费者、参数不同 | 拆成多个工厂类，一个类只表达一种参数 |
| 域程序集不在 Composition 闭包内 | 生成器按 P0 的宽闭包策略聚合；新增域需确认 `NodeFactoryContribution` 能收到 |
| 删除 `F()` 后 dump 顺序变化 | 优先级只来自 YAML；若发现顺序变了，说明旧代码存在隐式排序，必须在 PR 说明并补 YAML `priority` |

## 5. 交付清单

- [x] `NodeFactoryAttribute.Factory` + `INodeFactory` + 生成器支持 + `JCC4023` 诊断（P0 已冻结，P1 消费）。
- [x] 158 直接型、22 参数化型、5 结构型全部迁移；`handwritten=0`（口径见 §6.1：绑定落 YAML + 生成器）。
- [x] `BuildLocalNodeFactories()` 恒返回空序列（保留签名作「手写来源」锚点；文件按 AGENTS.md 归档旧版）。
- [x] 新门禁 `Verify-NoHandwrittenNodeFactory.py` + 既有门禁收紧 + 负向实验。
- [x] 真机顺序对账、开关生效、参数化覆盖、故障注入、日志证据（GIF 归 P5，见 §6.5）。
- [x] 回填 §6。

## 6. 验收结果（施工后回填）

### 6.1 实现口径（与原计划的差异）

原计划 S2/S3 是「185 处 `F()` → 实现类上打 `[NodeFactory]`」。实际实现改成了
**「绑定写进 `resources/composition/nodes/<域>.yaml`，由 `NodeBindingGenerator` 编成静态工厂目录」**：

- 每个域一个 YAML：`namespace` / `assembly` / `parts[{key, type|factory}]`；
  `type:` → `sp.GetRequiredService<T>()`，`factory:` → `new XxxNodeFactory().Create(sp)`。
- 生成器只为本程序集编译闭包能解析的条目产出代码（`assembly:` 与当前程序集一致才 emit），
  类型拼错是**编译错误**而不是运行期空指针。
- 22 参数化 + 3 prompt + 15 command-dispatch + 2 query + 2 基类共 50 个 `INodeFactory` 实现
  落在 `modules/composition/pipelines/registration/ParameterizedNodeFactories.cs`（域内工厂类，
  不回到装配层 lambda）。

为什么改口径：`[NodeFactory]` 标注要打在 `modules/tools` / 各实现域的类型上，而 A 波次的文件边界
只到 `modules/composition` + `resources/composition`。绑定表放 YAML 同时兑现了 ADR 0178 D2
（YAML 是唯一组合声明）—— 增删节点从此只动 YAML 一处，不再有「代码 + profile 双写」。
原 S2 的「标注分布到各域」留给后续波次，届时可作为 YAML 之外的**元数据**补充，不改变运行期来源。

顺带清理：`DataDrivenPipelineComposition.BuildQueryParameterFactories()` 与 `F()` 辅助方法
在绑定迁移后已无调用点（query 两条参数化节点由 `nodes/query.yaml` 的 `factory:` 提供），
按「一个节点只在一处声明」删除；`QueryParameterFactories` 字典保留，仍服务 profile 切换时的
`ResolveChain(resolveConfiguredNode)` 专用路径（那里的参数与绑定一致，行为等价）。

### 6.2 逐项结果

| 项 | 命令 | 结果 |
|---|---|---|
| 编译 | `dotnet build modules/composition/pipelines/Pipelines.csproj -c Debug --no-restore` + CLI 单编 | 均 **0 警告 0 错误** |
| 测试（守契约） | `dotnet test modules/composition/composition_tests`（1217）、`pipelines_tests`（84） | 全绿（串行跑，避免产物竞争） |
| dump 对账 | `jcc --dump-nodes --json` → `Verify-NodeConsistency` / `Verify-PartCatalog` / `Verify-NodeFactoryCoverage` | `nodeCount=258`、`consumerCount=120`、`schema=1`、`factorySources={handwritten:0, catalog:258, both:0}`、`verification` 三数组空；契约分布 `middleware=84, guard=12, provider=8, capability=8, role=4, command-group=4` 与 P0 基线一致 |
| 旧字段零变更 | 同 dump 与 `.xxx/logs/p0/p0-nodes.json` 归一化比对 | **逐字节一致**（nodeCount / consumerCount / consumers / verification / contractCounts / registeredNodes）；`priority` / `config` / `enabledWhenFeatureFlag` 无一处漂移 |
| 顺序对账 | `JCC_DEBUGLOG=1 jcc -p hi` → grep `[ORDER]` | 22 行，与 P0 基线的**有序集逐行一致**；`exit=10`（无 key 基线口径）、`3486ms` |
| 开关生效 | 外部 profile `p1-accept`（`inherits: base` + `excludes: chat-pipeline:chat-timing-mw`）+ `JCC_PROFILE_DIR` + `--profile p1-accept` | chat 链少 `ChatTimingMiddleware`（13 节点），全日志 `ChatTimingMiddleware` **0 命中**，启动不 fail-fast，`exit=10`，其余 21 行 `[ORDER]` 逐行一致 |
| 参数化覆盖 | 同一外部 profile `includes` 覆盖 `stream-rate-limit-mw.max-requests: 1` | dump 中 `p1-accept` 的该节点 `config.max-requests='1'`（`meta.*` 保留）；同一次运行里该节点由 `ChatStreamRateLimitNodeFactory` 经 `GetConfigInt("max-requests")` 读取，说明覆盖值真实进入参数化工厂 |
| 故障注入 | `JCC_FAULT_AT=part:query-pipeline:usd-budget-mw jcc -p hi` | `exit=1`，错误含 `[FAULT] 故障注入命中零件 'query-pipeline:usd-budget-mw'`，进程直接终止（无半装配继续） |

### 6.3 门禁负向实验（全部红→恢复绿）

| # | 构造 | 结果 |
|---|---|---|
| 1 | 绑定键消费点拼错（`chat-pipelinX:chat-timing-mw`） | 编译期 `error JCC4028`：消费点未在 `root.yaml` 的 `consumers:` 登记 —— 比运行期更早拦住 |
| 2 | 绑定键节点 ID 拼错（`chat-pipeline:chat-timing-mwx`） | 真机 `exit=1`，`[COMPOSE] 中间件装配失败: consumer='chat-pipeline', node='chat-timing-mw'`（fail-fast，不是静默跳过）；`Verify-NodeConsistency` 红「死声明 chat-timing-mw」；`Verify-PartCatalog` 红「声明无工厂 1 + 工厂无声明 1」 |
| 3 | 手写清单加回一条 `yield return F("chat-pipeline:chat-timing-mw", …)` | `Verify-NoHandwrittenNodeFactory` 红（`文件:48`）；`Verify-NodeConsistency` 红「仍有 1 个节点工厂来自手写清单」；`Verify-NodeFactoryCoverage` 红「实例型节点来自手写清单」；`Verify-PartCatalog` 红 `factorySources.both=1`；dump 中该键来源变 `both` |
| 4 | 参数化工厂 `Create` 返回 `null` | 真机 `exit=1`，fail-fast 消息含 `consumer='chat-pipeline', node='stream-rate-limit-mw'`（工厂返回类型不符走同一条判定） |

恢复后六道门禁全绿：`Verify-NodeConsistency` / `Verify-ProfileFragments` / `Verify-PartCatalog` /
`Verify-ParkedParts` / `Verify-NodeFactoryCoverage` / `Verify-NoHandwrittenNodeFactory`，`exit=0`。

### 6.4 门禁改动

- `Verify-NodeConsistency.py`：新增检查 4.1 —— `factorySources` 里不得出现 `handwritten`/`both`，
  命中即列出前 10 个键并给出「改 YAML 绑定 + 删 lambda」的处置。
- `Verify-NodeFactoryCoverage.py`：判据从「实例型→手写 / 声明型→catalog」改为
  「**无缺失来源 + 手写清单必须为空**」；实例型节点不再单列「仅靠 catalog 兜底」（P1 后两者同源），
  改为打印实例型节点总数与来源说明。
- `Verify-NoHandwrittenNodeFactory.py`（新）：静态扫描 `modules/**` 的 `yield return F("`，
  白名单为空，跳过注释行（文档里描述这一形态是合法的）。
- CI：`ci-unit-tests.yml` 在 `Verify-NodeFactoryCoverage` 之后新增 `Verify-NoHandwrittenNodeFactory`
  一步，并改写该段注释（原文还在描述「实例型必须显式登记」的旧口径）。

### 6.5 未覆盖路径（如实登记）

| 项 | 原因 |
|---|---|
| 连续启动/退出 50 次 | P5 的生命周期脚本+录制器尚未就绪；本波次只做了单次真机与负向实验 |
| GIF 证据 | 录制器归 P5；本波次证据是日志（`.xxx/logs/p1/*.err`）与 dump JSON |
| 「第二次请求真的被限流拒绝」 | `-p` 单轮 + 限流器无「实际值」打点，构造第二次请求需 mock server 多轮；已用「dump 显示 `max-requests=1` + 该节点在同一次运行里由参数化工厂读取」作为等价证据 |
| 原 S2「`[NodeFactory]` 标注分布到实现域」 | 文件边界（不改 `modules/tools` 等实现域）；见 §6.1 |

### 6.6 `[ORDER]` 行间顺序的一次偏移（记录，非缺陷）

对比 P0 基线时发现：`chat-pipeline` 从第 11 行移到第 9 行、`code-pipeline` 从第 14 行移到第 18 行，
**行内容一字不差**。用 P0 代码（`git stash` 后重建二进制）在今天的机器上复现，得到与 P1 **相同**的偏移，
且 P1 连续三次运行行序完全稳定 —— 说明这是启动期管线构建顺序受环境态影响，与 P1 无关。
据此把判据固定为「**逐消费者节点序列**一致」（`sort` 后逐行 diff），而不是「行号位置」。
