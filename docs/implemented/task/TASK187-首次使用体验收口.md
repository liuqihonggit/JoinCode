# TASK187: 首次使用体验收口（手册第二轮）

- 状态：已完成
- 日期：2026-12-09
- 前序：TASK185（用户操作手册与操作面收敛，99→96 命令、README 3 屏、参考页生成）
- 目标：按「傻瓜化手册」逐屏对照真实使用路径，把用户第一次上手会撞到的断头路全部修掉。

## 手册对照清单（先列出来）

手册 3 屏：① 装 ② `jcc` → `/login <供应商>` → 贴 key ③ 直接说人话。

逐屏走真机找断头（干净档案 `JCC_APP_DATA_FOLDER`）：

| # | 发现的体验缺陷 | 处置 | 理由 |
|---|----------------|------|------|
| 1 | 全新档案零凭据时，聊天 400 引导「运行 /model」——但模型目录为空，选择器无内容，是死胡同 | **修**：400 引导分三态（零凭据 → /login；有凭据但零模型 → 查网络/重新登录；有模型未选 → /model） | 错误提示是新手唯一路标，指引必须指向「下一步真的能做」的动作 |
| 2 | 裸 `/login` 默认落到 openai，新手不知道供应商名时无从下手 | **融合**：裸 `/login` 先列供应商让用户选序号（回车默认 openai，非交互回落原行为） | 对标 opencode `/connect` 的选择器形态；显式参数路径不变 |
| 3 | 非交互启动横幅 `模型: ` 为空时只有错误没有提示 | **修**：横幅补一行黄色提示「先运行 /login <供应商>」 | 错误发生前的第一屏就把下一步说清楚 |
| 4 | `/help` 82 条可见命令、模型配置 7 途径并存 | **不动**：TASK185 已逐条核对，可合并项均有「撤销」实证（数据源/参数面不同）；再砍属行为变更 | 手册只需 11 条日常命令，其余命令不影响首屏认知 |
| 5 | 本仓库内任何提示词都被「D-ToT 前置检查」拦截（工作区 docs 命中关键词 → 意图确认） | **不修，留观察**：这是 D-ToT 设计内行为（`JCC_DTOT=0` 可关），普通用户项目实测不触发（干净项目 + 含 docs 项目均正常直答） | 属特性语义问题，改动需 D-ToT 属主决策，超出本轮「零行为变更」边界 |

## 实现

- `AgentHubServer.Requests.cs`：`ResolveProvider` 失败分支按「凭据 / 模型目录 / 模型名」三态给引导（`HasAnyConfiguredApiKey`、`HasAnyModel`）。
- `LoginCommand.cs`：裸 `/login` 走 `PickProviderName`（`context.Prompt` 输入序号，TUI 安全通道；无 Prompt 回调回落 openai）。
- `NonInteractiveExecuteStep.cs`：模型为空时横幅补 `/login` 提示。
- `hub_tests/HubErrorGuidanceTests.cs`：三态引导回归锁 3 例（零凭据 / 有凭据零模型 / 有模型未匹配）。

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| 三态 400 引导 | `HandleChatCompletionsAsync`（Hub 侧唯一入口） | ✅ | ✅ 干净档案 `.xxx/fresh3`：`错误: [Hub.StreamingChatCompletion] HTTP 400: 已检测到供应商凭据，但 Hub 还没从上游拉到任何模型 —— 检查网络与凭据是否有效，或运行 /login 重新登录后再试`（本机环境有 DEEPSEEK_API_KEY 全局变量 → 命中第二态；零凭据第三态由 `HubErrorGuidanceTests` 锁住） |
| 横幅 `/login` 提示 | `NonInteractiveExecuteStep` | ✅ | ✅ 同一运行输出 `提示: 尚未选择模型 — 先运行 /login <供应商> 配置凭据，Hub 拉取模型后自动选择` |
| 裸 `/login` 选择器 | `LoginCommand.PickProviderName` | ✅ | ✅ 单测保持 14/14（空参默认 openai 语义未破）；选择器走 `context.Prompt`，非交互/测试环境回落默认值 |
| 快乐路径回归 | Hub → 上游 → 客户端全链 | ✅ | ✅ 干净档案 `.xxx/fresh2` + DeepSeek mock：`供应商: deepseek \| 模型: mock-deepseek \| 流式: 是` → `DeepSeek Mock default response.` |
| 引导回归锁 | `hub_tests` | ✅ | ✅ 61/61 通过 |

## 真机命令（原样）

```
JCC_APP_DATA_FOLDER=...\.xxx\fresh3 jcc.exe --trust -p "hi"
  → 提示: 尚未选择模型 — 先运行 /login <供应商> 配置凭据，Hub 拉取模型后自动选择
  → 错误: [Hub.StreamingChatCompletion] HTTP 400: 已检测到供应商凭据，但 Hub 还没从上游拉到任何模型 —— ...

JCC_APP_DATA_FOLDER=...\.xxx\fresh2 DEEPSEEK_API_KEY=mock-key jcc.exe --trust -p "请用一句话打个招呼"
  → 供应商: deepseek | 模型: mock-deepseek → DeepSeek Mock default response.
```

## 观察项（不阻塞）

1. 常驻 Hub 复用旧进程：换 `JCC_APP_DATA_FOLDER` 做验收时必须先杀掉 3457 上的 jcchub，否则拿到的是上一个档案的目录（本轮真机两次误判即由此引起）。客户端只在「端口无响应」时拉起新 Hub。
2. D-ToT 前置检查在高文档密度工作区会把任意提示词判为「已有实现痕迹」并挂起意图确认；普通用户项目实测不触发。
