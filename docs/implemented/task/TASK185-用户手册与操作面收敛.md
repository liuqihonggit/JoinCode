# TASK185: 用户操作手册与操作面收敛

- 状态：已完成（B3/B4/B6/B7 经真机证据撤销，见任务清单标注）
- 日期：2026-12-08
- 决策依据：[ADR 0197](../adr/architecture/0197-builtin-vendor-presets-with-settings-override.md)（内置供应商预设）
- 目标：把 jcc 的用户操作面收敛到「傻瓜化手册」能覆盖的规模，并保证手册每一步在真机可跑。

## 现状盘点（代码实测，非文档转抄）

| 面 | 收敛前 | 收敛后 | 手册需要 |
|----|--------|--------|----------|
| 斜杠命令 | 99（85 可见 / 14 隐藏） | **96（82 可见 / 14 隐藏）** | README 11 条 + 全表 `docs/reference/slash-commands.md` |
| CLI flag | 35 声明 / 44 可解析 token | 35（`-f` 等枚举别名不解析，已单列） | 8 |
| `JCC_*` 环境变量 | 144 声明（51 个零引用） | **104 个真实读取点**（脚本口径） | ~6 |
| `/config` 键 | 27 | 27（未动） | 4 |
| 配置层 | 5 层 + 运行时子目录 | 5 层（未动） | 2 |
| 设一个模型的途径 | 7 | 7（未动） | 2 |

> 收敛前的 99/144 是按「声明处」计数；收敛后用 `Gen-UserReferenceDocs.py` 按「源码里真被读/被注册」计数，
> 两个口径不同，不是同一维度的增减。

## 手册（目标形态，3 屏）

```
① 装      拿到 jcc.exe 并放进 PATH
② 配置    jcc  →  /login deepseek  →  贴 key          （一次性，写 ~/.jcc/auth.yml）
③ 使用    直接说人话；首次问「是否信任此目录? (y/N)」→ y
          日常命令：/model /effort /clear /compact /rewind /cost /mcp /help
          三个键：shift+tab 切权限模式 · esc 打断 · ctrl+d 退出
          脚本：jcc --trust -p "..."  [--format json] · jcc -c · jcc -r <id>
```

对标依据：Claude Code Quickstart 的「Essential commands」只给 5 个 shell + 3 个会话命令，权限模型压成一个按键；Codex README 只讲装→跑→登录；opencode 用 `/connect`；Crush 用内置模型选择器。共性 = **配置文件与环境变量绝不出现在第一页**。

## 任务清单

### A. 解除手册阻塞（代码）

- [x] A1 `vendor_inferences.yml` 增 `default_endpoint`（openai/anthropic/deepseek/zhipu）+ 补 zhipu 条目 —— ADR 0197 D1
- [x] A2 `VendorInference` 增 `DefaultEndpoint`，`VendorInferencesData.Parse` 读可选键 —— ADR 0197 D3
- [x] A3 `OpenAiCompatibleProviderDefinition` / `AnthropicCompatibleProviderDefinition` 接受预设端点 —— ADR 0197 D4
- [x] A4 `ProviderDefinitionRegistry` 两段构建：内置播种 → settings.yml 覆盖 —— ADR 0197 D2
- [x] A5 首跑模板去掉误导文案（"由 Hub 服务端管理，客户端不需手动配置"），改为指向 `/login`
- [x] A6 修错误提示文件名：`~/.jcc/auth.json` → `auth.yml`（`CliErrorCatalog`、`ApiKeyRedLine`）
- [x] A7 删除指向不存在的 `.env/api.json` 读取器的 hint（`NonInteractiveApiKeyCheckStep`）

### A+. Hub 模式下的手册阻塞（盘点时未发现，真机验收暴露）

手册第 2 步 `/login deepseek` 在默认 Hub 模式下整条链路是断的，四处都得修：

