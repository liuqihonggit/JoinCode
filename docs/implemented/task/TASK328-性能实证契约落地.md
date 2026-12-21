# TASK328. 性能实证契约落地

> 🔗 ADR：[0234](../implemented/adr/engineering_ci_test/0234-empirical-performance-contract.md)
> 📅 2026-12-21

## 1. 目标

把土豆姐第①条「快 100 倍」的 `be empirical` 落到提交契约：`perf:`（及含性能声明的 `refactor:`）提交必须带基线/实测/证据，回退超 20% 必须解释。

## 2. 现状盘点

| 项 | 现状 | 判定 |
|----|------|------|
| `Measure-TestStartup.py` | 已有 p95/baseline/delta/JSON，回退只警告 | 测量能力现成，缺契约接线 |
| `commit-msg` hook | 只检查 `fix:` 根因与测试关联 | 扩展点明确 |
| 历史 perf 提交 | 无基线字段 | 采用「触达即补」，不扫历史 |

## 3. 改动清单

1. `commit-msg` 增加 perf 检查（与 fix 检查并列，互不干扰）；
2. 本任务文档记录红绿验收；
3. 不改 `Measure-TestStartup.py`（职责分离：测量归 CI/hook 外，契约归 hook）。

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| ADR 0234 实证契约 | commit-msg hook | ✅ | ✅ 见 §5 六用例 + 端到端 |
| commit-msg perf 检查 | 每次 `perf:` / 含性能词 `refactor:` 提交 | ✅ | ✅ 正例放行、反例拦截 |
| 回退 >20% 解释 | 性能退化提交 | ✅ | ✅ 反例拦截、带解释放行 |
| 无基准豁免 | 首次引入/纯删除 | ✅ | ✅ 豁免放行 |

## 5. 验收记录

### 5.1 用例设计

| 用例 | 消息 | 预期 |
|------|------|------|
| 红1 | `perf: 优化启动（无字段）` | exit=1 |
| 绿1 | `perf: 优化启动 \| 基线: 2100ms \| 实测: 850ms \| 证据: .xxx/logs/x.json` | exit=0 |
| 绿2 | `perf: 首次引入 \| 无基准: 无旧实现` | exit=0 |
| 红2 | `perf: 回退改写 \| 基线: 100ms \| 实测: 200ms \| 证据: x`（超 20% 无解释） | exit=1 |
| 绿3 | 同上 + `\| 回退: 换来正确性` | exit=0 |
| 绿4 | `docs: 性能文档` / `fix: ...`（不进门禁） | exit=0 |
| 红3 | `refactor: 性能优化`（无字段，伪装绕过） | exit=1 |

### 5.2 真机输出

脚本级七用例（红 4 / 绿 3）与 fix 回归 2 例全部判定正确，原始输出见 `.xxx/logs/task328-perf-acceptance.log`。摘录：

```
--- red1 ---                              --- green1 ---
exit=1                                    exit=0
[FAIL] commit-msg：perf 提交缺少 | 基线: ...
  为什么：无基线的性能声明会被后续 Agent 当成「无需证据」的范式复制...
  怎么改：git commit -m "perf: 优化点 | 基线: 2100ms | 实测: 850ms | 证据: ..."
  豁免：| 无基准: <首次引入/纯删除/环境不可复现的具体原因>

--- red2 --- (回退超 20% 无解释)           --- green3 --- (补 | 回退: 后)
exit=1                                    exit=0
[FAIL] commit-msg：perf 提交性能回退超 20% 但未解释

--- red3 --- (refactor: 性能优化)          --- red4 --- (基线非数值)
exit=1                                    exit=1
--- 回归：fix 无根因仍拦截 ---              --- 回归：docs 放行 ---
exit=1                                    exit=0
```

### 5.3 端到端真机验收与踩坑

**第一次端到端失败（真实暴露的问题）**：

```
git commit --allow-empty -m "perf: 端到端测试无基线"
exit=0  ← 未拦截，产生了空提交 d591ba4ce
```

定位：安装版 `D:/project/JoinCode/.git/hooks/commit-msg` 时间戳 19:59，源文件 20:08，`grep -c 'perf 实证门禁'` 安装版为 0——**改了源码但没重装 hook**。按 ADR 0003 用 `git reset --soft HEAD~1` 撤销空提交（不动工作区），重跑 `Install-GitHooks.ps1` 覆盖安装。

**重装后重验**：

```
安装版含 perf 检查: 1
git commit --allow-empty -m "perf: 端到端测试无基线"
exit=1
[FAIL] commit-msg：perf 提交缺少 | 基线: ...
HEAD 仍为 9e9661780（未产生提交）
git commit --allow-empty -m "docs: 端到端验证 hook 放行" → exit=0
验证用空提交同样 soft reset 撤销，HEAD 仍为 9e9661780
```

**沉淀的引导**：hook 头部注释新增「改完必须重跑安装脚本」警示；ADR 0234 §4 记录该操作风险。这正是 ADR 0233「有禁止就要有引导」在**工具链自身**上的应用——连「改 hook」这个动作都有引导。
