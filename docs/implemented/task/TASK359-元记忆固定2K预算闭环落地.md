# TASK359 元记忆固定 2K 预算闭环落地（开关 + 真机验收）

- 状态：已完成
- 日期：2026-12-24
- 范围：`modules/abstractions`（契约/开关/工具名）、`modules/storage/vault`（元记忆服务 + `memory_meta_write`）、`modules/cognition/prompts`（`MemorySection` + `memory.yml`）、`modules/cognition/hands_core`（写入防御链 `guard-meta-memory`）、`modules/composition`（节点工厂）、`modules/apps/cli`（启动诊断）、`resources/*`、`docs/*`
- 设计依据：[ADR 0247](../adr/architecture/0247-meta-memory-fixed-budget-write-contract.md)

## 目标

把"元记忆固定 2K、超限提示 AI 修改否则写入失败、每回合注入且排在 AGENTS.md 之后"从设计落成可运行闭环：新增唯一规范路径与字节预算契约、注入读侧（带预算头/超限截断与写入指引）、LLM 专用写工具 `memory_meta_write`（整篇覆盖 + 超限硬拒绝不落盘）、写入防御链 `guard-meta-memory` 拦截通用文件工具绕过；全部行为挂多级开关并完成关闭→开启真机二值验收。

## 落地清单

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `MetaMemoryContract`（`modules/abstractions/abstractions_primitives_utils/src/memory/MetaMemoryContract.cs`）：规范路径 `.jcc/MEMORY.md`、UTF-8 字节统计、预算读取、UTF-8 截断、路径判定 | 提示词段 / `MetaMemoryService` / 写入防御链 | 唯一口径，禁止三处各自拼路径或算字节 | 全仓编译 240 项目通过；`Vault.Memdir.Tests` 2/2、`Brain.Prompts.Tests` 5/5 通过 |
| `IMetaMemoryService` + `MetaMemoryService`（Vault，`memdir.yaml` 注册）：读快照 / 整篇写 / 超限失败不写 / 自动建 `.jcc` 目录 | `MetaMemoryToolHandlers` | 超限返回实际字节、上限、超出字节与当前占用；预算内 UTF-8 无 BOM 写入 | 真机 `jcc mcp_call memory_meta_write`：21 字节写入成功；2100 字节被拒且文件保持 21 字节；参数覆盖 8 字节时 9 字节被拒 |
| `memory_meta_write` 工具：`MemoryToolName.MemoryMetaWrite` + `MetaMemoryToolHandlers` + system 组工具表面（`tool_catalog`/`cli_groups`/`node.yaml`/`help.txt`/`tool_permissions`/`policies/system.yaml`/`policy_trust`） | LLM 宿主工具调用 | 整篇覆盖，`ask` 权限档，参数 `content` | 真机 `jcc mcp_search memory_meta` 返回 `memory_meta_write`（共 666 工具）；`mcp_schema` 显示 `content` 必填；总开关关闭与写工具子开关关闭均拒绝 |
| `MemorySection` 元记忆模式 + `memory.yml` 新块（`meta_extracted`/`meta_empty`/`meta_truncated_notice`/`meta_recording`/`meta_recording_readonly`） | 系统提示词动态段 `memory`（order 64，在 `project_rules` order 27 之后） | 每回合注入 `<memory path=".jcc/MEMORY.md" used_bytes max_bytes over_budget>`；超限截断并告警；开关关闭回退旧双路径 | 真机 `jcc prompt --section memory`：关显示 `LEGACY-ROOT-MEMORY-MARKER`+`## 写记忆`；开显示 `used_bytes="28" max_bytes="2048"`+`元记忆规则A`+`memory_meta_write` 指引；3000 字节夹具开时 `over_budget="true"` 且出现截断告警；注入子开关关闭回退旧行为 |
| 写入防御链新步骤 `guard-meta-memory`：`WriteDefenseService` + `write_defense.yml` 8 个操作 + profile 650 + `nodes/guard.yaml` + `WriteGuardMetaMemoryStepNodeFactory` + `WriteDefenseService` 注入 `IFileSystem` | `write`/`edit`/`file_edit_regex`/补丁/插删行/`file_delete` 通用文件工具 | 命中 `.jcc/MEMORY.md` 返回 `MetaMemoryWriteRejected` 并引导 `memory_meta_write`；其他路径不受影响 | 真机：关时 `write` 成功改写为 `GENERIC-WRITE-OFF`；开时 `write`/`edit` 均被拒且文件仍 `ORIGINAL-META-CONTENT`；防绕过子开关关闭后 `write` 成功；`other.txt` 写入成功；`--dump-nodes --json` 含 `"write-defense-chain:guard-meta-memory": "catalog"` |
| 开关族与参数：`MetaMemory`/`MetaMemoryInject`/`MetaMemoryWriteTool`/`MetaMemoryWriteGuard`（flags.yaml 44 项、`JccFeatureFlag`、`JccFeatureFlags`）、`MetaMemory.MaxBytes`（params-storage.yaml 49 项） | 注入段 / 工具 / 防御链 / 启动诊断 | 总开关默认 false 试点（fail_safe=true），三子开关默认 true 挂父级；参数默认 2048 | `Verify-FeatureFlagCatalog.py` 通过（44 开关/多级 23/单级基线 21/1181 参数）；`JCC_PARAM_META_MEMORY_MAX_BYTES=8` 真机生效 |
| 启动诊断：`SessionInitStep` 增加 `[META-MEMORY] master=... inject=... writeTool=... guard=... maxBytes=...` | CLI 会话启动 | 打印四开关与上限 | 代码编译通过；`mcp_call` 路径不触发会话启动步骤，未单独截取该行输出（见"未验证路径"） |
| 文档与门禁：ADR 0247（含三要素、登记 `doc_metadata.yaml`）、`docs/README.md` 计数、`docs/reference/params.md`/`pipelines.md` 再生、服务分类基线 1089、策略信任目录 | 文档导航与 CI | 文档计数/索引同步 | `Sync-OrgReferenceDocs.py` 生成 44 开关/1181 参数、write-defense-chain 13 步（含 `guard-meta-memory`(650)）；`Verify-DocMetadata.py` 等门禁结果见下 |

