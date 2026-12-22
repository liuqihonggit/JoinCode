# 0235. 不变量登记册与轻量属性测试契约

> 根因：先纠正一个名字陷阱：ADR 0028《InvariantGlobalization 渐进式双语策略》中的 "Invariant" 指 .NET 的 InvariantGlobalization=true（剥离 ICU 数据），与「代码不变量 / 系统不变量」无关。搜索 "invariant" 命中它属于误报，不得作为本决策的依据。
> 触发条件：涉及「不变量登记册与轻量属性测试契约」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

> 🔗 **关联**：[0194](0194-test-only-key-points-policy.md)（测试只守关键点）、[0233](0233-blocking-must-guide.md)（拦截即引导）、[0161](../../../proposed/adr/engineering_ci_test/0161-architecture-contract-analyzer-and-gate.md)（架构契约，仍 proposed）、[0028](0028-invariant-globalization.md)（**名字歧义，见 §1**）
> 📌 **落地来源**：Lauren Tan（@poteto）四条提示词第③条「每个 bug 变成属性测试」、第④条「找出隐式不变量，形式化证明或找反例」
> 📅 **日期**：2026-12-21
> - 决策者：项目架构组

## 1. 背景与歧义澄清

**先纠正一个名字陷阱**：ADR 0028《InvariantGlobalization 渐进式双语策略》中的 "Invariant" 指 .NET 的 `InvariantGlobalization=true`（剥离 ICU 数据），与「代码不变量 / 系统不变量」**无关**。搜索 "invariant" 命中它属于误报，不得作为本决策的依据。

当前项目的真实缺口：

| 能力 | 现状 | 缺口 |
|------|------|------|
| 回归测试 | ADR 0194 规定「曾出 bug 处补测试」 | 全是单点 `[Fact]`，一个用例只能覆盖一条路径 |
| 隐式不变量 | 散落在代码注释与测试断言中 | 无登记册、无「断言是否可执行」的校验 |
| 架构契约 | ADR 0161 仍 proposed | 域边界规则未落地 |
| 属性测试框架 | 无 FsCheck / QuickCheck | 无生成器、无参考模型 |

土豆姐第④条要求「形式化证明或找反例」。对本项目而言，可执行的近似不是引入定理证明器，而是**用参考模型（reference model）作为 oracle，对生成输入做等价性对比**——任何反例都会让测试变红，这比文档里的自然语言不变量强得多。

## 2. 决策

### D1 不变量登记册

新增 `resources/invariants.yaml`，沿用 `resources/*` 的集中治理模式。每条记录字段：

| 字段 | 含义 | 约束 |
|------|------|------|
| `id` | 稳定标识 | 全局唯一，格式 `<域>-<序号>` |
| `subject` | 被约束的类型/契约 | 必须能在仓库中找到对应源码 |
| `statement` | 不变量陈述 | 自然语言，但必须是**可证伪**的断言 |
| `oracle` | 验证手段 | `reference_model` / `algebraic` / `metamorphic` 三选一 |
| `assertion` | 可执行断言 | 格式 `ClassName.MethodName`，指向真实测试方法 |
| `status` | 状态 | `active` / `proposed` |
| `source_bug` | 来源 bug（可选） | 关联 fix 提交或 issue |

`active` 的每条记录**必须**有可执行的 `assertion`；`proposed` 允许只有陈述，但不得进门禁的「已经守住了」统计。

### D2 属性测试用 xunit Theory + MemberData，不引入 FsCheck

| 方案 | 判定 |
|------|------|
| xunit `[Theory]` + `MemberData` 确定性种子 | ✅ 采用：零新增依赖，生成器是纯 C# 方法，AOT/反射风险为零 |
| FsCheck / QuickCheck | ❌ 否决：依赖反射与表达式树，与 NativeAOT 强制（ADR 0002/0042）冲突；且为试点引入新包收益不抵成本 |
| 纯随机 `[Theory]` 无种子 | ❌ 否决：反例不可复现，违反 ADR 0080「真实输出可追溯」 |

生成器的值域必须**覆盖边界**：空输入、重复输入、超过容量、null/空字符串。种子在 `MemberData` 中显式列出，测试失败时可直接复现。

### D3 三类 oracle

| oracle | 定义 | 本轮例子 |
|--------|------|----------|
| `reference_model` | 用更简单、独立实现的模型算出期望值，与被测系统对比 | `inputs.Where(非空).Distinct().TakeLast(capacity)` 对比 `ToListAsync()` |
| `algebraic` | 代数律：操作组合满足恒等式 | `Add(x)` 两次 == `Add(x)` 一次（幂等） |
| `metamorphic` | 蜕变关系：输入变换后输出的期望变化可推导 | `ClearAsync()` 后集合为空、随后可继续添加 |

### D4 试点域：BoundedUUIDSet

选它因为它同时满足三个条件：① 纯逻辑、无 I/O；② 已有 12 个单点 `[Fact]`（ADR 0194「曾出 bug 处」）；③ 不变量可形式上用参考模型表达（FIFO 环形缓冲 + 去重）。

属性测试类 `BoundedUUIDSetPropertyTests` 用一组 `(capacity, inputs)` 种子一次性覆盖原单点的全部场景，并对**每个**种子同时断言：有界性、去重性、FIFO 顺序、淘汰语义、幂等性。

### D5 门禁 Verify-Invariants.py

校验规则：

1. `id` 唯一、`statement` 非空且可证伪、`oracle` 合法；
2. `active` 记录的 `assertion` 必须能在仓库 `*.cs` 中找到对应方法名；
3. `subject` 必须对应存在的源码类型名；
4. FAIL 输出遵守 ADR 0233 三要素（根因 / 可执行替换 / 豁免出口）；
5. `--strict` 接入 CI 架构门禁。

### D6 触达即补

只登记本轮试点的不变量，不回溯全仓库。后续修复 bug 时按 ADR 0194 补回归测试，并**同步登记**一条不变量——让「每个 bug 都留下规则」从纪律变成可观测的台账。

## 3. 考虑的替代方案

| 方案 | 否决理由 |
|------|----------|
| 引入定理证明器（TLA+ / Coq） | 与 C# 产物脱节，无法在运行期拦截；本项目需要可执行反例而非纸面证明 |
| 一次性登记全仓库不变量 | 违反「触达即补」，且无法验证存量陈述是否可执行 |
| 把不变量只写进代码注释 | 正是土豆姐反金字塔最底层；AI 信任可执行断言远胜过注释 |
| 用随机生成器不固定种子 | 反例不可复现，无法真机验收 |

## 4. 后果

- **正面**：不变量从「散落的自然语言」变成「登记 + 可执行断言 + CI 校验」；一个属性测试覆盖原本十几个单点用例的组合空间。
- **代价**：新增一个 yaml 与一个门禁脚本；属性测试比单点测试更难读（需要理解参考模型）。
- **风险**：参考模型本身可能有 bug（oracle 错误会让测试误红/误绿）。缓解：参考模型必须用与被测实现不同的算法路径（用 LINQ `Distinct/TakeLast` 对比环形缓冲 CAS），且属性测试本身要有一条「故意注入错误」的反例验收。

## 5. 验证

见 `docs/implemented/task/TASK329-不变量登记册与属性测试试点.md` 四列验收表：属性测试正例、故意注入缺陷的反例、门禁正反例、编译与测试、CI 接线。
