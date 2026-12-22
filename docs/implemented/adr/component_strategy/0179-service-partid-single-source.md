# ADR 0179: 服务零件 ID 单一真相（一个 ID = 一个可开关能力）

> 根因：场景；运行期策略（ServiceRegistrationGenerator）；目录（PartCatalogGenerator）|---|---|---|| 单实现接口 | service/ISandboxManager | service/ISandboxManager || 多实现接口 | service/ISandboxProvider（所有实现共用一个开关） | service/ISandboxProvider/BubblewrapSandboxProvider（按实现拉长） || IHostedServic…
> 触发条件：涉及「服务零件 ID 单一真相（一个 ID = 一个可开关能力）」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态: **accepted**（2026-12-04 实装并验证，证据见 §6 与 [TASK167](../../../proposed/task/TASK167-P2-DI服务零件清单YAML化.md) §7.6）
- 日期: 2026-12-04
- 决策者: 用户（口径：工程要干净、唯一、统一，不选「更简单但留两套」的方案）
- 上游: [ADR 0178](../../../proposed/adr/component_strategy/0178-parts-catalog-and-yaml-single-composition.md) D5（服务默认全开 + YAML 管例外）
- 影响面: `modules/generators/part_catalog_generator/`、`resources/composition/services/*.yaml`、`non_deliverables_tools/scripts/Verify-PartCatalog.py`、`docs/proposed/task/TASK16x`

## 0. 问题：同一个 `[Register]` 有两套 partId

| 场景 | 运行期策略（`ServiceRegistrationGenerator`） | 目录（`PartCatalogGenerator`） |
|---|---|---|
| 单实现接口 | `service/ISandboxManager` | `service/ISandboxManager` |
| 多实现接口 | `service/ISandboxProvider`（所有实现共用一个开关） | `service/ISandboxProvider/BubblewrapSandboxProvider`（按实现拉长） |
| `IHostedService` | `service/KvStoreTtlCleanupService` | `service/IHostedService/KvStoreTtlCleanupService` |

2026-12-04 取证：`artifacts/obj/Composition/.../GeneratedServiceRegistration.g.cs` 里只有接口形态；
同目录 `PartCatalog_JoinCodeComposition.g.cs` 是拉长形态。`Verify-PartCatalog.py` 用前缀匹配，两种写法都能过门禁，分叉被掩盖。

后果：`services/*.yaml` 已登记的 41 条里有 **16 条是死配置**（housekeeping 1、sandbox 8、scheduling 6、telemetry 1）。
当前只写 `default: enabled`，行为无害；一旦在这些 ID 上写 `enabled: false` 或 `lifetime`，会静默不生效。

根因：目录的「多实现追加实现名」依赖**编译单元内的实现计数**，而运行期只能看到自己程序集；
程序集间计数不一致时无法用同一条规则同时满足两边（例如 `IWorkflowPlugin` 全局 2 个实现、Telemetry 程序集内 1 个）。

## 1. 决策

**服务 partId 只表达「一个可开关的能力单元」，不表达「哪个实现」。**

1. 接口注册：`partId = "service/" + 接口短名`（与该接口有几个实现、在哪个程序集无关）。
2. `IHostedService` 没有消费契约，按实现区分：`partId = "service/" + 实现短名`。
3. `PartCatalogGenerator` 采用同一规则，**删除「多实现追加实现名」逻辑**；`--dump-nodes` 的 `parts.services`
   保留「一个 `[Register]` 一条明细」，允许多条明细共享同一 `id`（多实现共享开关），实现细节继续看 `implementation` 字段。
4. `Verify-PartCatalog.py`：服务 ID 允许重复，但 `(id, implementation)` 必须唯一；YAML 引用改为**精确匹配**，
   不再接受 `service/IFoo` 前缀覆盖 `service/IFoo/Impl`。
5. 覆盖率口径按**类型数**统计（41 / 830），不按唯一 ID 数（改写后 YAML 条目数会从 41 降到 30）。

