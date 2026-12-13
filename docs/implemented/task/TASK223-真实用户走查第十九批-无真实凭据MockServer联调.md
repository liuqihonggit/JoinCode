# TASK223 真实用户走查第十九批 — 无真实凭据的 MockServer 客户端联调

> 状态：已完成（3 项修复全部编译 + 真机验收 + 本地提交，未 push / 未建 PR）
> 前提：用户手上没有任何真实 API Key；本批不向用户索要凭据，也不伪造外部凭据。
> 手段：用仓库既有 MockServer（ADR 0077）在本地模拟服务端，`jcc` 指向该端点；全部验证使用隔离 appdata（`JCC_APP_DATA_FOLDER` 指到 `.xxx/verify-mock/appdata*`）。

## 1. 环境与隔离

| 项 | 值 |
|----|----|
| 构建 | `dotnet build modules\apps\cli\JoinCode.csproj -c Debug`（真机用 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`） |
| MockServer | `artifacts/bin/OpenAI.MockServer/Debug/net10.0/JoinCode.OpenAI.MockServer.exe --port 9901 --config .xxx/verify-mock/mockserver-models.json` |
| 客户端指向 | `JCC_ENDPOINT=http://localhost:9901` + `JCC_ALLOW_DIRECT_FALLBACK=1`（绕过本机 Hub，避免读写真实凭据） |
| appdata | `JCC_APP_DATA_FOLDER=D:\project\w3\.xxx\verify-mock\appdata-*`（绝对路径，`AppDataPaths` 直接采用） |
| 凭据 | 仅隔离 appdata 内的 `auth.yml` / `settings.yml` 声明 `sk-mock-*` 字面量；MockServer 不校验 Key |
| 真实 `~/.jcc` | 全程只读：`command-history.json` 等文件时间戳在多次真机运行前后未变化 |

> 机器上真实存在 `DEEPSEEK_API_KEY`（User 级）。所有 MockServer 联调用例都显式 `--env DEEPSEEK_API_KEY=` 清空，
> 确保请求只打到本地 mock，不会把真实 Key 发到外网。

## 2. 发现与修复

| # | 现象（真机） | 根因 | 结论 |
|---|--------------|------|------|
| 1 | MockServer 只有 POST 通配，客户端启动拉模型列表 `GET /models` 收到 405，`providers_llm/{vendor}/models.yml` 永远不生成 | MockServer 缺 GET 端点（ADR 0077 只登记了 `POST {**path}`） | 已修：`MockServerConfig.models` 非空时注册 `GET /models`、`GET /v1/models`（OpenAI 兼容），空列表保持 405 不影响既有用例 |
| 2 | 模型清单拉取成功落盘（`models.yml` 3 条），但下一次启动 `/model info` 仍 `可用模型数: 0` | `SettingsLoader.LoadVendorSubConfigsAsync` 要求 `providers_llm/{vendor}/config.yml` 存在，缺失则整目录跳过 → 只有 `models.yml` 的目录永远读不回来 | 已修：config.yml 缺失时用 `settings.yml` 内联供应商补身份字段（仅对已声明供应商生效，不凭空造供应商） |
| 3 | 配置加载偶发 `NullReferenceException`（`SettingsJson.MergeProfileSettings` 第 106 行）→ `Failed to load settings for IConfigRoot, falling back to empty layers` | `overrideProfile.Models.Count` 对显式 `models: null` / 并发半写态不设防，与「null 字段保留 base 值」的文档契约不符 | 已修：`Models = overrideProfile.Models is { Count: > 0 } ? ... : ...` |
| 4 | `/login openai` 提示「openai 登录成功！」，同进程 `/status` 仍 `API密钥: 未配置（运行 /login）`、footer 仍 `未登录 · 运行 /login`、`/model` 被登录门拦 | `LoginCommand` 只写 `auth.yml`，运行态 `WorkflowConfig.Provider.ApiKey` 仍是启动时加载的空值 | 已修：登录成功后原地写回 `Provider.ApiKey`；登录供应商 ≠ 当前会话供应商时给出可操作提示（不改路由） |
| 5 | `/logout openai` 后同进程 `/status` 仍 `已配置`，下一轮请求继续带已登出的 Key | 与 #4 镜像：只删文件不刷运行态 | 已修：`PostLogoutRefreshAsync` 清运行态凭据（环境变量仍提供 Key 时以环境变量为准） |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| `KestrelMockServer.Models` + `GET /models`、`GET /v1/models`（`MockModelsResponse` / `MockModelItem` 源生成序列化） | MockServer 联调（OpenAI/Anthropic/DeepSeek/Responses 四个 mock 均接线） | ✅ | `Invoke-WebRequest http://localhost:9901/v1/models` → `{"object":"list","data":[{"id":"gpt-4o",...`；`Invoke-WebRequest http://localhost:9901/models` 同形；未配置 models 时仍 405；`MockModelsEndpointTests` 3 passed（两个路径 + 未配置保持 405）；mock 日志 `GET /v1/models → 3 models (mock catalog)` |
| 启动拉取写回 `providers_llm/{vendor}/models.yml` | `ModelFetchStartupService` → `/model`、`/model info` | ✅ | 隔离 appdata 首跑：`/status` 输出 `API密钥: 已配置`，落盘 `providers_llm/openai/models.yml` 含 `gpt-4o`/`gpt-4o-mini`/`o3-mock`；第二次进程 `/model info` → `可用模型数: 3`；TUI `/model` 选择器列出 `1. Gpt 4o ✓ / 2. Gpt 4o Mini / 3. O3 Mock` |
| 供应商子文件合并（config.yml 缺失时用内联供应商补身份 + models.yml 生效） | `SettingsLoader.MergeVendorSubConfigsAsync`（启动配置加载 / SettingsChangeApplier 重载） | ✅ | `ProviderModelsSubConfigMergeTests` 2 passed；`Guard.Config.Tests` 全量 1530 passed；隔离 appdata（只有 `models.yml`，无 `config.yml`）二次启动 `/model info` → `可用模型数: 3` |
| `MergeProfileSettings` 空 `Models` 容错 | 任意「settings.yml 内联 vendor + providers_llm 子文件」合并 | ✅ | 真机曾出现 `Failed to load settings for IConfigRoot` 后不再复现；`Guard.Config.Tests` 1530 passed |
| `LoginCommand.ApplyLoginToActiveSession`（写回运行态 + 供应商错位提示） | `/login <provider>` → banner/footer/`/status`/登录门 | ✅ | 隔离 appdata TUI：`/login openai` → `openai 登录成功！`；紧接 `/status` → `API密钥: 已配置`（修前 `未配置`）；footer 不再 `未登录`；`/model` + Enter 打开选择器（修前被登录门拦「命令未执行」）；`JCC_VENDOR=deepseek` 下 `/login openai` 输出 `注意：当前会话供应商是 deepseek，刚登录的是 openai；凭据已保存，但本次会话不会使用。运行 /vendor openai 切换供应商后生效`；`LoginCommandTest` 20 passed |
| `LogoutCommand.PostLogoutRefreshAsync` 清运行态凭据 | `/logout <provider>`、`/logout all` | ✅ | 隔离 appdata TUI：`/status`（`已配置`）→ `/logout openai` → `已登出 openai` + `已清除认证相关缓存` → `/status` → `API密钥: 未配置（运行 /login）`（修前仍 `已配置`）；`LogoutCommandTest` 10 passed |
| 新进程凭据回读（对照项，无需改代码） | `/status`、请求链路 | — | 同 appdata 新进程 `/status` → `API密钥: 已配置`；且**只用 `auth.yml`、不设任何 `*_API_KEY` 环境变量**跑 `jcc -p "hello" --trust`，启动凭据闸门放行、横幅 `端点: http://localhost:9901 | API Key: 已配置（未验证）`、请求由 MockServer 应答 —— 证明回读的 Key 进入了运行链路。TASK214 #28 里「新进程仍未登录」的真实原因是**登录供应商与当前会话供应商不一致**（openai 的 Key 挂在 deepseek 会话上），不是回读失败 |

