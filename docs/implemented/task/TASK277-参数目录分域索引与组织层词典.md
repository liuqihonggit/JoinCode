# TASK277 参数目录分域索引与组织层词典（参数分域 + 错误词典 + 门禁索引）

- 状态：已完成（2026-12-16）
- 关联：[ADR 0213 §15](../../proposed/adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK275](TASK275-Options默认值与硬编码阈值迁移第四批.md)
- 起点：main `edbfe547d`（PR #1050 合并后；工作期间 #1051 走查第三十六批合入，文档编号避让取 TASK277）
- 用户输入：「那么除此之外,有什么东西可以yml化呢?……组织要直观好看,上下文被AI读取时候方便」+「能一次性完成吗?」——把「组织层」一次补齐，一个 PR 交付。

## 1. 盘点：什么是缺的组织面

- 已有 278 份 YAML（`resources/composition` 装配/节点/管道、`resources/guard` 26 张规则表、`resources/prompts` 提示词、`resources/tools` 五张正交表、`resources/dtot`、键位与参数目录）。
- 已有生成物 `docs/reference/`：`env-vars.md`（156 个环境变量）、`slash-commands.md`（97 个命令）、`cli-flags.md`、`config-files.md`，由 `Gen-UserReferenceDocs.py` 从源码生成并 `--check`。再建环境变量/命令 YAML 会变成第二份真相，故不进本轮。
- 真正缺的三块：
  1. `resources/config/feature_flags.yaml` 长到 **7945 行 / 1117 参数**，是唯一来源但 AI 想查一个域要读整文件；
  2. 错误码只存在于 C# 枚举与各处文案拼接，没有「码 → 含义 → 原因 → 下一步」的可读表；
  3. 38 个 `Verify-*.py` 门禁散落在 workflows 与脚本头，没有一张选跑索引。

## 2. 实施

### 2.1 参数目录按 group 物理分域（不改语义）

- 原单文件按段/分组拆为 `resources/config/feature_flags/` 共 **16** 个文件：
  - `flags.yaml`（10 开关）、`thresholds.yaml`（6 阈值）
  - `params-<group>.yaml` ×14：abstractions 306、cognition 184、services 94、async_primitives 71、apps 71、tools 68、llm 63、guard 62、storage 57、mcp 53、native_gui 32、composition 30、perception 17、plugins 9。
- 保留每条原始字段文本；总条目不变：**10 开关 / 6 阈值 / 1117 参数 / 97 TUI 参数**。
- `Abstractions.Primitives.Shared.csproj` 改为嵌入 `resources/config/feature_flags/*.yaml`（LogicalName 前缀 `JoinCode.Configuration.feature_flags.`）。
- `FeatureFlagCatalog.Load()` 合并读取全部内嵌分域资源：`ParseFragment` 允许单文件只含部分段（至少一段非空），跨文件同 key 直接抛错；`Parse()` 公开单文档 API 语义保留。
- `Verify-FeatureFlagCatalog.py` 改为读取并聚合目录全部 `*.yaml`，跨文件 key/env 唯一、消费点核对、时长字面量检查与 TUI 对账规则不变。
- Doctor/错误提示/注释同步指向 `resources/config/feature_flags/` 分域目录。

### 2.2 运行时错误词典

- 新增 `resources/errors/catalog.yaml`：`error_codes` **33** 条（对应 `ErrorCode` 枚举：WF/CFG/API/CE/PERM/MCP/VAL/CTX/GEN），`tool_error_codes` **23** 条（对应 `ToolErrorCode` 枚举：PM/SV/PD/PR/TNF/EF/CNL）；每条含 `code/name/title/cause/next_step`。
- 新增门禁 `Verify-ErrorCatalog.py`：校验 schema_version、字段完整、code 唯一，并与两个 C# 枚举的 `[EnumValue]` 成员名一一对应（缺项/多项/名称漂移均判红），接入 `ci-unit-tests.yml`。

### 2.3 组织层参考页（生成 + 过期校验）

- 新增 `Sync-OrgReferenceDocs.py`，只读数据源生成三页：
  - `docs/reference/params.md`：域导航（域/数量/分域文件）、flags/thresholds 表、14 个参数域全表、TUI 参数表；
  - `docs/reference/errors.md`：错误词典两张表（含原因与下一步）；
  - `docs/reference/gates.md`：38 个门禁脚本索引（脚本头说明首行 + CI 工作流接线）。
- `--check` 模式接入 `ci-architecture.yml`；数据源变更不重跑生成即判红。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 参数目录按域可读且行为不变 | 16 个分域 YAML + 加载器合并 + 跨文件重复 key 抛错 + 门禁聚合 | `FeatureFlagCatalog`、`Verify-FeatureFlagCatalog.py`、Doctor | ✅ | ✅ 门禁 `10 开关 / 6 阈值 / 1117 参数 / 97 TUI 参数（分域 16 文件）`；真机 `/doctor params llm 3` 仍显示 63 项，`JCC_PARAM_REASONING_OPTIONS_MAX_NODES=120` 覆盖生效（100→120）；页头改法指向分域目录 |
| 错误码有可读词典且不漂移 | `resources/errors/catalog.yaml`（33 + 23 条）+ 枚举对账门禁 | `Verify-ErrorCatalog.py`、`docs/reference/errors.md` | ✅ | ✅ `[OK] 错误词典通过：33 个 ErrorCode / 23 个 ToolErrorCode`；接入 `ci-unit-tests.yml` |
| 组织层参考页可检索且防过期 | 生成器 + `--check` | `docs/reference/params.md`、`errors.md`、`gates.md`、`ci-architecture.yml` | ✅ | ✅ 生成 3 页；`Sync-OrgReferenceDocs.py --check` 通过；`gates.md` 收录 38 个门禁与 CI 接线 |
| 编译与回归 | — | slnx 全量 + 定向单测 | ✅ | ✅ `dotnet build build/sln/JoinCode.slnx -m:1` 0 警告 0 错误（3m04.65s）；`Reasoning.Tests` 385 通过；`Composition.Tests` 1513 通过 + 1 已知环境失败（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`，本机 `DEEPSEEK_API_KEY` 凭据被上游拒绝，与本轮无关） |
| 文档门禁 | — | 编号/状态/参数/错误词典/生成物 | ✅ | ✅ `Verify-TaskNumbering.py`、`Check-TaskDocStatus.py --scope all`、`Verify-FeatureFlagCatalog.py`、`Verify-ErrorCatalog.py`、`Sync-OrgReferenceDocs.py --check` 全通过 |

## 4. 未做项与边界

- **环境变量 / 斜杠命令不另建 YAML**：`docs/reference/env-vars.md`（156 变量）与 `slash-commands.md`（97 命令）已经从源码生成并有 `--check` 门禁；若要补“用途/默认/风险等级”，应扩展各自源码特性或生成器，不再手写第二张表。
- **模块地图未生成**：需从 csproj/composition 生成骨架 + 人工只补职责，避免第二份架构文档；留作下一批候选。
- **语言/LSP 映射**（`LanguageMapCatalog` 71 行）暂留代码：消费方少，迁 YAML 收益有限。
- 历史 ADR/任务文档中旧路径 `resources/config/feature_flags.yaml` 作为历史记录不改；当前代码、门禁、Doctor 文案与生成物均指向分域目录。
