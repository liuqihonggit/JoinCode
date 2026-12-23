# TASK356 通用编程智能体提示词身份与引导化

- 状态：已完成
- 日期：2026-12-24
- 范围：`resources/prompts`、`modules/cognition/prompts`、`modules/tools/cli_nodes`、`modules/mcp/mcp_tool_dispatch`、`modules/llm/agents_fork`、`modules/composition/slash`、`native_gui`、`README.md`、`modules/apps/sdk`

## 目标

把提示词与面向用户的身份文案从「C# 助手 / C# 开发专家 / C# 开发人员」统一为「通用编程智能体」；把写死具体语言词汇的编码指导改为引导式：严肃、专注、高性能，按用户是否强调性能要求与当前语言、项目目标系统环境取舍。

## 落地清单

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `intro.yml` / `simple_mode.yml` / `coordinator.yml` / `bots/_default.yml` 身份改为「通用编程智能体」 | 系统提示词注入、子代理提示词 | 身份文案统一为通用编程智能体 | 快照测试通过；`jcc prompt --section intro` 输出「您是一位通用编程智能体…」 |
| `coding_philosophy.yml` / `coding_config.yml` 改为引导式编码准则 | 常驻 / 关键词触发系统提示词 | 删除 NativeAOT、1BRC、CSX 等写死词汇，改为「未强调性能优先字典等惯用结构；强调性能再按当前语言与目标环境选 SIMD 等支持手段」 | `jcc prompt --section coding_philosophy` / `coding_config` 真机输出命中；快照刷新 |
| `performance_audit.yml` / `deadlock_audit.yml` / `replacement_methodology.yml` / `actions.yml` 去项目专属词汇 | 关键词触发系统提示词 | 检查项改为语言/环境无关的引导式清单（测量前置、单写者/所有权、脚本按工具链选择） | `jcc prompt --section performance_audit` / `deadlock_audit` / `replacement_methodology` 真机输出命中 |
| `code_generation.yml` / `code_analysis.yml` 代码技能提示词通用化 | `CodeLlmMiddleware`、`CodePrompts` | 改为通用编程智能体，遵循当前语言与项目最佳实践 | `Brain.Prompts.Tests` 247/247 通过 |
| `CodeCommands` / MCP 代码工具 / `AskClarifyCommand` / `AgentCoordinatorConstants` / `GuiPreferences` 身份文案中性化 | 工具子 LLM、需求澄清、子代理、GUI 默认提示词 | 删除「C# 开发助手 / C# 开发专家 / C# 代码审查专家 / 专业的助手」等身份限定 | 全仓 240 项目编译通过；`Brain.Prompts.Tests` 247/247 通过 |
| `README.md` / `Sdk.csproj` / `sdk/README.md` 产品定位改为通用编程智能体 | README、NuGet 描述、模块参考 | 由「pure C# AI coding agent / AI Coding 助手」改为通用编程智能体（C# 作为实现语言保留） | `Sync-OrgReferenceDocs.py` 同步 `docs/reference/modules.md`；`Verify-DocMetadata.py --check-index` 通过 |

## 验证记录

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 02:08.67`，退出码 0。
- 测试：`dotnet test modules/cognition/brain_prompts_tests/Brain.Prompts.Tests.csproj` → `通过: 247，失败: 0`，含快照刷新与关键词映射回归。
- 真机：`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe prompt --section intro` → 输出「您是一位通用编程智能体，帮助用户完成软件工程任务…」exit 0；`coding_philosophy` → 「以严肃、专注、高性能的态度对待每一次改动…」exit 0；`coding_config` → 「未强调性能要求时：优先当前语言惯用…」「强调性能或处于热路径时：…SIMD/向量化…」exit 0；`performance_audit` / `deadlock_audit` / `replacement_methodology` / `simple_mode` 均 exit 0（`coordinator` 不属于 `jcc prompt --section` 可打印段，由快照测试覆盖）。
- 门禁：`Verify-PromptYamlConsistency.py`（102 个 yml）、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-StyleGate.py` 全部 exit 0。
- 未验证路径：GUI 真实设置面板仅改默认系统提示词字符串，未启动 GUI 重装验证；已有用户的 `~/.jcc/gui-preferences.yml` 保留其原有保存值。

<!-- 🤖 Auto Decision: 采用引导式、语言无关的提示词文案替换写死 C# 词汇，因为通用编程智能体需要按用户诉求与目标语言/环境自适应；替代方案（只替换单个词）无法消除其余项目专属表述，弃。验证：全仓 240 项目编译、Brain.Prompts.Tests 247/247、jcc prompt 真机输出与六项门禁全过。 -->