# 0244. 感知独立进程实时服务与 AI 任务投递

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：查询进程内的感知工厂只能在 ReAct 轮次之间被动收集，进程退出即丢失观察；AI 想在任务结束后继续等待文件/进程/Git 变化时无处寄存，也没有独立于查询生命周期的实时采集进程。
> 触发条件：实现或修改感知采集、AI 感知任务投递、感知源开关/分层、感知独立进程生命周期时适用；普通查询内快路径仍按 ADR 0217 与 DSG078 执行。
> 有效期：2027-12-22（到期按 0241 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](0241-jcca-project-style-regulation.md) · [ADR 0217](0217-react-loop-perception-state.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md)

- 状态：accepted（2026-12-22）
- 日期：2026-12-22
- 决策者：项目负责人

## 1. 决策

### D1 三层感知职责

| 层 | 位置 | 职责 | 失败策略 |
|----|------|------|----------|
| 即时应答快路径 | 查询进程内本地 provider | 环境/项目/Git/意图/后台摘要在每轮并行采集，源超时只标 Unknown | 不影响主任务 |
| 独立常驻进程 | `jccperception.exe`（由 `jcc` 按 `PerceptionDaemon` 开关拉起） | 接收 AI 存入的持续观察任务（watch），按间隔实时评估文件/进程/Git 条件，保存并广播达标事件 | 不可达时 daemon provider 显式降级为 `Unavailable`，不阻塞快路径 |
| 查询级投影 | 感知工厂 `daemon` provider/source | 每轮 HTTP 读取 daemon 快照，把 watch 句柄、达标事件与条件评估映射回 `PerceptionHandle/Event/Evaluation` | 单源超时/异常只降级本 provider |

- 入口唯一：AI 通过 `jcc perception watch add|list|remove`（HTTP API 同源）向独立进程投递/查看/清理任务；查询侧只经 `PerceptionRuntimeFactory` 读取，不直接扫描 daemon 状态文件。
- 分层：本地快路径不得等待 daemon 启动或网络；daemon 启动由 provider 构建期一次性尝试（带超时），失败仅诊断并继续。
- 开关：`Perception`（总开关）→ `PerceptionDaemon`（子开关，`JCC_PERCEPTION_DAEMON`，默认开启，`fail_safe=true`）；关闭时工厂不装配 daemon provider，不拉起进程，不注入句柄/事件。
- 隔离：daemon 端口由参数 `PerceptionDaemon.Port` 与当前 `JccDirectory` 稳定哈希推导，健康响应携带 `appDataHash`，避免不同 appdata/测试环境串台；测试可显式设置 `JCC_PERCEPTION_DAEMON_URL` 与 `--port`。

### D2 watch 生命周期与清理

- 状态机：`Armed → Triggered`；任意非终态在 TTL 到期时 `Expired` 清理；用户/AI `remove` 立即终态清理；daemon 退出/重启把持久化任务重新装载，不丢失未到期观察。
- 条件类型限定为无副作用只读探测：`file_exists`、`file_changed`、`file_contains`、`process_alive`、`git_head`、`git_dirty`；不接受任意 shell 命令，避免把感知进程变成执行面。
- 每次评估写条件台账：`daemon.watches_active` 规则对每个 watch 给出 `NotMet/Met`、原因码与是否具备推荐资格；达标事件 `MustDeliver`，AI 必须在收尾前感知并决定查看/清理。
- 清理：TTL 过期任务从注册表与持久化状态移除；`remove` 后快照不再返回句柄/事件；daemon 空闲且无活动 watch 时自动退出，避免无主进程常驻。

### D3 可验证性

- 真机二值：同一输入在 `JCC_PERCEPTION_DAEMON=0` 与 `=1` 各运行一次，核对 provider 日志、`<perception>` 注入与台账，并记录 daemon `pid` 与 `jcc` 进程不同。
- 静态门禁：`Verify-PerceptionCatalog.py` 校验 provider/rule/强类型常量映射；`Verify-FeatureFlagCatalog.py` 校验父子开关层级；属性测试守端口推导确定性与 watch 合法性。

## 2. 替代方案

| 方案 | 放弃原因 |
|------|----------|
| 全部塞进查询进程内 | 查询结束即消失，无法在任务间隙持续观察；长等待拖慢主循环 |
| 宿主 Hub 承载感知 | Hub 与 LLM 代理网关耦合，显式端点模式/隔离测试不启动 Hub，无法独立验收开关与降级 |
| daemon 接受任意 shell 轮询 | 放大权限面，把感知变成隐蔽执行通道；只读探测已覆盖文件/进程/Git 主要等待场景 |
| 固定端口 + 全局状态 | 多 appdata/测试环境串台；改为目录哈希端口 + appDataHash 校验 |