- [x] A8 `LoginCommand` 在 Hub 模式直接拒绝（"请在 Hub 端配置凭据"），但 Hub 读的正是同一份 `auth.yml` —— 死胡同，删掉拒绝分支，改为登录后提示"Hub 与 jcc 共用 …，凭据即时生效"
- [x] A9 `ServiceRegistration` Hub 分支用 `CreateEmpty()` 注册表 → 内置预设全丢 → `/login` 认为供应商未知。新增 `ProviderDefinitionRegistry.CreateBuiltInOnly` 并改用它
- [x] A10 `AgentHubServer` 启动与热重载都走 `ConfigLoader.LoadSettingsJsonAsync`（只读 `settings.yml` 本体），ADR 0176 树状布局下 `vendor` 永远为空 → 目录恒空。改用 `SettingsLoader.LoadUserSettingsFromDirAsync`
- [x] A11 `BuildCatalog` 只遍历 `settings.Vendor` → 全新安装目录为空。改为遍历「内置预设 ∪ settings 供应商」，端点/协议/env 变量名按 用户显式 > 预设 回落
- [x] A12 `ResolveProvider` 多供应商时兜底 `catalog[0]` → 用户 `--vendor deepseek` 却被悄悄发到 sensenova，再报"未配置"指错地方。改为仅单供应商兜底，否则回 400 并列出候选与 `/model` 指引
- [x] A13 热重载只重建目录不重拉模型 → 登录完仍看不到模型。`ReloadProvidersAsync` 末尾补 `FetchModelsAsync()`，文件监听扩到 `auth.yml`
- [x] A14 `FetchModelsAsync` 用 `providerNames[0]` 覆盖当前档案；`/config/default` 的 `CurrentProfile` 取 `[0]` —— 都改为读 `ProviderCatalog.CurrentProviderName`（新增该只读属性）
- [x] A15 Anthropic 目录拉取端点补 `/v1/models`；`FetchHubModelsAsync` 两处静默 early-return 加 `Diag` 打点（状态码 / 空响应体），否则客户端只显示"模型: "

### B. 零风险命令收敛（代码）

- [x] B1 删 `/quit`(+`q`)，保 `/exit`(+`x`) —— 描述逐字相同
- [x] B2 修 `/fork`↔`/branch` 撞名：删 `ForkCommand` 的 `branch` 别名；`BranchCommand`（BranchManager 未实现、诚实拒绝）整体归档
- [ ] B3 `/cost` → `/stats` 别名 —— **撤销**：`/cost` 走 `CostTracking`（`cost-tracking.json`），`/stats` 走会话统计，两套数据源不同，合并即丢信息
- [ ] B4 `/version` → `/status` 别名 —— **撤销**：`/version` 标记 `IsAvailableWithoutServer`，未启动引擎也能跑；并入 `/status` 会破坏该语义
- [x] B5 `/color` → `/theme` 别名（同职责），并归档 `ColorCommand` 与其测试、清理 `StringKey.Host` / `LocalizerInitializer.Host` 中 54 行无消费者的 `Color*` 残留
- [ ] B6 `/extra-usage` + `/rate-limit-options` 并入 `/usage` —— **撤销**：三者参数面不同（`/usage` 无参只读，另两者改配置），收敛属行为变更，不是"零风险冗余"
- [ ] B7 删 `--output-format` —— **撤销**：它是 SDK 方言别名（`stream-json` ↔ `ndjson`），SDK 兼容层在用
- [x] B8 清 `JccCliArg` 死枚举 —— **部分撤销**：`--print` / `--sdk-url` 必须保留。删掉后全仓编译红：`ProcessStartInfoBuilderTests.cs(187)` / `BridgeChildArgumentsTests.cs(58,59)` 是"子进程曾 100% 起不来"的回归锁，枚举别名正是被断言的对象（见「踩坑」）
- [x] B9 清 51 个零引用 `JCC_*` 环境变量 —— 实测收敛后 104 个真实读取点（脚本口径见 C2），差异来自常量间接引用与 `ResolveEnv` 槽位

> **不动**：`--bypass` / `--force` / `--dangerously-skip-permissions` / `-y` / `--no-confirm` 保留（CI 与现有脚本在用，收敛范围经用户确认排除）。

### C. 手册落地（文档）

- [x] C1 README「Quick Start / CLI Reference / Slash Commands」重写为上面 3 屏；删 `jcctui`（实测 `artifacts/bin` 无产物、无 csproj 引用）、删 `--force / -f`（`CliArgParser.g.cs` 只注册 `--force`）、`settings.json` → `settings.yml`、补 `/login` 与 `/theme` 行、命令计数改为实测 96 / 82 可见
- [x] C2 新建 `docs/reference/` 全量页（`slash-commands.md` / `cli-flags.md` / `env-vars.md` / `config-files.md`），由 `non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` 从源码特性生成，支持 `--check` 做一致性门禁；README 只留常用 8 flag + 11 命令 + 链接
  - 生成口径全部来自源码，**不依赖编译产物**：`[CliOption]` 的「枚举主值（长名）+ 声明短名」规则经与 `CliArgParser.g.cs` 分派表逐条核对，35/35 一致；核对结果写进页首，脚本仍保留 `CliArgParser.g.cs` 交叉校验，规则变了会在页尾列漂移表。
  - 门禁挂在 `.github/workflows/ci-architecture.yml` 的 `gate` job（纯校验、无 artifact、实测 3.1s，符合 §3.2-12 的 30s 预算），不进 `ci-build.yml`。
  - 产物统一 `newline=chr(10)` 写 LF：仓库 `.gitattributes` 对 `*.md` 钉了 `text eol=crlf`（任何平台检出都是 CRLF），`--check` 用 `read_text` 归一化比较，两端都绿。副作用：Windows 工作区被脚本重写后 `git status` 可能报 modified 假象（`git diff` 为空、内容哈希一致），`git restore` 或 `git add` 即消失。