## 真机二值验收表（关 → 开）

证据原始输出保存在 `.xxx/meta-memory-accept/logs/`（本机工作区，忽略目录）；命令均在 `.xxx/meta-memory-accept/{inject,inject-over,tool2,guard}` 下通过 `D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe` 执行。

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| 注入读侧（`JCC_META_MEMORY` 未设置 vs `=1`，夹具：根 `MEMORY.md`=`LEGACY-ROOT-MEMORY-MARKER`，`.jcc/MEMORY.md`=`元记忆规则A\n- 第一条`，28 字节） | `<memory_context>` / `LEGACY-ROOT-MEMORY-MARKER` / `</memory_context>` / `## 写记忆`（不出现 `元记忆规则A`、不出现 `used_bytes`） | `<memory path=".jcc/MEMORY.md" used_bytes="28" max_bytes="2048" over_budget="false">` / `元记忆规则A` / `## 写元记忆` / `- 修改元记忆只能用 memory_meta_write 工具整篇覆盖；内容超过 2048 字节时写入会失败且不落盘…` | 读过路径收敛到 `.jcc/MEMORY.md`，新增预算属性、`memory_meta_write` 指引，且不再注入根目录旧文件 |
| 注入子开关（`JCC_META_MEMORY=1` 下 `JCC_META_MEMORY_INJECT=0` vs 默认 1） | 输出回到 `LEGACY-ROOT-MEMORY-MARKER`，无 `元记忆` 预算属性 | 同上开启输出 | 子开关可独立回退注入行为 |
| 读侧超限（3000 字节中文夹具，`JCC_META_MEMORY=1`） | —（关闭时旧行为无预算、全文注入） | `<memory path=".jcc/MEMORY.md" used_bytes="3000" max_bytes="2048" over_budget="true">` + `[元记忆超出固定预算：实际 3000 字节 > 上限 2048 字节，注入内容已截断到预算内；请精简后用写入工具整篇重写。]` | 读侧截断到预算并显式告警，不撑爆上下文 |
| 写工具开关（`JCC_META_MEMORY` 未设置 vs `=1`；内容 `元记忆测试内容`=21 字节） | `EXIT=1`：`元记忆写入工具未启用（需开启总开关 MetaMemory 与子开关 MetaMemoryWriteTool…）；未写入任何内容。`；文件不存在 | `EXIT=0`：`元记忆已写入：21/2048 字节（写入前 0 字节），下一回合注入生效。`；文件内容= `元记忆测试内容`，字节=21 | 关闭拒绝且不落盘；开启成功落盘到 `.jcc/MEMORY.md` |
| 写工具子开关（`JCC_META_MEMORY=1` 下 `JCC_META_MEMORY_WRITE_TOOL=0`） | `EXIT=1` 未启用提示；文件保持 21 字节不变 | `EXIT=0` 写入成功（关→开） | 子开关独立控制写入口 |
| 写侧硬超限（2100 字节中文 `超`×700，`JCC_META_MEMORY=1`） | 关闭：工具未启用拒绝 | `EXIT=1`：`元记忆写入失败：提交内容 2100 字节，超过固定预算 2048 字节（超出 52 字节）；未写入任何内容。请精简或合并条目后，把完整内容重新传给 memory_meta_write（整篇覆盖）。当前文件 21/2048 字节。`；文件仍为 21 字节 `元记忆测试内容` | 超限明确报出实际/上限/超出字节且零落盘 |
| 参数覆盖（`JCC_META_MEMORY=1 JCC_PARAM_META_MEMORY_MAX_BYTES=8`，内容 `123456789`=9 字节） | 默认 2048 下 9 字节可写 | `EXIT=1`：`提交内容 9 字节，超过固定预算 8 字节（超出 1 字节）…`；文件不变 | 参数是生产消费点且真机生效 |
| 写后下一回合注入（`tool2` 目录 `JCC_META_MEMORY=1 jcc prompt --section memory`） | — | `<memory path=".jcc/MEMORY.md" used_bytes="21" max_bytes="2048" over_budget="false">` + `元记忆测试内容` + 写工具指引 | 写入路径与注入路径同一规范路径，闭环生效 |
| 通用工具防绕过（夹具 `.jcc/MEMORY.md`=`ORIGINAL-META-CONTENT`，`write`/`edit` 指向该绝对路径） | `write`：`EXIT=0`，`The file …\.jcc\MEMORY.md has been updated successfully.`；文件变为 `GENERIC-WRITE-OFF` | `write`：`EXIT=1`，`元记忆文件 .jcc/MEMORY.md 只能通过 memory_meta_write 工具整篇覆盖写入（固定预算 2048 字节，超限拒绝）；通用文件工具禁止改写该路径。`（details: `reason=MetaMemoryWriteGuard`）；`edit` 同样被拒；文件保持 `ORIGINAL-META-CONTENT` | 开启时 write/edit 均被拦截且不落盘，关闭时放行 |
| 防绕过子开关（`JCC_META_MEMORY=1 JCC_META_MEMORY_WRITE_GUARD=0` 调 `write`） | `write` 被 `MetaMemoryWriteRejected` 拒绝（子开关默认 1） | `write`：`EXIT=0` 写入成功 `GENERIC-WRITE-ON` | 子开关可独立关闭防御链步骤 |
| 非目标路径（`JCC_META_MEMORY=1` 调 `write` 写 `guard/other.txt`） | — | `EXIT=0`：`File created successfully at: …\guard\other.txt`，未命中 `MetaMemoryWriteRejected` | 防御链只拦截元记忆路径，不误伤普通文件 |

