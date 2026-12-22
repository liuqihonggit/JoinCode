# 0026. PR 两段式流水线验证

> 根因：单段 CI 验证存在盲区：PR 上的 CI 通过后合并到 main，但 main 上的构建环境可能与 PR 分支不同（如 squash 合并后哈希变化、main 上有其他合并），导致合并后的 main 实际编译失败。
> 触发条件：涉及「PR 两段式流水线验证」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口；目录地图与场景索引见该文件）

- 状态：accepted
- 日期：2026-08-29
- 决策者：项目架构组

## 背景

单段 CI 验证存在盲区：PR 上的 CI 通过后合并到 main，但 main 上的构建环境可能与 PR 分支不同（如 squash 合并后哈希变化、main 上有其他合并），导致合并后的 main 实际编译失败。

## 决策

**PR 两段式流水线验证**：

1. **第一段（PR → main）**：PR 触发 CI（编译 + 单元测试 + 集成测试 + E2E + AOT），CI 通过后 auto-merge（squash 方式）合并到 main
2. **第二段（main → main CI）**：main 合并后自动触发自身 CI 实现二次验证

**实现落点（2026-12-19 补记；同日按使用反馈调整触发方式）**：
- 第二段由 `.github/workflows/ci-daily-main-verify.yml` 兑现：`on: schedule`（每日 UTC 04:00）
  + `workflow_dispatch`，编排复用 ci.yml 已有的 5 个 `workflow_call` 子工作流
  （build / architecture / unit-tests / integration / e2e），排除依赖 PR context 的 detect / task-doc-gate。
- **触发方式决策变更**：初版用 `on: push: [main]`（每次合并跑一轮），真机两次全绿后按项目负责人反馈
  改为每日一次 —— 项目 PR 频率高（一天可数十次），逐次全量的机时成本远超收益；每日一次仍覆盖当天
  所有合并产生的新 SHA，同样能捕获"squash 后 main 编译不过"的盲区。
- **影子语义**：沿用 ci.yml 的 job id，check name 与 required contexts 天然重合，但**不改分支保护配置**；
  schedule run 不受 PR 保护规则拦截，失败只在 Actions 面板可见，稳定观察后再评估是否纳入合并门禁。
- **按需省时（2026-12-19 再补记）**：每日一轮仍可再省两层 —— 新增自有 `detect` 闸门，基线取
  「上一次成功 run 的 head_sha」（失败轮不作为基线，避免同 SHA 漏验；API 历史缺失时降级 24h 前 commit，
  再不行全量兜底）。基线到当前 SHA 无提交 → 5 个 job 整轮跳过；只有文档改动 → 沿用 FIX012 的 `docs_only`
  跳过内部重步骤。补充 `workflow_dispatch.inputs.force` 作为人工强制全量逃生口。
- 详见 TASK301（`docs/implemented/task/TASK301-CI第二段缺口评估-main合并后二次验证.md`）
  与 TASK313（`docs/implemented/task/TASK313-日跑CI按需省时-无变化整轮跳过与文档快速通道.md`）。

**PR 创建规则**：
- 任务分支 → main：`gh pr create --base main --head wN`
- 创建后启用 auto-merge：`gh pr merge <number> --auto --squash`
- 禁止手动合并 PR（除非 auto-merge 不可用）

**PR 创建前必须先合并最新 main**：
1. `git fetch origin main`
2. `git merge origin/main`（用 merge 保留完整历史供 CI 验证）
3. 解决冲突后编译验证
4. 编译通过后再创建 PR

## 替代方案

1. **单段 CI（仅 PR 验证）**：放弃。squash 合并后 main 哈希与 PR 不同，单段验证无法覆盖 main 实际状态。
2. **手动合并 PR**：放弃。人为因素多，容易跳过 CI 检查。
3. **rebase 合并 PR**：放弃。rebase 会重写哈希，与 squash 语义不同，且多 commit rebase 冲突复杂。

## 后果

- 正面：main 上代码始终经过二次验证，可靠性高；自动化程度高
- 负面：CI 运行两次，耗时增加；auto-merge BLOCKED 需排查 check 名称匹配
- 中性：dirty PR（分支与 main 有冲突）不触发 CI，必须先解决冲突
