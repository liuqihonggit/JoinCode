# 0260. 工具执行中间件接线门禁：service 登记、节点声明与 profile 装配必须一一对应

> 根因：`IToolExecutionMiddleware` 的接线分散在 `resources/composition/services/*.yaml`（DI 服务登记）、`resources/composition/nodes/web.yaml`（`tool-execution-pipeline:*` 节点绑定）、`resources/profiles/base/web.yaml`（管道节点与 priority）三份手工清单；漏掉 nodes 或 profile 任一处时 DI 仍正常注册，运行期静默少装中间件且无任何报错（FIX021 实测 `GitCommitConstraintHidingMiddleware` 与 `ToolExecutionLoggingMiddleware` 均登记为服务但未接入管道）。
> 触发条件：新增、改造、删除或重命名任何 `IToolExecutionMiddleware` 实现或其服务/节点/profile 登记时适用；其他 `IToolExecutionMiddleware` 以外的管道中间件暂不适用。
> 有效期：2027-12-28（复审前有效；到期按第四十一条复审续期，条件变化即重估）

- 状态：accepted（2026-12-28）
- 日期：2026-12-28
- 决策者：项目负责人
- 关联：[ADR 0258](0258-user-project-footprint-guard.md) · [FIX021](../../fix/FIX021-工具执行中间件未接线与冗余日志中间件清理.md) · [ADR 0241](0241-jcca-project-style-regulation.md)（第十三条开关分级、第十九条纵深防御）

## 决策

1. `resources/composition/services/*.yaml` 中登记的每个 `service/IToolExecutionMiddleware` 必须在 `resources/composition/nodes/web.yaml` 有且仅有一个 `tool-execution-pipeline:<id>` 节点绑定其 `type`，并在 `resources/profiles/base/web.yaml` 的 `tool-execution-pipeline.nodes` 出现且声明唯一整数 `priority`。
2. 反向同样成立：`tool-execution-pipeline:*` 节点（`type` 或 `factory`）必须全部在 profile 中装配；`type` 节点必须是已登记的 `service/IToolExecutionMiddleware`；profile 中不得出现无节点的孤儿 id。
3. 冗余或被取代的中间件必须归档实现文件、删除 `services/*.yaml` 登记，不得以「已登记但未接线」的死代码形态留在仓库。
4. 静态门禁 `non_deliverables_tools/scripts/Verify-ToolExecutionMiddlewareWiring.py` 是唯一自动判定入口，必须接入 `.github/workflows/ci-unit-tests.yml` 的 `module-order-cli` job；任何一处在门禁中失败即阻断合并。
5. 行为型中间件接线到管道时，须按 ADR 0241 第十三条提供可回退开关并进行「关 → 开 + 父级关闭」真机二值验收。

## 替代方案（不采纳）

| 方案 | 放弃原因 |
|---|---|
| 只靠人工 review 检查接线 | 三份 YAML 分散，漏登记无编译/运行期报错，本次两个中间件长期静默未接线即为例证 |
| 运行期启动时对未接线服务抛异常 | 装配期强耦合、影响测试与最小宿主；静态门禁可在 CI 阶段更早拦截且无运行期风险 |
| 把服务登记自动推导为节点与 profile | 改变数据驱动装配的显式真相结构，节点顺序与 priority 仍需人工决策，收益不抵改造成本 |

## 验证

- 门禁：`python non_deliverables_tools/scripts/Verify-ToolExecutionMiddlewareWiring.py` 输出 `[OK] 工具执行中间件接线一致：17 个中间件服务 ↔ 17 个类型节点 + 1 个工厂节点 ↔ 18 个 profile 节点`。
- 单测：`GitCommitConstraintHidingMiddlewareTest` 覆盖子开关关闭放行与总开关关闭覆盖子开关；真机二值见 FIX021。