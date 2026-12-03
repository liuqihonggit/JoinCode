# TASK166 — P1 节点工厂去双写（185 → 0）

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

- [ ] `NodeFactoryAttribute.Factory` + `INodeFactory` + 生成器支持 + `JCC4023` 诊断。
- [ ] 158 直接型、22 参数化型、5 结构型全部迁移；`handwritten=0`。
- [ ] `BuildLocalNodeFactories()` 为空或归档（按 AGENTS.md 归档，不删除）。
- [ ] 新门禁 `Verify-NoHandwrittenNodeFactory.py` + 既有门禁收紧 + 负向实验。
- [ ] 真机顺序对账、开关生效、故障注入、GIF/日志证据。
- [ ] 回填 §6。

## 6. 验收结果（施工后回填）

| 项 | 命令 | 结果 |
|---|---|---|
| 编译 | | |
| dump 对账（258/120，handwritten=0） | | |
| 顺序 diff（P0 基线 vs P1） | | |
| 开关/参数化/故障注入 | | |
| 门禁负向实验 | | |
| GIF/证据 | | |
| 未覆盖路径 | | |
