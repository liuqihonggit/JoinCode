# TASK168 — P3 工具与命令表面统一

> 总纲：[TASK164](TASK164-零件化总纲-零件目录与YAML单一装配.md) · 前置：[TASK165 P0](TASK165-P0-零件目录基座与Profile分片.md) 已合并
> **定位**：工具与命令表面**已经大部分 YAML 化**（ADR 0157、TASK100 S4/S6/S7）。本任务不做推倒重来，只做「源头收敛 + 三方对账 + 开关可裁剪 + 门禁」。
> **纪律**：先取证再改。任何「看起来硬编码」的清单，先查它是不是生成物（文件头常写「不要手改」）。

## 1. 一页速览

| 项 | 内容 |
|---|---|
| 目标 | 工具/命令的「描述、注册、分发、帮助、裁剪」五处同源；门禁锁住漂移 |
| 非目标 | 不重写 `[McpTool]` 描述源（ADR 0157 明确推迟）；不改工具实现；不恢复 `tool-dispatch` 死声明 |
| 现有源 | `resources/tools/base.yaml`（基础工具）、`cli_groups.yaml`（分组索引，生成物）、`policies/*.yaml`（组策略）、`group_map.yaml`；`cli-commands` 契约节点表：[CliCommandNodes.cs](file:///d:/project/w1/modules/apps/cli/core/commands/core/CliCommandNodes.cs) |
| 独占文件 | `resources/tools/**`、`modules/tools/**`、`modules/apps/cli/core/commands/**`、`non_deliverables_tools/scripts/Verify-ToolSurface.py` |
| 验收 | 关掉一个工具组 → 工具从 `jcc tool tree` 与模型工具面同时消失；`jcc -h` 与节点表一致；门禁负向实验红 |

## 2. 现状链路（先核对，改前必须逐条取证）

```
[McpTool] 源方法
   └─ scripts/migrate_mcp_tools_to_cli_nodes.py
        └─ modules/tools/cli_nodes/groups/<group>/node.yaml + help.txt
             └─ resources/tools/cli_groups.yaml（索引，注释「不要手改」）
                  └─ ToolsSection（系统提示词里的工具面）
                       └─ 模型调用 <exe> -h / 直接调用

resources/tools/base.yaml ── 基础工具（进供应商原生 tools 数组）
resources/tools/policies/*.yaml ── 每组的权限/信任策略
resources/tools/group_map.yaml ── 分组映射

CliSubCommand 枚举 + CliCommandNodes.All + profile `cli-commands`
   └─ FlatSubCommandRouter（无 switch，按节点表分发）
   └─ jcc -h（应同源）
```

需核对的怀疑点（逐条给出结论，不允许「应该没问题」）：

| # | 怀疑点 | 取证方式 | 期望 |
|---|---|---|---|
| 1 | `cli_groups.yaml` 的 `tools` 数字与分组 `node.yaml` 实际条数不一致 | 重跑生成脚本 + diff | 零差异 |
| 2 | `base.yaml` 中存在 `[McpTool]` 已不存在的工具 ID（幽灵）或反之（孤儿） | 脚本双向差集 | 零差异 |
| 3 | 某分组缺 `policies/<group>.yaml` | 枚举组 + 文件存在性 | 全覆盖 |
| 4 | `CliSubCommand` 枚举值无对应 `CliCommandNode` | 反射/脚本比对枚举与 `CliCommandNodes.All` | 零缺失 |
| 5 | `CliCommandNodes.All` 有但 profile `cli-commands` 未声明（或反之） | dump + 脚本比对 | 零差异（除非显式 park） |
| 6 | 别名（`rc`/`remote`）重复指向不同节点 | 脚本检查别名唯一 | 零冲突 |
| 7 | `jcc -h` 与节点表不同源 | 禁用一条命令后看帮助 | 禁用项不出现 |
| 8 | `tool-dispatch` 死声明复活 | `grep "tool-dispatch" resources/ modules/` | 0 声明、0 工厂 |

## 3. 施工步骤

### S1 取证脚本（先做，不改行为）

新增 `non_deliverables_tools/scripts/Verify-ToolSurface.py`，输出四张表：

1. `base.yaml` ↔ `[McpTool]` 双向差集；
2. `cli_groups.yaml` ↔ 各组 `node.yaml` 计数与 tool_ids 差集；
3. `policies` 覆盖表；
4. `CliSubCommand` ↔ `CliCommandNodes.All` ↔ profile `cli-commands` 三方差集。

先跑基线，把差异写入任务文档；差异为 0 也要留证据（防止以后漂移）。

### S2 关闭漂移源

- `cli_groups.yaml` 若被手改过：重跑
  `python scripts/migrate_mcp_tools_to_cli_nodes.py --out modules/tools/cli_nodes/groups --index-only`
  并把生成命令写入 CI（或加「生成后 diff 为空」门禁）。
- `base.yaml` 幽灵/孤儿：按工具真实存在性修正；删条目要确认无消费方（禁止直接删文件，按 AGENTS.md 归档）。
- 缺 policy 的组：补最小策略或显式登记「无策略」并在 `cli_groups.yaml` 里注明。

### S3 裁剪能力（若核对发现缺失）

目标：`excludes` 一个 tool-group 节点后：

- `ToolsSection` 不再列出该组；
- `jcc tool tree` 不显示该组；
- 模型工具面（供应商原生 tools / 组索引）同步消失；
- `<exe> -h` 仍可作为独立 exe 调用（隔离 exe 不受影响），但不再被模型发现。

若当前实现只在提示词层隐藏、注册层仍全量，则补一个「组启用集合」查询接口（读 profile 的 `tool-groups` 节点），让三处共用。

### S4 命令表面同源

- 确认 `jcc -h`、`FlatSubCommandRouter`、`CliCommandNodes.All`、profile `cli-commands` 四处同源。
- 若帮助文本仍是手写列表：改为从节点表生成（保持输出格式不变，用快照测试锁格式）。
- 别名冲突：在节点表加载期 fail-closed（启动失败并指出两个节点）。

### S5 门禁与 CI

- `Verify-ToolSurface.py` 接入 CI（放在既有 node gate job）。
- 负向实验：
  1. 手改 `cli_groups.yaml` 一个计数 → 门禁红；
  2. 在 `base.yaml` 加一个不存在工具 → 红；
  3. 新增一个 `CliSubCommand` 值但不加节点 → 红；
  4. 给两个节点配同一别名 → 启动失败。

## 4. 验收（纵深防御）

### 4.1 编译

```powershell
dotnet build modules/apps/cli/JoinCode.csproj -c Debug
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed
```

### 4.2 真机

| 项 | 操作 | 判据 |
|---|---|---|
| 工具树 | `jcc tool tree` | 组数/工具数与 `cli_groups.yaml` 一致 |
| 帮助 | `jcc -h` | 与节点表一致；禁用命令不出现 |
| 关闭工具组 | 外部 profile `excludes: tool-groups/<id>` | 启动成功；`jcc tool tree` 不含该组；`ToolsSection` 打点不含该组 |
| 组 exe 直调 | `jcc-tool-file -h` | 仍可用（隔离 exe 不受 profile 影响） |
| 命令禁用 | 外部 profile `excludes: cli-commands/<node>` | `jcc <cmd>` 返回明确「未启用」错误，退出码符合约定 |
| 别名冲突 | 外部 profile 引入冲突别名 | 启动 fail-closed，错误指出两个节点 |
| 资源错误 | `resources/tools` 缺 policy | 门禁红；启动按设计 fail-closed 或显式降级（不得静默） |
| GIF | `jcc tool tree` + `jcc -h` | `.xxx/records/p3-*.gif` 或等价日志 |

### 4.3 对账

- 工具总数：`jcc tool tree` 实测 = `cli_groups.yaml` 的 `tools` 求和 = 生成脚本输出。
- 命令总数：`CliSubCommand` 枚举值数 = `CliCommandNodes.All` 数 = profile `cli-commands` 声明数 + parked 数。

## 5. 风险与边界

| 风险 | 处置 |
|---|---|
| 把生成物当手写清单重排 | 文件头标注 + 门禁「重新生成后 diff 为空」 |
| 关闭工具组被误当作卸载 exe | 明确：profile 只影响「模型可见性/提示词」，不删除磁盘 exe |
| 帮助文本格式被改 | 用快照测试锁住首行与缩进；只允许内容增删 |
| `[McpTool]` 数量巨大 | 不逐条重写；只做双向差集与生成链校验 |

## 6. 交付清单

- [ ] `Verify-ToolSurface.py` 四张表基线 + 差异清单。
- [ ] 漂移源收敛（生成物重跑、幽灵/孤儿修正、policy 补齐）。
- [ ] 工具组裁剪三处同源（若不满足）。
- [ ] 命令表面四处同源 + 别名冲突 fail-closed。
- [ ] CI 门禁 + 4 条负向实验。
- [ ] 真机验收 + GIF/日志。
- [ ] 回填 §7 与 TASK164 §9 台账。

## 7. 验收结果（施工后回填）

| 项 | 命令 | 结果 |
|---|---|---|
| 编译 | | |
| 四张对账表 | | |
| 工具树/帮助 | | |
| 关闭工具组 | | |
| 命令禁用/别名冲突 | | |
| 门禁负向 | | |
| GIF/证据 | | |
| 未覆盖路径 | | |
