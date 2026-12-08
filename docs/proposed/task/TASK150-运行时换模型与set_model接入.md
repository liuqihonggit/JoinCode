# TASK150 — 运行时换模型真正生效 + SDK `set_model` 接入
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 承接 [TASK155](TASK155-set_model可行性调研.md)（调研结论：运行时换模型未打通）与
> [TASK148](TASK148-SDK输入侧控制面骨架.md)（控制面骨架：新 subtype 只需注册一个 handler）。
> 基准：`w2` = `origin/main` = `2f23c2b6b`；基准侧源码 `D:\project\claude-code-rust\claude-code-rev-main\src`。
>
> **编号说明**：本串任务（骨架 / 调研 / 生效 / 供应商）最初占用 TASK144–147，与同期并行合入的
> [TASK144](TASK144-思考摘要零时长修复与TUI验收.md)、[TASK145](TASK145-每轮注入提示词透明化.md)、
> [TASK146](TASK146-鼠标交互面真机验收与工具输出保全文修复.md) 撞号。为免「同一个号指两件事」，
> 本串整体顺延为 TASK148–151（顺序不变），代码注释、探针脚本名、互链一并改齐；内容未改。

## 1. 一句话

`set_model` 之所以接不上，不是协议层缺东西，而是**请求层从来没有被写回过**：
`FastModeService.SetPrimaryModel` 只改自己的 Actor 私有字段，而四个 QueryService 每轮读的是
装配期交给内核的 `ProviderConfig.ModelId`。把写回补到那个实例上，`set_model` 就退化成
「注册一个 handler + 一次接线」。

## 2. 结构原因（为什么此前「切了模型没反应」）

| 事实 | 位置 | 后果 |
|------|------|------|
| 内核拿到的是 `config.Provider` **引用本身** | `ServiceRegistration.Kernel.cs:15` | 想让请求层换模型，必须原地改这个实例 |
| 四个 QueryService 每轮读 `Config.ModelId` | `OpenAIQueryService.cs:274`、`AnthropicQueryService.cs:70`、`ResponsesQueryService.cs:292`、`JevQueryService.cs:108` | 读取侧本来就是「每轮读」，不需要加钩子 |
| `ProviderConfig.ModelId` 是 `get; set;` | `ProviderConfig.cs:30` | 原地改**可行**（父属性 `WorkflowConfig.Provider` 虽是 `init`，不影响嵌套对象可变） |
| `FastModeService` 只写 `_primaryModelId` | `FastModeService.cs`（改前） | `/model`、TUI 选择器、`set_model` 全都「切了个寂寞」 |
| `/vendor` 用 `config with { Provider = ... }` 造新对象 | `VendorCommand.cs`（改前） | 换供应商同样对请求不生效（本轮顺带发现，见 §6.1） |

## 3. 改动清单

| 文件 | 改什么 | 为什么 |
|------|--------|--------|
| `modules/guard/guard/configuration/services/FastModeService.cs` | 构造期存 `_provider = config?.Provider`；`SetPrimaryModel` **在调用线程**写回 `_provider.ModelId` | 唯一入口补齐写回；放在调用线程是为了「应答已切」与「下一轮真的用」之间没有窗口 |
| `modules/apps/cli/core/output/SdkModelSwitchApplier.cs`（新） | 协议字符串 → 别名/`default` 解析 → 目录校验 → 能力降级 → 调 `SetPrimaryModel` → 回实际生效模型 | 分辨率与拒绝口径集中一处，handler 只管协议形状 |
| `modules/apps/cli/core/output/SdkControlHandlers.cs` | 新增 `SetModelControlHandler` | TASK148 骨架兑现：新 subtype = 一个 handler |
| `modules/apps/cli/core/output/SdkControlPlane.cs` | `CreateDefault` 增 `applyModel` 形参（默认 `null` = 无能力，回 error） | 保持「引擎没能力不假装成功」 |
| `modules/apps/cli/core/output/SdkControlCommand.cs` / `SdkStreamControlMessage.cs` | `Acknowledge(requestId, key, value)` / `Success(requestId, key, value)` 重载 | 不再为每个 subtype 各加一个重载；`mode` 走同一实现 |
| `modules/apps/cli/entry/runners/NonInteractiveModeRunner.cs` | 接线 `SdkModelSwitchApplier.Create(sp)` | 一处注入 |
| `modules/composition/slash/ai/model/VendorCommand.cs` | `config with` 改为**原地改** `Provider.Vendor/ModelId`，与 TUI 同口径；输出补一句「协议与端点需重启」 | 写回目标就是这个实例，否则会把新供应商的默认模型写进旧供应商配置（只能修一半，见 §6.1） |
| `modules/abstractions/abstractions_configuration/workflow/WorkflowConfig.cs` | `FastMode` 由 `init` 改 `set` | 它承载请求侧开关，切换必须能原地写（`with` 造拷贝的写法没人消费） |
| `modules/composition/slash/ai/model/FastCommand.cs` | `/fast` 改为原地写 `config.FastMode` + 保留 Actor 开关 | 修「只改拷贝」这一处；入口是否消费记 §6.2 |
| `modules/composition/slash/ai/model/ModelCommand.cs` | fast mode 自动关闭时同时原地清 `config.FastMode` | 否则「已自动关闭」只关在界面台账上 |

