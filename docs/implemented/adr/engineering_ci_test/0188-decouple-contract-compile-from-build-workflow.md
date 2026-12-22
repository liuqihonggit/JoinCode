# 0188 - 把 Contract Compile 从 ci-build 工作流解耦，测试不再等它

> 根因：ADR 0187 腿 B 落地后，重编耗时被压下去了，但 CI 墙钟只从 6.3m 降到 8.0m（cache-miss 场景），时间轴（run 1589，全绿 27/27）暴露出真正的大头不在编译，而在编排串行。
> 触发条件：涉及「把 Contract Compile 从 ci-build 工作流解耦，测试不再等它」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-08 文档治理核对：工作流在线运行）
- 日期：2026-12-07
- 类别：engineering_ci_test
- 相关：ADR 0187（组件增量打包）、PR #723（契约漂移一次红九份）、PR #729

## 背景

ADR 0187 腿 B 落地后，重编耗时被压下去了，但 CI 墙钟只从 6.3m 降到 8.0m（cache-miss 场景），
时间轴（run 1589，全绿 27/27）暴露出真正的大头不在编译，而在**编排串行**：

| 时刻 | 事件 |
|---|---|
| 0s | `detect` 起跑（11s） |
| 13s | `build / Build`（178s）与 `build / Contract Compile`（244s）起跑 |
| 13~257s | **只有这 2 个 job 在跑**，其余 25 个 job 全部空等 |
| 259s | 20 个测试 job 同时起跑（runner 20 槽占满） |
| 310s | `Unit - apps-tools` 才排到槽位 |
| 475s | E2E - Mock Server C 结束 |

并发度曲线：`0:2 30:2 … 240:1 → 270:20 → 330:18 → 390:6 → 480:1`。
一次 PR 有 **246 秒（占墙钟 51%）机器几乎全空**。

根因是一条依赖边：

```yaml
unit-tests: { needs: [detect, build] }   # build = 整个 ci-build.yml 可复用工作流
```

`ci-build.yml` 里有**两个 job**：`Build`（178s）与 `Contract Compile`（244s）。`needs:` 指向的是
整个可复用工作流，于是测试等的是较慢的那个。证据：Contract Compile 257s 结束、测试 259s 起跑，
而 Build 早在 191s 就结束了。Contract Compile **不产出任何 artifact、无任何 job 消费它**，
它只是"所有实现方能否编译"的门禁 —— 却把 25 个 job 挡了 4 分钟。

## 决策

把 `contract-compile` 从 `ci-build.yml` 迁到 `ci-architecture.yml`（后者已 `needs: detect`，与 Build 并行）。

- `ci-architecture.yml` 新增 `contract-changed` 输入，由 `ci.yml` 从 `detect.outputs.contract` 传入
- job 名保持 `Contract Compile (all implementers)` 不变；它不在分支保护必需检查清单内
  （已核实：必需检查 22 项，含 `build / Build`，不含本 job），迁移不产生"等一个永不出现的检查"
- 门禁语义不变：仍只在改动命中 `interfaces|models|Directory.Build.*` 时运行

## 放弃的备选

| 备选 | 为什么放弃 |
|---|---|
| 保留在 `ci-build.yml`，让测试 `needs` 指向内部某个 job | GitHub 的 `needs` 只能指向调用方能看到的 job，无法穿透到可复用工作流内部 |
| 把 `contract-compile` 挪进 `ci-unit-tests.yml` | 同样会被 `needs: unit-tests` 的其它调用方拖住，且它不属于单元测试语义 |
| 直接删掉这个闸门 | PR #723 的真实事故：接口加参数、4 个测试 fake 没跟，一次红 9 份。闸门有价值，只是不该挡路 |
| 让 Contract Compile 改用 `UsePackedComponents=true` 加速 | 它要验的正是"实现方是否跟上了契约"，用包编译就绕过了源码实现方；且必须等 Build 产出包，变串行 |

## 预期影响

- 测试 job 起跑时刻：259s → **约 191s**，墙钟 482s → **约 415s**（−67s）
- 机时不变（Contract Compile 仍跑 244s），但它不再决定测试何时开始
- **槽位风险（需实测）**：191s 时共有 22 个 job 竞争 20 槽（21 个测试 job + 仍在跑的 Contract Compile），
  会有 2 个 job 排队。若排队的是 E2E 分片（216s 的最长 job），收益会被吃掉一部分，
  落地后须实测"测试起跑时刻"与"E2E 分片起跑时刻"两个点再判断是否要叠加 P4（合并微型闸门 job）。

## 验收

1. 契约面 PR 上，测试 job 起跑时刻 ≈ `build` 结束时刻（不再是 `contract-compile` 结束时刻）
2. `Contract Compile (all implementers)` 仍只在契约面改动时出现且仍会红
3. 普通 PR（无契约改动）不出现该 job，墙钟不劣化
4. 分支保护必需检查全部仍能正常出结论

## 回退

把 `contract-compile` job 原样搬回 `ci-build.yml`，并把 `ci.yml` 的 `with: contract-changed` 从
`architecture` 挪回 `build`。两个文件、无数据迁移。