- [x] C3 修用户可见文案里 `providers_llm/{vendor}/models.json` → `models.yml`（`ModelInfo`、`SdkModelSwitchApplier` ×2 及对应测试断言）——写回器 `SettingsJsonModelWriter` 落的是 `models.yml`，`.json` 只是 `ConfigFileFormat` 的迁移回落路径
- [x] C4 README 其余与源码分叉的段落一并修正（盘点时按「README 说的 == 代码做的」逐条查证）：
  - 删 `jcctui` 行（`artifacts/bin` 无产物、无 csproj 引用）；
  - 「Test Architecture」表整段是 `core/*/tests`、`tests/Unit/Host.Tests` 旧布局 → 换成 ADR 0137 就近隔离的真实目录；
  - Contributing 的 `dotnet test App.slnx` / `tests/Unit/Hands.Tests` 均不存在 → 换成实测跑过的 `Build-AllDomains.ps1` + 单域 `dotnet test` + 两条门禁命令；
  - 「Provider Configuration」声称 `settings.yml` 内置 51 个模型条目 → 预设表 `vendor_inferences.yml` 只有协议/端点/key 变量名，`grep deepseek-v4-flash` 全仓 0 命中，删掉 `/model flash|pro|4o|opus5|5.6` 别名示例；
  - 「Project-Level Configuration」整段讲 `.env/api.json`，代码里没有任何读取点 → 换成真实的 `.jcc/settings.yml` / `settings.local.yml` / `--settings` / `managed-settings.yml` 四层 + `ConfigLoader.cs:42` 的优先级链；
  - 「API Key Priority」第 3 条「Fallback: OPENAI_API_KEY」不存在（`OPENAI_API_KEY` 只是 openai 的 `api_key_env_var`）→ 改为按供应商解析并明写"无跨供应商兜底"；
  - 顶部 `🌐 Languages: English | 简体中文` 没有对应译文文件 → 改为如实说明；
  - Detailed Documentation 里 `Available Models` / `Small Model Strategy` 两行无链接无文件 → 换成 4 个 reference 页。

## 验收表

