# TASK379 — 提示词工作流倒置零件装配 AB 实验落地

<!-- TASK-STATUS
status: in_progress
evidence: P1 开关/装配器/新段/接线/单测完成，FeatureFlagCatalog 78 开关通过、PromptYamlConsistency 106 yml 通过、Verify-ExplicitOrder 51/75 段通过；三臂真机 jcc prompt 已留原样输出；实验任务集 30 个 + 运行器 dry-run 90 次计划 + 评分脚本自测通过；真实 smoke 因本机 DEEPSEEK_API_KEY 上游 401 阻塞
updated: 2026-12-28
-->

- 状态：实施中（P1 基础设施与三臂真机验证已完成；P2 配对实验待执行）
- 关联：[DSG083](../../proposed/design/DSG083-提示词工作流倒置零件装配AB实验设计.md) · [ADR 0257](../adr/architecture/0257-prompt-assembly-plans-workflow-inversion-ab.md) · [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md)

## 1. 范围与批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 基础设施 | 三级开关 + `JccPromptWorkflowMode`；`assembly_plans.yaml` + `PromptAssemblyPlanner`；`acceptance_first` 新段；Provider/节点工厂/中间件接线与 `[PROMPT-PLAN]` 日志；单测与门禁 | 编译 0 警告；单测通过；三臂 `jcc prompt` 顺序/字数符合预期；默认臂门禁通过 | 已完成（2026-12-28） |
| P2 烟测与主实验 | 30 任务 fixture + 运行器 + 盲评汇总脚本；每臂 5 任务烟测 → 每臂 ≥ 30 任务配对盲评 → AAB 复跑（若正效应） | 按 DSG083 §4 预设判据给出结论与台账 | 部分完成（任务集/运行器/评分脚本已交付并 dry-run/自测；真实 smoke 因 `DEEPSEEK_API_KEY` 401 阻塞） |
| P3 后续文案批次 | 既有段正文改写（桌面 UI 工作流、澄清、计划、bot 首提示等）单列开关与批次 | 不混淆顺序效应；另立 ADR/DSG/TASK | 未开始 |

## 2. P1 实现落点（四列验收表）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 三级开关 `PromptWorkflowInverted` / `PromptWorkflowInvertedOrder` / `PromptWorkflowInvertedContent` 登记与分级 | `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `flags.yaml` / `JccPromptWorkflowMode.cs` | 是 | 是（`Verify-FeatureFlagCatalog.py`：78 开关 / 多级 56 / 基线 22；`JccPromptWorkflowMode` 唯一判定） |
| 显式装配清单数据 `assembly_plans.yaml`（`default`、`acceptance_first`） | `Prompts.csproj` EmbeddedResource；`PromptAssemblyPlanner.LoadPlans` | 是 | 是（未登记段落/重复项/缺 default 均 fail-closed；单测覆盖） |
| `PromptAssemblyPlanner`：静态段按清单重排、动态段保序固定后缀、顺序指纹 | `DefaultSystemPromptProvider.GetSections`、`AgentModePromptNodeFactory`、`CoordinatorModePromptNodeFactory` | 是 | 是（`PromptAssemblyPlannerTests` 4/4；真实 always 51 段重排后动态后缀与原序一致） |
| 新段 `acceptance_first`（yml + 代码段，文案开关控制返回 null/正文） | `sections.yaml` 登记、`AcceptanceFirstSection.Create/GetContent` | 是 | 是（默认臂字符 0、C 臂 360 字符；快照仅新增 `<null>` 占位） |
| 启动与装配诊断 `[PROMPT-PLAN]`（plan / orderHash / 开关态势） | `DefaultSystemPromptProvider` 构造、`SystemPromptMiddleware` | 是 | 是（三臂 `jcc prompt` 与诊断输出采集） |
| 默认臂顺序门禁与 YAML 一致性 | `sections.yaml` / `resources/prompts/README.md` / 生成器 `AllSectionNames` | 是 | 是（`Verify-ExplicitOrder.py` 51/75 段通过；`Verify-PromptYamlConsistency.py` 106 个 yml 通过；`Sync-CatalogDocs.py` 已同步） |
| 实验任务集（30 任务，前 5 个 smoke） + 隔离运行器 + 盲评汇总脚本 | `non_deliverables_tools/experiments/prompt_workflow/tasks.jsonl`、`Run-PromptWorkflowExperiment.py`、`Score-PromptWorkflowExperiment.py` | 是 | 是（运行器 `--dry-run` 输出 90 次/15 次计划；评分脚本 `--self-test` 通过；真实模型运行见 §3.5 阻塞） |