## 4. 未验证路径

- 真实外网端点下的登录/模型拉取（本批全部指向本地 MockServer，不涉及真实凭据与外网）。
- Hub 托管凭据链路（本机 `jcchub` 常驻 `localhost:3457`，但本批一律 `JCC_ALLOW_DIRECT_FALLBACK=1` 走直连，避免读写真实凭据）。
- 需要真实模型回合的鉴权命令（`/compact`、`/init`、`/insights`、`/goal`）：MockServer 只会按脚本回放，本批未把它们当作验收对象。
- OAuth 登录分支（`/login --oauth`）：需要真实浏览器授权回调，本批只覆盖 API Key 分支。

## 5. 备注

- `Composition.Tests` 中 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 与 `Composition.Tests` 其余用例无关，
  本机 Hub 实时返回 `凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY）` 时该用例必失败（TASK214 §6-7 已记录同一现象）。

<!-- 🤖 Auto Decision:
决策: MockServer 增加可配置模型清单端点（`models` 非空才注册 GET /models 与 /v1/models），而不是另起一个"模型服务 mock"。
原因: ADR 0077 的四个 mock 共用 KestrelMockServer；客户端拉模型只认 `{modelsEndpoint}` 相对路径，加一个配置开关即可复用到四个 mock，且空列表保持 405 不改变既有用例预期。
替代方案: ①在测试夹具里起自定义最小 HTTP 服务（否决：多一套端口/生命周期，真机验收还要再拼一次端点）；②让客户端在 405 时跳过拉取（否决：那是掩盖服务端缺能力，真机问题仍在）。
验证: `MockModelsEndpointTests` 3 passed；真机 `GET /models`、`GET /v1/models` 返回 3 条；未配置时 405。
-->

<!-- 🤖 Auto Decision:
决策: `/login` 成功后原地写回 `WorkflowConfig.Provider.ApiKey`，供应商错位时只提示不切换；`/logout` 对称清空（环境变量仍提供 Key 时保留环境值）。
原因: banner/footer/`/status`/登录门四处都读启动时的运行态配置，只落盘会让"登录成功"与"未登录"同屏；静默切供应商会让模型与端点错配，风险高于提示。
替代方案: ①登录后重启引擎/会话（否决：丢当前对话上下文，且 Hub/直连两套语义要各写一遍）；②让 `/status` 每次重读 auth.yml（否决：请求链路仍用旧 Key，症状只治一半）。
验证: 隔离 appdata TUI 前后帧对比（`/status` 未配置→已配置、`/logout` 已配置→未配置、`/model` 登录门放行）；Composition.Tests 登录/登出用例全过。
-->