| 项 | 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----|----------|--------|--------|------------------------|
| A1-A4 内置供应商预设 | `resources/guard/vendor_inferences.yml` + `ProviderDefinitionRegistry.CreateBuiltInOnly` | `/login`、`/vendor`、Hub `BuildCatalog` | ✅ | ✅ `/health` → `"providers":6`（openai/anthropic/deepseek/agnes/sensenova/zhipu）；无 key 档案 → 4 |
| A5 首跑模板 | `EngineConfigInitializer.BuildDefaultSettingsTemplate` | 首跑生成的 `~/.jcc/settings.yml` | ✅ | ✅ 隔离档案 `JCC_APP_DATA_FOLDER=D:\project\w1\.jcc-t185c` 首跑文案指向 `/login` |
| A6-A7 错误提示 | `CliErrorCatalog.AuthApiKeyMissing` / `NonInteractiveApiKeyCheckStep` | 缺 key 时终端输出 | ✅ | ✅ 输出含 `auth.yml` 路径，不再提 `.env/api.json` |
| A8-A15 Hub 链路 | `LoginCommand` / `ServiceRegistration` / `AgentHubServer{,.Requests,.Catalog}` / `ProviderCatalog` | 裸 `jcc` → 自动拉起的 Hub → 对话 | ✅ | ✅ `/config/default` 返回 deepseek `http://127.0.0.1:18086/v1` + `mock-deepseek`；`/v1/models` → `{"data":[{"name":"mock-deepseek","provider":"deepseek",…}]}`；客户端 `供应商: deepseek \| 模型: mock-deepseek \| 流式: 是` → `[AI对话结束]`；写 `auth.yml` 触发 `开始热重载 Provider 配置` → `API Key: 已配置` → `=== 开始拉取模型列表 ===` |
| B1/B2/B5 命令删除 | `ChatCommandName` 枚举 + 各 Command 特性（`/quit` `/branch` `/color` 归档 `.xxx/*.del`） | `/help` 清单、slash 策略、E2E 脚本 | ✅ | ✅ `Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 96 个命令 / 98 个参数，help/node/策略与源码一致`（99→96） |
| B8 CLI 枚举 | `JccCliArg` + `CliArg.cs` | 子进程参数拼装 | ✅（保留 `--print`/`--sdk-url`） | ✅ 恢复后 `dotnet build build/sln/JoinCode.slnx` → `已成功生成。 0 个警告 0 个错误` |
| B9 死环境变量 | `JccEnvVar` | 全仓 `ResolveEnv` / `GetEnvironmentVariable` 读取点 | ✅ | ✅ 生成表 104 个真实读取点（含 `CLAUDE_*` 兼容位），文档未列即视为陈旧 |
| C1-C3 手册 | `README.md` + `docs/reference/*` + `Gen-UserReferenceDocs.py` | 新用户第一屏 | ✅ | ✅ 汇总：`96 命令 / 35 CLI 参数 / 104 环境变量`；`-f` 归入"枚举里挂着但 jcc 不解析"清单；`--check` 连跑两次均 `[OK] 参考页与源码一致`（3.1s） |
| C4 README 事实校正 | Test Architecture / Configuration / Contributing / Detailed Documentation 四段 | 新用户与贡献者 | ✅ | ✅ 本地链接存在性检查（README + docs/README + 本文）缺失 0（仅 `mailto:` 正则误报）；`grep "settings\.json\|jcctui\|/quit\|/color\|/branch\|80+\|deepseek-chat" README.md` 只剩 1 处合法迁移说明；`dotnet test test/unit/host.tests/Host.Tests.csproj --filter "FullyQualifiedName~SdkModelSwitchApplier"` → `已通过! - 失败: 0，通过: 12，总计: 12`；`dotnet build build/sln/JoinCode.slnx` → `已成功生成。 0 个警告 0 个错误` |
| 测试组 | hub / guard vendor / LoginCommand / host.tests | CI | ✅ | ✅ hub 40/40、guard vendor+registry 96/96、`LoginCommandTest` 14/14（含新回归锁 `Execute_HubMode_WritesSharedAuthFileInsteadOfRefusing`）、e2e + infra.io + host.tests 编译 0W/0E |
| 全仓编译 | `Build-AllDomains.ps1` | A4/A11 属跨域契约变更 | ✅ | ✅ `JoinCode.slnx True` · `native_tui True` · `native_gui True` |

## 踩坑（写给下一次自己）

1. **只编改动域 = 假绿**。删 `--print` 后单域编译全绿，全仓编译才暴露两条回归锁测试在断言该别名。跨域契约（枚举/DTO/协议）必须走全仓编译。
2. **相对 `JCC_APP_DATA_FOLDER` 会串档案**。自动拉起的 Hub 用自己的 CWD 解析相对路径，读到的是另一份档案，症状是"改了没生效"。隔离验收一律传绝对 Windows 路径。
3. **改了 Hub 不重编客户端 = 拿旧 exe 验收**。`FetchHubModelsAsync` 的打点加在 `JoinCode.csproj`，只重编 `Hub.csproj` 时客户端仍显示空模型。
4. **裸 `git stash` 类"清理"禁做**：删文件一律走 `.xxx/*.del` 归档（ADR 0008），归档后必须修 `<see cref>`、`GlobalUsings` 与旧测试引用。
5. **测试里 `ProviderDefinitionRegistry.Create(loader, null, null)` = 把开发机 `~/.jcc` 当 fixture**。断言在本地绿、在干净 CI 上必红（预设供应商数量不同）。单测要显式给 fs（mock）或用 `CreateEmpty()`/`CreateBuiltInOnly()`，别让全局静态目录决定期望值。
6. **"绿"不等于"对"**：`providers:1` 一直通过，是因为端点被注册表抹掉、目录只剩测试供应商——一个真 bug 恰好喂饱了一条脆断言。断言反直觉地通过时，先去打真实值（探针 throw 带 body），别急着往下走。

## 收尾 D：第一轮标「未做」的三项

