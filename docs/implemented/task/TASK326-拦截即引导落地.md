# TASK326 拦截即引导落地

> 🔗 决策：[ADR 0233](../adr/engineering_ci_test/0233-blocking-must-guide.md)（拦截即引导）、[ADR 0207](../adr/engineering_ci_test/0207-ai-guided-diagnostics-contract.md)（分析器诊断契约）

- 状态：completed
- 日期：2026-12-21

## 1. 目标

把 ADR 0233 的「禁止即引导」从分析器扩展到 git hooks，并落地土豆姐三条可工程化的提示词：

1. **根因可追溯**：`fix:` 提交必须写 `| 根因: ...`，堵住「创可贴补丁被后续 Agent 复制」的路径（对应「别做最小改动」）；
2. **bug → 回归测试**：`fix:` 提交必须关联测试文件，或显式声明 `| 无测试: <原因>` 豁免出口（对应「把每个 bug 变成属性测试」的第一步）；
3. **实证**：拦截输出必须给出可直接粘贴的修复命令，不许只喊禁止。

## 2. 任务清单

| # | 任务 | 落点 | 状态 |
|---|------|------|------|
| 1 | ADR 0233 拦截即引导契约 | `docs/implemented/adr/engineering_ci_test/0233-blocking-must-guide.md` | 已落 |
| 2 | commit-msg：fix 必带根因（三要素引导） | `non_deliverables_tools/git-hooks/commit-msg` | 已落 |
| 3 | commit-msg：fix 必关联测试或声明豁免 | 同上 | 已落 |
| 4 | 同步 CONTRIBUTING | `.github/CONTRIBUTING.md` | 已落 |
| 5 | 真机红绿验收（命令 + 原样输出） | 本文档 §5 | 已落 |
| 6 | 逐点提交 | git | 已落 |

## 3. 设计要点

- **只检查当前提交**，不扫历史。实测最近 20 个 `fix:` 提交 17 个关联测试、3 个为文档类修复；若扫历史会形成永久红灯，违反「存量触达即补」。
- **豁免出口必须显式**：文档类修复用 `docs:` 类型（天然豁免）；确需 `fix:` 但无测试时写 `| 无测试: <原因>`，原因会被门禁打印，可被 review 追问。
- **不改提交类型格式**：沿用 `类型: 描述 [| 根因: ...] [| 无测试: ...]`，与既有 `| 决策: ...` 共存。
- **三要素输出**：根因 → 可直接粘贴的命令 → 规范路径，缺一不可（ADR 0233 D2）。
- **安装脚本零改动自动发现**：`Install-GitHooks.ps1` 用 `Get-ChildItem -File` 遍历源目录，新 hook 放进去即被安装。
- **验收注入点**：`JCC_COMMITMSG_STAGED_OVERRIDE` 仅在验收时注入暂存文件列表，用于脱离真实 `git commit` 做红绿验证；生产路径读 `git diff --cached --name-only`。

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| ADR 0233 契约 | AGENTS.md §3.1 / 0207 上游 | ✅ 文档已落 | — 文档无需真机 |
| commit-msg 根因拦截 | 本地 `git commit` | ✅ | ✅ 红1/红3 见 §5 |
| commit-msg 测试关联拦截 | 本地 `git commit` | ✅ | ✅ 红2 见 §5；绿2 有测试放行、绿3 豁免放行 |
| CONTRIBUTING 同步 | `.github/CONTRIBUTING.md` | ✅ | ✅ 文本已核对 |

## 5. 验收记录

原始日志：`.xxx/logs/task326-commit-msg-acceptance.log`（28 行）。

执行方式：`sh non_deliverables_tools/git-hooks/commit-msg <消息文件>`；绿2 用 `JCC_COMMITMSG_STAGED_OVERRIDE='modules/foo/foo_tests/FooTests.cs'` 注入暂存文件列表。

| 用例 | 输入 | 期望 | 实测 exit | 结论 |
|------|------|------|-----------|------|
| 红1 | `fix: 修了个 bug`（无根因） | 拦截 | 1 | ✅ 输出三要素 |
| 绿1 | `feat: 新功能` | 放行（不进门禁） | 0 | ✅ 无输出 |
| 红2 | `fix: 空引用崩溃 \| 根因: 构造后延迟赋值未守卫`（无测试） | 拦截 | 1 | ✅ 输出三要素 |
| 绿2 | 同上 + 注入 `foo_tests/FooTests.cs` | 放行 | 0 | ✅ 无输出 |
| 绿3 | `fix: 帮助文案 typo \| 根因: ... \| 无测试: 纯文档修复` | 放行 | 0 | ✅ 豁免生效 |
| 红3 | `fix: 空引用崩溃 \| 根因: `（空根因） | 拦截 | 1 | ✅ 空值被拦截 |

**路径覆盖**：成功（绿1/绿2/绿3）、失败（红1/红2/红3）、边界（非 fix 类型、空根因、显式豁免）。

**端到端路径（2026-12-21 补验）**：hook 已装到共享 hooks 目录 `D:/project/JoinCode/.git/hooks`（`Install-GitHooks.ps1` 自动发现，三个 hook 全部安装）。用 `git commit --allow-empty` 真实触发：

- 红：`git commit --allow-empty -m "fix: 端到端测试无根因"` → exit=1，输出三要素引导，**未产生提交**（HEAD 仍为 `09a4ef936`）。
- 绿：`git commit --allow-empty -m "docs: 端到端验证 hook 放行"` → 放行，产生提交 `1949b7e94`，随后 `git reset --soft HEAD~1` 撤销该验证用空提交，工作区复归干净。

**未验证路径**：无。所有路径（成功 / 失败 / 边界 / 端到端）均已覆盖。

**红1 原样输出**：

```
[FAIL] commit-msg：fix 提交缺少根因
  为什么：只写现象的 fix 提交会被后续 Agent 当成项目范式复制，创可贴补丁蔓延；根因是判断「这次修复能否沿用」的唯一依据。
  怎么改：git commit -m "fix: 现象 | 根因: 触发条件 → 错误机制 → 正确做法"
  参考：docs/implemented/adr/engineering_ci_test/0233-blocking-must-guide.md
```

**红2 原样输出**：

```
[FAIL] commit-msg：fix 提交未关联测试文件
  为什么：每个修过的 bug 都应留下回归防线；无测试的 fix 会被后续 Agent 复制成「修 bug 不写测试」的范式，同类 bug 会复发。
  怎么改：
    方案 A（推荐）：补一个回归测试后一起提交，断言从需求或 fixture 取值（ADR 0194 D4）。
    方案 B（确无逻辑改动）：git commit -m "fix: 现象 | 根因: ... | 无测试: 具体原因"
    方案 C（纯文档修复）：把类型改为 docs:  docs: 修正文档措辞
  参考：docs/implemented/adr/engineering_ci_test/0194-test-only-key-points-policy.md
```
