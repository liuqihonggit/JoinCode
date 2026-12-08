# TASK172 — 零件化收尾任务清单（顺序执行 / 逐个打勾）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 起点：main 含 #842（台账 43 PASS / 0 SKIP）、#843（第三批分类）、#844（覆盖率门禁）、#845（partId 统一，ADR 0179）
> 规则：不再向外部工作树分派任务；按顺序执行，每个任务独立分支/PR；编译或 CI 期间可继续下一项（不同分支互不阻塞）。
> 关联：[TASK164](TASK164-零件化总纲-零件目录与YAML单一装配.md) · [TASK167](TASK167-P2-DI服务零件清单YAML化.md) · [TASK171](TASK171-剩余零件化任务分工.md) · [ADR 0179](../../implemented/adr/component_strategy/0179-service-partid-single-source.md)

## 进度总览

| # | 任务 | 分支 | PR | 状态 |
|---|---|---|---|---|
| 1 | 清理 w1~w4 以外分支 | — | — | ✅ 2026-12-04 |
| 2 | 服务 partId 单一真相（ADR 0179） | `w1` | #845 | ✅ 2026-12-04 |
| 2.5 | 合并后对齐：#843 bridge/mcp 的 `/Impl` 改写 + 基线抬到 98 | — | #846 | ✅ |
| 3 | 服务分类覆盖率门禁 `Verify-ServiceClassification.py` + CI | — | #844 | ✅（基线 41 → 98 随 2.5） |
| 4 | P2d 服务分类第四批（guard_security/code_index/vision） | — | #847 | ✅ 2026-12-04 |
| 5 | P2d 服务分类第五批（llm/lsp/web） | — | #849 | ✅ 2026-12-04（152/830） |
| 6 | P2d 服务分类第六批（permission/hooks/hands） | w1 直接提交 | — | ✅ 2026-12-04（212/830） |
| 7 | 启动期未知 `service/*` partId 候选提示 | — | #848 | ✅ 2026-12-04 |
| 8 | A-6 P4 残留评审：background `required` 失败回传 / dump `capabilities[]` | w1 直接提交 | — | ✅ 2026-12-04（required 强制前台；dump 字段不做） |
| 9 | 收尾：台账回填、全量验收、主干同步 | `w1` | — | 🔄 台账与验收已完成，主干合并待用户执行 |
| 10 | 额外：`-p` 启动耗时治理（CodeIndex 非交互跳过预热） | w1 直接提交 | — | ✅ 2026-12-04（5.0s → 2.1s） |
| 11 | P2d 余量扫尾至 100% | w1 直接提交 | — | ✅ 2026-12-04（569/569 ID，830/830 实现） |

## 各任务判据

### 2.5 合并后对齐（本 PR）

- [x] `bridge.yaml` 49 → 27 条、`mcp.yaml` 52 → 26 条（多实现共享接口开关；hosted 用实现名）
- [x] 跨文件重复 `service/IWorkflowPlugin` 只保留 `telemetry.yaml` 一处，mcp 头注释说明
- [x] `--dump-nodes`：`serviceCount=830`、`distinctIds=569`、YAML 98 条全部精确命中
- [x] `Verify-PartCatalog.py` 绿；`Verify-ServiceClassification.py --write` → 基线 98
- [x] 全量 `Run-Acceptance.ps1`：PASS=43 FAIL=0 SKIP=0（`.xxx/logs/acceptance/20261204-021703/summary.md`）
- [x] ⚠️ 已知偶发：`Record-RunGif.ps1` window 后端帧数取决于进程存活时间，首跑 5 帧 FAIL、复跑 PASS；
      后续把采样间隔 200ms 降到 50ms（或在 window 帧不足时补 text 帧），单独立项，不影响本 PR 判据

### 3. 服务分类覆盖率门禁（已完成，#844）

- [x] `non_deliverables_tools/scripts/Verify-ServiceClassification.py`（口径：YAML ∩ dump，只增不减）
- [x] 基线文件 + `--write`
- [x] 接入 `ci-unit-tests.yml` 的 `module-order` job
- [x] 负向实验：删一条 → `[FAIL]`；恢复 → `[OK]`

### 4~6. P2d 服务分类（每批独立 PR）

- [x] 第五批（llm 9 / lsp 9 / web 11）：`loaded=152 files=14`，#849
- [x] 第六批（permission 10 / hooks 35 / hands 15）：`loaded=212 files=17`，w1 直接提交
- [x] 每批 2~3 个域，只新增 `resources/composition/services/<domain>.yaml`
- [x] id 直接取 `--dump-nodes --json`，无 `/Impl` 形态；跨文件重复 = 0
- [x] 只写 `id`，不写 `enabled` / `lifetime`
- [x] 真机：`[COMPOSE] services loaded=212 files=17 disabled=0`；`serviceCount` 仍 830；`jcc -p hi` exit=10
- [x] `Verify-PartCatalog.py` 绿；`Verify-ServiceClassification.py --write` → 基线 212；全量 PASS=43 FAIL=0 SKIP=0

### 7. 启动期未知 partId 候选（已完成，#848）

- [x] 方案：**目录成员校验**（比 a/b 更简单且无跨宿主误报）—— `ServicePartsLoader.ValidateAgainstCatalog`
      用 `PartCatalogContribution.Parts`（与 dump 同一份编译期目录、同一 ADR 0179 口径）在加载后、建容器前校验
- [x] 负向 1：`service/ISandboxProvidr` → exit=1，消息含「最相似候选: service/ISandboxProvider」
- [x] 负向 2：旧两层形态 `service/ISandboxProvider/BubblewrapSandboxProvider` → exit=1，候选 3 个
- [x] 正向：123 条配置启动零告警，`[COMPOSE] services loaded=123 files=11 disabled=0`
- [x] 候选算法：Levenshtein（接口段与实现段取最小距离，阈值 `max(2, len/3)`，最多 3 个）
- [x] 不新增第二套 ID 规则（ADR 0179 不变）

### 8. A-6 P4 残留（已评审并落地）

- [x] 评审结论：`required=true` 声明在 `background` 链上失败会被 Bootstrap 兜底吞掉 → 退化成「静默缺失」，与声明语义相反
- [x] 修复：`PlanPluginLoads` 把 `required` 一律强制前台（`[CAPS-PLUGIN] xxx=required-forced-foreground`），失败即启动失败；
      日志 `mode=` 改为实际入队（`foreground`/`background`），不再照抄 YAML
- [x] `--dump-nodes --json` 增 `capabilities[]`：**不做** —— `Verify-Capabilities.py` 已把 capabilities.yaml ↔ CapabilityNodes ↔ profile ↔ plugins ↔ catalog 五向闭合，无消费方时新增字段属过度设计
- [x] 真机：4 个 required 插件全部前台加载，`jcc -p hi` exit=10，预热后 2.35–2.44s（比后台版 +~300ms，换取 fail-closed 语义）
- [x] 门禁 `Verify-Capabilities.py` 绿；全量验收 FAIL=0

### 9. 收尾

- [ ] TASK164 §9 / TASK167 §7.4 / TASK171 数字回填（158 类型 / 98 条配置 / 830）
- [ ] 全量 `Run-Acceptance.ps1`：FAIL=0
- [ ] `git fetch origin main` → `w1` 重置并强推，与其他工作树同点
