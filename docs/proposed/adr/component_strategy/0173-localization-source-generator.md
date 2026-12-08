# ADR 0173 — 本地化注册表源生成：17 个手写 Register 方法改为生成

- 状态：proposed
- 日期：2026-12-01
- 关联：ADR 0019（枚举 + 源码生成器）、LocalizerInitializer Phase 2 注释

## 背景

本地化当前是"键常量 + 手写注册表"双份维护：

- `StringKey.*.cs`（17 个分部）定义 2032 个 `public const string` 键；
- `LocalizerInitializer.*.cs`（17 个分部）各手写 `RegisterXxxEntries(defaultEntries, zhEntries)`，
  逐键写 `defaultEntries[StringKey.X] = "..."; zhEntries[StringKey.X] = "...";`（约 3830 行）；
- `LocalizerInitializer.Initialize` 手工按固定顺序调用 17 个 Register 方法。

实测漂移：2032 个键中 117 个从未注册（`L.T` 返回键名），另有 3 个键在 default 表内、2 个键在 zh 表内重复赋值。
`LocalizerInitializer.cs` 注释已注明"Phase 2 源码生成器就绪后，DefaultStrings/ZhStrings 将自动生成"。

## 决策

1. 新增 `Localization.Generator`（IIncrementalGenerator，`modules/generators/localization_generator/`）。
2. 17 个 `LocalizerInitializer.*.cs` 保留为**数据源**，通过 `<AdditionalFiles>` 传给生成器，不再参与编译
   （`<Compile Remove="LocalizerInitializer.*.cs" />` 后重新 Include 主文件 `LocalizerInitializer.cs`）。
3. 生成器解析数据文件中的 `defaultEntries[StringKey.X] = "...";` / `zhEntries[StringKey.X] = "...";`，
   生成 `LocalizerInitializer.Generated.g.cs`，内含唯一的 `RegisterGeneratedEntries(defaultEntries, zhEntries)`。
4. 生成顺序按原 `Initialize` 调用顺序（Core → Skill → … → Eyes），保证重复键的覆盖结果与现状一致。
5. `LocalizerInitializer.Initialize` 删除 17 个手工调用，改为调用 `RegisterGeneratedEntries`；`L.Initialize` 行为不变。
6. `StringKey` 常量表本轮保留：键仍在编译期显式声明，便于 IDE 导航与 `nameof`；后续可再评估由数据文件生成键。

## 备选方案（放弃）

- **把文本搬进 `[Localized("en","zh")]` 特性再生成全部注册表**：真正单一真相源，但需迁移 1915 条文本并处理字符串转义，
  迁移脚本风险高；本轮先用数据文件收敛"手写代码"。
- **只在生成器里做一致性校验（诊断 117 个未注册键）**：解决漂移但不消除 3830 行手写注册代码，收益不足。
- **外部 JSON/YAML 资源文件**：非程序员可维护，但引入新格式与工具链；当前文本仍在 C# 源码内，迁移成本高。

## 影响

- 构建：新增生成器项目与分析器引用；17 个数据文件不再编译（内容仍保留在仓库）。
- 运行时：注册表内容与顺序不变（默认中文基底 + 非 zh 用英文覆盖的逻辑不变）。
- 可维护性：注册代码由生成器统一产出，键/文本漂移只需修数据文件；未注册键清单可后续用诊断补全。
- 验收：`Infrastructure.Localization` 编译通过；`L.T` 既有键返回值不变；PR CI 全量编译 + 本地化相关测试通过。