单测：`FastModeServiceTests` +3、`OpenAIQueryServiceTests` +1、`SdkControlPlaneTests` +5（并把
「未实现 subtype」样本从 `set_model` 换成 `initialize`）、`SdkControlIntegrationTests` +1、
`SdkModelSwitchApplierTests`（新 12 条）、`FastCommandTest` +2（`/fast` 必须写回共享实例）。

## 4. 与基准的取舍（不是「顺手改」，逐条给理由）

| 点 | 基准（`print.ts:2933`） | 本仓 | 理由 |
|----|------------------------|------|------|
| 缺 `model` | `request.model ?? 'default'` | **同基准**：缺省即 `default` | 客户端表达「恢复默认」不必知道供应商默认模型叫什么 |
| `default` 语义 | `getDefaultMainLoopModel()` | `IModelCatalog.GetDefaultModelForProvider(vendor)` | 同一个概念的本仓对应物 |
| 模型名校验 | 不校验，靠下一次 API 报错 | **提前校验**，未注册回 `control_response.error` | 本仓请求期有 GRD016 硬校验，不提前拦等于让整轮失败换一条错误 |
| 成功应答 | 空载荷 `{}` | `{"model": "<实际生效 id>"}` | 别名/`default` 会解析成别的 id，不回值客户端不知道自己换到了什么；与 TASK143 回 `{"mode"}` 先例一致（基准 `response` 是开放 record） |
| 面包屑注入 | `injectModelSwitchBreadcrumbs` | **无对应物** | 本仓无此机制，见 §6.4 |
| 元数据通知 | `notifySessionMetadataChanged({model})` | **无对应物** | 本仓无 session metadata 通知通道，见 §6.5 |

## 5. 验收方式（可执行；任一红即回到对应层修）

### 门禁 A — 编译

```bash
dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore --nologo -v minimal \
  -p:BuildProjectReferences=false -p:EmitCompilerGeneratedFiles=false
dotnet build build/sln/JoinCode.slnx -c Debug --nologo -v minimal     # 跨库改动：Guard/Slash/CLI 都动了
```

判据：均 **0 警告 0 错误**（分析器 JCC1017 / JCC11003 / JCC10011 / JCC4008 / JCC9305 是 error 门禁）。

### 门禁 B — 单测（写回 + 读取两半各自锁死）

```bash
dotnet test test/unit/host.tests/Host.Tests.csproj -c Debug --nologo \
  --filter "FullyQualifiedName~SdkModelSwitchApplierTests|FullyQualifiedName~SdkControlPlaneTests|FullyQualifiedName~SdkControlIntegrationTests"
dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj -c Debug --nologo \
  --filter "FullyQualifiedName~FastModeServiceTests"
dotnet test modules/llm/llm_tests/Llm.Tests.csproj -c Debug --nologo \
  --filter "FullyQualifiedName~OpenAIQueryServiceTests"
```

判据（缺一不算过）：

| # | 测试 | 锁什么 |
|---|------|--------|
| 1 | `SetPrimaryModel_Should_Write_Through_To_ProviderConfig` | 切模型**同步**写回（不等 Actor 邮箱） |
| 2 | `SetPrimaryModel_Should_Mutate_The_Same_ProviderConfig_Instance` | 必须原地改（换新对象对持引用的消费者不可见） |
| 3 | `SetPrimaryModel_Without_Config_Should_Only_Update_Actor_State` | 精简启动/单测形态不抛 |
| 4 | `CreateRequest_AfterRuntimeModelSwitch_UsesNewModel` | 请求模型**每轮读**，不是构造期快照 |
| 5 | `SdkModelSwitchApplierTests`（12 条） | 别名解析、`default`、未注册拒绝（带清单 + 注册方法）、无目录透传、快速模式回实际值、fast 不支持时**关在 config 上**、max effort 不支持降 high、支持则不动、无执行设置按关闭处理、大小写 |
| 6 | `SetModel_*`（`SdkControlPlaneTests` 5 条 + `SdkControlIntegrationTests` 1 条） | 应答带 `model`、缺省即 `default`、无能力回 error、拒绝文案原样透传、warning 不算失败 |
| 7 | `Execute_WithService_AlsoWritesWorkflowConfigFastMode`（`FastCommandTest` 2 条） | `/fast` 必须写回请求侧读取的 `WorkflowConfig.FastMode`（不是改拷贝） |

