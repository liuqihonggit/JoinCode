# TASK334-显式流程感知与状态机落地

> 关联：[DSG075](../../proposed/design/DSG075-显式流程感知与状态机设计.md) / [ADR 0237](../adr/architecture/0237-explicit-flow-perception-and-unique-model-marker.md) / [ADR 0238](../adr/architecture/0238-llm-filled-intent-perception-vs-machine-perception.md)

## 任务清单

- [x] 1. 流程状态机：意图 / OS / 项目 / Git / 会话环境切换（`Infrastructure.Diagnostics`）
- [x] 2. 感知探测与会话投影：`SituationProbe`、`SituationSession`、`SituationPerceptionSource`，接入 `QueryEngine`
- [x] 3. 会话环境锚点持久化到 `SessionInfo.meta.json`，切换时强制重探并必达提醒
- [x] 4. 会话重命名同步更新 `meta.json`（`CustomTitle`），并保留既有字段
- [x] 5. 模型唯一标记 `ModelMarker`：配置校验、精确查询、标记解析
- [x] 6. 单元测试 + 全仓编译 + 真机运行验收
- [x] 7. 分离机器感知与 LLM 填写意图感知：`AwaitingReport/Skipped/Ignored`、`SITUATION_INTENT` 解析与 `ObserveModelOutput` 接线

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `IntentPerceptionMachine` / `OsPerceptionMachine` / `ProjectPerceptionMachine` / `GitPerceptionMachine` / `SessionEnvironmentMachine` | `SituationSession`、`SituationPerceptionSource` | 是（`modules/abstractions/infrastructure/diagnostics/situation/`） | `SituationPerceptionTests` 4/4 通过：意图必须 LLM 报告→前置条件→Ready→Acting→CleaningUp→Reviewing；探测编程项目（node 缺失/toolchain=false、10 条 Git 历史、docs）与文书项目 |
| `SituationProbe` + `SituationSession` + `SituationPerceptionSource` | `QueryEngine.AddSituationPerceptionSourceAsync`（新开关 `SituationPerception`，默认开） | 是（首步事实卡 + 切换 MustDeliver + FlushForEnd 收尾驱动） | `SituationPerceptionSourceTests` 6/6 通过（10 条提交分片、未填写 Ignored、不相关 Skipped、阻塞 Blocked、回显不误判、Switched 双必达） |
| `ILlmOutputPerceptionSource` + `PerceptionSession.ObserveModelOutput` + `SituationPerceptionSource` 解析 | `QueryEngine` 每轮模型输出后转发 | 是（只接受 `SITUATION_INTENT:` 合法单行；无则保持 `AwaitingReport`，收尾记 `Ignored`，不伪造清理/审核） | `PerceptionSessionTests` 8/8 通过；真机 MockServer 填写→`wired intent=AwaitingReport`→`llm-report ... state=Acting`→`finalize state=Completed cleanup=transient-state-released review=flows-terminal;anchor-recorded`；忽略→`finalize state=Ignored cleanup= review=` |
| `SessionInfo.CustomTitle/EnvironmentHost/EnvironmentWorkingDirectory/EnvironmentSignature` + `TranscriptService` 同步 | `QueryEngine` 锚点读写、`RenameCommand`、`/resume`、GUI/CLI 会话读取 | 是（`SaveCustomTitleAsync` 同步 meta；`SaveSessionInfoAsync` 空标题不覆盖旧标题；`GetCustomTitleAsync` 回退 meta） | `Vault.Other.Tests` 408/408 通过；真机 `/rename 显式流程测试` 后 `meta.json` 的 `customTitle` 同步且退出码 0 |
| `ModelMarker`（`provider/modelId`）+ `ModelConfigLoader` 唯一性/精确匹配校验 | `/model`、SDK 切换、供应商能力查询、模型目录 | 是（`CanonicalId` 归一为 `Id`，取消 `Contains` 模糊匹配，跨供应商裸 ID 不再误命中） | `Abs.Ai.Tests` 116/116 通过（20 条模型测试覆盖重复/非法标记拒绝、标记解析与跨供应商消歧）；真机 `/model definitely-not-a-model` 被目录校验拒绝 |

## 验收记录（原样输出）

### 全量编译

```text
[build] 模式=Fast 项目=239 配置=Debug
[build] 临时解决方案: D:\project\w1\.xxx\build\full.slnx
[build] 通过：239 个项目，用时 01:47.25
[build] 日志: D:\project\w1\.xxx\logs\build\20261221-201630-full.log
```

### 单元测试

