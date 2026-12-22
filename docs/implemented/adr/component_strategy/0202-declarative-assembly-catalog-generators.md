# 0202. 声明式组织推广：节点实例清单 / 插件目录 / 管道顺序由生成器展开

> 根因：0199 D1 已把「服务装配 → YAML、代码只留零件」立为默认。但全仓仍有三种组织关系副本散在 C#。
> 触发条件：涉及「声明式组织推广：节点实例清单 / 插件目录 / 管道顺序由生成器展开」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-11 落地：三批重构，编译 + 门禁 + 真机验收通过）
- 日期：2026-12-11
- 关联：[0199](../architecture/0199-design-philosophy-ai-friendly-parts-yaml-jit-debug-real-machine-first.md)（设计理念 D1：代码是零件，YAML 是默认组织手段）· [0180](0180-service-manifest-yaml-single-truth.md)（服务装配 YAML 唯一真相）· [0182](0182-yaml-assembly-factory-instance.md)（YAML 声明组装）· [0183](0183-factory-method-parameters-from-di.md)（工厂参数由 DI 解析）

## 1. 背景

0199 D1 已把「服务装配 → YAML、代码只留零件」立为默认。但全仓仍有三种**组织关系副本**散在 C#：

1. `[NodeFactory]` 已标注节点实现，而每个 consumer 的 `All` 清单仍手写 `new XxxNode()`（`CliCommandNodes` / `LlmProviderNodes` 是活清单，`CapabilityNodes.All` / `ToolGroupNodes.All` / `AgentRoleNodes.All` 已是死清单，节点实例实际由 `services/*.yaml` 注册）。
2. `plugins.yaml` 声明插件 id/type，`CapabilityPluginCatalog` 又手写同一份 id→加载委托；新增插件要改两处，YAML 只起台账作用。
3. `services/bridge.yaml` 只声明「装了哪五条 Bridge 管道」，`.Use(...)` 的中间件顺序仍硬编码在 `BridgePipelineParts.cs`——看 YAML 看不到管道内部结构。

## 2. 决策

**D1：节点实例清单从 `[NodeFactory]` 生成，禁止手写第二份 `new` 清单。**

- `NodeFactoryCatalogGenerator` 增加 `CreateInstances(consumer)`，只收录可无参构造的具体节点；参数化工厂 / 泛型 / 抽象类型仍走容器工厂目录。
- `[NodeFactory]` 是节点「存在性」的唯一声明；profile 的 nodes 是「启用集合」的另一维，两者不互相替代。

**D2：插件目录从 `plugins.yaml` 生成，禁止手写 id→工厂映射。**

- `PluginCatalogGenerator` 在编译期解析 `type:`，产出 `CapabilityPluginCatalog.Factories`；类型不可见报 `JCCGEN004`，重复 id 报 `JCCGEN003`。
- 生成加载委托使用泛型静态引用（`LoadAsync<T>`），保持 NativeAOT 零反射。

**D3：管道中间件顺序从 YAML 生成，C# 只保留稳定方法名。**

- 新文件 `resources/composition/pipelines/*.yaml` 声明 `method / context / hooks / errorLog / steps(new|resolve)`；`BridgePipelineGenerator` 展开为 `PipelineBuilder` 链。
- 服务清单工厂方法必须保留手写薄壳（`BridgePipelineParts` 转发到生成的 `BridgePipelinePlans`）：Roslyn 生成器之间看不到彼此输出，`ServiceRegistrationGenerator` 需要在原编译单元解析真实方法符号。
- 生成器只生成 `assembly:` 与当前程序集一致的管道；类型写错是编译错误，不会运行期静默少一层。

**D4：生成器单一职责。**

- `NodeFactoryCatalogGenerator` 从 `McpToolDispatch.Generator` 拆到独立 `node_factory_generator` 项目：只被需要节点目录的 CLI / Composition / LLM 引用，避免把整套 ServiceRegistration/Options 生成器注入无关程序集（实际触发过 `Core.DependencyInjection.ServiceRegistration` 与下游同名类型 CS0436）。

**D5：验收闭环不变。**

- 每批：全量编译（生成器变更必须 `--no-incremental`）→ 真机 `jcc -p hi`（exit=10）→ `--dump-nodes --json` 数量/一致性 → 相关门禁 → commit。

## 3. 替代方案

| 方案 | 放弃原因 |
|------|----------|
| 继续手写清单 + 门禁对账 | 两份事实必然漂移；门禁只能事后发现，新增节点时仍要改多处 |
| 运行期读 YAML + 反射实例化 | NativeAOT 禁止反射构造；类型错误从编译期退化为启动/运行期 |
| 生成器直接生成服务清单工厂方法 | 生成器之间不可见彼此输出，`ServiceRegistrationGenerator` 解析不到方法符号（实测 5 条 Bridge 管道注册直接消失，`--dump-nodes` 631→626） |
| 维持一个大生成器项目 | 被引用程序集被动获得空壳 `ServiceRegistration` 类型，下游同名类型歧义（实际踩中 CS0436） |

## 4. 落地记录（2026-12-11）

| 项 | 实测 |
|---|---|
| 节点清单 | `CliCommandNodes` 18 个命令、`LlmProviderNodes` 7 个供应商改由 `CreateInstances` 生成；删除 3 份死清单 |
| 插件目录 | 6 个插件由 `plugins.yaml` 生成；`Verify-Capabilities.py` 改读生成物 |
| Bridge 管道 | 5 条管道 28 个中间件步骤迁 `resources/composition/pipelines/bridge.yaml`；`--dump-nodes` services=900 与迁移前一致 |
| 编译 | `Build-AllDomains.ps1 -Changed -Since HEAD~3` 9 个项目全部通过；CLI/Engine/Composition/Llm 均 0 警告 0 错误 |
| 真机 | `jcc -p hi` exit=10（dummy 401 预期）；`jcc bridge_serve` 握手 `session_info` exit=0；`[CAPS-PLUGIN]` 6 个插件全部 loaded |
| 门禁 | PartCatalog / ServiceClassification / ManualServiceRegistrations / NodeFactoryCoverage / NoHandwrittenNodeFactory / NodeConsistency / Capabilities 全绿 |
