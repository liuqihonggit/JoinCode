# FIX013. gh api 关闭 auto-merge 命中 REST 404 无自动降级

> 📍 导航: [docs/README.md](../../README.md)（唯一入口）

- 状态：fixed（代码修复 + 定向测试 + 真机验证，见 §4）
- 日期：2026-12-19
- 关联：`GitHubToolHandlers.Api.cs`、`GitHubToolHandlers.PrLifecycle.cs`、ADR 0073 / 0036
- 发现途径：真实会话中关闭 PR auto-merge，`jcc gh api -X DELETE .../auto-merge` 返回 404，AI 按工具回退规则改用系统 gh（也是 jcc 包装）仍 404，最终人肉切 GraphQL 才成功

## 1. 问题

关闭 PR 的 auto-merge 时，直觉命令是 `jcc gh api -X DELETE repos/{owner}/{repo}/pulls/{n}/auto-merge`，但返回 404，auto-merge 仍在。会话里被迫手动三步走：REST DELETE 404 → 系统 gh 包装同样 404 → 手写 GraphQL `disablePullRequestAutoMerge` mutation。用户诉求：**纵深防御，一个做不好自动轮下一个，不要人肉切换**。

雪上加霜：`BuildApiErrorHint` 对该 404 的诱导提示写的是"改用 gh_pr_merge --auto_merge **启用**"——用户想的是**禁用**，提示方向完全反了，把 AI 引向死循环。

## 2. 根因

GitHub REST API **没有禁用 auto-merge 的端点**：

- 启用：`PUT /repos/{o}/{r}/pulls/{n}/auto-merge`（存在）
- 禁用：**仅 GraphQL `disablePullRequestAutoMerge` mutation**，REST 侧无对应 DELETE 端点

代码事实链：

```
GhApiAsync → 忠实转发 DELETE repos/.../pulls/{n}/auto-merge
  → 404（GitHub 无此端点）
  → BuildApiErrorHint → 提示"改用 --auto_merge 启用"（方向反）
  → 无降级链，直接 Fail
```

而正确路径其实早已实现在 `GhPrMergeCoreAsync` 的 `disableAuto == true` 分支（GraphQL mutation），只是通用 `gh api` 入口没有接到它。

## 3. 修复

- **自动降级链**：`GhApiAsync` 在 `DELETE` + 路径含 `auto-merge` + `StatusCode == 404` 这一确定语义下，调用 `TryDisableAutoMergeFallbackAsync`：
  1. 解析路径取 owner/repo/number；
  2. `GetPrNodeIdAsync` 拿 PR node_id；
  3. POST `graphql` 发 `disablePullRequestAutoMerge` mutation；
  4. 成功返回 `Ok`，GraphQL 错误/失败返回带原因的 `Fail`。
- **不扩大影响面**：仅对 DELETE+auto-merge+404 降级；PUT（启用）、非 auto-merge 端点、非 404 全部保持原行为——避免改变 `gh api` 通用代理语义（ADR 0036 纵深防御按层，不全局改）。
- **修正误导提示**：404 文案改为同时给出启用（`--auto_merge`）与禁用（`--disable_auto`）两个正确出口，并说明 REST 无 DELETE 端点、工具已自动降级。
- 新增测试：降级成功（3 次调用 DELETE→GET→graphql）、GraphQL 错误透传、PUT 不触发降级。

## 4. 验收（真实输出）

```text
$ dotnet test modules/tools/gh_tests/Gh.Tests.csproj --filter "FullyQualifiedName~Api_DeleteAutoMerge|FullyQualifiedName~Api_PutAutoMerge|FullyQualifiedName~Api_AutoMergeEndpoint"
已通过! - 失败: 0，通过: 4，已跳过: 0，总计: 4

$ dotnet test modules/tools/gh_tests/Gh.Tests.csproj
已通过! - 失败: 0，通过: 857，已跳过: 0，总计: 857

$ dotnet build modules/tools/gh/gh.csproj --nologo -v q
已成功生成。 0 个警告 0 个错误

$ pwsh Deploy-JccDev.ps1 -Configuration Debug
指针已切换: dev -> dev-c6-8df5dcc907b219b；验证通过

$ jcc gh api repos/liuqihonggit/JoinCode/pulls/999999/auto-merge --method DELETE
{"type":"execution_failed","message":"自动降级 GraphQL 失败（获取 PR node_id）: Not Found",...}
↑ 返回的是"自动降级 GraphQL 失败"而非旧 404 的"Allow auto-merge"提示，证明降级链被触发
```

### 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|------|----------|--------|--------|--------|
| DELETE auto-merge 404 自动降级 GraphQL | `TryDisableAutoMergeFallbackAsync` | `GhApiAsync` | 是 | 是：单测 `Api_DeleteAutoMerge_404_AutoFallbackToGraphQL` 3 次调用链全绿 |
| 降级失败明确报错不静默成功 | 同上 | 同上 | 是 | 是：单测 `Api_DeleteAutoMerge_404_GraphQLError_FailsWithReason` |
| PUT/非 auto-merge 端点不受影响 | 降级条件限定 | 同上 | 是 | 是：单测 `Api_PutAutoMerge_404_NoFallback` CallLog 仅 1 条 |
| 错误提示方向正确（启用/禁用双出口） | `BuildApiErrorHint` | 同上 | 是 | 是：单测 `Api_AutoMergeEndpoint_404_ContainsAllowAutoMergeHint` 通过 |
| 新版本端到端降级链生效 | 部署 + 真机 | jcc dev 入口 | 是 | 是：真机 DELETE 返回"自动降级 GraphQL 失败"文案 |

**未验证路径**：真实开放 PR 上"降级成功禁用"未做（会改变 PR 状态且当前仓库无开放 PR）；成功路径由 FakeClient 单测覆盖（DELETE→GET node_id→graphql mutation 全链）。