| 项 | 落点 | 结论 |
|----|------|------|
| D1 `default_vendors.json` 冗余 | `modules/services/hub/app/Program.cs` + `Hub.csproj` + `modules/services/hub/app/default_vendors.json` | **已删（归档 `.xxx/*.del`）**。读透后发现它不只是冗余：兜底替换的是整个 `SettingsJson`，含 `"current": {"profile": "sensenova"}`，用户没配 vendor 时首跑被强行指向 sensenova——正是「401 报了个没选过的供应商」的根因之一。`[jcchub] Providers:` 改报 `server.Catalog.GetProviderNames().Count`（原来报 settings 条数，与真实目录无关） |
| D2 `.github/CONTRIBUTING.md` 迁移前布局 | 全文重写 | **已改**。删除不存在的 `Generators/Foundation/…/App.slnx` 七段构建、`.\build.ps1`（真实路径 `build/build.ps1`）、`core/ai/Llm/src/Llm.csproj`（真实 `modules/llm/core/Llm.csproj`）、`tests/Unit/Hands.Tests`；不存在的 ADR 0001 换成 ADR 0137；已归档的 ADR 0006 双层 TDD 换成 ADR 0194 只守关键点；补 `build/sln/*.slnx` 项目数、测试位置、门禁脚本、斜杠命令生成链，ADR 落点改 `docs/proposed/adr/<主题>/` → `docs/implemented/` |
| D3 `/cost`↔`/stats`、`/usage` 三命令、`--output-format` | 见文末撤销记录 | **确认撤销，不是遗漏**。`/cost`（成本，`today\|session\|total`）与 `/stats`（会话统计，`today\|total\|7d\|30d\|all\|session` + `stat` 别名）数据源与参数面都不同；`/usage` 是速率限制用量（别名 `rate-limit`），`/extra-usage` 与 `/rate-limit-options` **已经是 `IsHidden = true`**，`/help` 可见 82 条不含它们；`--output-format` 是 SDK 方言别名，子进程在传。合并必然改行为，超出用户批准的「零风险」档 |

### D 轮暴露的新缺陷（计划外，已修）

`ProviderDefinitionRegistry.ApplyVendorFromSettingsAsync` 把 settings.yml 的 vendor 节点当**整条替换**：只读 `protocol`/`apiKeyEnvVar`/`anthropicBeta`，`endpoint` 读不到且 `defaultEndpoint` 硬传 `null`，缺省 `protocol` 还被填成 `openai-compatible`。取证（临时探针，跑完归档）：

```text
PROBE body={"status":"ok","agents":0,"providers":1} | catalog=test-provider
          | registry=openai,anthropic,azure,deepseek,agnes,sensenova,zhipu,deepseek-anthropic
```

8 个已注册预设因端点为 null 被 `BuildCatalog` 全部跳过——ADR 0197 的「打底」在有 settings.yml 的机器上实际等于「抹平」。修复为字段级覆盖，并把 Hub 目录的激活项判定收敛到「无用户选择且目录唯一供应商」才自动激活（细节已写进 ADR 0197「修订」节）。

## 验收表（D 轮）

| 项 | 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----|----------|--------|--------|------------------------|
| D1 嵌入兜底删除 | `Program.cs`（`ResolveSettings`/`LoadDefaultVendorsFromEmbeddedResource` 移除）+ `Hub.csproj` 去掉 `EmbeddedResource` | `jcchub.exe` 启动行、`/health` | ✅ | ✅ `[jcchub] Providers: 4, Agents: 0`（不再来自嵌入表，也不再冒出 sensenova） |
| D4 注册表字段级覆盖 | `ProviderDefinitionRegistry.ApplyVendorFromSettingsAsync` | Hub `BuildCatalog`、`ProviderSwitchService`、`SettingsMapper`、`StartupWorkflow` 的 `DefaultEndpoint` 消费点 | ✅ | ✅ 隔离档案 `D:/project/w1/.jcc-t185e`（`vendor.deepseek` 不写 endpoint）→ `/config/default` = `{'deepseek': 'https://api.deepseek.com', …}`、`currentProfile: 'deepseek'`；`/health` → `"providers":4` |
| D5 激活项不冒充用户选择 | `AgentHubServer.Catalog.cs` `FetchModelsAsync` | `/config/default` → 客户端 `ConvertHubConfigToSettingsJson` 写 `current.profile` | ✅ | ✅ 干净档案 `D:/project/w1/.jcc-t185d` → 拉完模型后 `currentProfile: ''`（修复前 `'openai'`），供应商仍是 4 个预设 |
| D6 测试去环境耦合 | `Hub.Tests` 注册表改 `CreateEmpty()` | `HealthEndpoint_ReturnsProviderCount` 等 20 例 | ✅ | ✅ `已通过! - 失败: 0，通过: 39，总计: 39`（含 2 条新目录规则锁）；guard 侧 4 条合并规则锁 → `已通过! - 失败: 0，通过: 1523，总计: 1523` |
| D2 CONTRIBUTING | 全文 | 贡献者第一屏 | ✅ | ✅ 链接存在性脚本：`links checked: 24 / missing: none`；反引号路径 10 条仅裸名 `JoinCode.slnx` 未匹配（正文指代 `build/sln/JoinCode.slnx`，已在上文列出） |
| 门禁与全仓编译 | `Gen-UserReferenceDocs.py --check`、`Verify-SlashCommandPolicies.py`、`Build-AllDomains.ps1` | CI `Architecture Gate` | ✅ | ✅ `[OK] 参考页与源码一致` + `=== 汇总: 96 命令 / 35 CLI 参数 / 104 环境变量 ===`；`[OK] 斜杠命令对账通过: 96 个命令 / 98 个参数，help/node/策略与源码一致`；`Domain Ok generators True · solution True · native_tui True · native_gui True → 全部通过` |

