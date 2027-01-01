# TASK412 — 难题拆解提示词落点

- 状态：已完成
- 日期：2027-01-02
- 用户输入：「当你觉得任务难以完成,试试用步骤化形式重新梳理好问题,列出1,2,3,4...并记录到笔记,制造火箭并不是一蹴而就,而是每次把问题二分,先做到你能完成的部分」

## 1. 落点

| 内容 | 落点 | 注入方式 |
|---|---|---|
| 难题拆解：步骤化重述问题，列 1、2、3、4 并记录到笔记；每次把问题二分，先做能完成的部分 | `resources/prompts/sections/workflow/coding_philosophy.yml` 新增 `## 难题拆解`（`version` 3→4） | 常驻（静态段 `coding_philosophy`，default 顺序与 `acceptance_first` 清单均含） |

不选其他落点的原因：

- 关键词触发短提示（`sections/rules/*.yml`）：`KeywordInjectionMiddleware` 只用 `UserPromptKeywordAnalyzer.AnalyzeInput(userInput)` 匹配用户原始输入；本句的触发条件是 AI 自己觉得任务难以完成，用户消息里通常没有可命中的关键词，按需注入基本触发不到。
- 新建独立常驻段：需新增 C# 段类、`sections.yaml` 登记与快照条目，为一句话新增一个段维护面过大。
- `doing_tasks.yml`：该段是执行纪律条目，本句属于解题方法，与 `coding_philosophy` 已有的「获取循环」同层。

## 2. 改动文件

```
resources/prompts/sections/workflow/coding_philosophy.yml
modules/cognition/brain_prompts_tests/snapshots/system_prompt_sections.txt
docs/README.md
docs/implemented/task/TASK412-难题拆解提示词落点.md
```

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 常驻段 `coding_philosophy` 新增「## 难题拆解」 | `CodingPhilosophySection` → 系统提示词常驻段装配 | 是 | 是（`jcc prompt --section coding_philosophy` 输出新节，exit=0；快照更新且 `Brain.Prompts.Tests` 282/282 通过） |

## 4. 验收记录

**快照先红（改动后、刷新前）**：

```
$ dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj --filter "FullyQualifiedName~SystemPromptSectionSnapshotTests" --nologo
  失败 Core.Tests.Prompts.SystemPromptSectionSnapshotTests.RenderedSections_MatchGoldenSnapshot [336 ms]
  错误消息:
   段落文本与迁移前快照不一致（首个差异偏移 3273）。
--- 实际 ---
## 难题拆解
当你觉得任务难以完成时，试试用步骤化形式重新梳理好问题，列出 1、2、3、4……并记录到笔记；制造火箭并不是一蹴而就，而是每次把问题二分，先做到你能完成的部分。
失败!  - 失败:     1，通过:     0，已跳过:     0，总计:     1，持续时间: 352 ms
```

**快照刷新（`JCC_SNAPSHOT_UPDATE=1` 重录，仅 default/rich 两处 `coding_philosophy` 各 +3 行）后全套通过**：

```
已通过! - 失败:     0，通过:     1，已跳过:     0，总计:     1，持续时间: 1 s - JoinCode.Brain.Prompts.Tests.dll (net10.0)
$ dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj --nologo
已通过! - 失败:     0，通过:   282，已跳过:     0，总计:   282，持续时间: 1 s - JoinCode.Brain.Prompts.Tests.dll (net10.0)
```

**编译**：

```
$ dotnet build modules\apps\cli\JoinCode.csproj --nologo -v:minimal
已成功生成。
    0 个警告
    0 个错误
已用时间 00:01:01.44
```

**真机提示词自省**：

```
$ artifacts\bin\JoinCode\Debug\net10.0\jcc.exe prompt --section coding_philosophy
exit=0, chars=1758
## 获取循环
- 时刻记住「获取循环」：解决问题时主动构造「获取信息/感知 → 行动/修改 → 再获取新信息 → …」的闭环，让每一步由新获取的反馈驱动，而不是凭猜测一步到位；ReAct、测量-修改、测试-修复都是获取循环的不同形态
## 难题拆解
当你觉得任务难以完成时，试试用步骤化形式重新梳理好问题，列出 1、2、3、4……并记录到笔记；制造火箭并不是一蹴而就，而是每次把问题二分，先做到你能完成的部分。

$ artifacts\bin\JoinCode\Debug\net10.0\jcc.exe prompt
exit=0
  coding_philosophy            缓存     1700 字符
```

**门禁**：

```
Verify-PromptYamlConsistency: [PROMPT-GATE] OK 108 个 yml 全部通过（yml 为唯一来源）
Sync-CatalogDocs --check: [CATALOG] OK 清单与 yml 一致
Verify-TaskNumbering: [OK] 任务编号门禁通过：405 份任务文档，TASK152+ 编号唯一且标题一致；历史归档重号基线冻结 32 组（TASK151 及以前）
Verify-DocMetadata --check-index: [OK] 索引计数: docs/README.md 四状态计数与 ADR 目录地图（242 个 ADR）全部对账通过；文书三要素门禁通过
```

## 5. 未验证路径及原因

- 真实 LLM 多轮对话中的行为效果（模型卡住时是否真的按此拆解）：本机无有效供应商凭据，未跑真实 LLM 回合；真机只验证到 `jcc prompt --section coding_philosophy` 按段输出的正文含新节，并由快照守护进入默认系统提示词。

<!-- 🤖 Auto Decision: 落点选常驻 coding_philosophy 新增「## 难题拆解」小节，因触发条件是 AI 自身觉得任务难以完成（关键词触发只匹配用户输入、独立成段维护面大）；替代方案为关键词触发短提示或 doing_tasks 条目；验证：快照刷新 + Brain.Prompts.Tests 282/282 + jcc prompt --section 真机输出 + 提示词/目录/编号门禁全过。 -->