## 3. 真机二值证据（同构建 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`）

### 3.1 臂 A（默认，总开关关闭）

```text
系统提示词共 51 段：
  intro                        缓存      102 字符
  cyber_risk                   缓存      146 字符
  system                       缓存      605 字符
  goal_driven                  缓存      904 字符
  formation                    动态        0 字符
  system_reminders             缓存      126 字符
  acceptance_first             缓存        0 字符
  coding_philosophy            缓存     1422 字符
  hooks                        缓存      156 字符
  context_compression          缓存      129 字符
  project_rules                缓存        0 字符
  external_rules               缓存        0 字符
  doing_tasks                  缓存     1937 字符
  actions                      缓存     1099 字符
  tools                        缓存     3696 字符
  agent_tool                   动态      264 字符
  team_tools                   动态     4132 字符
  skill                        缓存      136 字符
  companion                    动态        0 字符
  discover_skills              缓存      147 字符
  tone                         缓存      291 字符
  output_efficiency            缓存      290 字符
  communicating                缓存      978 字符
  tool_result_clearing         缓存       92 字符
  summarize_tool_results       缓存       57 字符
  verification                 缓存      501 字符
  proactive                    缓存     1715 字符
  brief                        动态        0 字符
  simple_mode                  动态       72 字符
  feedback                     缓存      187 字符
  repl_mode                    缓存        0 字符
  todo_task                    缓存        0 字符
  numeric_length               缓存        0 字符
  advisor_tool                 缓存      725 字符
  token_budget                 缓存      141 字符
  away_summary                 动态        0 字符
  meta_instruction_hiding      缓存     1119 字符
  language                     动态        0 字符
  model_info                   动态        0 字符
  version_info                 动态        0 字符
  shell_info                   动态       27 字符
  environment                  动态      257 字符
  scratchpad                   动态        0 字符
  git_worktree                 动态        0 字符
  additional_workdirs          动态        0 字符
  session_guidance             动态      232 字符
  mcp_server                   动态        0 字符
  memory                       动态     1430 字符
  glob_rules                   动态        0 字符
  description_rules            动态        0 字符
  output_style                 动态        0 字符
合计 23115 字符（缓存段可被供应商前缀缓存复用）
```

### 3.2 臂 B（`JCC_PROMPT_WORKFLOW_INVERTED=1`，`JCC_PROMPT_WORKFLOW_INVERTED_CONTENT=0`，纯顺序）

```text
系统提示词共 51 段：
  intro                        缓存      102 字符
  cyber_risk                   缓存      146 字符
  system                       缓存      605 字符
  goal_driven                  缓存      904 字符
  system_reminders             缓存      126 字符
  acceptance_first             缓存        0 字符
  verification                 缓存      501 字符
  communicating                缓存      978 字符
  tone                         缓存      291 字符
  output_efficiency            缓存      290 字符
  proactive                    缓存     1715 字符
  actions                      缓存     1099 字符
  project_rules                缓存        0 字符
  external_rules               缓存        0 字符
  coding_philosophy            缓存     1422 字符
  hooks                        缓存      156 字符
  context_compression          缓存      129 字符
  doing_tasks                  缓存     1937 字符
  tools                        缓存     3696 字符
  skill                        缓存      136 字符
  discover_skills              缓存      147 字符
  tool_result_clearing         缓存       92 字符
  summarize_tool_results       缓存       57 字符
  feedback                     缓存      187 字符
  repl_mode                    缓存        0 字符
  todo_task                    缓存        0 字符
  numeric_length               缓存        0 字符
  advisor_tool                 缓存      725 字符
  token_budget                 缓存      141 字符
  meta_instruction_hiding      缓存     1119 字符
  formation                    动态        0 字符
  agent_tool                   动态      264 字符
  team_tools                   动态     4132 字符
  companion                    动态        0 字符
  brief                        动态        0 字符
  simple_mode                  动态       72 字符
  away_summary                 动态        0 字符
  language                     动态        0 字符
  model_info                   动态        0 字符
```

### 3.3 臂 C（`JCC_PROMPT_WORKFLOW_INVERTED=1`，默认顺序与文案子开关均开）