## 审核轮（2026-12-08）：分支交付前审查发现并修复

| 缺陷 | 根因 | 修复 | 验证 |
|------|------|------|------|
| `docs/reference/env-vars.md` 读取点路径与 main 类型拆分批次（#906~#915）后的真实文件名不一致 | 参考页生成于拆分合并进基线之前，分支变基后未重生成 | 重跑生成器 | `--check` → `[OK] 参考页与源码一致` |
| `docs/reference/cli-flags.md` 生成文案依赖本机 `artifacts/`（`CliArgParser.g.cs` 存在与否改变页首文案）——CI `gate` job 是干净检出，`--check` 必红 | `render_flags` 把 `parser` 存在性写进页面文案 | 页面文案改为与环境无关；交叉核对结果只打 stdout，漂移清单仍写文末（漂移=真问题，CI 红灯即要求收敛） | 模拟 CI（`parser=None`）渲染四页与提交物逐字节比对：全部 `MATCH` |
| `OpenAiCompatibleProviderDefinition.ResolveApiKeyFromEnv` 显式 `apiKeyEnvVar` 缺失时回退 `OPENAI_API_KEY`，与 README「无跨供应商兜底」矛盾，且与 Anthropic 兼容定义「显式指定不回退」语义漂移 | 历史实现（main 已存在） | 显式声明 envVar 就只认它；仅未声明 envVar 的自定义端点保留 OPENAI 兜底 | 新增回归锁 `DeepSeek_ResolveApiKeyFromEnv_WithOnlyOpenAiKey_ShouldNotFallBack`；guard 配置测试 1524/1524 |
| 删命令后生成物未跟上：`resources/tools/cli_groups.yaml` 仍是 99/5（真实 96/4），`policy_trust.yaml` 的 slash 哈希还是旧策略文件；`base` profile 静态解析 638 ≠ 真机 635；broker 信任校验单测红 | 删 `/quit` `/branch` `/color` 时只重生成了 help.txt/node.yaml，漏了组索引与信任哈希 | 重跑 `migrate_mcp_tools_to_cli_nodes.py --index-only` + `Generate-CliToolPolicies.py --trust-only` | `Verify-ToolGroupNodes.py --live` → 4 个 profile 全部 `[OK]`（base 13 组/635）；`Verify-ToolNodes.ps1 -DeclarationsOnly` → slash 96/4；`jcc-tool-slash --list-local` → local_count=4；`CliToolPolicyTrustTests` 5/5 |
| host.tests 还有一份 `ThemeCommandTests.Aliases_Should_Be_Empty` 未随 `/color` 别名更新 | 别名改动只更新了 composition 侧同名测试 | 断言改为 `["color"]` | `ThemeCommandTests` 7/7 |
| rebase 到批次八后 `build / Build` 红：`Agents.Coordinator.Core` 报 NU1504（重复 `JoinCode.Structura`） | main 上 #888 的机械转换给 10 个工程补了显式 Structura 引用对，与 `Directory.Build.props` 的全局注入重复；源码模式 MSBuild 静默去重，打包模式 NuGet 报错——组件一进增量编译集就必红（潜伏缺陷，非本分支引入） | 批量移除 10 处冗余引用（保留 `ExcludeStructura` 的测试/基准工程） | 打包模式 restore 不再出现 NU1504；`Verify-ComponentReferences.py` 通过；全仓编译全部通过 |
| 同一轮再红：`Guard.Sandbox` 报 CS0234（缺 `JoinCode.Abstractions.Composition`） | 同类潜伏缺陷：#888 只写了源码侧 ProjectReference，打包侧 PackageReference 在 5 处缺失（`AsyncLock`×4、`Abstractions.Composition`×1）；上一轮修改让这些组件进入增量编译集后暴露 | 全仓脚本枚举 24 处未配对引用（19 处由全局 Structura 注入覆盖），补齐 5 处真缺口 | `Verify-ComponentReferences.py` 通过；全仓编译全部通过 |
| 遗留：`PolicyIndex` 注释示例引用已删命令 `/color`；E2E 脚本 3 处连续空行 | 命令收敛的清理遗漏 | 示例改 `/theme`、空行收敛 | 全仓编译（`Build-AllDomains.ps1`）全部通过 |

