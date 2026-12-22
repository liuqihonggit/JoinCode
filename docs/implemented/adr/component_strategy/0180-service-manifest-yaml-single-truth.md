# ADR 0180 — 服务装配清单以 YAML 为唯一真相（删除 `[Register]` 特性）

> 根因：节点侧（middleware/guard/provider/role/capability）已完成「绑定表在 resources/composition/nodes/*.yaml、代码由 NodeBindingGenerator 生成」，200 条手写 yield return F(...) 已清零（factorySources.handwritten = 0）。
> 触发条件：涉及「服务装配清单以 YAML 为唯一真相（删除 [Register] 特性）」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-04 落地：953 处特性清零，`Build-AllDomains` 全通过，`Run-Acceptance` PASS=43 FAIL=0）
- 日期：2026-12-04
- 关联：[0178](../../../proposed/adr/component_strategy/0178-parts-catalog-and-yaml-single-composition.md)（零件目录与 YAML 单一装配）· [0179](0179-service-partid-single-source.md)（服务 partId 单一规则）· [0199](../architecture/0199-design-philosophy-ai-friendly-parts-yaml-jit-debug-real-machine-first.md)（设计理念 D1：代码是零件，YAML 默认装配）
- 取代：ADR 0178 D5 中「服务侧默认全开、特性做类型声明」的过渡态

## 1. 背景

节点侧（middleware/guard/provider/role/capability）已完成「绑定表在 `resources/composition/nodes/*.yaml`、代码由 `NodeBindingGenerator` 生成」，200 条手写 `yield return F(...)` 已清零（`factorySources.handwritten = 0`）。

服务侧停在过渡态：

- 953 处 `[Register(typeof(IFoo), ServiceLifetime.Singleton)]` 散落在 799 个 `.cs` 文件里，类型与生命周期只能逐类查看；
- `resources/composition/services/*.yaml` 的 569 条只写 `id`，不写类型，无法作为装配依据；
- 于是同一个服务在「类上的特性」和「YAML 的 id」各有一份事实，`Verify-ServiceClassification.py` 只能度量覆盖率，不能证明装配正确。

用户诉求：**装配关系必须能在一个文件里看全，类上不留声明**。

## 2. 决策

服务装配清单 `resources/composition/services/*.yaml` 升级为唯一真相，条目携带实现类型：

```yaml
schema: 1
parts:
  - id: service/IFileSystem
    type: JoinCode.IO.FileSystem      # 实现类型全限定名（必填）
    lifetime: singleton               # 可选，默认 singleton
    service: JoinCode.IO.IFileSystem  # 可选，显式服务类型（默认按 id 推导）
    scenarios: [bridge-minimal]       # 可选，场景标签：该条目还要进入列出的最小容器
```

规则：

1. **服务类型默认由 id 推导，不重复书写**：`id = service/{短名}` 时，生成器在 `type` 的接口与基类链里按短名匹配
   （基类要算：`[Register(typeof(MapRegistry<string, T>))]` 这类注册的是闭合泛型基类）。
   - 恰好命中 1 个 → `Add{Lifetime}<服务类型, 实现>()`；
   - 命中多个 → 依次按「与实现同命名空间」「非泛型」「与实现同程序集」消歧，仍不唯一报编译错误 `JCC4030`；
   - 命中 0 个且 `id = service/{实现短名}` → 自注册 `Add{Lifetime}<实现, 实现>()`；
   - 命中 0 个且短名不等于实现名 → 编译错误 `JCC4031`。
2. **`service:` 只用于无法推导的场合**：同一实现向多个同名接口注册（如 `Services.Voice.IVoiceService`
   与 `JoinCode.Abstractions.Interfaces.IVoiceService`）时，额外补一条条目并用 `service:` 显式指定，
   避免按短名消歧丢掉注册。`service:` 解析失败报 `JCC4032`。
3. **同 id 多实现是合法设计**（ADR 0179）：多个条目共享同一 partId，开关一起生效；同一实现对多接口注册时，
   实现自身只注册一次，其余接口用工厂转发到该实例。同一份 YAML 内允许同 id 重复条目，
   但 `enabled` / `lifetime` / `reason` 必须一致，否则启动期报错（生效值不得取决于行序）。
4. `IHostedService` 由类型符号判定 → 生成 `AddHostedService<T>()`，partId 取 `service/{实现短名}`。
5. 零件目录（`PartCatalogContribution`）与注册代码由**同一份清单、同一次解析**产出，不再分别扫特性。
6. **`scenarios:` 解决最小容器的第二装配路径**：Bridge 子命令等只建最小容器，不走完整宿主入口；
   历史做法是在代码里把依赖再手写一遍（第二真相）。带 `scenarios` 的条目会被生成进
   `Add{Asm}ScenarioServices(services, scenario)`，最小容器只调这一个方法。
   三条语义必须同时成立，否则会重复注册或解析不到：
   - **豁免宿主程序集过滤**：场景条目的类型常属于被引用程序集，不豁免会被 `filterByCurrentAssembly` 静默丢弃；
   - **不进全量入口**：场景条目只出现在场景方法里，否则完整宿主会重复注册一遍；
   - **运行期解析器承认该字段**：`ServicePartsLoader` 未知字段是 fail-closed，必须加入白名单。
7. **场景标签的粒度是"容器"，不是"运行模式"**：`TransportMode.Stdio/Sse` 这类运行期条件分支无法用清单表达，
   继续保留手写；`scenarios` 只描述「哪个容器需要它」。
6. 生成器只发出「当前编译单元能解析到的类型」，各聚合程序集（Composition / Engine / CLI）各自产出自己的注册方法，重叠注册与今日行为一致。
7. 类型解析失败不报错（该类型由能看见它的程序集负责），由 `--dump-nodes` 的服务数量（目录口径 830）与门禁兜底。
8. **宿主程序集的服务也写进清单**：Engine / CLI 不在 Composition 的最宽闭包里，它们的自注册服务放在
   `services/engine.yaml` / `services/cli.yaml`，由各自程序集的生成器产出注册；这部分不进零件目录
   （目录仍按 Composition 闭包产出 830 条），运行期 ID 校验也只针对**没有 `type:` 的外部覆盖条目**——
   带 `type:` 的条目已在编译期由 `JCC4030/4031/4032` 校验过，不需要再查目录。

## 3. 删除项

| 对象 | 处置 |
|---|---|
| 953 处 `[Register(...)]` | 删除（脚本批量，逐域编译验证） |
| `RegisterAttribute` 类型 | 删除并归档到 `.xxx/` |
| `ServiceRegistrationGenerator` 的服务扫描分支 | 删除，注册改由清单生成；`[RegisterOptions]` 分支保留 |
| `PartCatalogGenerator` 的 `[Register]` 扫描分支 | 删除，服务条目改由清单生成 |
| `services/*.yaml` 中「只有 id」的 569 条 | 升级为带 `type:` 的 830 条 |
| `Verify-ServiceClassification.py` 的覆盖率口径 | 改为「清单条目数 = 目录服务数」，基线 830 |

保留：`[AllowCycle]`（循环依赖豁免仍贴在类上，它不是装配声明）、`[RegisterOptions]`（配置绑定不属于本次范围）。

## 4. 为什么不是「保留特性 + 删 YAML」

保留特性意味着类型声明永续散落 799 个文件，YAML 永远只能是副本或台账；两条事实必然漂移，且「一次看全装配」的产品诉求无法满足。代价是类改名需要同步 YAML 字符串——由生成器的 `JCC4030/JCC4031` 在编译期拦截，不会静默失效。

## 5. 迁移顺序（每步编译 + 真机 + 提交）

1. 新增清单读取器与生成器，特性路径跳过清单已声明类型（去重），单域试点；
2. 脚本把 830 条实现补进 41 份 YAML，`--dump-nodes` 服务数保持 830、distinct id 保持 569；
3. 脚本删除 953 处特性，删特性类型与扫描分支；
4. 全仓编译 + 门禁 + `Run-Acceptance.ps1` 全量验收。

## 6. 验收判据

- `--dump-nodes --json`：`services = 830`、`distinctIds = 569`，与迁移前逐条一致（目录口径 = Composition 闭包）；
- `services/*.yaml` 带 `type:` 的条目 = 917（830 目录服务 + 60 CLI + 24 Engine + 3 个 `service:` 显式补充），
  `Verify-ServiceClassification.py` 基线 917；
- `Verify-PartCatalog.py` / `Verify-Capabilities.py` 绿；
- `jcc -p hi` exit=10，启动耗时不高于迁移前（非交互 2.3–2.6s）；
- 全仓 `Build-AllDomains.ps1` 0 错误 0 警告。
