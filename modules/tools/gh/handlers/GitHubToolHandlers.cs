namespace McpToolDispatch;

/// <summary>
/// GitHub CLI 工具处理器 — 将 gh 子命令暴露为 MCP 工具供 LLM 直接调用
/// <para>避坑要点（AGENTS.md 坑1-5 内化）：</para>
/// <para>1. 禁用 --jq，改 gh --json 输出完整 JSON 后用 JsonDocument 解析（AOT 友好）</para>
/// <para>2. 大日志加 maxLines 截断（默认 200），优先 --job 精准拉单 job</para>
/// <para>3. Release 下载复用 IDownloader 多线程分片 + 断点续传</para>
/// <para>4. pr checks 正确处理 skipping 语义（非失败）</para>
/// <para>5. 不经 PowerShell 管道，C# Process 直接调 gh</para>
/// </summary>
[McpToolDispatch(ToolCategory.GitHub)]
public partial class GitHubToolHandlers {
    internal readonly IGitHubApiClient? _apiClient;
    private readonly IGitCommandRunner? _git;
    private readonly IDownloader _downloader;
    private readonly IFileSystem _fs;
    private readonly ILogger<GitHubToolHandlers>? _logger;
    private readonly GitHubRunLogFetcher _logFetcher;
    private readonly GitHubRunLogFilterRunner? _logFilterRunner;
    private readonly IGhCacheService? _cacheService;
    private readonly bool _compactLinePrefix;

    /// <summary>
    /// 日志过滤运行器 — 仅在 _apiClient 配置后可用(ExecuteGhAsync 已守卫)
    /// </summary>
    private GitHubRunLogFilterRunner LogFilterRunner =>
        _logFilterRunner ?? throw new InvalidOperationException("日志过滤运行器未初始化(API 客户端未配置)");

    /// <summary>
    /// 创建 GitHubToolHandlers 实例
    /// </summary>
    /// <param name="downloader">文件下载器（Release asset 下载用）</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="apiClient">GitHub REST API 客户端（可选，未注入时 API 工具返回未配置错误）</param>
    /// <param name="git">git 命令执行器（可选，未注入时 clone/checkout 等本地 git 工具返回错误）</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <param name="kvStore">KV 缓存存储（可选，LSM-Tree PithosKvStore，用于日志缓存避免重复下载）</param>
    /// <param name="workflowConfig">工作流配置（可选，从中读取 FileOperation.CompactLinePrefix 控制日志行号格式）。未注入时默认紧凑 tab 格式。</param>
    public GitHubToolHandlers(
        IDownloader downloader,
        IFileSystem fs,
        IGitHubApiClient? apiClient = null,
        IGitCommandRunner? git = null,
        ILogger<GitHubToolHandlers>? logger = null,
        IKvStore? kvStore = null,
        WorkflowConfig? workflowConfig = null) {
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _cacheService = new GhCacheService(kvStore, logger);
        _apiClient = ComposeGhPipeline(apiClient, _cacheService, logger);
        _git = git;
        _logger = logger;
        _compactLinePrefix = workflowConfig?.FileOperation.CompactLinePrefix ?? true;
        _logFetcher = new GitHubRunLogFetcher();
        _logFilterRunner = _apiClient is not null ? new GitHubRunLogFilterRunner(_apiClient, _compactLinePrefix, _cacheService, logger) : null;
    }

    /// <summary>
    /// 组装 gh API 客户端装饰器管道 — GitHubApiClient → CacheGitHubApiClient → TimingGitHubApiClient
    /// <para>可插拔: kvStore=null 剥离缓存层;apiClient=null 返回 null</para>
    /// <para>所有 handler(无论是否通过 ExecuteGhAsync)统一通过此管道,自动获得缓存+计时</para>
    /// </summary>
    private static IGitHubApiClient? ComposeGhPipeline(IGitHubApiClient? inner, IGhCacheService? cacheService, ILogger? logger) {
        if (inner is null) return null;
        var pipeline = inner;
        if (cacheService is not null) pipeline = new CacheGitHubApiClient(pipeline, cacheService, logger);
        pipeline = new TimingGitHubApiClient(pipeline);
        return pipeline;
    }

    // === 共用辅助方法 ===

    /// <summary>
    /// 临时禁用 gh 缓存执行等待轮询，结束后还原 — Run/Pr 的 wait 入口共用。
    /// </summary>
    private static async Task<ToolResult> WithCacheDisabledAsync(Func<Task<ToolResult>> action) {
        var tracker = GhTimingTracker.CurrentTimer.Value;
        var prevCacheDisabled = tracker?.CacheDisabled ?? false;
        if (tracker is not null) tracker.CacheDisabled = true;
        try {
            return await action().ConfigureAwait(false);
        } finally {
            if (tracker is not null) tracker.CacheDisabled = prevCacheDisabled;
        }
    }

    /// <summary>
    /// 转义并引用命令行参数 — 值用双引号包裹，内部双引号转义
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Quote(string value) {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        if (!value.Contains('"')) return string.Concat("\"", value, "\"");
        return string.Concat("\"", value.Replace("\"", "\\\""), "\"");
    }