## 验证记录

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `构建通过：240 个项目，用时 02:20.48`（日志 `.xxx/logs/build/20261224-060801-full.log`；此前首轮真机验收发现 `MetaMemoryService` 误用 `IFileSystem.GetDirectoryName`（返回叶名）导致 `.jcc` 未创建，已改 `System.IO.Path.GetDirectoryName` 并重建后复验通过）。
- 单元测试：
  - `dotnet test modules/cognition/brain_prompts_tests/Brain.Prompts.Tests.csproj --filter "FullyQualifiedName~MemoryPromptGuidanceTests"` → `已通过! 失败: 0，通过: 5`
  - `dotnet test modules/storage/vault_memdir_tests/Vault.Memdir.Tests.csproj --filter "FullyQualifiedName~MetaMemoryServiceTests"` → `已通过! 失败: 0，通过: 2`
  - `dotnet test modules/cognition/hands_tool_handlers_tests/Hands.ToolHandlers.Tests.csproj --filter "FullyQualifiedName~WriteDefense"` → `已通过! 失败: 0，通过: 23`
- 静态门禁（均 exit 0）：
  - `Verify-FeatureFlagCatalog.py`：`开关目录通过：44 开关（多级 23 / 单级存量基线 21）/ 6 阈值 / 1181 参数 / 97 TUI 参数`
  - `Verify-ToolSurface.py`：`工具与命令表面四表一致`
  - `Verify-ToolExecutionPolicy.py`：`node.yaml 与执行语义注册表一致`
  - `Verify-ToolParamNames.py`：`参数名归一化一致：36 项抽查全部通过`
  - `Verify-PromptYamlConsistency.py`：`OK 102 个 yml 全部通过`
  - `Verify-PartCatalog.py`：`零件目录一致: nodes=276 services=939 consumers=124`
  - `Verify-ServiceClassification.py`：已写基线 `baseline=1089`；复跑通过
  - `Verify-RegistrationOrder.py` / `Verify-NodeFactoryCoverage.py` / `Verify-NodeConsistency.py`：全部通过（276 节点 / 276 工厂键）
  - `pwsh Verify-ToolNodes.ps1 -DeclarationsOnly`：`共 13 组 / 657 个工具，声明自洽（system 77 / local 22）`
  - `jcc --dump-nodes --json`：输出包含 `"write-defense-chain:guard-meta-memory": "catalog"`（guard-meta-memory 出现于 4 个操作步骤与节点目录）
  - `jcc mcp_search memory_meta`：`{"name":"memory_meta_write","description":"Replace the fixed-budget (2K) meta memory; fails when over budget","category":"system"}`，`total_count:666`
- 未验证路径及原因：
  - `[META-MEMORY]` 启动诊断行未在真机截取：`jcc prompt` 与 `jcc mcp_call` 不执行 `SessionInitStep`；完整会话启动需要真实模型调用，本轮未用凭据发起 LLM 请求。该行为仅完成代码接线与编译验证。
  - 写侧仅验证了单进程内 `memory_meta_write` 与文件工具；并发会话同时写同一工作区元记忆的竞态、以及 shell 重定向等 OS 级旁路不在本防御链范围，未验证也不声称防护。
  - 既有悬空项（`ExtractMemoriesCallback`/`PostSamplingCallbackManager`/`remember` 技能 `memory_save`、`/memory` 目录 `memories` 与 `~/.jcc/memdir` 的差异、`Dream` 整合、`AgentMemoryService` 子代理记忆）按 ADR 0247 §2 明确不在本轮范围，未修改、未声称修复。