## 后续（仍不做，已留证据）

- `/cost` 与 `/stats` 数据源不同（`cost-tracking.json` vs 会话统计），若将来要合并，得先统一 tracker，不能靠别名糊过去。
- `README.md` 的 Contributing 段仍只讲测试与真机验收，指向 `CONTRIBUTING.md`；贡献者细节以该文件为准，不再双写。

<!-- 🤖 Auto Decision: Hub 模式下 /login 不再拒绝，改为写共用 auth.yml / 原因：Hub 的 ResolveApiKeyForEntry 读的就是同一份 ~/.jcc/auth.yml，拒绝分支把用户推进死胡同，手册第 2 步无法成立 / 替代方案：让 Hub 暴露凭据写入端点（多一层协议，凭据过 HTTP，否决）/ 验证：真机 /health providers=6 → 写 auth.yml 触发 Hub「开始热重载 Provider 配置 → API Key: 已配置」，JoinCode.slnx 0W/0E -->
<!-- 🤖 Auto Decision: 新增 ProviderDefinitionRegistry.CreateBuiltInOnly 而非复用 Create / 原因：Hub 需要内置预设但不需要 settings 覆盖，Create 的签名会逼调用方构造一份 settings / 替代方案：CreateEmpty + 事后播种（漏一步就复现本次 bug，否决）/ 验证：LoginCommandTest 14/14 含新回归锁 Execute_HubMode_WritesSharedAuthFileInsteadOfRefusing -->
<!-- 🤖 Auto Decision: AgentHubServer 启动与热重载统一改用 SettingsLoader.LoadUserSettingsFromDirAsync / 原因：ADR 0176 树状布局下 vendor 全在 providers_llm/*/config.yml，ConfigLoader.LoadSettingsJsonAsync 只读本体，目录恒空 / 替代方案：把 vendor 冗余写回 settings.yml 本体（违背拆分意图，否决）/ 验证：/config/default 返回 deepseek 端点与 mock-deepseek，/v1/models 非空 -->
<!-- 🤖 Auto Decision: BuildCatalog 改为「内置预设 ∪ settings 供应商」且 ResolveProvider 仅在单供应商时兜底 / 原因：全新安装目录为空 + 多供应商兜底 provider[0] 会把请求悄悄发给用户没选的供应商并报错误导 / 替代方案：兜底时把候选名塞进错误文案（仍是错发请求，否决）/ 验证：多供应商下未知模型回 400 并列出候选与 /model 指引 -->
<!-- 🤖 Auto Decision: docs/reference 用生成脚本 + --check 门禁，而非手写表格 / 原因：README 的谎言全部来自手抄漂移（jcctui/-f/51 模型/.env/api.json），生成物才不会再错 / 替代方案：手工维护并在 PR 里靠人盯（已被证伪）；从 CliArgParser.g.cs 取真相（CI 无编译产物，否决——改为源码规则推导 + 产物存在时交叉核对，35/35 一致）/ 验证：--check 两次 [OK]，实测 3.1s，产物 LF -->
<!-- 🤖 Auto Decision: 参考页门禁挂 ci-architecture.gate 而非 ci-build / 原因：AGENTS §4.1 禁止把纯校验 job 塞回 ci-build.yml（needs 等整个可复用工作流）/ 替代方案：新建独立 workflow（多一条入口，收益不足）/ 验证：与既有 ArchitectureGate 同步长，无 artifact 依赖 -->
<!-- 🤖 Auto Decision: 用户可见文案 models.json → models.yml（含测试断言）/ 原因：SettingsJsonModelWriter 写回 models.yml，.json 只是 ConfigFileFormat 迁移回落；照文案改文件会让用户白改 / 替代方案：保留 .json 文案（真机误导，否决）/ 验证：host.tests 12/12 通过，JoinCode.slnx 0W/0E -->
<!-- 🤖 Auto Decision: 撤销 B3/B4/B6/B7 与 B8 的 --print/--sdk-url 删除 / 原因：/cost 与 /stats 数据源不同、/version 带 IsAvailableWithoutServer、/usage 三命令参数面不同、--output-format 是 SDK 方言别名；删 --print/--sdk-url 触发两条子进程回归锁测试编译失败（跨域假绿陷阱）/ 替代方案：为收敛而改行为（超出用户批准的「零风险」档，否决）/ 验证：全仓编译恢复 0W/0E，slash 门禁 96/98 一致 -->
<!-- 🤖 Auto Decision: 删除 jcchub 的 default_vendors.json 嵌入兜底而不是补 current 判断 / 原因：兜底替换整个 SettingsJson（含 current.profile=sensenova），既与 ADR 0197 重复又是"401 报没选过的供应商"的根因；补判断等于把第二份真相长期化 / 替代方案：只删 current 节点（仍留双份供应商表，否决）；保留文件但改成只读预设（与 vendor_inferences.yml 并存，否决）/ 验证：jcchub 真机 `[jcchub] Providers: 4, Agents: 0`，Hub.Tests 39/39 -->
<!-- 🤖 Auto Decision: settings.yml 的 vendor 节点改为字段级覆盖内置预设 / 原因：整条替换会把预设 endpoint/protocol 抹成 null，BuildCatalog 随即跳过全部内置供应商（探针实测 registry=8 而 catalog=1）；ADR 0197 的"打底"因此形同虚设 / 替代方案：在 BuildCatalog 里二次回退查 yml（把合并逻辑散到两处，否决）；把用户 endpoint 写回注册表加载前的 dict（同义，只是位置更差，否决）/ 验证：guard_config_tests 新增 4 条规则锁全绿（1523/1523），真机 .jcc-t185e 档案 deepseek 端点存活且 currentProfile=deepseek -->
<!-- 🤖 Auto Decision: FetchModelsAsync 无用户选择时只在目录唯一供应商的情况下自动激活 / 原因：providerNames[0] 是注册表顺序，把它写进 current 会让客户端 settings.yml 落一个用户没选过的供应商；count==1 与 ResolveProvider 同口径 / 替代方案：永远保持空（单供应商用户要手动 /model，体验倒退，否决）；按模型数量挑（非确定性，否决）/ 验证：真机干净档案 /config/default → currentProfile=''，唯一供应商档案 → 'deepseek' -->
<!-- 🤖 Auto Decision: CONTRIBUTING.md 按仓库实测重写，命令与 ADR 引用逐条核验 / 原因：原文的七段 slnx 构建、build.ps1 根路径、Llm.csproj、ADR 0001/0006 都已不存在或已归档，贡献者照做必然失败 / 替代方案：只加"内容可能过时"横幅（把谎言合法化，否决）；让脚本生成 CONTRIBUTING（叙述性文档，收益不抵复杂度，否决）/ 验证：链接存在性脚本 24/24 通过、dotnet/jcc gh 命令逐条本地跑通 -->
<!-- 🤖 Auto Decision: 参考页文案去掉「CliArgParser.g.cs 是否存在」的分支 / 原因：CI Architecture Gate 是无产物的干净检出，产物条件文案会让 --check 在 CI 恒红；生成物必须只由仓库内文件决定 / 替代方案：CI 里先编一遍再跑门禁（为 3s 校验加分钟级编译，且违背 ADR 0186 高频环预算，否决）；删掉产物交叉核对（本地自检仍有价值，降级为 stdout 保留，否决）/ 验证:模拟 parser=None 渲染四页与提交物逐字节 MATCH，有产物路径 [OK] 一致 -->
<!-- 🤖 Auto Decision: 显式 apiKeyEnvVar 的供应商不再回退 OPENAI_API_KEY / 原因：README（本分支）明写「无跨供应商兜底」，而实现里 DEEPSEEK_API_KEY 缺失会拿 OPENAI_API_KEY 去请求 DeepSeek 端点——静默错发+401 指错供应商；Anthropic 兼容定义早就是「显式指定不回退」，两定义语义应对齐 / 替代方案：改 README 描述回退行为（把静默错发合法化，违背 ADR 0197 同批修复的主旨，否决）/ 验证：新增回归锁 1 例，guard 配置测试 1524/1524，全仓编译通过 -->