    /// <summary>
    /// 截断输出到指定行数 — 避免大日志撑爆 LLM 上下文（避坑2/5）
    /// </summary>
    private static string TruncateLines(string output, int maxLines) {
        if (string.IsNullOrEmpty(output) || maxLines <= 0) return output;
        var ranges = LineSpanIndexer.BuildLineRanges(output.AsSpan());
        var (selectedRanges, hasMore, _) = LineRangeReader.Slice<LineCharRange>(ranges, 0, maxLines);
        if (!hasMore) return output;
        var sb = new StringBuilder(maxLines * 80);
        var span = output.AsSpan();
        foreach (var (start, length) in selectedRanges) {
            sb.Append(span.Slice(start, length));
            sb.Append('\n');
        }
        sb.Append($"... [已截断，共 {ranges.Count} 行，仅显示前 {maxLines} 行]\n💡 查看更多：增大 max_lines（如 max_lines={Math.Min(maxLines * 2, 5000)}）或用 jq 表达式筛选");
        return sb.ToString();
    }

    /// <summary>
    /// 构建失败 ToolResult(直接错误消息)
    /// </summary>
    internal static ToolResult Fail(string? message) {
        return ToolResultBuilder.Error().WithText(string.IsNullOrWhiteSpace(message) ? "未知错误" : message).Build();
    }

    /// <summary>
    /// 把失败的 GitHub API 响应转成工具错误结果 — 瞬态 / 限流响应带结构化错误码（EF005 / EF006），
    /// 供托管层判定是否重试；终态响应（401 / 非限流 403 / 404 / 422）不附加错误码（DSG066 D1）。
    /// </summary>
    internal static ToolResult FailFromResponse(GitHubApiResponse response) {
        var message = string.IsNullOrWhiteSpace(response.Error) ? $"HTTP {response.StatusCode}" : response.Error;
        var code = GitHubApiFailures.ErrorCodeFor(response);
        var builder = ToolResultBuilder.Error().WithText(message);
        if (code is { } errorCode)
            builder = builder.WithErrorType(ToolErrorType.ExecutionFailed, errorCode);
        return builder.Build();
    }