## 2. 备选方案与否决理由

| 方案 | 否决理由 |
|---|---|
| A 运行期对账（记录查询过的 ID，事后报「配置了但没查询」） | 只止血，不统一；两套 ID 规则仍并存，新人仍会照目录形态写 |
| B 目录补 `policyId`，id 保持类型级 | 两个字段长期并存，误用面更大；「唯一」不成立 |
| C 运行期按实现拆 ID（`service/IXxx/Impl`） | 依赖「同接口实现数」，跨程序集无法得出同一答案；要么全局计数（运行期不可得），要么按程序集计数（跨程序集撞 ID） |
| D 所有服务一律拉长 `service/{接口}/{实现}` | 规则确定但 ID 冗长、41 条 YAML 全改写；且「关掉一个实现」不是本项目的开关语义（沙箱 provider 由策略选择，不由 YAML 关） |

## 3. 后果

正向：

- 一条 YAML 就对应一个真实生效的开关；不存在「写了但永远不查询」的 ID。
- 运行期生成代码零改动（本来就是这个规则）；目录、门禁、YAML 向运行期对齐。
- 多实现接口的禁用语义明确：关掉接口 = 关掉该能力的全部实现，不会留下一半实现带病工作。

负向/风险：

- 无法用 YAML 单独禁用一个实现；若将来确有需求，应按「提供方策略配置」解决，而不是给 partId 加层级。
- `--dump-nodes` 的 `parts.services` 会出现重复 `id`；消费方必须以 `(id, implementation)` 为键。
- 存量 16 条 YAML 必须改写为接口/实现形态（数据修正，无行为变化）。

## 4. 迁移与回滚

- 顺序：ADR → 目录生成器 → 门禁 → 4 份 YAML → 全量验收 → 文档回填。
- 回滚：目录生成器恢复计数拉长 + 门禁恢复前缀匹配 + YAML 回退即可；无数据迁移、无持久化格式变化。
- 兼容性：`service/IFileSystem`、`service/ILoggerFactory` 等关键项本来就是接口形态，不受影响。

## 5. 明确不做

- 不在本次实现「启动期未知 partId 列候选」；统一口径后另行立项（可用生成期已知 ID 集合或运行期查询对账）。
- 不改变 `[Register]` 语义、不改变默认全开策略、不改变 `serviceCount`（仍是 `[Register]` 类型数）。

## 6. 验证（2026-12-04）

| 项 | 命令 | 结果 |
|---|---|---|
| 重建 | `dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-incremental` | 0 警告 0 错误 |
| 目录 | `jcc --dump-nodes --json` | `serviceCount=830`、明细 830、`distinctIds=569`、`/Impl` 形态 0 条、`(id, implementation)` 重复 0 |
| 门禁正/负 | `Verify-PartCatalog.py` | 正向 `[OK]`；临时写 `service/ISandboxProvider/BubblewrapSandboxProvider` → `[FAIL] 引用不存在的服务零件`；移除后恢复 `[OK]` |
| 配置 | 4 份 `services/*.yaml` | 41 条去重为 30 条；`[COMPOSE] services loaded=30 files=5 disabled=0` |
| 运行期命中 | 外部 `JCC_SERVICES_DIR` 禁用 `service/KvStoreTtlCleanupService` | `[SERVICE-PART] disabled=...`、`disabled=1`、exit=10 |
| 全量 | `Run-Acceptance.ps1` | `PASS=43 FAIL=0 SKIP=0`（`.xxx/logs/acceptance/20261204-014053/summary.md`） |
| 合并对齐（#843/#845） | `bridge.yaml` 49→27、`mcp.yaml` 52→26；跨文件重复 `service/IWorkflowPlugin` 只留 `telemetry.yaml` | 98 条配置全部精确命中；`Verify-ServiceClassification.py --write` → 基线 98 |
