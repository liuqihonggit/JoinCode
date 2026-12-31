namespace McpToolDispatch;

/// <summary>GitHub PR 工具 — pr 生命周期。</summary>
public partial class GitHubToolHandlers {
    /// <summary>
    /// 合并 PR — 支持 squash/merge/rebase 方式、auto-merge、自定义提交标题/正文、禁用 auto-merge、可选删除分支
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrMerge, "合并 PR(支持 squash/merge/rebase + auto-merge + 自定义提交信息)", "github")]
    public async Task<ToolResult> GhPrMergeAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("合并方式(squash/merge/rebase,默认 squash)", Required = false)] string? merge_method = null,
        [McpToolParameter("是否启用 auto-merge(CI 通过后自动合并)", Required = false)] bool? auto_merge = null,
        [McpToolParameter("禁用 auto-merge(可选)", Required = false)] bool? disable_auto = null,
        [McpToolParameter("合并提交标题(可选)", Required = false)] string? subject = null,
        [McpToolParameter("合并提交正文(可选)", Required = false)] string? body = null,
        [McpToolParameter("管理员强制合并(可选,绕过 required checks)", Required = false)] bool? admin = null,
        [McpToolParameter("合并后是否删除分支", Required = false)] bool? delete_branch = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, (client, owner, repoName)
            => GhPrMergeCoreAsync(client, owner, repoName, pr_number, merge_method, auto_merge, disable_auto, subject, body, delete_branch, cancellationToken)).ConfigureAwait(false);

    /// <summary>
    /// GhPrMerge 核心逻辑 — 支持 squash/merge/rebase + auto-merge/disable-auto + 自定义提交信息 + 可选删除分支
    /// </summary>

    private async Task<ToolResult> GhPrMergeCoreAsync(IGitHubApiClient client, string owner, string repoName, string prNumber, string? mergeMethod, bool? autoMerge, bool? disableAuto, string? subject, string? body, bool? deleteBranch, CancellationToken ct) {
        var number = ParseNumberFromRef(prNumber);
        var method = string.IsNullOrWhiteSpace(mergeMethod) ? "squash" : mergeMethod;
        if (disableAuto == true) {
            var (nodeId, nodeErr) = await GetPrNodeIdAsync(client, owner, repoName, number, ct).ConfigureAwait(false);
            if (nodeErr is not null) return Fail(nodeErr);
            var graphqlBody = $$"""{"query":"mutation { disablePullRequestAutoMerge(input: {pullRequestId: \"{{nodeId}}\"}) { pullRequest { number } } }"}""";
            var graphqlResult = await client.SendAsync(HttpMethod.Post, "graphql", graphqlBody, ct: ct).ConfigureAwait(false);
            { if (CheckGraphQLError(graphqlResult.Body) is { } gqlError) return gqlError; }
            if (!graphqlResult.Success) return Fail(graphqlResult.Error);
            return Ok($"已为 PR {number} 禁用 auto-merge");
        }
        if (autoMerge == true) {
            var (nodeId, nodeErr) = await GetPrNodeIdAsync(client, owner, repoName, number, ct).ConfigureAwait(false);
            if (nodeErr is not null) return Fail(nodeErr);
            var (success, usedMethod, err) = await EnableAutoMergeAsync(client, nodeId, method, ct).ConfigureAwait(false);
            return success ? Ok($"已为 PR {number} 启用 auto-merge（{usedMethod}）") : Fail(err);
        }
        var mergeRequest = new PrMergeRequest { MergeMethod = method, CommitTitle = subject, CommitMessage = body };
        var mergeBody = JsonSerializer.Serialize(mergeRequest, GitHubApiJsonContext.Safe.PrMergeRequest);
        var result = await client.SendAsync(HttpMethod.Put, $"repos/{owner}/{repoName}/pulls/{number}/merge", mergeBody, ct: ct).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        if (deleteBranch == true) {
            await TryDeleteBranchAsync(client, owner, repoName, number, ct).ConfigureAwait(false);
        }
        return OkBrief(result.Body, "PR 合并成功");
    }

    /// <summary>
    /// 获取 PR 的 node_id — 用于 GraphQL mutation（auto-merge enable/disable）
    /// </summary>
    private async Task<(NodeId NodeId, string? Error)> GetPrNodeIdAsync(IGitHubApiClient client, string owner, string repoName, string number, CancellationToken ct) {
        var prResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/pulls/{number}", ct: ct).ConfigureAwait(false);
        if (!prResult.Success) return (NodeId.Empty, prResult.Error);
        try {
            var prDetail = JsonSerializer.Deserialize(prResult.Body, GitHubApiJsonContext.Safe.PrDetailResponse);
            var nodeId = prDetail?.NodeId;
            if (nodeId is not { } parsedNodeId || parsedNodeId.IsEmpty) return (NodeId.Empty, "无法从 PR 响应中解析 node_id");
            return (parsedNodeId, null);
        } catch (Exception ex) { return (NodeId.Empty, $"解析 PR node_id 失败: {ex.Message}"); }
    }

    /// <summary>
    /// 尝试删除 PR 分支 — 合并成功后清理远程分支(非致命,失败仅记日志)
    /// </summary>
    private async Task TryDeleteBranchAsync(IGitHubApiClient client, string owner, string repo, string number, CancellationToken ct) {
        var prResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/pulls/{number}", ct: ct).ConfigureAwait(false);
        if (!prResult.Success) return;
        try {
            var prDetail = JsonSerializer.Deserialize(prResult.Body, GitHubApiJsonContext.Safe.PrDetailResponse);
            var branchName = prDetail?.Head?.Ref;
            if (!string.IsNullOrEmpty(branchName)) await client.SendAsync(HttpMethod.Delete, $"repos/{owner}/{repo}/git/refs/heads/{branchName}", ct: ct).ConfigureAwait(false);
        } catch (Exception ex) { _logger?.LogDebug(ex, "删除 PR 分支失败(非致命)"); }
    }

    /// <summary>
    /// 检出 PR 分支到本地 — 走 git fetch + checkout，支持自定义分支名/强制/detached HEAD
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrCheckout, "检出 PR 分支到本地(支持自定义分支名/强制/detached HEAD)", "github")]
    public async Task<ToolResult> GhPrCheckoutAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("本地分支名(可选,默认 pr-{number})", Required = false)] string? branch = null,
        [McpToolParameter("强制重置已有分支(可选)", Required = false)] bool? force = null,
        [McpToolParameter("detached HEAD 检出(可选)", Required = false)] bool? detach = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_git is null) return Fail("git 命令执行器未配置（IGitCommandRunner 未注入）");
        var number = ParseNumberFromRef(pr_number);

        if (detach == true) {
            var fetchResult = await _git.ExecuteAsync($"fetch origin pull/{number}/head", DirectoryPath.From(common?.WorkingDir), cancellationToken).ConfigureAwait(false);
            if (!fetchResult.Success) return Fail(fetchResult.Error);
            var checkoutResult = await _git.ExecuteAsync("checkout --detach FETCH_HEAD", DirectoryPath.From(common?.WorkingDir), cancellationToken).ConfigureAwait(false);
            return checkoutResult.Success ? Ok(checkoutResult.Output, $"已检出 PR {number}(detached HEAD)") : Fail(checkoutResult.Error);
        }

        var branchName = string.IsNullOrWhiteSpace(branch) ? $"pr-{number}" : branch;
        var forceArg = force == true ? " --force" : "";
        var fetchResult2 = await _git.ExecuteAsync($"fetch origin pull/{number}/head:{branchName}{forceArg}", DirectoryPath.From(common?.WorkingDir), cancellationToken).ConfigureAwait(false);
        if (!fetchResult2.Success) return Fail(fetchResult2.Error);

        var checkoutResult2 = await _git.ExecuteAsync($"checkout {branchName}", DirectoryPath.From(common?.WorkingDir), cancellationToken).ConfigureAwait(false);
        return checkoutResult2.Success ? Ok(checkoutResult2.Output, $"已检出 PR {number}") : Fail(checkoutResult2.Error);
    }

    /// <summary>
    /// 关闭 PR — 可选附评论和删除分支，调 REST API PATCH state=closed
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrClose, "关闭 PR(可附评论,可选删除分支)", "github")]
    public async Task<ToolResult> GhPrCloseAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("关闭评论(可选)", Required = false)] string? comment = null,
        [McpToolParameter("关闭后是否删除分支", Required = false)] bool? delete_branch = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var number = ParseNumberFromRef(pr_number);
            var commentWarning = await TryPostCommentAsync(client, owner, repoName, number, comment, cancellationToken).ConfigureAwait(false);
            var body = JsonSerializer.Serialize(new PrEditRequest { State = "closed" }, GitHubApiJsonContext.Safe.PrEditRequest);
            var result = await client.SendAsync(HttpMethod.Patch, $"repos/{owner}/{repoName}/pulls/{number}", body, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            if (delete_branch == true) {
                await TryDeleteBranchAsync(client, owner, repoName, number, cancellationToken).ConfigureAwait(false);
            }
            return OkBrief(result.Body, $"已关闭 PR {number}{commentWarning}");
        }).ConfigureAwait(false);

    /// <summary>
    /// 重新打开 PR — 可选附评论，调 REST API PATCH state=open
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrReopen, "重新打开 PR(可附评论)", "github")]
    public async Task<ToolResult> GhPrReopenAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("重开评论(可选)", Required = false)] string? comment = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var number = ParseNumberFromRef(pr_number);
            var commentWarning = await TryPostCommentAsync(client, owner, repoName, number, comment, cancellationToken).ConfigureAwait(false);
            var body = JsonSerializer.Serialize(new PrEditRequest { State = "open" }, GitHubApiJsonContext.Safe.PrEditRequest);
            var result = await client.SendAsync(HttpMethod.Patch, $"repos/{owner}/{repoName}/pulls/{number}", body, ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已重开 PR {number}{commentWarning}") : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 创建 PR — 支持 title/head/base/body/draft/assignee/label/reviewer/milestone/body_file/fill/fill_first/fill_verbose/dry_run/no_maintainer_edit + auto-merge 一步到位
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrCreate, "创建 PR(支持 assignee/label/reviewer/milestone/body_file/fill/fill_first/dry_run/no_maintainer_edit + auto-merge)", "github")]
    public async Task<ToolResult> GhPrCreateAsync(
        [McpToolParameter("PR 标题", Required = true)] string title,
        [McpToolParameter("源分支(head,可选,缺省时自动推断当前 git 分支)", Required = false)] string? head = null,
        [McpToolParameter("目标分支(base,默认 main)", Required = false)] string? @base = null,
        [McpToolParameter("PR 正文(可选,支持 markdown)", Required = false)] string? body = null,
        [McpToolParameter("从文件读 body(可选,替代 body)", Required = false)] string? body_file = null,
        [McpToolParameter("是否 draft PR(可选,默认 false)", Required = false)] bool? draft = null,
        [McpToolParameter("指派人(可选,多个用逗号)", Required = false)] string? assignee = null,
        [McpToolParameter("标签(可选,多个用逗号)", Required = false)] string? label = null,
        [McpToolParameter("审阅人(可选,多个用逗号)", Required = false)] string? reviewer = null,
        [McpToolParameter("里程碑 ID(可选)", Required = false)] int? milestone = null,
        [McpToolParameter("添加到 Project 编号(可选,GraphQL addProjectV2ItemById)", Required = false)] int? project = null,
        [McpToolParameter("从 git commit 自动填充 title/body(可选,取 HEAD 最新 commit)", Required = false)] bool? fill = null,
        [McpToolParameter("从分支第一条 commit 自动填充 title/body(可选,取 base..head 最早 commit)", Required = false)] bool? fill_first = null,
        [McpToolParameter("fill 模式下显示 commit 详细信息(可选)", Required = false)] bool? fill_verbose = null,
        [McpToolParameter("是否启用 auto-merge(CI 通过后自动合并,可选)", Required = false)] bool? auto_merge = null,
        [McpToolParameter("auto-merge 合并方式(squash/merge/rebase,默认 squash,可选)", Required = false)] string? merge_method = null,
        [McpToolParameter("dry-run 模式(可选,不实际创建 PR,只返回预览信息)", Required = false)] bool? dry_run = null,
        [McpToolParameter("禁止维护者编辑 PR(可选,等价 maintainer_can_modify=false)", Required = false)] bool? no_maintainer_edit = null,
        [McpToolParameter("从上次失败的创建恢复(可选,暂未支持,需状态文件持久化)", Required = false)] bool? recover = null,
        [McpToolParameter("附加文件到 PR(可选,多个用逗号,暂未支持,需文件上传 API)", Required = false)] string? attach = null,
        [McpToolParameter("创建后自动等候 CI 完成(可选,等价 gh pr wait)", Required = false)] bool? wait = null,
        [McpToolParameter("wait 模式下 fail-fast(可选,job 失败立即拉日志返回)", Required = false)] bool? fail_fast = null,
        [McpToolParameter("wait 模式超时秒数(可选,默认 1800)", Required = false)] int? wait_timeout = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
    {
        var (resolvedHead, headError) = await ResolvePrHeadAsync(head, common, cancellationToken).ConfigureAwait(false);
        if (headError is not null) return headError;
        var actualHead = resolvedHead ?? throw new InvalidOperationException("--head 未指定且自动推断失败");
        return await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            if (recover == true) return Fail("--recover 暂未支持: 需要状态文件持久化草稿功能,请手动重新输入 title/body");
            if (!string.IsNullOrWhiteSpace(attach)) return Fail("--attach 暂未支持: 需要文件上传 API,请先创建 PR 再手动上传 asset");
            var (actualTitle, actualBody, fillInfo) = await ResolvePrTitleAndBodyAsync(
                title, body, body_file, @base, actualHead, fill, fill_first, fill_verbose, common, cancellationToken).ConfigureAwait(false);
            var maintainerCanModify = no_maintainer_edit == true ? false : (bool?)null;
            var jsonBody = BuildPrCreateJson(actualTitle ?? "", actualHead, @base, actualBody, draft, maintainerCanModify);
            var baseBranchForAudit = string.IsNullOrWhiteSpace(@base) ? "main" : @base;
            if (dry_run == true) {
                var preview = $"[dry-run] 预览 PR 创建请求:\n仓库: {owner}/{repoName}\n标题: {actualTitle}\nhead: {actualHead}\nbase: {baseBranchForAudit}\ndraft: {draft ?? false}\nmaintainer_can_modify: {(maintainerCanModify ?? true)}\nbody 长度: {actualBody?.Length ?? 0}{fillInfo}";
                return Ok(preview);
            }
            // 两条独立异步路线并行发起: PR 创建(POST /pulls) || 分支审计(GET /protection + 读 yml)
            var prTask = client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repoName}/pulls", jsonBody, ct: cancellationToken);
            var auditTask = TryAuditBranchProtectionAsync(client, owner, repoName, baseBranchForAudit, common?.WorkingDir, cancellationToken);
            // 数组等待两条路线都完成
            await Task.WhenAll(prTask, auditTask).ConfigureAwait(false);
            var result = await prTask.ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            var (prNumber, nodeId) = ExtractPrInfoFromResponse(result.Body);
            if (prNumber > 0) await AddPrPostCreateAttributesAsync(client, owner, repoName, prNumber, assignee, label, reviewer, milestone, cancellationToken).ConfigureAwait(false);
            string? projectWarning = null;
            if (project is not null && prNumber > 0 && nodeId is { } projectNodeId && !projectNodeId.IsEmpty) {
                var projectResult = await AddToProjectAsync(client, owner, projectNodeId, project.Value, cancellationToken).ConfigureAwait(false);
                if (!projectResult.Success) projectWarning = $"\n⚠ 添加到 Project #{project} 失败: {projectResult.Error}";
            }
            var auditWarning = await auditTask.ConfigureAwait(false);
            // PR URL 必须是首行: 终端输出可能被审计/警告段落淹没, AI 与人都需要第一眼拿到位置
            var prUrl = TryExtractJsonField(result.Body, "html_url") ?? TryExtractJsonField(result.Body, "url");
            var location = prUrl ?? $"PR #{prNumber}";
            if (auto_merge == true && prNumber > 0 && nodeId is { } autoNodeId && !autoNodeId.IsEmpty) {
                var autoMergeResult = await EnableAutoMergeAsync(client, autoNodeId, merge_method, cancellationToken).ConfigureAwait(false);
                var msg = autoMergeResult.Success
                    ? $"{location}\nPR {prNumber} 创建成功，已启用 auto-merge（{autoMergeResult.Method}）"
                    : $"{location}\nPR {prNumber} 创建成功（auto-merge 启用失败: {autoMergeResult.Error}）";
                if (wait == true && prNumber > 0) {
                    var waitResult = await GhPrWaitCoreAsync(client, owner, repoName, prNumber.ToString(), wait_timeout, null, fail_fast == true, common?.WorkingDir, cancellationToken, null).ConfigureAwait(false);
                    return Ok(msg + projectWarning + auditWarning + fillInfo + "\n\n" + waitResult.GetFirstText());
                }
                return Ok(msg + projectWarning + auditWarning + fillInfo);
            }
            var createMsg = $"{location}\nPR 创建成功{projectWarning}{auditWarning}{fillInfo}";
            if (wait == true && prNumber > 0) {
                var waitResult = await GhPrWaitCoreAsync(client, owner, repoName, prNumber.ToString(), wait_timeout, null, fail_fast == true, common?.WorkingDir, cancellationToken, null).ConfigureAwait(false);
                return Ok(createMsg + "\n\n" + waitResult.GetFirstText());
            }
            return Ok(createMsg);
        }).ConfigureAwait(false);
    }

    private async Task<(string? Head, ToolResult? Error)> ResolvePrHeadAsync(
        string? head, GitHubCommonOptions? common, CancellationToken cancellationToken) {
        if (!string.IsNullOrWhiteSpace(head)) return (head, null);
        if (_git is null)
            return (null, Fail("--head 未指定且 IGitCommandRunner 未注入，无法自动推断当前分支。请显式传入 --head <分支名>"));
        var branchResult = await _git.ExecuteAsync("rev-parse --abbrev-ref HEAD", DirectoryPath.From(common?.WorkingDir), cancellationToken).ConfigureAwait(false);
        if (!branchResult.Success || string.IsNullOrWhiteSpace(branchResult.Output))
            return (null, Fail($"--head 未指定且自动推断当前分支失败: {branchResult.Error.Trim()}\n提示: 请显式传入 --head <分支名>，或确保当前目录是 git 仓库"));
        return (branchResult.Output.Trim(), null);
    }

    private async Task<(string? Title, string? Body, string FillInfo)> ResolvePrTitleAndBodyAsync(
        string? title, string? body, string? bodyFile, string? @base, string autoHead,
        bool? fill, bool? fillFirst, bool? fillVerbose, GitHubCommonOptions? common, CancellationToken cancellationToken) {
        var actualBody = body;
        if (!string.IsNullOrWhiteSpace(bodyFile)) actualBody = await _fs.ReadAllTextAsync(bodyFile, cancellationToken).ConfigureAwait(false);
        var actualTitle = title;
        var fillInfo = "";
        if (fill == true && _git is not null) {
            var (fillTitle, fillBody) = await GetGitFillAsync(_git, common?.WorkingDir, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(actualTitle)) actualTitle = fillTitle;
            if (string.IsNullOrWhiteSpace(actualBody)) actualBody = fillBody;
            if (fillVerbose == true) fillInfo = $"\n[fill] 使用 HEAD commit: title={fillTitle}, body 长度={fillBody?.Length ?? 0}";
        }
        if (fillFirst == true && _git is not null) {
            var baseBranch = string.IsNullOrWhiteSpace(@base) ? "main" : @base;
            var (fillTitle, fillBody) = await GetGitFillFirstAsync(_git, baseBranch, autoHead, common?.WorkingDir, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(actualTitle)) actualTitle = fillTitle;
            if (string.IsNullOrWhiteSpace(actualBody)) actualBody = fillBody;
            if (fillVerbose == true) fillInfo = $"\n[fill-first] 使用 base..head 第一条 commit: title={fillTitle}, body 长度={fillBody?.Length ?? 0}";
        }
        // AI 署名守卫（ADR 0258）：PR 标题与正文不携带 AI 工具署名行
        if (JccFeatureFlags.ProjectFootprintAttributionGuardEnabled) {
            actualTitle = CommitAttributionGuard.StripAiAttributionLines(actualTitle);
            actualBody = CommitAttributionGuard.StripAiAttributionLines(actualBody);
        }
        return (actualTitle, actualBody, fillInfo);
    }

    /// <summary>
    /// 尝试审计分支保护一致性 — 非阻断, 失败时返回空字符串, 有差异时返回警告段落
    /// <para>场景: gh pr create 后自动检查 CI matrix 与 required_status_checks 是否对齐, 提示 AI 同步</para>
    /// </summary>
    private async Task<string> TryAuditBranchProtectionAsync(
        IGitHubApiClient client, string owner, string repo, string branch, string? workingDir, CancellationToken ct) {
        try {
            var dir = string.IsNullOrWhiteSpace(workingDir) ? Environment.CurrentDirectory : workingDir;
            var ymlPath = Path.Combine(dir, ".github/workflows/ci-unit-tests.yml");
            if (!_fs.FileExists(ymlPath)) return "";
            var auditor = new BranchProtectionAuditor(client, _fs);
            var auditResult = await auditor.AuditAsync(owner, repo, branch, ymlPath, ct).ConfigureAwait(false);
            if (auditResult.IsConsistent) return "";
            return "\n\n⚠️ 分支保护审计发现差异（仅警告, 不影响本次创建; required check 命名以 check suite 注册为准, CI 未跑完时可能误报）:\n" + auditResult.BuildReport();
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "分支保护审计失败(非阻断)");
            return "";
        }
    }

    /// <summary>
    /// 创建 PR 后添加 assignee/label/reviewer/milestone — 各属性独立调 API，失败不阻断 PR 创建
    /// </summary>
    private static async Task AddPrPostCreateAttributesAsync(IGitHubApiClient client, string owner, string repo, int number, string? assignee, string? label, string? reviewer, int? milestone, CancellationToken ct) {
        if (!string.IsNullOrWhiteSpace(assignee)) {
            var assigneesBody = JsonSerializer.Serialize(new AssigneesRequest { Assignees = ParseCsvToList(assignee) }, GitHubApiJsonContext.Safe.AssigneesRequest);
            await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repo}/issues/{number}/assignees", assigneesBody, ct: ct).ConfigureAwait(false);
        }
        if (!string.IsNullOrWhiteSpace(label)) {
            var labelsArray = JsonSerializer.Serialize(ParseCsvToList(label), GitHubApiJsonContext.Safe.ListString);
            await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repo}/issues/{number}/labels", labelsArray, ct: ct).ConfigureAwait(false);
        }
        if (!string.IsNullOrWhiteSpace(reviewer)) {
            var reviewersBody = JsonSerializer.Serialize(new ReviewersRequest { Reviewers = ParseCsvToList(reviewer) }, GitHubApiJsonContext.Safe.ReviewersRequest);
            await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repo}/pulls/{number}/requested_reviewers", reviewersBody, ct: ct).ConfigureAwait(false);
        }
        if (milestone is not null) {
            var milestoneBody = JsonSerializer.Serialize(new MilestoneRequest { Milestone = milestone }, GitHubApiJsonContext.Safe.MilestoneRequest);
            await client.SendAsync(HttpMethod.Patch, $"repos/{owner}/{repo}/issues/{number}", milestoneBody, ct: ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 从 PR 创建响应提取 number 和 node_id — 用于后续添加 assignee/label/reviewer 和启用 auto-merge
    /// </summary>
    private (int Number, NodeId? NodeId) ExtractPrInfoFromResponse(string body) {
        try {
            var pr = JsonSerializer.Deserialize(body, GitHubApiJsonContext.Safe.PrDetailResponse);
            return (pr is not null ? pr.Number.Value : 0, pr?.NodeId);
        } catch (Exception ex) { _logger?.LogDebug(ex, "解析 PR 信息失败"); return (0, null); }
    }

    /// <summary>
    /// 将 Issue/PR 添加到 GitHub Project v2 — 查询 project node_id 后调 GraphQL addProjectV2ItemById mutation
    /// </summary>
    /// <param name="client">GitHub API 客户端</param>
    /// <param name="owner">仓库 owner（用于查 organization project）</param>
    /// <param name="contentNodeId">Issue/PR 的 node_id</param>
    /// <param name="projectNumber">Project 编号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>(成功?, 错误信息)</returns>
    private async Task<(bool Success, string? Error)> AddToProjectAsync(IGitHubApiClient client, string owner, NodeId contentNodeId, int projectNumber, CancellationToken ct) {
        var projectQuery = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectV2(number:{projectNumber}){{id}}}}}}");
        var projectResult = await client.SendAsync(HttpMethod.Post, "graphql", projectQuery, ct: ct).ConfigureAwait(false);
        string? projectId = null;
        if (projectResult.Success) {
            try {
                var orgResp = JsonSerializer.Deserialize(projectResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectV2IdWrapperResponse);
                projectId = orgResp?.Data?.Organization?.ProjectV2?.Id;
            } catch (Exception ex) { _logger?.LogDebug(ex, "解析 organization projectV2 id 失败"); }
        }
        if (string.IsNullOrEmpty(projectId)) {
            var viewerQuery = BuildGraphQL($"query{{viewer{{projectV2(number:{projectNumber}){{id}}}}}}");
            var viewerResult = await client.SendAsync(HttpMethod.Post, "graphql", viewerQuery, ct: ct).ConfigureAwait(false);
            if (viewerResult.Success) {
                try {
                    var viewerResp = JsonSerializer.Deserialize(viewerResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectV2IdWrapperResponse);
                    projectId = viewerResp?.Data?.Viewer?.ProjectV2?.Id;
                } catch (Exception ex) { _logger?.LogDebug(ex, "解析 viewer projectV2 id 失败"); }
            }
        }
        if (string.IsNullOrEmpty(projectId)) return (false, $"无法找到 Project #{projectNumber}（尝试 organization 和 viewer 均失败）");
        var mutation = BuildGraphQL($"mutation{{addProjectV2ItemById(input:{{projectId:\"{projectId}\",contentId:\"{contentNodeId}\"}}){{item{{id}}}}}}");
        var mutationResult = await client.SendAsync(HttpMethod.Post, "graphql", mutation, ct: ct).ConfigureAwait(false);
        if (!mutationResult.Success) return (false, mutationResult.Error);
        { var gqlErr = TryExtractGraphQLError(mutationResult.Body); if (gqlErr is not null) return (false, gqlErr); }
        return (true, null);
    }

    /// <summary>
    /// 启用 auto-merge — 调 GraphQL enablePullRequestAutoMerge mutation，复用于 GhPrCreate 和 GhPrMerge
    /// </summary>
    private async Task<(bool Success, string Method, string? Error)> EnableAutoMergeAsync(IGitHubApiClient client, NodeId nodeId, string? mergeMethod, CancellationToken ct) {
        var method = string.IsNullOrWhiteSpace(mergeMethod) ? "squash" : mergeMethod;
        var graphqlMethod = method.ToUpperInvariant() switch { "SQUASH" => "SQUASH", "REBASE" => "REBASE", _ => "MERGE" };
        var graphqlBody = $$"""{"query":"mutation { enablePullRequestAutoMerge(input: {pullRequestId: \"{{nodeId}}\", mergeMethod: {{graphqlMethod}}}) { pullRequest { number } } }"}""";
        var graphqlResult = await client.SendAsync(HttpMethod.Post, "graphql", graphqlBody, ct: ct).ConfigureAwait(false);
        if (!graphqlResult.Success) return (false, method, graphqlResult.Error);
        { var gqlErr = TryExtractGraphQLError(graphqlResult.Body); if (gqlErr is not null) return (false, method, gqlErr); }
        return (true, method, null);
    }

    /// <summary>
    /// 从 git log 获取最新 commit 的 title 和 body — fill 模式用
    /// </summary>
    private async Task<(string Title, string Body)> GetGitFillAsync(IGitCommandRunner git, string? workingDir, CancellationToken ct) {
        var logResult = await git.ExecuteAsync("log -1 --format=%s%n%n%b", DirectoryPath.From(workingDir), ct).ConfigureAwait(false);
        if (!logResult.Success) return ("", "");
        var output = logResult.Output;
        var idx = output.IndexOf("\n\n", StringComparison.Ordinal);
        return idx >= 0 ? (output[..idx].Trim(), output[(idx + 2)..]) : (output.Trim(), "");
    }

    /// <summary>
    /// 从 git log 获取 base..head 最早 commit 的 title 和 body — fill-first 模式用
    /// </summary>
    /// <para>用 git rev-list --reverse 取最早 commit hash, 再 git log -1 取 message</para>
    private async Task<(string Title, string Body)> GetGitFillFirstAsync(IGitCommandRunner git, string baseBranch, string headBranch, string? workingDir, CancellationToken ct) {
        var revResult = await git.ExecuteAsync($"rev-list --reverse {baseBranch}..{headBranch}", DirectoryPath.From(workingDir), ct).ConfigureAwait(false);
        if (!revResult.Success || string.IsNullOrWhiteSpace(revResult.Output)) return ("", "");
        var trimmed = revResult.Output.AsSpan().Trim();
        var nlIdx = trimmed.IndexOf('\n');
        var firstHash = (nlIdx < 0 ? trimmed : trimmed[..nlIdx]).ToString();
        var logResult = await git.ExecuteAsync($"log -1 --format=%s%n%n%b {firstHash}", DirectoryPath.From(workingDir), ct).ConfigureAwait(false);
        if (!logResult.Success) return ("", "");
        var output = logResult.Output;
        var idx = output.IndexOf("\n\n", StringComparison.Ordinal);
        return idx >= 0 ? (output[..idx].Trim(), output[(idx + 2)..]) : (output.Trim(), "");
    }

    /// <summary>
    /// 构建 PR 创建 JSON 请求体 — DTO 序列化(编译期类型安全)
    /// </summary>
    private static string BuildPrCreateJson(string title, string head, string? @base, string? body, bool? draft, bool? maintainerCanModify = null)
        => JsonSerializer.Serialize(new PrCreateRequest { Title = title, Head = head, Base = @base, Body = body, Draft = draft, MaintainerCanModify = maintainerCanModify }, GitHubApiJsonContext.Safe.PrCreateRequest);

    /// <summary>
    /// 评论 PR — 调 REST API POST issues/{number}/comments 端点（PR 复用 issues 评论）
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrComment, "评论 PR", "github")]
    public async Task<ToolResult> GhPrCommentAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("评论内容", Required = true)] string body,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var number = ParseNumberFromRef(pr_number);
            var reqBody = JsonSerializer.Serialize(new CommentRequest { Body = body }, GitHubApiJsonContext.Safe.CommentRequest);
            var result = await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repoName}/issues/{number}/comments", reqBody, ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已评论 PR {number}") : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 编辑 PR — 修改标题/body/base 分支/标签/指派人/审查者/里程碑，调 REST API PATCH /pulls + PATCH /issues + POST/DELETE labels/reviewers/assignees
    /// </summary>

    [McpTool(GitHubToolNameEnumConstants.GhPrEdit, "编辑 PR(title/body/body_file/base/label/add_label/remove_label/assignee/add_reviewer/remove_reviewer/add_assignee/remove_assignee/milestone/remove_milestone/auto_merge/merge_method)", "github")]
    public async Task<ToolResult> GhPrEditAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("新标题(可选)", Required = false)] string? title = null,
        [McpToolParameter("新 body(可选)", Required = false)] string? body = null,
        [McpToolParameter("从文件读 body(可选,替代 body)", Required = false)] string? body_file = null,
        [McpToolParameter("新 base 分支(可选)", Required = false)] string? @base = null,
        [McpToolParameter("标签(可选,多个用逗号,替换全部标签)", Required = false)] string? label = null,
        [McpToolParameter("添加标签(可选,多个用逗号)", Required = false)] string? add_label = null,
        [McpToolParameter("移除标签(可选,多个用逗号)", Required = false)] string? remove_label = null,
        [McpToolParameter("指派人(可选,多个用逗号,替换全部指派人)", Required = false)] string? assignee = null,
        [McpToolParameter("添加审查者(可选,多个用逗号)", Required = false)] string? add_reviewer = null,
        [McpToolParameter("移除审查者(可选,多个用逗号)", Required = false)] string? remove_reviewer = null,
        [McpToolParameter("添加指派人(可选,多个用逗号)", Required = false)] string? add_assignee = null,
        [McpToolParameter("移除指派人(可选,多个用逗号)", Required = false)] string? remove_assignee = null,
        [McpToolParameter("里程碑名称(可选,按名称设置)", Required = false)] string? milestone = null,
        [McpToolParameter("移除里程碑(可选)", Required = false)] bool? remove_milestone = null,
        [McpToolParameter("添加到项目(可选,按项目标题)", Required = false)] string? add_project = null,
        [McpToolParameter("从项目移除(可选,按项目标题)", Required = false)] string? remove_project = null,
        [McpToolParameter("附加文件(可选,上传到 GitHub 附件)", Required = false)] string? attach = null,
        [McpToolParameter("是否启用 auto-merge(CI 通过后自动合并,可选)", Required = false)] bool? auto_merge = null,
        [McpToolParameter("auto-merge 合并方式(squash/merge/rebase,默认 squash,可选)", Required = false)] string? merge_method = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var number = ParseNumberFromRef(pr_number);
            var effectiveBody = body;
            if (!string.IsNullOrWhiteSpace(body_file)) {
                if (!_fs.FileExists(body_file)) return Fail($"body_file 不存在: {body_file}");
                effectiveBody = await _fs.ReadAllTextAsync(body_file, cancellationToken).ConfigureAwait(false);
            }
            // AI 署名守卫（ADR 0258）：PR 编辑的标题与正文不携带 AI 工具署名行
            if (JccFeatureFlags.ProjectFootprintAttributionGuardEnabled) {
                title = CommitAttributionGuard.StripAiAttributionLines(title);
                effectiveBody = CommitAttributionGuard.StripAiAttributionLines(effectiveBody);
            }
            if (title is not null || effectiveBody is not null || @base is not null) {
                var prBody = JsonSerializer.Serialize(new PrEditRequest { Title = title, Body = effectiveBody, Base = @base }, GitHubApiJsonContext.Safe.PrEditRequest);
                var prResult = await client.SendAsync(HttpMethod.Patch, $"repos/{owner}/{repoName}/pulls/{number}", prBody, ct: cancellationToken).ConfigureAwait(false);
                if (!prResult.Success) return Fail(prResult.Error);
            }
            if (label is not null || assignee is not null) {
                var issueBody = JsonSerializer.Serialize(new IssueEditRequest { Labels = ParseCsvToList(label), Assignees = ParseCsvToList(assignee) }, GitHubApiJsonContext.Safe.IssueEditRequest);
                var issueResult = await client.SendAsync(HttpMethod.Patch, $"repos/{owner}/{repoName}/issues/{number}", issueBody, ct: cancellationToken).ConfigureAwait(false);
                if (!issueResult.Success) return Fail(issueResult.Error);
            }
            if (!string.IsNullOrWhiteSpace(add_label)) {
                var labelsBody = JsonSerializer.Serialize(new LabelsAddRequest { Labels = ParseCsvToList(add_label) }, GitHubApiJsonContext.Safe.LabelsAddRequest);
                var addLabelResult = await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repoName}/issues/{number}/labels", labelsBody, ct: cancellationToken).ConfigureAwait(false);
                if (!addLabelResult.Success) return Fail(addLabelResult.Error);
            }
            if (!string.IsNullOrWhiteSpace(remove_label)) {
                foreach (var lbl in ParseCsvToList(remove_label)) {
                    var removeLabelResult = await client.SendAsync(HttpMethod.Delete, $"repos/{owner}/{repoName}/issues/{number}/labels/{Uri.EscapeDataString(lbl)}", ct: cancellationToken).ConfigureAwait(false);
                    if (!removeLabelResult.Success) return Fail(removeLabelResult.Error);
                }
            }
            if (!string.IsNullOrWhiteSpace(milestone)) {
                var milestoneId = await ResolveMilestoneIdAsync(client, owner, repoName, milestone, cancellationToken).ConfigureAwait(false);
                if (milestoneId is null) return Fail($"未找到里程碑 \"{milestone}\"。可能原因: ① 里程碑不存在 ② 里程碑已关闭。请在仓库 Issues → Milestones 中确认里程碑名称");
                var milestoneBody = JsonSerializer.Serialize(new MilestoneRequest { Milestone = milestoneId }, GitHubApiJsonContext.Safe.MilestoneRequest);
                var milestoneResult = await client.SendAsync(HttpMethod.Patch, $"repos/{owner}/{repoName}/issues/{number}", milestoneBody, ct: cancellationToken).ConfigureAwait(false);
                if (!milestoneResult.Success) return Fail(milestoneResult.Error);
            }
            if (remove_milestone == true) {
                var milestoneResult = await client.SendAsync(HttpMethod.Patch, $"repos/{owner}/{repoName}/issues/{number}", """{"milestone":null}""", ct: cancellationToken).ConfigureAwait(false);
                if (!milestoneResult.Success) return Fail(milestoneResult.Error);
            }
            if (!string.IsNullOrWhiteSpace(add_reviewer)) {
                var reviewersBody = JsonSerializer.Serialize(new ReviewersRequest { Reviewers = ParseCsvToList(add_reviewer) }, GitHubApiJsonContext.Safe.ReviewersRequest);
                var addResult = await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repoName}/pulls/{number}/requested_reviewers", reviewersBody, ct: cancellationToken).ConfigureAwait(false);
                if (!addResult.Success) return Fail(addResult.Error);
            }
            if (!string.IsNullOrWhiteSpace(remove_reviewer)) {
                var reviewersBody = JsonSerializer.Serialize(new ReviewersRequest { Reviewers = ParseCsvToList(remove_reviewer) }, GitHubApiJsonContext.Safe.ReviewersRequest);
                var removeResult = await client.SendAsync(HttpMethod.Delete, $"repos/{owner}/{repoName}/pulls/{number}/requested_reviewers", reviewersBody, ct: cancellationToken).ConfigureAwait(false);
                if (!removeResult.Success) return Fail(removeResult.Error);
            }
            if (!string.IsNullOrWhiteSpace(add_assignee)) {
                var assigneesBody = JsonSerializer.Serialize(new AssigneesRequest { Assignees = ParseCsvToList(add_assignee) }, GitHubApiJsonContext.Safe.AssigneesRequest);
                var addResult = await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repoName}/issues/{number}/assignees", assigneesBody, ct: cancellationToken).ConfigureAwait(false);
                if (!addResult.Success) return Fail(addResult.Error);
            }
            if (!string.IsNullOrWhiteSpace(remove_assignee)) {
                var assigneesBody = JsonSerializer.Serialize(new AssigneesRequest { Assignees = ParseCsvToList(remove_assignee) }, GitHubApiJsonContext.Safe.AssigneesRequest);
                var removeResult = await client.SendAsync(HttpMethod.Delete, $"repos/{owner}/{repoName}/issues/{number}/assignees", assigneesBody, ct: cancellationToken).ConfigureAwait(false);
                if (!removeResult.Success) return Fail(removeResult.Error);
            }
            if (add_project is not null || remove_project is not null || attach is not null) {
                var nodeId = await GetIssueNodeIdAsync(client, owner, repoName, number, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(nodeId)) return Fail($"无法获取 PR {number} 的 node_id。可能原因: ① PR 不存在 ② Token 缺少 repo scope ③ 网络错误");
                if (!string.IsNullOrWhiteSpace(add_project)) {
                    foreach (var pTitle in ParseCsvToList(add_project)) {
                        var (ok, err) = await AddToProjectByTitleAsync(client, owner, NodeId.From(nodeId), pTitle, cancellationToken).ConfigureAwait(false);
                        if (!ok) return Fail(err);
                    }
                }
                if (!string.IsNullOrWhiteSpace(remove_project)) {
                    foreach (var pTitle in ParseCsvToList(remove_project)) {
                        var (ok, err) = await RemoveFromProjectByTitleAsync(client, owner, NodeId.From(nodeId), pTitle, cancellationToken).ConfigureAwait(false);
                        if (!ok) return Fail(err);
                    }
                }
                if (!string.IsNullOrWhiteSpace(attach)) {
                    foreach (var filePath in ParseCsvToList(attach)) {
                        var (assetUrl, err) = await AttachFileAsync(client, owner, repoName, filePath, cancellationToken).ConfigureAwait(false);
                        if (assetUrl is null) return Fail(err);
                        effectiveBody = (effectiveBody ?? "") + $"\n\n![{Path.GetFileNameWithoutExtension(filePath)}]({assetUrl})";
                    }
                    var prBody = JsonSerializer.Serialize(new PrEditRequest { Body = effectiveBody }, GitHubApiJsonContext.Safe.PrEditRequest);
                    var attachResult = await client.SendAsync(HttpMethod.Patch, $"repos/{owner}/{repoName}/pulls/{number}", prBody, ct: cancellationToken).ConfigureAwait(false);
                    if (!attachResult.Success) return Fail(attachResult.Error);
                }
            }
            if (auto_merge == true) {
                var (nodeId, nodeErr) = await GetPrNodeIdAsync(client, owner, repoName, number, cancellationToken).ConfigureAwait(false);
                if (nodeErr is not null) return Fail(nodeErr);
                var method = string.IsNullOrWhiteSpace(merge_method) ? "squash" : merge_method;
                var (amSuccess, usedMethod, amErr) = await EnableAutoMergeAsync(client, nodeId, method, cancellationToken).ConfigureAwait(false);
                if (!amSuccess) return Fail(amErr);
                return Ok($"已编辑 PR {number} 并启用 auto-merge（{usedMethod}）");
            }
            return OkBrief("", $"已编辑 PR {number}");
        }).ConfigureAwait(false);

    /// <summary>
    /// 审查 PR — approve/request_changes/comment，调 REST API POST reviews 端点
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrReview, "审查 PR(approve/request_changes/comment)", "github")]
    public async Task<ToolResult> GhPrReviewAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("审查动作(approve/request_changes/comment)", Required = true)] string action,
        [McpToolParameter("审查评论(可选)", Required = false)] string? body = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var number = ParseNumberFromRef(pr_number);
            var eventVal = action.ToLowerInvariant() switch {
                "approve" or "approved" => "APPROVE",
                "request" or "request_changes" or "request_changes" => "REQUEST_CHANGES",
                "comment" => "COMMENT",
                _ => action.ToUpperInvariant(),
            };
            var jsonBody = JsonSerializer.Serialize(new PrReviewRequest { Event = eventVal, Body = body }, GitHubApiJsonContext.Safe.PrReviewRequest);
            var result = await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repoName}/pulls/{number}/reviews", jsonBody, ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已审查 PR {number}: {eventVal}") : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 锁定 PR — 调 REST API PUT issues/{number}/lock（PR 复用 issues 锁定机制），可选锁定原因
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrLock, "锁定 PR(可选原因)", "github")]
    public async Task<ToolResult> GhPrLockAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("锁定原因(off-topic/resolved/spam/too heated,可选)", Required = false)] string? reason = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var number = ParseNumberFromRef(pr_number);
            var body = string.IsNullOrWhiteSpace(reason) ? null : JsonSerializer.Serialize(new LockRequest { LockReason = reason }, GitHubApiJsonContext.Safe.LockRequest);
            var result = await client.SendAsync(HttpMethod.Put, $"repos/{owner}/{repoName}/issues/{number}/lock", body, ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已锁定 PR {number}") : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 解锁 PR — 调 REST API DELETE issues/{number}/lock
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrUnlock, "解锁 PR", "github")]
    public async Task<ToolResult> GhPrUnlockAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var number = ParseNumberFromRef(pr_number);
            var result = await client.SendAsync(HttpMethod.Delete, $"repos/{owner}/{repoName}/issues/{number}/lock", ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已解锁 PR {number}") : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 查看 PR 状态 — 显示当前仓库 open 状态的 PR 列表(按创建/分配分组)，调 REST API pulls?state=open
    /// <para>系统 gh pr status 显示 3 组(当前分支/你创建的/分配给你的)，需当前用户名；简化为列出 open PR 并按 author 分组</para>
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrStatus, "查看 PR 状态(当前仓库 open PR)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhPrStatusAsync(
        [McpToolParameter("显示合并冲突状态(可选)", Required = false)] bool? conflict_status = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var query = new Dictionary<string, string> { ["state"] = "open", ["per_page"] = "30" };
            var result = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/pulls", query: query, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            return Ok(SummarizePrStatus(result.Body, conflict_status == true));
        }).ConfigureAwait(false);

    /// <summary>
    /// 精简 PR 状态 JSON — 按 author 分组显示 open PR
    /// </summary>
    private static string SummarizePrStatus(string json, bool showConflict) {
        try {
            var prs = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.ListPrStatusItemResponse);
            if (prs is null) return json;
            var byAuthor = new Dictionary<string, List<(int number, string title, string headRef, bool draft, bool mergeable)>>();
            foreach (var pr in prs) {
                var author = pr.User?.Login ?? "";
                var headRef = pr.Head?.Ref ?? "";
                var mergeable = pr.Mergeable ?? false;
                if (!byAuthor.TryGetValue(author, out var list)) { list = new(); byAuthor[author] = list; }
                list.Add((pr.Number.Value, pr.Title, headRef, pr.Draft, mergeable));
            }
            var sb = new StringBuilder(512);
            foreach (var (author, authorPrs) in byAuthor) {
                sb.AppendLine($"## {author}");
                foreach (var (number, title, headRef, draft, mergeable) in authorPrs) {
                    var draftMark = draft ? " [draft]" : "";
                    var conflictMark = showConflict && !mergeable ? " [conflict]" : "";
                    sb.AppendLine($"  #{number}: {title}{draftMark}{conflictMark} ({headRef})");
                }
            }
            return sb.ToString();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_pr_status", json, ex); }
    }

    /// <summary>
    /// 标记 PR 为 ready for review — 调 REST API PATCH pulls/{n} {"draft":false}，--undo 反向设 draft=true
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrReady, "标记 PR 为 ready for review(--undo 转为 draft)", "github")]
    public async Task<ToolResult> GhPrReadyAsync(
        [McpToolParameter("PR 编号或 URL(可选,默认当前分支 PR)", Required = false)] string? pr_number = null,
        [McpToolParameter("undo=true 转为 draft(默认 false 标记 ready)", Required = false)] bool? undo = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            if (string.IsNullOrWhiteSpace(pr_number)) return Fail("pr ready 需要显式传 pr_number(当前分支自动检测未实现)");
            var number = ParseNumberFromRef(pr_number);
            var draftVal = undo == true ? "true" : "false";
            var body = JsonSerializer.Serialize(new PrDraftRequest { Draft = undo == true }, GitHubApiJsonContext.Safe.PrDraftRequest);
            var result = await client.SendAsync(HttpMethod.Patch, $"repos/{owner}/{repoName}/pulls/{number}", body, ct: cancellationToken).ConfigureAwait(false);
            var msg = undo == true ? $"已将 PR {number} 转为 draft" : $"已将 PR {number} 标记为 ready for review";
            return result.Success ? OkBrief(result.Body, msg) : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 回退 PR — 获取 PR merge_commit_sha 后用 git revert 创建回退提交，再创建回退 PR
    /// <para>GitHub REST API 无 revert 端点，需本地 git revert + push + create PR</para>
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrRevert, "回退 PR(git revert + 创建回退 PR)", "github")]
    public async Task<ToolResult> GhPrRevertAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("回退 PR 标题(可选)", Required = false)] string? title = null,
        [McpToolParameter("回退 PR body(可选)", Required = false)] string? body = null,
        [McpToolParameter("标记为 draft(可选)", Required = false)] bool? draft = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            if (_git is null) return Fail("git 命令执行器未配置(IGitCommandRunner 未注入)，pr revert 需要本地 git");
            var number = ParseNumberFromRef(pr_number);
            var prResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/pulls/{number}", ct: cancellationToken).ConfigureAwait(false);
            if (!prResult.Success) return Fail(prResult.Error);
            string? mergeCommitSha;
            string? headRef;
            string? baseRef;
            try {
                var prDetail = JsonSerializer.Deserialize(prResult.Body, GitHubApiJsonContext.Safe.PrDetailResponse);
                mergeCommitSha = prDetail?.MergeCommitSha;
                headRef = prDetail?.Head?.Ref;
                baseRef = prDetail?.Base?.Ref;
            } catch (Exception ex) { return Fail($"解析 PR 响应失败: {ex.Message}"); }
            if (string.IsNullOrEmpty(mergeCommitSha)) return Fail($"PR {number} 尚未合并(merge_commit_sha 为空)，无法 revert");
            var revertBranch = $"revert-{number}-{mergeCommitSha[..7]}";
            var checkoutResult = await _git.ExecuteAsync($"checkout -b {revertBranch} {baseRef}", DirectoryPath.From(common?.WorkingDir), cancellationToken).ConfigureAwait(false);
            if (!checkoutResult.Success) return Fail($"创建回退分支失败: {checkoutResult.Output}");
            var revertResult = await _git.ExecuteAsync($"revert {mergeCommitSha} --no-edit", DirectoryPath.From(common?.WorkingDir), cancellationToken).ConfigureAwait(false);
            if (!revertResult.Success) return Fail($"git revert 失败: {revertResult.Output}");
            var pushResult = await _git.ExecuteAsync($"push origin {revertBranch}", DirectoryPath.From(common?.WorkingDir), cancellationToken).ConfigureAwait(false);
            if (!pushResult.Success) return Fail($"push 失败: {pushResult.Output}");
            var prTitle = string.IsNullOrWhiteSpace(title) ? $"Revert \"{headRef}\"" : title;
            var revertRequest = new PrCreateRequest { Title = prTitle, Head = revertBranch, Base = baseRef ?? "main", Body = body, Draft = draft };
            var jsonBody = JsonSerializer.Serialize(revertRequest, GitHubApiJsonContext.Safe.PrCreateRequest);
            var createResult = await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repoName}/pulls", jsonBody, ct: cancellationToken).ConfigureAwait(false);
            return createResult.Success ? OkBrief(createResult.Body, $"已创建回退 PR(基于 {mergeCommitSha[..7]})") : Fail(createResult.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 更新 PR 分支 — 用 base 分支最新变更更新 PR 分支，调 REST API PUT pulls/{n}/update-branch
    /// <para>update_method: merge(默认) 或 rebase</para>
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrUpdateBranch, "更新 PR 分支(merge/rebase)", "github")]
    public async Task<ToolResult> GhPrUpdateBranchAsync(
        [McpToolParameter("PR 编号或 URL(可选,默认当前分支 PR)", Required = false)] string? pr_number = null,
        [McpToolParameter("rebase=true 用 rebase 更新(默认 merge)", Required = false)] bool? rebase = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            if (string.IsNullOrWhiteSpace(pr_number)) return Fail("pr update-branch 需要显式传 pr_number(当前分支自动检测未实现)");
            var number = ParseNumberFromRef(pr_number);
            var method = rebase == true ? "rebase" : "merge";
            var body = JsonSerializer.Serialize(new PrUpdateBranchRequest { UpdateMethod = method }, GitHubApiJsonContext.Safe.PrUpdateBranchRequest);
            var result = await client.SendAsync(HttpMethod.Put, $"repos/{owner}/{repoName}/pulls/{number}/update-branch", body, ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已更新 PR {number} 分支({method})") : Fail(result.Error);
        }).ConfigureAwait(false);
}