### 门禁 C — 真机（判决性证据：换模型对**后续回合**生效）

```bash
python non_deliverables_tools/scripts/task150_set_model_probe.py
```

脚本自建 OpenAI 兼容 SSE 服务端，记录**每个请求体的 `model` 字段**，驱动 `jcc
--input-format stream-json --model gpt-4o-mini` 跑四轮：第一轮 → `set_model gpt-4o` → 第二轮 →
`set_model gpt-9-typo`（未注册）→ 第三轮 → `set_model`（缺 model）→ 第四轮。

判据（7 条，全过才算过）：

| # | 判据 | 实测 |
|---|------|------|
| 1 | 第一轮请求用启动模型 | `models[0]=gpt-4o-mini` |
| 2 | `set_model` 回 success 且带实际生效模型 | `response={'model': 'gpt-4o'}` |
| 3 | **第二轮请求用新模型** | `models[1]=gpt-4o` |
| 4 | 未注册模型回 error 且提示注册方法 | `error` 含 `models.json` |
| 5 | 拒绝不半生效：第三轮仍是上一轮模型 | `models[2]=gpt-4o` |
| 6 | 缺 `model` 等价 `default`，第四轮用的就是它 | `response={'model': 'gpt-5.6-sol'}`、`models[3]=gpt-5.6-sol` |
| 7 | 进程正常退出 | `exit=0` |

服务端观测到的模型序列（一次性、判决性）：

```
['gpt-4o-mini', 'gpt-4o', 'gpt-4o', 'gpt-5.6-sol']
```

### 门禁 C2 — 真机（slash 入口：`/model` 也必须影响后续回合）

```bash
python non_deliverables_tools/scripts/task150_set_model_probe.py --scenario slash
```

同一条服务端观测通道，但入口换成命令链（`user` 行 `/model gpt-4o`，不经 `control_request`）：

| # | 判据 | 实测 |
|---|------|------|
| 1 | 第一轮请求用启动模型 | `models[0]=gpt-4o-mini` |
| 2 | `/model` 后下一轮请求换模型 | `models[1]=gpt-4o` |
| 3 | 进程正常退出 | `exit=0` |

（`/fast` 不并入本探针判据 —— 它有自己的场景 `--scenario fast`，见 TASK152。）

### 门禁 D — 风格/顺序门禁不升

```bash
python non_deliverables_tools/scripts/Verify-StyleGate.py        # 总计 ≤ 1821（基线）
python non_deliverables_tools/scripts/Verify-ExplicitOrder.py
python non_deliverables_tools/scripts/Verify-RegistrationOrder.py
```

判据：StyleGate `总计 ≤ 1821`（脚本把「存量违规清单」本身当输出，只要有清单就返回 1，
所以判据取**总数不升**而不是退出码；本轮 1821 = 基线）；两个顺序门禁「与源码双向一致」。

### 门禁 E — 全量回归

```bash
dotnet test test/unit/host.tests/Host.Tests.csproj -c Debug --nologo
```

判据：0 失败（本轮 1476 通过，基线 1460 + 新增 16）。

## 6. 残余缺口（明确记录，不当已完成）

### 6.1 供应商切换只生效一半（→ 独立任务单 TASK151）
`/vendor` 现在与 TUI 同口径地原地改 `Provider.Vendor/ModelId`，但 `Protocol` / `Endpoint` /
`Definition` 换不动，切换后请求会带着新供应商的模型名打到旧端点。不是「再加一行写回」能解决的：

- `IQueryService` 在 **DI 解析期一次性**构造，实现按 `providerConfig.ProtocolKind` 选定
  （`ServiceRegistration.cs:84-114`）——换协议等于换实现；
- `IQueryService` 被 **17 处**构造函数注入，换实例要重建这些消费者；
- `Protocol`/`Endpoint`/`Definition` 是 `init`-only，且 `Definition` 缺了 `QueryServiceBase` 直接抛。

`/vendor` 的输出已明说「协议与端点仍按启动时的配置发请求，重启后完全生效」，用户不必对着
model-not-found 猜。完整修法见 [TASK151](TASK151-供应商切换运行期生效.md)（路由型 QueryService + 5 条验收）。

