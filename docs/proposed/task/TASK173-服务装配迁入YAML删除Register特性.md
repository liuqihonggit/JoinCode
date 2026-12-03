# TASK173 — 服务装配迁入 YAML（删除 `[Register]`）

> 决策：[ADR 0180](../adr/0180-service-manifest-yaml-single-truth.md)
> 起点：`w1`（PR #850 合入后与 `main` 同点）
> 纪律：每阶段「编译 → 真机 → 提交」，不新建分支。

## 阶段与判据

### A. 机制（不动现有注册行为）

- [ ] `ServiceManifestReader`：解析 `resources/composition/services/*.yaml` 的 `parts[].{id,type,lifetime}`
- [ ] `ServiceManifestGenerator`（`part_catalog_generator` 工程）：
  - [ ] `type` → `compilation.GetTypeByMetadataName`，解析不到直接跳过
  - [ ] 接口按 `id` 短名在 `AllInterfaces` 里匹配：1 个 → 映射注册；0 个且 id=实现短名 → 自注册；>1 个 → `JCC4030`
  - [ ] `IHostedService` → `AddHostedService<T>()`
  - [ ] 同一实现对多接口：自身注册一次，其余接口工厂转发
  - [ ] 沿用 `ServicePartPolicy.IsEnabled` / `LifetimeOverride` 与禁用打点
- [ ] `PartCatalogGenerator` 的服务条目改由同一清单产出（与节点条目合并排序）
- [ ] 特性路径去重：`[Register]` 类型若已在清单声明则跳过（本阶段两者并存不重复注册）
- [ ] 试点：`services/io.yaml` 补 21 条 `type:` → 编译 → `--dump-nodes` 服务数仍 830

### B. 数据

- [ ] 脚本从 `obj/**/PartCatalog_JoinCodeComposition.g.cs` 提取 (id, type, lifetime)，按现有 41 份文件的 id 归位，生成 830 条带 `type:`
- [ ] 校验：`services = 830`、`distinctIds = 569`、`Verify-PartCatalog.py` 绿

### C. 删特性

- [ ] 脚本删除 799 个文件里的 953 处 `[Register(...)]`
- [ ] 删 `ServiceRegistrationGenerator` 服务扫描分支（保留 `[RegisterOptions]`）
- [ ] 删 `PartCatalogGenerator` 的 `[Register]` 扫描分支
- [ ] `RegisterAttribute` 移到 `.xxx/`（禁止直接删除文件）
- [ ] `Verify-ServiceClassification.py` 口径改为「清单条目 = 目录服务数」，基线 830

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
