# TASK383 — 技能目录与工具友好报错落地

<!-- TASK-STATUS
status: completed
evidence: 内置 7 个 SKILL.md 技能嵌入并接入 SkillService（总开关 SkillCatalog + 子开关 SkillCatalogSuggestions）；/skills 统一列内置/用户/自定义并按「报错先浮顶」把无效技能原因置顶、未知技能给相近建议；全量构建 0 警告 0 错误；单测 Hands.Skills.Tests 117 通过 + Composition.Tests 22 通过；真机 slash_call /skills 与 skill 工具做关→开二值验收
updated: 2026-12-29
-->

> 状态：completed
> 日期：2026-12-29
> 关联：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（真实用户体验 / P1 统一错误结构）、[ADR 0156](../adr/architecture/0156-unified-tool-error-json.md)（工具错误统一 JSON）、[ADR 0180](../adr/architecture/0180-yaml-composition.md)（YAML 装配）、[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（多级开关 + 二值验收）

**这份路径从哪到哪：** 从「jcc 只有 11 个 C# 硬编码技能、用户技能目录实际不加载、`/skills` 只列自定义命令、未知技能只有一句『技能不存在』」走到「**内置 7 个可交付技能（文档/表格/演示/PDF/网页/技能创作/办公路由）随程序嵌入 → `/skills` 一个入口列出内置 + 用户 + 自定义 → 无效技能文件不再静默消失，错误原因在最上方先说 → 拼错技能名给相近建议 → `skill` 工具报错同样首行错误 + 建议**」。

## 1. 起点：助手技能盘点与移植取舍

助手可用技能 51 个，按能力域归类与移植决定：

| 类别 | 代表技能 | 是否移植 | 理由 |
|---|---|---|---|
| 技能元工具 | skill-creator | ✅ 移植 | 纯本地，直接服务 `SKILL.md` 创作与 `/skills` 报错后的修复引导 |
| 办公交付物 | office-routing、docx、xlsx、pptx、pdf、html | ✅ 移植 | 本地 Python / jcc `read` 工具可完成；每条技能自带依赖检查与「缺依赖先报修复命令」写法 |
| 图像/视频/3D 生成 | buddy-image-processing、buddy-multimodal-generation | ❌ | 依赖云端生成服务与宿主连接器，CLI 无对应 provider |
| 云服务/小程序/站点发布 | cloud-service、mini-program-development、sites、workbuddy-html | ❌ | 依赖托管平台账号与发布链路 |
| 腾讯生态/支付 | tencent-docs\*、tencent-pptx、weixinpay-\* | ❌ | 依赖平台连接器与授权 |
| 专家/插件/技能市场 | expert-manager、plugin-creator、recommend-experts、recommend-plugins、marketplace-skill-installer | ❌ | 宿主生态专属能力，jcc 无此对象模型 |
| 宿主界面/路由 | workbuddy-office-routing、workbuddy-local-office-edit、tdoc-orchestrator、design-router、design-token、html-\* 等 | ❌ | 绑定 WorkBuddy 编辑器与资料库 |
| 其他领域模板 | brief-compose、livestream-poster、doc-typeset 等 | ❌ | 一次性模板，非通用能力 |

## 2. 产品设计原则落地

- **工具友好**：`/skills` 是唯一入口，按 `[内置技能]` / `[用户技能]` / `[自定义命令]` 分组并带数量；用户技能副行显示来源路径；`info` 支持全名、命名空间短名（`ops:deploy` 可用 `deploy` 命中）、大小写不敏感；未知名称按「相等 > 前缀 > 包含 > 被包含 > 编辑距离 ≤2」给最多 3 个建议。
- **报错先浮顶**：无效 `SKILL.md` 不再被静默跳过——`SkillService` 把失败记录成 `SkillLoadIssue`（路径 + 可直接照做的中文原因）；`/skills` 列表与 `info` 都先输出 `⚠ N 个技能文件无法加载（已跳过；修复后重新运行 /skills）` 再输出正常内容；未知技能的错误行在建议之前；工具报错首行永远是「技能不存在: X」。
- **模型侧同步**：`skill` / `skill_execute` 未知名时首行错误 + `你是不是想用: /docx` +「可用技能共 N 个，运行 /skills 查看全部。」，与 `/skills` 共用同一套评分规则（`SkillNameSuggester`）。

## 3. 落地改动

| 落点 | 改动 |
|---|---|
| `resources/skills/*/SKILL.md`（7 个） | docx / xlsx / pptx / pdf / html / office-routing / skill-creator；frontmatter 含 `name/description/tags/allowed_tools`；正文写依赖检查与缺依赖时的第一条回复（具体 `pip install` 命令） |
| `Hands.Core.csproj` | 以 `EmbeddedResource` 嵌入 `resources/skills/**/SKILL.md`，LogicalName 前缀 `JoinCode.Skills.Bundled.` |
| `SkillMarkdownParser.cs` | 统一解析 frontmatter（name/description/tags/allowed_tools/model/effort/agent/context/isolation/disable_model_invocation）+ 正文；失败原因中文可操作（缺 frontmatter / 未闭合 / 缺 name / 缺 description / 正文为空） |
| `BundledSkillCatalog.cs` | 从嵌入资源加载全部内置技能，来源记为 `builtin:<资源名>` |
| `SkillService.cs` | 构造期加载内置技能与用户技能目录（`~/.jcc/skills`，含 `*.json` 与 `*/SKILL.md`）；`GetLoadIssues()` 暴露失败清单；重载时重建 |
| `ISkillService.cs` | 新增 `GetLoadIssues()` |
| `SkillLoadIssue.cs` / `SkillNameSuggester.cs` | 失败记录模型与相近名建议（`/skills` 与 `skill` 工具共用） |
| `SkillsCommand.cs` | 开关开：统一列三类 + 报错置顶 + 未知建议；开关关：完整保留旧逻辑（`ExecuteLegacyAsync`）供二值对照 |
| `SkillToolHandlers.cs` | 未知名错误改为首行错误 + 建议 + 总数，不再只有一句话 |
| `flags.yaml` / `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `env_catalog.yaml` | 两级开关（见 §4） |

## 4. 开关

| 开关 | env | 层级 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `SkillCatalog` | `JCC_SKILL_CATALOG` | 总开关 | `true` | `true` | 开：加载内置 SKILL.md 与用户技能目录、`/skills` 统一列表并报错置顶；关：回退旧 `/skills`（只列自定义命令，不加载内置/用户技能） |
| `SkillCatalogSuggestions` | `JCC_SKILL_CATALOG_SUGGESTIONS` | 子（父 `SkillCatalog`） | `true` | `true` | 开：`/skills info` 未知名与 `skill` 工具未知名输出相近建议；关：只报错不给建议 |

## 5. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 7 个 `SKILL.md` 嵌入 + `BundledSkillCatalog` 加载 | `SkillService` 构造 | ✅ | ✅ 真机 `/skills` 列出 18 个内置（11 C# + 7 嵌入），`/skills info docx` 显示标签/允许工具/预览 |
| `SkillMarkdownParser` + `SkillLoadIssue` 收集 | `SkillService.GetLoadIssues()` → `SkillsCommand.WriteLoadIssues` / `SkillToolHandlers` | ✅ | ✅ 真机坏文件（缺 description）报错置顶（见 §6.1）；单测 `InvalidSkillFile_ShouldBeReportedInLoadIssues` |
| 用户技能目录加载（`~/.jcc/skills/*/SKILL.md`） | `SkillService.LoadExternalSkillsSync` | ✅ | ✅ 隔离目录放 `good-demo/SKILL.md` 后 `/skills` 出现在 `[用户技能] (1)` 并显示路径 |
| 未知技能相近建议 `SkillNameSuggester` | `SkillsCommand.WriteSuggestions` / `SkillToolHandlers.BuildSkillNotFoundMessageAsync` | ✅ | ✅ 真机 `/skills info docxx` 给出 `你是不是要找: /docx`；`skill --skill docxx` 给出 `你是不是想用: /docx` |
| 总开关 `SkillCatalog` 关态回退 | `SkillsCommand.ExecuteAsync` / `SkillService` 构造 / 重载 | ✅ | ✅ 真机关→开二值（§6.2）：关态 `当前无可用技能` 引导，开态 18 内置 + 1 用户；`skill` 工具关态「可用技能共 11 个」 |
| 子开关 `SkillCatalogSuggestions` | `SkillsCommand.WriteSuggestions` / `SkillToolHandlers` | ✅ | ✅ 真机关建议：`未知技能: docxx` 后无建议；`skill` 工具无 `你是不是想用` |
| `/skills` 描述变更同步生成物 | `help.txt` / `node.yaml` / `docs/reference/*.md` | ✅ | ✅ `generate_slash_cli_node.py` 与 `Gen-UserReferenceDocs.py` 重新生成，`Verify-SlashCommandPolicies.py` 与 `--check` 通过 |

## 6. 真机验收记录（2026-12-29，jcc.exe Debug 构建）

隔离数据目录：`JCC_APP_DATA_FOLDER=D:/project/w1/.xxx/accept-home`；其中 `skills/good-demo/SKILL.md` 合法、`skills/broken-demo/SKILL.md` 缺 `description`。

### 6.1 开关开（默认，无 env 覆盖）

```text
$ jcc slash_call /skills
⚠ 1 个技能文件无法加载（已跳过；修复后重新运行 /skills）:
  ✗ D:\project\w1\.xxx\accept-home\skills\broken-demo\SKILL.md
      - frontmatter 缺少 description（模型据此判断何时使用该技能）
  修复提示: 参考 /skills info skill-creator 的 frontmatter 要求

=== 可用技能 ===

  [内置技能] (18)
    /batch - ...
    /docx - 创建、读取、编辑 Word 文档（.docx）...
    /html - ...
    /office-routing - ...
    /pdf - ...
    /pptx - ...
    /skill-creator - ...
    /xlsx - ...
    （另有 verify/debug/stuck/hunter/loop/remember/simplify/skillify/update-config/keybindings）

  [用户技能] (1)
    /good-demo - 验收用用户技能：演示加载与详情展示
        D:\project\w1\.xxx\accept-home\skills\good-demo\SKILL.md

使用 /skills info <skill-name> 查看详细信息
```

```text
$ jcc slash_call "/skills info docxx"
⚠ 1 个技能文件无法加载（... 同上 ...）

未知技能: docxx
你是不是要找: /docx
使用 /skills 查看全部可用技能
```

```text
$ jcc tool call tools skill --skill docxx
{"ok":true,"data":{"content":[{"type":"text","text":"{\"type\":\"execution_failed\",\"message\":\"技能不存在: docxx\\n你是不是想用: /docx\\n可用技能共 19 个，运行 /skills 查看全部。\",...}"}],"isError":true}}
```

### 6.2 开关关 → 开二值对比

| 输入 | 关（`JCC_SKILL_CATALOG=false`，子开关 true） | 开（默认） |
|---|---|---|
| `jcc slash_call /skills` | `当前无可用技能` + 创建技能引导（旧行为） | 报错置顶 + `[内置技能] (18)` + `[用户技能] (1)` |
| `jcc tool call tools skill --skill docxx` | `技能不存在: docxx` / `可用技能共 11 个，运行 /skills 查看全部。`（无建议） | `技能不存在: docxx` / `你是不是想用: /docx` / `可用技能共 19 个，运行 /skills 查看全部。` |

子开关二值（父开、只切子开关）：

| 输入 | `JCC_SKILL_CATALOG_SUGGESTIONS=false` | 默认（true） |
|---|---|---|
| `jcc slash_call "/skills info docxx"` | `未知技能: docxx` + `使用 /skills 查看全部可用技能` | `未知技能: docxx` + `你是不是要找: /docx` + 提示 |
| `jcc tool call tools skill --skill docxx` | `技能不存在: docxx` / `可用技能共 19 个...` | `技能不存在: docxx` / `你是不是想用: /docx` / `可用技能共 19 个...` |

## 7. 自动化验证

```text
dotnet build build/sln/JoinCode.slnx -c Debug --no-restore -v quiet
→ 已成功生成。0 个警告 0 个错误

dotnet test modules/cognition/hands_skills_tests/Hands.Skills.Tests.csproj --no-build
→ 已通过! - 失败: 0，通过: 117，已跳过: 0，总计: 117

dotnet test modules/composition/composition_tests/Composition.Tests.csproj --no-build --filter "FullyQualifiedName~SkillsCommand"
→ 已通过! - 失败: 0，通过: 22，已跳过: 0，总计: 22

Verify-FeatureFlagCatalog.py → [OK] 开关目录通过：89 开关（多级 67 / 单级存量基线 22）
Verify-EnvCatalog.py → [OK] 环境变量词典通过：189 项
Verify-SlashCommandPolicies.py → [OK] 斜杠命令对账通过: 97 个命令 / 103 个参数
Verify-DocMetadata.py → 文书三要素门禁通过
Verify-JccaRegulation.py → JCC-A 条例门禁通过
```

## 8. 未验证路径及原因

- 交互式 `Selector` 选择器路径（TTY 下方向键搜索与选中后详情）：当前终端为无交互自动化环境，`TestEnvironmentDetector.IsNonInteractive` 走纯文本分支；非交互列表/详情/建议均已真机验收，交互分支逻辑复用既有 `Selector` 组件且单元测试覆盖了同一份 `WriteSkillDetail`。
- `JCC_SKILL_CATALOG=false` 下用户自定义命令（`.jcc/commands/*.md`）的旧分组展示：旧代码原样保留（`ExecuteLegacyAsync` 未改），由既有单元测试 `Execute_List_WithSkills_ListsGroupedCommands` 覆盖。

## 9. 设计取舍

- 内置技能走嵌入资源而非硬编码 `SkillDefinition`：`SKILL.md` 是唯一格式，用户技能与内置技能共用同一解析器与错误提示，避免两条路径字段支持漂移。
- 报错数据由 `SkillService` 暴露（`GetLoadIssues`）而非 `/skills` 自己扫目录：加载失败发生在构造期，只有服务知道哪些文件被跳过；展示端只负责排序与置顶。
- 开关做成两级：总开关控制「目录统一化」整体回退，子开关只切「相近建议」，两者都有真实可对比的关态输出。