> **已修（2026-11-28）**：TASK151 + [ADR 0170](../../implemented/adr/architecture/0170-runtime-provider-switching.md) 把这一项做完了 ——
> `Protocol`/`Endpoint`/`Definition` 改为可原地写，`IProviderSwitchService` 成为 `/vendor` 与 TUI 的唯一入口，
> 非 pipe 路径的 `IQueryService` 外套 `ProviderRoutingQueryService` 按身份指纹重建实现。
> 进程级证据：切到 anthropic 后下一轮请求从 `/chat/completions` 变成 `/v1/messages`（带 `x-api-key`）。

### 6.2 快速模式开关：写入已修，入口消费未验（2026-11-28 已由 TASK152 修完）
`/fast` 从前写的是 `config with { FastMode = ... }` 的拷贝（没人读），本轮改成原地写共享实例，
`ExecutionSettingsProvider.FastMode` 读的就是它。但真机探针给了个更麻烦的事实：

> 在 `-p --input-format stream-json` 这条路径上，临时打点（`ChatOptionsFactory.Create` 与
> `ExecutionSettingsProvider.FastMode`）**一次都没触发** —— 说明该路径的 `ChatOptions` 不是
> `ChatOptionsFactory` 产出的（`PreChatMiddleware` 链路没走到）。所以 `/fast` 在这条路径上
> 即使写对了配置，也到不了请求。

因此：`set_model` 的「实际生效模型」按 `config.FastMode || settings.FastMode` 判（宁可少报「已切」），但不拿 `/fast` 当探针判据。谁在非交互路径构造 ChatOptions、要不要让它读执行设置，是独立问题。

> **已修（2026-11-28）**：[TASK152](TASK152-非交互路径执行设置生效.md) 定位到根因 —— 非交互路径既不经过
> `ChatOptionsFactory`，也没人给 `QueryOptions.ExecutionOverrides` 赋值；`QueryEngine` 现在直接合并
> `IExecutionSettingsProvider` 的快速模式/effort。进程级证据：`['gpt-4o','gpt-4o-mini','gpt-4o']`
> （`/fast on` 后请求真的换成快速模型，`/fast off` 后回到主模型）。

### 6.3 effort 降级同理（读取端已修，进程级证据仍缺）
`set_model` 已复用 `/model` 的 `SupportsMaxEffort` 降级（写 `IExecutionSettingsProvider.EffortLevel`），
单测锁住了写入；但「谁来读它」与 §6.2 是同一个待确认项，未取得进程级证据。

> **读取端已修（2026-11-28）**：与 §6.2 同一处（`QueryEngine.MergeProviderExecutionSettings`），
> 但进程级证据仍缺 —— 探针的判据是请求体 `model`，effort 落在别的字段上，见 TASK152 §5。

### 6.4 面包屑注入无对应物
基准 `injectModelSwitchBreadcrumbs` 会把「模型已切换」写进对话上下文，让模型知道工具/能力可能变了。
本仓全仓无 breadcrumb 机制（`grep -i breadcrumb` 为 0），需先有「上下文注入 + 缓存断点」的统一位置。

### 6.5 session metadata 通知无对应物
基准 `notifySessionMetadataChanged({model})`；本仓无该通道，客户端目前只能靠 `control_response`
的 `response.model` 知道结果。

### 6.6 仍未接入的 subtype
`initialize`（能力协商）、`mcp_*`、`get_context_usage`、`rewind_files`、多模态输入 —— 与 TASK148 §5 一致。

## 7. 诚实提示：哪些是本轮验过的、哪些没验

- 验过（进程级，两条入口）：
  - `control_request/set_model`：四轮模型序列（门禁 C）；
  - slash `/model`：`models=['gpt-4o-mini','gpt-4o']`（门禁 C2）。
- 未验（调用的是同一个 `IFastModeService.SetPrimaryModel`，但「调用同一方法」不是证据）：
  TUI 的选择器回调、hub/bridge 入口。要按 TASK142-B 的口径算证据，需各自补进程级探针。
- 观察到但未修：§6.2 的非交互路径 ChatOptions 来源问题（TEMP-DIAG 零触发即证据）。

> **后续补齐（2026-11-28）**：
> - TUI 入口（打字 `/model`）已取得进程级证据：`['gpt-4o-mini','gpt-4o']`，见
>   [TASK156](TASK156-TUI入口进程级证据.md)；
> - §6.2 已修，见 [TASK152](TASK152-非交互路径执行设置生效.md)；
> - 仍未验：TUI 选择器的回调路径（`ModelPickerAssembly.ApplyModel` / `VendorPickerAssembly.ApplyVendor`）、
>   hub/bridge 入口 —— 它们由单测锁定「委派给同一服务」，进程级未驱动。
