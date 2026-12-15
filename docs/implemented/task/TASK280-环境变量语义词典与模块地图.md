# TASK280 环境变量语义词典与模块地图（组织层补齐）

- 状态：已完成（2026-12-16）
- 关联：[ADR 0213 §16](../../proposed/adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK277](TASK277-参数目录分域索引与组织层词典.md)、[TASK275](TASK275-Options默认值与硬编码阈值迁移第四批.md)
- 起点：main `d79c3dbdd`（期间合入 TASK276/TASK277/TASK278/TASK279；当前无在途 PR，取 TASK280）
- 用户输入：「剩下的东西应该不多吧,一次性完成,还是分两批?你来决定,然后施工。」——决定合成一批完成：环境变量语义词典 + 模块地图。

## 1. 范围决策

| 候选 | 决策 | 理由 |
|---|---|---|
| 环境变量语义词典 | ✅ 本批 | `env-vars.md` 已有 156 个变量但只有「变量 → 读取点」，缺分类/受众/说明；补上语义并由门禁锁住源码读取集 |
| 模块地图 | ✅ 本批 | 无现成「域 → 定位 → 工程 → 依赖 → 参数」总览；数据源全在 README/csproj/参数分域文件，可纯生成防漂移 |
| 语言/LSP 映射迁 YAML | ⏸ 不做 | `LanguageMapCatalog` 仅 71 行、3 个消费方；迁 YAML 要引入运行时解析与失败路径，收益不抵风险，保留代码 |
| 孤儿参数审计 | ⏸ 不做 | 需要跨 `native_gui` 与枚举间接引用精确排除后才可删，容易误删，留独立批次 |

## 2. 实施

### 2.1 环境变量语义词典

- 新增 `resources/config/env_catalog.yaml`（`schema_version: 1`，`env_vars` 156 条），每条字段：`name` / `category`（15 类：模型与供应商、认证与权限、运行时与会话、路径与文件、桥接与传输、工具与外围、网络与传输、沙箱与安全、安全与权限、遥测与诊断、界面与终端、代码索引与感知、推理与 D-ToT、更新与分发、测试与故障注入）/ `audience`（user / diagnostic / internal / test）/ `description`。
- `Gen-UserReferenceDocs.py` 改为合并两份数据源：读取点仍从源码扫描（不手写），语义从 `env_catalog.yaml` 读取；`docs/reference/env-vars.md` 表头扩展为 `变量 | 分类 | 受众 | 说明 | 读取点`，排序仍按变量名（大小写敏感字符串序）。
- 新增 `Verify-EnvCatalog.py`：解析 YAML 校验字段完整/唯一/audience 合法，并导入 `Gen-UserReferenceDocs.load_env_vars()` 与词典做**双向精确对账**（漏登记或多登记均判红），接入 `ci-unit-tests.yml`。

### 2.2 模块地图（生成 + 过期校验）

- `Sync-OrgReferenceDocs.py` 新增 `render_modules()` 产出 `docs/reference/modules.md`：
  - **域**：`modules/*` 16 个 + `native_tui` / `native_gui` 2 个 UI 域，共 18 域；定位取各域 `README.md` 首行标题（UI 域用固定定位）。
  - **工程**：递归扫描 csproj（排除 obj/bin），取 `<Description>`、`<OutputType>`；角色按路径/命名/OutputType 分为 库 / 可执行入口 / 测试 / 测试运行器 / 源码生成器 / 示例·探针；共 231 个工程。
  - **依赖域**：解析所有 `<ProjectReference>`（去掉 `$(RepoRoot)`，按域去重、排除自身）。
  - **参数目录**：按同名 `resources/config/feature_flags/params-<domain>.yaml` 统计条目数并链接。
  - 页首给 18 域总览表（定位 / 工程数 / 可执行入口 / 依赖域 / 参数目录），每域给工程明细表（工程链接 / 角色 / 说明）。
- `--check` 接入既有 `ci-architecture.yml` 的 “Verify generated org reference docs” 步骤，与 params/errors/gates 同时校验。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 环境变量语义可读且不漂移 | `resources/config/env_catalog.yaml`（156 条，分类/受众/说明）+ 生成器合并 + `Verify-EnvCatalog.py` 双向对账 | `Gen-UserReferenceDocs.py`、`docs/reference/env-vars.md`、`ci-unit-tests.yml` | ✅ | ✅ `Verify-EnvCatalog.py` → `[OK] 环境变量词典通过：156 项（用户 111 / 诊断 23 / 内部 16 / 测试 6）`；`Gen-UserReferenceDocs.py --check` → `97 命令 / 35 CLI 参数 / 156 环境变量` 一致 |
| 模块地图可检索且防过期 | `render_modules()` 从 README 标题 + csproj Description/OutputType/ProjectReference + 参数分域文件生成 | `docs/reference/modules.md`、`Sync-OrgReferenceDocs.py --check`、`ci-architecture.yml` | ✅ | ✅ 生成 18 域 / 231 工程（16 modules 217 + UI 14）；总览含可执行入口（`JoinCode`、`Hub`、`SandboxSatellite`、`NativeGui.Host`、工具链 exe）与跨域依赖；`--check` 通过 |
| 既有组织层页面不回归 | 参数分域/错误词典/门禁索引/环境变量/模块地图均挂同一生成器链 | `Sync-OrgReferenceDocs.py`、`Gen-UserReferenceDocs.py` | ✅ | ✅ `Sync-OrgReferenceDocs.py --check` → `params.md / errors.md / gates.md / modules.md` 最新；`gates.md` 收录 39 个 `Verify-*.py`（含新门禁） |
| 文档门禁 | — | 编号 / 状态 / 台账 / 参数目录 | ✅ | ✅ `Verify-TaskNumbering.py`、`Check-TaskDocStatus.py --scope all`、`Verify-FeatureFlagCatalog.py`（`10 开关 / 6 阈值 / 1117 参数 / 97 TUI 参数（分域 16 文件）`）、`Verify-ConstClassification.py` |

## 4. 未做项与边界

- **语言/LSP 映射**：保留 `LanguageMapCatalog` / `LspServerType` 代码实现（见 §1 决策）。
- **孤儿参数审计**与 **native TUI/GUI 之外第二套手写文档**：不做；模块地图全部生成，不引入第二份架构文档。
- 本轮不改 C# 生产代码与资源嵌入，仅新增 YAML/脚本/生成物/文档；`dotnet` 编译与单测无需重跑（沿用 TASK277 基线）。
