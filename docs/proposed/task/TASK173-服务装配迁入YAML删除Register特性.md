# TASK173 — 服务装配迁入 YAML（删除 `[Register]`）

> 决策：[ADR 0180](../adr/0180-service-manifest-yaml-single-truth.md)
> 起点：`w1`（PR #850 合入后与 `main` 同点）
> 纪律：每阶段「编译 → 真机 → 提交」，不新建分支。

## 阶段与判据

### A. 机制（不动现有注册行为）✅

- [x] `ServiceManifestYaml`（`modules/generators/shared/`）：两个生成器共用同一份解析，避免规则漂移
- [x] 服务注册改由 `ServiceRegistrationGenerator` 消费清单（不再单开生成器，避免同一 partial 方法两个产出方）：
  - [x] `type` → `compilation.GetTypeByMetadataName`，解析不到直接跳过
  - [x] 服务类型按 `id` 短名在「接口 + 基类链（含闭合泛型）」匹配；多个候选按同命名空间→非泛型→同程序集消歧，仍不唯一报 `JCC4030`
  - [x] 命中 0 个且 `id = 实现短名` → 自注册；`service:` 显式指定无法推导的服务类型（解析失败 `JCC4032`）
  - [x] `IHostedService` → `AddHostedService<T>()`
  - [x] 同一实现对多接口：自身注册一次，其余接口工厂转发
  - [x] 沿用 `ServicePartPolicy.IsEnabled` / `LifetimeOverride` 与禁用打点
- [x] `PartCatalogGenerator` 的服务条目改由同一清单产出（与节点条目合并排序，按 `(Id, TypeName)` 去重）
- [x] 特性路径去重：同一 (实现, 零件 ID) 由清单产出后特性路径跳过
- [x] 同 id 多实现在同一文件内重复条目：`ServicePartPolicy.Load` 放宽为「配置一致即合法」，不一致仍 fail-closed
- [x] 试点：`services/io.yaml` 21 条 `type:` → 编译 → `--dump-nodes` 服务数仍 830（并用错误类型做变异测试确认清单路径真的驱动注册）

### B. 数据 ✅

- [x] 脚本从 `obj/**/PartCatalog_JoinCodeComposition.g.cs` 提取 (id, type, lifetime)，按现有 41 份文件的 id 归位，生成 830 条带 `type:`
- [x] 校验：`services = 830`、`distinctIds = 569`、`Verify-PartCatalog.py` / `Verify-ServiceClassification.py` / `Verify-Capabilities.py` 绿
- [x] 3 处「同一实现向两个同名接口注册」用 `service:` 补显式条目（Voice/Vcr/SkillSearch）

### C. 删特性 ✅

- [x] 脚本删除 799 个文件里的 953 处 `[Register(...)]`
- [x] 删 `ServiceRegistrationGenerator` 服务扫描分支（保留 `[RegisterOptions]`）
- [x] 删 `PartCatalogGenerator` 的 `[Register]` 扫描分支
- [x] `RegisterAttribute` 移到 `.xxx/`（`ServiceLifetime` 拆到独立文件保留）
- [x] `Verify-ServiceClassification.py` 口径改为「目录服务全覆盖 + 声明条目只增不减」，基线 917
- [x] 发现并补齐 Composition 闭包外的宿主服务：`services/cli.yaml`（60 条）、`services/engine.yaml`（24 条）
- [x] `Verify-PartCatalog.py` / 运行期 `ValidateAgainstCatalog` 对「带 type 的条目」放行（编译期已校验）

### D. 总验收

- [ ] `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` 0 错误 0 警告
- [ ] `Run-Acceptance.ps1` FAIL=0
- [ ] `jcc -p hi` exit=10，非交互耗时 ≤ 2.6s
- [ ] `--dump-nodes --json` 与迁移前逐条比对一致

## 关键文件

| 作用 | 路径 |
|---|---|
| 现有注册生成器 | `modules/generators/mcp_tool_dispatch_generator/ServiceRegistrationGenerator.cs` |
| 现有目录生成器 | `modules/generators/part_catalog_generator/PartCatalogGenerator.cs` |
| 节点绑定生成器（可复用解析写法） | `modules/generators/part_catalog_generator/NodeBindingGenerator.cs` |
| 清单 YAML | `resources/composition/services/*.yaml` |
| 目录汇聚点 | `modules/composition/composition/dependency_injection/core/PartCatalogContribution.cs` |
| 装配入口 | `modules/composition/composition/dependency_injection/core/ServiceRegistration.cs` |
| AdditionalFiles 注入点 | `modules/composition/composition/Composition.csproj`、`modules/apps/engine/JoinCode.Engine.csproj`、`modules/apps/cli/JoinCode.csproj` |