```text
Infra.Utils.Tests（全量）: 已通过! - 失败: 0，通过: 601，已跳过: 0，总计: 601
SituationPerceptionTests: 已通过! - 失败: 0，通过: 4，已跳过: 0，总计: 4
SituationPerceptionSourceTests: 已通过! - 失败: 0，通过: 2，已跳过: 0，总计: 2
Abs.Ai.Tests（全量）: 已通过! - 失败: 0，通过: 116，已跳过: 0，总计: 116
Vault.Other.Tests（全量）: 已通过! - 失败: 0，通过: 408，已跳过: 0，总计: 408
Brain.Other.Tests（全量）: 已通过! - 失败: 0，通过: 778，已跳过: 0，总计: 778
```

LLM 感知分离补充验证（2026-12-21）：

```text
Infra.Utils.Tests（全量）: 已通过! - 失败: 0，通过: 602，已跳过: 0，总计: 602
Brain.Other.Tests（全量）: 已通过! - 失败: 0，通过: 783，已跳过: 0，总计: 783
Abs.Core.Tests（全量）: 已通过! - 失败: 0，通过: 553，已跳过: 0，总计: 553
Guard.Config.Tests（全量）: 已通过! - 失败: 0，通过: 1561，已跳过: 0，总计: 1561
```

### 真机运行

1. 首步流程感知与锚点回写（`jcc.exe -p "请只回复：感知检查完成"`）：

```text
[PERCEPTION-SITUATION] wired intent=Ready env=FirstSeen os=Ready project=Ready git=Ready changed=
[PERCEPTION] session sources=8 backgroundAlreadyInjected=False
[PERCEPTION] inject len=1481 handles=0 events=10
```

会话 `meta.json` 回写结果：

```json
"environmentHost": "A1|Microsoft Windows 10.0.19045|X64|54076",
"environmentWorkingDirectory": "D:\\project\\w1",
"environmentSignature": "py=3.13.16;pwsh=7.6.4;git=2.55.0;project=programming:C#;branch=w1"
```

2. 模拟换电脑继续同一会话（把该会话 `environmentHost` 改为 `OLD-PC|Windows|X64|tester` 后 `jcc.exe -r <sid> -p "..."`）：

```text
[PERCEPTION-SITUATION] wired intent=Ready env=Switched os=Ready project=Ready git=Ready changed=host
[PERCEPTION-ENV] round0 state=Delivered facts=5 conflicts=1 recommendations=1
[PERCEPTION] inject len=2010 handles=0 events=12
回写后: host=A1|Microsoft Windows 10.0.19045|X64|54076 sig=py=3.13.16;pwsh=7.6.4;git=2.55.0;project=programming:C#;branch=w1
```

3. 会话重命名同步已写入配置：

```text
已恢复会话: 20261221-1215-w1-w1-parent-2 (0 条消息)
会话已重命名: 20261221-1215-w1-w1-parent-2 → 显式流程测试
meta.customTitle=显式流程测试
```

4. 模型任意字符串被拒绝：

```text
未知模型: definitely-not-a-model（输入 /model 查看 deepseek 可用模型）
```

5. LLM 填写感知协议（真实 jcc.exe + 本地 OpenAI MockServer，`JCC_ENDPOINT=http://127.0.0.1:18080`，`DEEPSEEK_API_KEY=mock-key`，exit=0）：

```text
[PERCEPTION-SITUATION] wired intent=AwaitingReport env=FirstSeen os=Ready project=Ready git=Ready changed=
[PERCEPTION-SITUATION] llm-report relevant=True precondition=True started=True state=Acting intent=验证LLM填写感知
[PERCEPTION-SITUATION] finalize state=Completed cleanup=transient-state-released review=flows-terminal;anchor-recorded
SITUATION_INTENT: relevant=yes; precondition=ready; intent=验证LLM填写感知; note=mock-llm
[CliSession] StreamResponseAsync done: succeeded=True, responseLen=94
```

6. AI 不填写协议（真实 jcc.exe + MockServer 返回普通文本 `直接回答，不填协议。`，exit=0）：

```text
[PERCEPTION-SITUATION] wired intent=AwaitingReport env=Stable os=Ready project=Ready git=Ready changed=
[PERCEPTION-SITUATION] finalize state=Ignored cleanup= review=
[CliSession] StreamResponseAsync done: succeeded=True, responseLen=10
```

### 未验证路径与原因

- 真实上游 LLM 对提示词的语义遵从/忽略判断：本机无有效上游模型凭据（真实请求返回 `HTTP 401`），改用本地 OpenAI MockServer 验证了写入协议→`Acting→Completed` 与忽略协议→`Ignored` 两条真机路径；真实模型的语义质量依赖上游模型行为，不在本机可验证范围。
- 真实跨物理电脑切换：通过改写同一会话 `meta.json` 的 `environmentHost` 模拟上一台电脑锚点，验证了 `Switched`、`changed=host`、必达事件从 10 增至 12 及锚点回写。