```text
系统提示词共 51 段：
  intro                        缓存      102 字符
  cyber_risk                   缓存      146 字符
  system                       缓存      605 字符
  goal_driven                  缓存      904 字符
  system_reminders             缓存      126 字符
  acceptance_first             缓存      360 字符
  verification                 缓存      501 字符
  communicating                缓存      978 字符
  tone                         缓存      291 字符
  output_efficiency            缓存      290 字符
  proactive                    缓存     1715 字符
  actions                      缓存     1099 字符
  project_rules                缓存        0 字符
  external_rules               缓存        0 字符
  coding_philosophy            缓存     1422 字符
  hooks                        缓存      156 字符
  context_compression          缓存      129 字符
  doing_tasks                  缓存     1937 字符
  tools                        缓存     3696 字符
  skill                        缓存      136 字符
  discover_skills              缓存      147 字符
  tool_result_clearing         缓存       92 字符
  summarize_tool_results       缓存       57 字符
  feedback                     缓存      187 字符
  repl_mode                    缓存        0 字符
  todo_task                    缓存        0 字符
  numeric_length               缓存        0 字符
  advisor_tool                 缓存      725 字符
  token_budget                 缓存      141 字符
```

### 3.4 门禁与测试原样输出

```text
[OK] 开关目录通过：78 开关（多级 56 / 单级存量基线 22）/ 6 阈值 / 1206 参数 / 99 TUI 参数（分域 16 文件）
[PROMPT-GATE] OK 106 个 yml 全部通过（yml 为唯一来源）
[CATALOG] OK 清单与 yml 一致
段落 51/75 个（条件段按需注入），模块 9/9 个（cli←jcc，gui←JoinCode.Engine 7 个）
显式顺序表与真机装配一致，特性里无 Order 数字。
文书三要素门禁通过
JCC-A 条例门禁通过
通过: 18 失败: 0（PromptAssemblyPlannerTests / SystemPromptSectionSnapshotTests / KeywordSectionMapperTests 联合过滤运行；其中 Planner 5/5，含默认臂 null 占位段构建前缀不变用例）
```

`jcc prompt --section acceptance_first`：默认臂输出 `(空)`；C 臂输出 360 字符总纲正文（开头为 `# 验收优先（工作流倒置）`，按「多重验收 → 当前项目人机交互与用户体验 → 技术实现」列 3 步）。

### 3.5 实验运行器自测与真实模型阻塞

```text
[DRY-RUN] 计划 90 次运行（任务 30 × 臂 3），清单: D:\project\w2\.xxx\logs\prompt-workflow\run-20261228-194209\runs.jsonl
  臂 A: JCC_PROMPT_WORKFLOW_INVERTED=<unset>, JCC_PROMPT_WORKFLOW_INVERTED_ORDER=<unset>, JCC_PROMPT_WORKFLOW_INVERTED_CONTENT=<unset>
  臂 B: JCC_PROMPT_WORKFLOW_INVERTED=1, JCC_PROMPT_WORKFLOW_INVERTED_ORDER=1, JCC_PROMPT_WORKFLOW_INVERTED_CONTENT=0
  臂 C: JCC_PROMPT_WORKFLOW_INVERTED=1, JCC_PROMPT_WORKFLOW_INVERTED_ORDER=1, JCC_PROMPT_WORKFLOW_INVERTED_CONTENT=1
[DRY-RUN] 计划 15 次运行（任务 5 × 臂 3）
[SELF-TEST] Score-PromptWorkflowExperiment OK（样本门槛/正向判据/成本护栏）
```

真实模型烟测命令：`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe -p "请只回复 OK"`。实际输出（退出码 10）：

```text
错误: HTTP 401: 供应商 'deepseek' 的 API Key 被上游拒绝（可能已失效、欠费或被封禁）：Authentication Fails, Your api key: ****5856 is invalid —— 该 Key 来自环境变量 DEEPSEEK_API_KEY（优先级高于登录写入）：更新该环境变量后重启 jcchub（或结束 Hub 让 jcc 自动拉起），或运行 /model 换供应商
```

结论：本机当前唯一配置的模型凭据（环境变量 `DEEPSEEK_API_KEY`）被上游 401 拒绝，无法自行产生真实任务轨迹与评分；运行器、任务集、评分汇总已就绪，凭据可用后执行 `--smoke-only`（每臂 5 任务）再执行主实验（每臂 ≥ 30 任务）即可。

## 4. 未验证路径与原因

- P2 的 30 任务配对实验尚未执行：本机 `DEEPSEEK_API_KEY` 上游 401（已实测），无法产生真实轨迹；不得用合成数据或空运行冒充实验结论。
- 既有段正文改写（桌面 UI 工作流、澄清、计划、bot 首提示等）未在本批改动：按 DSG083 §4 作为独立文案批次，避免与顺序效应混淆。
- 未做 UI 改动，故无截图验收；`[PROMPT-PLAN]` 中间件诊断行仅在真实会话请求链路输出，本批真机证据用 `jcc prompt` 与实际 CLI 构建验证顺序与字数。