    /// <summary>发布评论并返回警告文案(失败时非 null) — close/reopen 附带评论场景,评论失败不阻止主操作但警告用户</summary>
    internal static async Task<string?> TryPostCommentAsync(IGitHubApiClient client, string owner, string repoName, string number, string? comment, CancellationToken ct) {
        if (string.IsNullOrWhiteSpace(comment)) return null;
        var commentBody = JsonSerializer.Serialize(new CommentRequest { Body = comment }, GitHubApiJsonContext.Safe.CommentRequest);
        var result = await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repoName}/issues/{number}/comments", commentBody, ct: ct).ConfigureAwait(false);
        return result.Success ? null : $"(⚠ 评论发布失败: {result.Error})";
    }

    /// <summary>
    /// 构建成功 ToolResult
    /// </summary>
    internal static ToolResult Ok(string output, string? prefix = null) {
        var decorated = GitHubToolFallback.DecorateOutput(output);
        var text = string.IsNullOrEmpty(prefix) ? decorated : $"{prefix}\n{decorated}";
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>
    /// 守卫编排模板 — client 检查 + owner/repo 解析,失败短路返回错误,成功执行 apiCall(client, owner, repo)
    /// <para>消除 21 处重复的 client 检查 + ResolveOwnerRepoAsync 样板,主方法只写 API 调用核心逻辑</para>
    /// <para>client 作为参数传入 apiCall,调用方直接用 client 而非 _apiClient!,消除空抑制</para>
    /// <para>计时由 GhSubCommand 入口统一创建 tracker,此处只编排 client 检查 + owner/repo 解析 + apiCall</para>
    /// </summary>
    private async Task<ToolResult> ExecuteGhAsync(
        string? repo, string? workingDir, CancellationToken ct,
        Func<IGitHubApiClient, string, string, Task<ToolResult>> apiCall) {
        if (_apiClient is null) return ApiClientNotConfigured();
        var resolved = await ResolveOwnerRepoAsync(repo, workingDir, ct).ConfigureAwait(false);
        if (resolved is null) return RepoNotResolved();
        var (owner, repoName) = resolved.Value;

        // tracker 由 GhSubCommand 入口统一创建,timing 由 GhSubCommand 统一输出
        using var fallbackScope = GitHubToolFallback.BeginScope();
        try {
            return await apiCall(_apiClient, owner, repoName).ConfigureAwait(false);
        } catch (UnknownJsonFieldException ex) {
            // MCP 侧没有 CLI 层的参数错误通道：转成工具错误返回，别把异常抛给调用方
            return Fail(ex.Message);
        }
    }

    /// <summary>
    /// 为 API 错误添加上下文 — 404 Not Found / 403 Forbidden 时给出可能原因和引导,避免裸错误让 AI 困惑
    /// </summary>
    private static string EnrichApiError(string error, string? toolName, string apiPath) {
        var isNotFound = error.Contains("Not Found", StringComparison.OrdinalIgnoreCase);
        var isForbidden = error.Contains("Forbidden", StringComparison.OrdinalIgnoreCase)
            || error.Contains("You must have", StringComparison.OrdinalIgnoreCase)
            || error.Contains("Resource not accessible", StringComparison.OrdinalIgnoreCase)
            || error.Contains("Must have admin", StringComparison.OrdinalIgnoreCase);
        if (!isNotFound && !isForbidden)
            return error;
        var context = BuildToolSpecificErrorHint(error, toolName, apiPath);
        var noGenericHint = toolName is "gh_gpg_key_list" or "gh_gpg_key_add" or "gh_gpg_key_delete" or "gh_ssh_key_view" or "gh_gpg_key_view" or "gh_org_view" or "gh_team_list" or "gh_collaborator_list" or "gh_notification_list" or "gh_gist_list" or "gh_gist_view" or "gh_gist_create" or "gh_gist_delete" or "gh_gist_edit" or "gh_gist_rename" or "gh_repo_gitignore_view" or "gh_repo_license_view";
        if (noGenericHint || isForbidden) return context;
        return $"{context}\n提示: 若仓库为私有, 404 也可能是 token 未配置/无效 — 设置 JCC_GITHUB_TOKEN 或运行 gh auth login";
    }

    private static string BuildToolSpecificErrorHint(string error, string? toolName, string apiPath) {
        return toolName switch {
            "gh_pr_view"    => $"PR 获取失败 — {error}。可能原因: ① PR 编号不存在 ② 仓库不存在或无权限。提示: 用 gh pr list 查看可用 PR 编号",
            "gh_pr_checks"  => $"PR checks 获取失败 — {error}。可能原因: ① PR 编号不存在 ② 仓库不存在或无权限 ③ PR 无 CI checks。提示: 用 gh pr list 查看可用 PR 编号",
            "gh_issue_view" => $"Issue 获取失败 — {error}。可能原因: ① Issue 编号不存在 ② 仓库不存在或无权限。提示: 用 gh issue list 查看可用 Issue 编号",
            "gh_repo_view"  => $"仓库获取失败 — {error}。可能原因: ① 仓库不存在或无权限 ② 仓库名格式错误(应为 owner/repo)。提示: 用 gh search repos 搜索仓库",
            "gh_release_view" => $"Release 获取失败 — {error}。可能原因: ① Release 不存在 ② 仓库不存在或无权限。提示: 用 gh release list 查看可用 Release",
            "gh_workflow_view" => $"Workflow 获取失败 — {error}。可能原因: ① Workflow ID 不存在 ② 仓库不存在或无权限。提示: 用 gh workflow list 查看可用 Workflow",
            "gh_workflow_list" => $"Workflow 列表获取失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 repo scope。提示: 用 gh repo view 确认仓库存在",
            "gh_workflow_run" => $"Workflow 触发失败 — {error}。可能原因: ① Workflow ID 不存在 ② workflow 未启用 ③ token 缺 actions:write scope。提示: 用 gh workflow list 查看可用 Workflow",
            "gh_workflow_enable" => $"Workflow 启用失败 — {error}。可能原因: ① Workflow ID 不存在 ② token 缺 actions:write scope。提示: 用 gh workflow list 查看可用 Workflow",
            "gh_workflow_disable" => $"Workflow 禁用失败 — {error}。可能原因: ① Workflow ID 不存在 ② token 缺 actions:write scope。提示: 用 gh workflow list 查看可用 Workflow",
            "gh_label_list" => $"标签列表获取失败 — {error}。可能原因: ① 仓库不存在或无权限。提示: 用 gh repo view 确认仓库存在",
            "gh_label_create" => $"标签创建失败 — {error}。可能原因: ① 标签已存在(用 --force 更新) ② 颜色格式错误(应为 6 字符 hex)。提示: 用 gh label list 查看已有标签",
            "gh_label_delete" => $"标签删除失败 — {error}。可能原因: ① 标签不存在。提示: 用 gh label list 查看已有标签",
            "gh_label_edit" => $"标签编辑失败 — {error}。可能原因: ① 标签不存在。提示: 用 gh label list 查看已有标签",
            "gh_gist_list" => $"Gist 列表获取失败 — {error}。可能原因: token 缺 gist scope。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_gist_view" => $"Gist 获取失败 — {error}。可能原因: ① Gist ID 不存在 ② token 缺 gist scope。提示: 用 gh gist list 查看可用 Gist ID",
            "gh_gist_create" => $"Gist 创建失败 — {error}。可能原因: ① 文件内容为空 ② token 缺 gist scope。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_gist_delete" => $"Gist 删除失败 — {error}。可能原因: ① Gist ID 不存在 ② token 缺 gist scope。提示: 用 gh gist list 查看可用 Gist ID",
            "gh_gist_edit" => $"Gist 编辑失败 — {error}。可能原因: ① Gist ID 不存在 ② token 缺 gist scope。提示: 用 gh gist list 查看可用 Gist ID",
            "gh_gist_rename" => $"Gist 文件重命名失败 — {error}。可能原因: ① Gist ID 不存在 ② 旧文件名不存在 ③ token 缺 gist scope。提示: 用 gh gist view 查看 Gist 文件列表",
            "gh_repo_gitignore_view" => $"gitignore 模板获取失败 — {error}。可能原因: ① 模板名不存在 ② 模板名大小写错误。提示: 用 gh repo gitignore-list 查看可用模板",
            "gh_repo_license_view" => $"License 获取失败 — {error}。可能原因: ① license key 不存在 ② key 大小写错误。提示: 用 gh repo license-list 查看可用 license",
            "gh_org_view" => $"组织获取失败 — {error}。可能原因: ① 组织名不存在 ② token 无权限访问该组织。提示: 用 gh org list 查看当前用户所属组织",
            "gh_ssh_key_view" => $"SSH Key 获取失败 — {error}。可能原因: ① Key ID 不存在。提示: 用 gh ssh-key list 查看可用 Key ID",
            "gh_gpg_key_view" => $"GPG Key 获取失败 — {error}。可能原因: ① Key ID 不存在。提示: 用 gh gpg-key list 查看可用 Key ID",
            "gh_gpg_key_list" => $"GPG Key 列表获取失败 — {error}。可能原因: token 缺少 admin:gpg_key scope。提示: 到 https://github.com/settings/tokens 更新 token scope 添加 admin:gpg_key 后重新设置 JCC_GITHUB_TOKEN",
            "gh_gpg_key_add" => $"GPG Key 添加失败 — {error}。可能原因: ① key 格式不是 ASCII armored ② token 缺少 admin:gpg_key scope。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_gpg_key_delete" => $"GPG Key 删除失败 — {error}。可能原因: ① Key ID 不存在 ② token 缺少 admin:gpg_key scope。提示: 用 gh gpg-key list 查看可用 Key ID",
            "gh_team_list" => $"团队列表获取失败 — {error}。可能原因: ① 组织名不存在 ② {apiPath} 路径不对(token 缺 read:org scope) ③ 参数是用户名而非组织名。提示: 用 gh org list 查看当前用户所属组织",
            "gh_collaborator_list" => $"协作者列表获取失败 — {error}。可能原因: ① 仓库不存在或无权限 ② 仓库名格式错误(应为 owner/repo)。提示: 用 gh repo view 确认仓库存在",
            "gh_notification_list" => $"通知列表获取失败 — {error}。可能原因: token 缺 notifications scope。提示: 到 https://github.com/settings/tokens 更新 token scope 添加 notifications 后重新设置 JCC_GITHUB_TOKEN",
            "gh_secret_list" => $"Secret 列表获取失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 actions:write scope(fine-grained token 需 secrets 权限)。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_secret_set" => $"Secret 设置失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 actions:write scope ③ 环境名不存在。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_secret_delete" => $"Secret 删除失败 — {error}。可能原因: ① Secret 不存在 ② token 缺 actions:write scope。提示: 用 gh secret list 查看已有 Secret",
            "gh_variable_list" => $"Variable 列表获取失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 actions:write scope(fine-grained token 需 variables 权限)。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_variable_get" => $"Variable 获取失败 — {error}。可能原因: ① Variable 不存在 ② token 缺 actions:write scope。提示: 用 gh variable list 查看已有 Variable",
            "gh_variable_set" => $"Variable 设置失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 actions:write scope。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_variable_delete" => $"Variable 删除失败 — {error}。可能原因: ① Variable 不存在 ② token 缺 actions:write scope。提示: 用 gh variable list 查看已有 Variable",
            "gh_repo_deploy_key_list" => $"Deploy Key 列表获取失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 admin:public_key scope。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_repo_deploy_key_add" => $"Deploy Key 添加失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 admin:public_key scope ③ key 格式错误。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_repo_deploy_key_delete" => $"Deploy Key 删除失败 — {error}。可能原因: ① Key ID 不存在 ② token 缺 admin:public_key scope。提示: 用 gh repo deploy-key-list 查看已有 Key",
            "gh_ruleset_list" => $"规则集列表获取失败 — {error}。可能原因: ① 仓库/组织不存在或无权限 ② token 缺 admin scope。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_ruleset_view" => $"规则集获取失败 — {error}。可能原因: ① 规则集 ID 不存在 ② token 缺 admin scope。提示: 用 gh ruleset list 查看可用规则集",
            "gh_ruleset_check" => $"规则检查失败 — {error}。可能原因: ① 分支不存在 ② token 缺 admin scope。提示: 用 gh branch list 查看可用分支",
            "gh_repo_autolink_list" => $"Autolink 列表获取失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 admin scope。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_repo_autolink_view" => $"Autolink 获取失败 — {error}。可能原因: ① Autolink ID 不存在 ② token 缺 admin scope。提示: 用 gh repo autolink-list 查看已有 Autolink",
            "gh_repo_autolink_create" => $"Autolink 创建失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 admin scope ③ key_prefix/url_template 格式错误。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_repo_autolink_delete" => $"Autolink 删除失败 — {error}。可能原因: ① Autolink ID 不存在 ② token 缺 admin scope。提示: 用 gh repo autolink-list 查看已有 Autolink",
            "gh_codespace_list" => $"Codespace 列表获取失败 — {error}。可能原因: ① token 缺 codespace scope ② fine-grained token 需 codespaces 权限。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_codespace_create" => $"Codespace 创建失败 — {error}。可能原因: ① 仓库不存在或无权限 ② token 缺 codespace:write scope ③ 分支不存在。提示: 到 https://github.com/settings/tokens 更新 token scope",
            "gh_codespace_delete" => $"Codespace 删除失败 — {error}。可能原因: ① Codespace 不存在 ② token 缺 codespace:write scope。提示: 用 gh codespace list 查看可用 Codespace",
            _ => $"{toolName ?? "gh"} 调用失败 — {error}。API 路径: {apiPath}"
        };
    }

    /// <summary>
    /// 检测 GraphQL 响应中的错误 — GraphQL 返回 HTTP 200 但 body 可能包含 {"errors":[...]}
    /// <para>返回 null 表示无错误,返回 string 表示友好的错误消息</para>
    /// </summary>
    private static string? TryExtractGraphQLError(string body) {
        if (!body.Contains("\"errors\"", StringComparison.Ordinal)) return null;
        try {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("errors", out var errorsEl) || errorsEl.ValueKind != JsonValueKind.Array) return null;
            if (errorsEl.GetArrayLength() == 0) return null;
            var sb = new StringBuilder(256);
            sb.AppendLine("GraphQL 查询失败:");
            foreach (var err in errorsEl.EnumerateArray()) {
                var msg = err.TryGetProperty("message", out var msgEl) ? msgEl.GetString() : null;
                var type = err.TryGetProperty("type", out var typeEl) ? typeEl.GetString() : null;
                if (!string.IsNullOrEmpty(type) && type == "INSUFFICIENT_SCOPES")
                    sb.AppendLine($"  [权限不足] {msg}");
                else if (!string.IsNullOrEmpty(type))
                    sb.AppendLine($"  [{type}] {msg}");
                else
                    sb.AppendLine($"  {msg}");
            }
            sb.AppendLine("提示: 若为权限不足,请到 https://github.com/settings/tokens 更新 token scope 后重新设置 JCC_GITHUB_TOKEN");
            return sb.ToString();
        } catch (Exception ex) { GitHubToolFallback.Record("try_extract_graph_q_l_error", "null", ex); return null; }
    }

    /// <summary>
    /// 检测 GraphQL 响应错误并返回 Fail ToolResult — 无错误时返回 null
    /// </summary>
    private static ToolResult? CheckGraphQLError(string body) {
        var error = TryExtractGraphQLError(body);
        return error is null ? null : Fail(error);
    }

    /// <summary>
    /// verbosity 三档输出模板 — 调 API 取数据,按 verbosity 决定输出格式
    /// <para>缓存由 CacheGitHubApiClient 装饰器统一处理,此处只管输出格式</para>
    /// <para>verbosity: 0=gh风格人类可读(默认) 1=精简JSON 2=完整JSON</para>
    /// </summary>
    private async Task<ToolResult> GetOrFetchWithCacheAsync(
        IGitHubApiClient client, string apiPath, int? verbosity,
        string? json_fields, Func<string, string> summarize, string? compactFields,
        CancellationToken ct, string? jq = null, int? skipLines = null, int? startLine = null, string? toolName = null) {
        var result = await client.SendAsync(HttpMethod.Get, apiPath, ct: ct).ConfigureAwait(false);
        if (!result.Success) return Fail(EnrichApiError(result.Error, toolName, apiPath));
        return Ok(FormatGhOutput(result.Body, verbosity, json_fields, summarize, compactFields, jq, skipLines, startLine, toolName));
    }

    /// <summary>
    /// JSON 字段过滤 — 从 JSON 中只提取指定字段(逗号分隔),支持数组和 search API 包装格式
    /// <para>用于 --json 参数: gh pr list --json number,title,url → [{"number":1,"title":"x","url":"y"}]</para>
    /// <para>数组: 过滤每个元素; 对象有 items 数组: 过滤 items; 对象无 items: 过滤自身</para>
    /// </summary>
    /// <param name="json">原始 JSON 字符串</param>
    /// <param name="fields">逗号分隔的字段名列表</param>
    /// <returns>只包含指定字段的 JSON 字符串;解析失败回退原始 json</returns>
    private static string FilterJsonFields(string json, string fields) {
        try {
            using var doc = JsonDocument.Parse(json);
            var fieldList = fields.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var resolution = new FieldResolution { Fields = new bool[fieldList.Length] };
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) {
                WriteFilteredElement(writer, doc.RootElement, fieldList, ref resolution);
                writer.Flush();
            }
            // 一个字段都没匹配上 = 参数写错（或该字段只有 GraphQL 才有），不能静默返回 {} / [{}]。
            // 实测踩坑：`pr view --json mergedAt` 曾返回 `{}`，使用者会误判成"这个 PR 没有合并信息"。
            // 空数组没有对象可解析，字段名对错无从判断 —— 那种情况照旧返回 []，不报错。
            if (resolution.Objects > 0 && fieldList.Length > 0 && Array.IndexOf(resolution.Fields, true) < 0)
                throw new UnknownJsonFieldException(fields, json);
            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        } catch (UnknownJsonFieldException) {
            throw;  // 参数错误要透到 CLI 层转退出码 2，不能被下面的宽容回退吞掉
        } catch (Exception ex) { return GitHubToolFallback.RawJson("filter_json_fields", json, ex); }
    }

    /// <summary>
    /// --json 字段解析统计 — <see cref="Fields"/> 按请求下标记录"至少命中过一次"，
    /// <see cref="Objects"/> 记录实际解析到的对象数（空数组时不计，用于区分"字段写错"与"本来没数据"）。
    /// </summary>
    private struct FieldResolution {
        /// <summary>每个请求字段是否至少命中一次。</summary>
        public bool[] Fields;
        /// <summary>解析到的对象数量。</summary>
        public int Objects;
    }

    /// <summary>
    /// 递归写入过滤后的 JSON 元素
    /// <para><paramref name="resolved"/> 按字段下标累计"至少命中过一次"，用于判断整份 JSON 是否全字段落空</para>
    /// </summary>
    private static void WriteFilteredElement(Utf8JsonWriter writer, JsonElement element, string[] fields, ref FieldResolution resolution) {
        if (element.ValueKind == JsonValueKind.Array) {
            writer.WriteStartArray();
            foreach (var item in element.EnumerateArray()) {
                WriteFilteredElement(writer, item, fields, ref resolution);
            }
            writer.WriteEndArray();
        } else if (element.ValueKind == JsonValueKind.Object) {
            var arrayProp = FindArrayProperty(element);
            if (arrayProp is not null) {
                writer.WriteStartArray();
                foreach (var item in element.GetProperty(arrayProp).EnumerateArray()) {
                    WriteFilteredObject(writer, item, fields, ref resolution);
                }
                writer.WriteEndArray();
            } else {
                WriteFilteredObject(writer, element, fields, ref resolution);
            }
        } else {
            element.WriteTo(writer);
        }
    }

    /// <summary>
    /// 查找对象中的列表数组属性 — 优先 items,其次 workflows/workflow_runs/secrets/variables/releases/labels/runs 等已知包装属性
    /// </summary>
    private static readonly string[] ArrayPropertyCandidates = ["items", "workflows", "workflow_runs", "secrets", "variables", "releases", "labels", "runs", "issues", "pulls", "jobs", "check_runs", "actions_caches", "codespaces", "branches", "teams", "keys", "autolinks", "milestones", "notifications", "repositories", "topics", "collaborators", "assignees", "reviewers", "events", "comments", "reviews", "statuses", "deployments", "tags", "contents", "commits", "hooks", "installations", "permissions"];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string? FindArrayProperty(JsonElement element) {
        // search API 包装: {"total_count": N, "incomplete_results": false, "items": [...], ...} — 有 total_count 就是 search 包装
        if (element.TryGetProperty("items", out var itemsProp) && itemsProp.ValueKind == JsonValueKind.Array
            && element.TryGetProperty("total_count", out _))
            return "items";
        foreach (var name in ArrayPropertyCandidates) {
            if (element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Array) {
                // list API 包装: {"total_count": N, "items": [...]} — 属性少(<=3)
                // detail API: {"url":..., "id":..., "number":..., "labels":[...], ...} — 属性多(>3)
                var propCount = 0;
                foreach (var _ in element.EnumerateObject()) propCount++;
                if (propCount <= 3) return name;
            }
        }
        return null;
    }

    /// <summary>
    /// 写入过滤后的 JSON 对象 — 只包含指定字段
    /// <para>字段解析顺序：原样 → 结构别名（headRefName→head.ref / mergeCommit→{"oid"}）→ camelCase→snake_case，
    /// 后两步让系统 gh 文档里的 --json 字段名（mergedAt/headSha/displayTitle…）在 REST 响应上也能命中。</para>
    /// </summary>
    private static void WriteFilteredObject(Utf8JsonWriter writer, JsonElement element, string[] fields, ref FieldResolution resolution) {
        writer.WriteStartObject();
        resolution.Objects++;
        for (var i = 0; i < fields.Length; i++) {
            var field = fields[i];
            // PR 的 REST state 对 merged/closed 都返回 closed；系统 gh 的 --json state 返回 MERGED。
            // 不归一化会让 `--json state` 与摘要/实际状态互相矛盾。
            if (field.Equals("state", StringComparison.OrdinalIgnoreCase) && IsMergedPr(element)) {
                writer.WritePropertyName(field);
                writer.WriteStringValue("MERGED");
                resolution.Fields[i] = true;
                continue;
            }
            if (element.TryGetProperty(field, out var value)) {
                writer.WritePropertyName(field);
                value.WriteTo(writer);
                resolution.Fields[i] = true;
                continue;
            }
            // mergeCommit 在系统 gh 里是对象 {oid}，REST 只有 merge_commit_sha 字符串 — 包一层保持形状一致
            if (field.Equals("mergeCommit", StringComparison.OrdinalIgnoreCase)
                && element.TryGetProperty("merge_commit_sha", out var sha) && sha.ValueKind == JsonValueKind.String
                && !string.IsNullOrEmpty(sha.GetString())) {
                writer.WritePropertyName(field);
                writer.WriteStartObject();
                writer.WriteString("oid", sha.GetString());
                writer.WriteEndObject();
                resolution.Fields[i] = true;
                continue;
            }
            if (TryResolveFlattenedAlias(element, field, out var flattened)) {
                writer.WritePropertyName(field);
                flattened.WriteTo(writer);
                resolution.Fields[i] = true;
                continue;
            }
            if (TryResolveSnakeCaseAlias(element, field, out var snakeCased)) {
                writer.WritePropertyName(field);
                snakeCased.WriteTo(writer);
                resolution.Fields[i] = true;
            }
        }
        writer.WriteEndObject();
    }

    /// <summary>
    /// gh CLI 平铺字段别名解析 — 系统 gh CLI 用 --json headRefName 时从嵌套 head.ref 提取并平铺输出
    /// <para>映射: headRefName→head.ref, headRefOid→head.sha, baseRefName→base.ref, baseRefOid→base.sha</para>
    /// <para>简单别名: databaseId→id, nameWithOwner→full_name, isDraft→draft, url→html_url, author→user</para>
    /// <para>run 命令: number→run_number（PR/Issue 有自己的 number，原样匹配优先，不会冲突）</para>
    /// <para>宽容: 字段名忽略大小写，匹配 gh CLI 习惯</para>
    /// </summary>
    private static bool TryResolveFlattenedAlias(JsonElement element, string field, out JsonElement value) {
        value = default;
        if (field.Equals("databaseId", StringComparison.OrdinalIgnoreCase))
            return element.TryGetProperty("id", out value);
        if (field.Equals("nameWithOwner", StringComparison.OrdinalIgnoreCase))
            return element.TryGetProperty("full_name", out value);
        if (field.Equals("isDraft", StringComparison.OrdinalIgnoreCase))
            return element.TryGetProperty("draft", out value);
        if (field.Equals("url", StringComparison.OrdinalIgnoreCase) && !element.TryGetProperty("url", out value))
            return element.TryGetProperty("html_url", out value);
        if (field.Equals("author", StringComparison.OrdinalIgnoreCase))
            return element.TryGetProperty("user", out value);
        if (field.Equals("number", StringComparison.OrdinalIgnoreCase))
            return element.TryGetProperty("run_number", out value);
        string parent, child;
        if (field.Equals("headRefName", StringComparison.OrdinalIgnoreCase)) { parent = "head"; child = "ref"; }
        else if (field.Equals("headRefOid", StringComparison.OrdinalIgnoreCase)) { parent = "head"; child = "sha"; }
        else if (field.Equals("baseRefName", StringComparison.OrdinalIgnoreCase)) { parent = "base"; child = "ref"; }
        else if (field.Equals("baseRefOid", StringComparison.OrdinalIgnoreCase)) { parent = "base"; child = "sha"; }
        else return false;
        return element.TryGetProperty(parent, out var p) && p.TryGetProperty(child, out value);
    }

    /// <summary>
    /// camelCase → snake_case 兜底解析 — 系统 gh 的 --json 字段几乎都是 camelCase，而 REST 响应是 snake_case。
    /// <para>没有这一步，<c>--json mergedAt / headSha / displayTitle</c> 这类"照文档写"的调用会静默拿到空对象。</para>
    /// </summary>
    private static bool TryResolveSnakeCaseAlias(JsonElement element, string field, out JsonElement value) {
        value = default;
        var snakeCase = ToSnakeCase(field);
        return snakeCase.Length != field.Length && element.TryGetProperty(snakeCase, out value);
    }

    /// <summary>
    /// camelCase/PascalCase → snake_case — 连续大写按首字母断词（headSHA→head_sha），数字前不断词。
    /// </summary>
    private static string ToSnakeCase(string name) {
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++) {
            var c = name[i];
            if (!char.IsUpper(c)) { sb.Append(c); continue; }
            var prevIsLowerOrDigit = i > 0 && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]));
            var nextIsLower = i + 1 < name.Length && char.IsLower(name[i + 1]);
            if (i > 0 && (prevIsLowerOrDigit || nextIsLower)) sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>判断 PR 对象是否已合并 — detail 用 merged，list/search 用 merged_at</summary>
    private static bool IsMergedPr(JsonElement element) {
        if (element.ValueKind != JsonValueKind.Object) return false;
        if (element.TryGetProperty("merged", out var merged) && merged.ValueKind == JsonValueKind.True) return true;
        return element.TryGetProperty("merged_at", out var mergedAt)
            && mergedAt.ValueKind == JsonValueKind.String
            && !string.IsNullOrEmpty(mergedAt.GetString());
    }

    /// <summary>
    /// 精简 PR JSON 输出 — 提取关键字段构建人类可读文本
    /// </summary>
    private static string SummarizePr(string json) {
        try {
            var pr = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.PrDetailResponse);
            if (pr is null) return json;
            var sb = new StringBuilder(512);
            var mergeable = pr.Mergeable?.ToString() ?? "unknown";
            var state = pr.Merged ? "merged" : pr.State;
            sb.AppendLine($"PR #{pr.Number}: {pr.Title}");
            sb.AppendLine($"状态: {state}{(pr.Draft ? " (draft)" : "")} (mergeable: {mergeable}, mergeable_state: {pr.MergeableState ?? ""})");
            sb.AppendLine($"作者: {pr.User?.Login ?? ""}");
            sb.AppendLine($"分支: {pr.Head?.Ref ?? ""} → {pr.Base?.Ref ?? ""}");
            sb.AppendLine($"变更: +{pr.Additions} -{pr.Deletions} ({pr.ChangedFiles} files)");
            sb.Append($"URL: {pr.HtmlUrl ?? ""}");
            return sb.ToString();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_pr", json, ex); }
    }

    /// <summary>
    /// 精简 Issue JSON 输出 — 提取关键字段构建人类可读文本
    /// </summary>
    private static string SummarizeIssue(string json) {
        try {
            var issue = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.IssueDetailResponse);
            if (issue is null) return json;
            var sb = new StringBuilder(512);
            var labels = string.Join(", ", issue.Labels.Select(l => l.Name));
            sb.AppendLine($"Issue #{issue.Number}: {issue.Title}");
            sb.AppendLine($"状态: {issue.State}");
            sb.AppendLine($"作者: {issue.User?.Login ?? ""}");
            if (!string.IsNullOrEmpty(labels)) sb.AppendLine($"标签: {labels}");
            sb.AppendLine($"创建: {issue.CreatedAt ?? ""}");
            sb.Append($"URL: {issue.HtmlUrl ?? ""}");
            return sb.ToString();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_issue", json, ex); }
    }

    /// <summary>
    /// 精简 Repo JSON 输出 — 提取关键字段构建人类可读文本
    /// </summary>
    private static string SummarizeRepo(string json) {
        try {
            var repo = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.RepoDetailResponse);
            if (repo is null) return json;
            var sb = new StringBuilder(512);
            sb.AppendLine($"仓库: {repo.FullName}");
            sb.AppendLine($"可见性: {(repo.Private ? "private" : "public")}");
            sb.AppendLine($"默认分支: {repo.DefaultBranch ?? ""}");
            sb.AppendLine($"Stars: {repo.StargazersCount}, Forks: {repo.ForksCount}");
            sb.Append($"URL: {repo.HtmlUrl ?? ""}");
            return sb.ToString();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_repo", json, ex); }
    }

    /// <summary>
    /// 精简 PR 列表 JSON — 表格格式(number, state, title, author, branch head→base)，兼容 pulls API 数组和 search API {items} 格式
    /// </summary>
    private static string SummarizePrList(string json) {
        try {
            List<PrListItemResponse>? prs;
            try {
                prs = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.ListPrListItemResponse);
            } catch (JsonException) {
                var wrapper = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.PrListItemsResponse);
                prs = wrapper?.Items;
            }
            if (prs is null) return json;
            var sb = new StringBuilder(512);
            sb.AppendLine("PR#\t状态\t标题\t作者\t分支");
            foreach (var pr in prs) {
                var branch = FormatPrBranch(pr);
                // REST 的 state 只有 open/closed，"已合并"要看 merged_at —— 否则合并后的 PR 显示成 closed
                var stateText = pr.MergedAt is not null ? "merged" : pr.State;
                sb.AppendLine($"{pr.Number}\t{stateText}\t{pr.Title}\t{pr.User?.Login ?? ""}\t{branch}");
            }
            return sb.ToString();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_pr_list", json, ex); }
    }

    /// <summary>PR 分支列文案 — head→base（同分支省箭头；引用缺失回退空串——search API 精简响应无 head/base）。</summary>
    private static string FormatPrBranch(PrListItemResponse pr) {
        var head = pr.Head?.Ref ?? string.Empty;
        var @base = pr.Base?.Ref ?? string.Empty;
        if (head.Length == 0 && @base.Length == 0) {
            return string.Empty;
        }

        return head == @base || @base.Length == 0 ? head : $"{head}→{@base}";
    }

    /// <summary>
    /// 精简 Issue 列表 JSON — 表格格式(number, state, title, author)
    /// </summary>
    private static string SummarizeIssueList(string json) {
        try {
            List<IssueListItemResponse>? issues;
            try {
                issues = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.ListIssueListItemResponse);
            } catch (JsonException) {
                var wrapper = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.IssueListItemsResponse);
                issues = wrapper?.Items;
            }
            if (issues is null) return json;
            var sb = new StringBuilder(512);
            sb.AppendLine("Issue#\t状态\t标题\t作者");
            foreach (var issue in issues) sb.AppendLine($"{issue.Number}\t{issue.State}\t{issue.Title}\t{issue.User?.Login ?? ""}");
            return sb.ToString();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_issue_list", json, ex); }
    }



    /// <summary>
    /// 将源 JsonElement 的指定属性原样复制到 Utf8JsonWriter — AOT 友好(无反射/emit)
    /// </summary>
    private static void CopyProperty(JsonElement source, Utf8JsonWriter writer, string name) {
        if (source.TryGetProperty(name, out var value)) {
            writer.WritePropertyName(name);
            writer.WriteRawValue(value.GetRawText());
        }
    }

    /// <summary>
    /// 解析 owner/repo — 优先用 repo 参数，否则从 git remote origin 推断（ADR 0073）
    /// </summary>
    private async Task<(string owner, string repo)?> ResolveOwnerRepoAsync(string? repo, string? workingDir, CancellationToken ct) {
        if (!string.IsNullOrWhiteSpace(repo)) {
            var parsed = ParseGitHubRepoRef(repo);
            if (parsed is not null) return parsed;
        }
        if (_git is null) return null;
        var gitResult = await _git.ExecuteAsync("remote get-url origin", workingDir, ct).ConfigureAwait(false);
        if (!gitResult.Success || string.IsNullOrWhiteSpace(gitResult.Output)) return null;
        return ParseGitHubRemoteUrl(gitResult.Output.Trim());
    }

    /// <summary>
    /// 解析 "owner/repo" 格式
    /// </summary>
    private static (string owner, string repo)? ParseGitHubRepoRef(string repo) {
        if (repo.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            || repo.StartsWith("git@", StringComparison.OrdinalIgnoreCase)
            || repo.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
            return ParseGitHubRemoteUrl(repo);
        var parts = repo.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        var owner = parts[0];
        var repoName = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1];
        return (owner, repoName);
    }

    /// <summary>
    /// 解析 GitHub remote URL — 支持 https://github.com/owner/repo.git、git@github.com:owner/repo.git 和 ssh://git@host:port/owner/repo.git
    /// </summary>
    internal static (string owner, string repo)? ParseGitHubRemoteUrl(string url) {
        if (string.IsNullOrEmpty(url)) return null;
        string path;
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)) {
            var uri = new Uri(url);
            path = uri.AbsolutePath.TrimStart('/');
        } else if (url.Contains('@')) {
            var colonIdx = url.IndexOf(':');
            if (colonIdx < 0) return null;
            path = url[(colonIdx + 1)..];
        } else return null;

        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path[..^4];
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        if (string.IsNullOrEmpty(parts[0]) || string.IsNullOrEmpty(parts[1])) return null;
        return (parts[0], parts[1]);
    }
}