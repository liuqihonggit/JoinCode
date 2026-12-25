namespace McpToolDispatch;

/// <summary>
/// GitHub API 通用调用工具 — 直调 GitHub REST API（ADR 0073）
/// <para>替代原 gh api 子命令包装，不再起 gh 子进程</para>
/// <para>支持 --jq: 简易 jq 子集表达式筛选（.field, [], select, {key: .field}, | 管道）</para>
/// <para>避坑3: 优先用专用工具(gh_pr_view 等),此工具用于无专用工具的 API 调用</para>
/// </summary>
public partial class GitHubToolHandlers {
    /// <summary>
    /// 通用 GitHub REST API 调用 — 直调 api.github.com，输出完整 JSON（截断到 max_lines 行）
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhApi, "通用 GitHub REST API 调用(直调 api.github.com,输出完整 JSON)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhApiAsync(
        [McpToolParameter("API 路径(如 repos/owner/repo/issues)", Required = true)] string path,
        [McpToolParameter("HTTP 方法(GET/POST/PATCH/PUT/DELETE,默认 GET,path 为 graphql 时默认 POST)", Required = false)] string? method = null,
        [McpToolParameter("请求体 JSON(可选,POST/PATCH/PUT 用)", Required = false)] string? body = null,
        [McpToolParameter("请求体 JSON 文件路径(可选,读取文件内容作为 body,彻底绕开命令行转义问题)", Required = false)] string? body_file = null,
        [McpToolParameter("查询参数(可选,格式 key=value,多个用逗号分隔)", Required = false)] string? fields = null,
        [McpToolParameter("jq 表达式(可选,筛选结果。支持 .field/.field.sub/[]/select(.f==\"v\" or .g==\"w\")/{k: .f}/| 管道)", Required = false)] string? jq = null,
        [McpToolParameter("是否分页(默认 false,结果多时启用)", Required = false)] bool? paginate = null,
        [McpToolParameter("最大输出行数(默认 500,超出截断)", Required = false)] int? max_lines = null,
        [McpToolParameter("工作目录(可选,REST API 直调时忽略,保留兼容性)", Required = false)] string? working_dir = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) {
            return ToolResultBuilder.Error().WithText("GitHub REST API 客户端未配置（IGitHubApiClient 未注入，请检查 DI 注册）").Build();
        }

        if (!string.IsNullOrWhiteSpace(body_file) && !_fs.FileExists(body_file)) {
            _logger?.LogWarning("body_file 指定的文件不存在: {FilePath}", body_file);
            return Fail("body_file 指定的文件不存在或无法读取");
        }

        var isGraphQL = path.Equals("graphql", StringComparison.OrdinalIgnoreCase);
        var httpMethod = string.IsNullOrWhiteSpace(method)
            ? (isGraphQL ? HttpMethod.Post : HttpMethod.Get)
            : new HttpMethod(method.ToUpperInvariant());
        var resolvedBody = await ResolveRequestBodyAsync(body, body_file).ConfigureAwait(false);

        // 非 GET 请求: --fields 转为 JSON body(如果 body 未指定), 因为系统 gh CLI 的 -f/--field 是添加到 request body
        // GET 请求: --fields 作为 query params(原有行为)
        IReadOnlyDictionary<string, string>? query = null;
        if (httpMethod != HttpMethod.Get && string.IsNullOrEmpty(resolvedBody) && !string.IsNullOrWhiteSpace(fields)) {
            resolvedBody = FieldsToJsonBody(fields);
        } else {
            query = EnsurePerPageForListEndpoint(ParseFieldsToQuery(fields), httpMethod, path);
        }
        var cleanPath = UndoMsysPathConversion(path);
        if (cleanPath.Contains("{owner}", StringComparison.OrdinalIgnoreCase)
            || cleanPath.Contains("{repo}", StringComparison.OrdinalIgnoreCase)) {
            var resolvedRepo = await ResolveOwnerRepoAsync(common?.Repo, working_dir ?? common?.WorkingDir, cancellationToken).ConfigureAwait(false);
            if (resolvedRepo is null)
                return Fail("路径包含 {owner}/{repo} 占位符，但无法解析当前仓库。可能原因: ① 未传 --repo owner/repo ② 当前目录不是 git 仓库。提示: 用 --repo owner/repo 指定仓库，或在仓库目录执行");
            var (placeholderOwner, placeholderRepo) = resolvedRepo.Value;
            cleanPath = cleanPath
                .Replace("{owner}", placeholderOwner, StringComparison.OrdinalIgnoreCase)
                .Replace("{repo}", placeholderRepo, StringComparison.OrdinalIgnoreCase);
        }
        var result = await _apiClient.SendAsync(httpMethod, cleanPath, resolvedBody, query, paginate == true, cancellationToken).ConfigureAwait(false);
        if (!result.Success) {
            // 纵深防御：GitHub REST 没有 DELETE .../auto-merge 端点（只有 PUT 启用），禁用只能走 GraphQL。
            // 用户/AI 习惯用 gh api -X DELETE（ADR 0073 直调），命中 404 时自动降级 GraphQL mutation，
            // 无需人肉切换端点 —— 一个做不好就自动轮下一个。
            if (httpMethod == HttpMethod.Delete && result.StatusCode == 404
                && cleanPath.Contains("auto-merge", StringComparison.OrdinalIgnoreCase)
                && await TryDisableAutoMergeFallbackAsync(_apiClient, cleanPath, cancellationToken).ConfigureAwait(false) is { } fallback)
                return fallback;
            // 写方法 404 的成对判据（TASK134 C1）：body 在本机被 wrapper 改写，documentation_url 不可见；
            // 改用「同路径 GET 是否成功」区分「资源不存在」与「写方法被网络层拦截」。
            // 两个状态码都是工具层直接拿到，不经过 wrapper 改写 —— 避免上次单测绿真机无效的坑。
            var writeProbeSucceeded = false;
            if (result.StatusCode == 404 && httpMethod != HttpMethod.Get && IsProbeableResourcePath(cleanPath)) {
                try {
                    var probe = await _apiClient.SendAsync(HttpMethod.Get, cleanPath, query: query, ct: cancellationToken).ConfigureAwait(false);
                    writeProbeSucceeded = probe.Success;
                } catch (Exception ex) {
                    _logger?.LogDebug(ex, "写方法 404 的 GET 探测失败，按原提示返回: {Path}", cleanPath);
                }
            }
            return Fail(BuildApiErrorHint(cleanPath, result.StatusCode, result.Error, writeProbeSucceeded));
        }

        var output = string.IsNullOrWhiteSpace(jq)
            ? result.Body
            : EvaluateJqOrThrow(result.Body, jq);
        var maxLines = max_lines ?? 500;
        var truncated = TruncateLines(output, maxLines);
        return Ok(truncated);
    }

    /// <summary>
    /// 解析请求体 — 优先 body_file,其次 body,并对 body 做宽容 JSON 修复
    /// <para>body_file 从文件读取,彻底绕开 PowerShell/Shell 命令行转义问题(推荐)</para>
    /// <para>body 直接传 JSON 字符串,可能被 Shell 转义破坏,通过 LlmJsonHelper.RepairJson 统一修复</para>
    /// <para>返回 null 表示 body_file 指定但文件不可读</para>
    /// </summary>
    private async Task<string?> ResolveRequestBodyAsync(string? body, string? body_file) {
        if (!string.IsNullOrWhiteSpace(body_file)) {
            if (!_fs.FileExists(body_file)) {
                _logger?.LogWarning("body_file 指定的文件不存在: {FilePath}", body_file);
                return null;
            }
            return await _fs.ReadAllText(body_file).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(body)) {
            return null;
        }

        var trimmed = body.Trim();
        try {
            using var _ = JsonDocument.Parse(trimmed);
            return trimmed;
        } catch (JsonException) {
            var repairResult = LlmJsonHelper.RepairJson(body, _logger);
            return repairResult.Success ? repairResult.RepairedJson : trimmed;
        }
    }

    /// <summary>
    /// 解析 fields 字符串(key=value,逗号分隔)为查询参数字典 — 逗号分割时跳过花括号/引号内的逗号(支持 GraphQL 查询)
    /// </summary>
    private static IReadOnlyDictionary<string, string>? ParseFieldsToQuery(string? fields)
        => ParseFieldPairs(fields)?.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// 将 fields(key=value,逗号分隔)转为 JSON body — 用于非 GET 请求的系统 gh CLI 兼容
    /// <para>系统 gh CLI 的 -f/--field 将 key=value 添加到 request body(非 GET), 不是 query param</para>
    /// <para>AI 习惯用 --fields state=open 做 PATCH 请求, jcc 应自动转为 {"state":"open"} body</para>
    /// </summary>
    private static string FieldsToJsonBody(string fields)
        => JsonSerializer.Serialize(ParseFieldPairs(fields) ?? new Dictionary<string, string>(), GitHubApiJsonContext.Safe.DictionaryStringString);

    /// <summary>
    /// 解析 fields 字符串为 key=value 对列表 — 智能分割逗号(跳过花括号/引号内的逗号,支持 GraphQL 查询含逗号)
    /// </summary>
    private static Dictionary<string, string>? ParseFieldPairs(string? fields) {
        if (string.IsNullOrWhiteSpace(fields)) return null;
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        var span = fields.AsSpan();
        while (!span.IsEmpty) {
            var commaIdx = FindFieldSeparator(span);
            var pair = commaIdx < 0 ? span : span[..commaIdx];
            span = commaIdx < 0 ? default : span[(commaIdx + 1)..];
            if (pair.IsEmpty) continue;
            var eqIdx = pair.IndexOf('=');
            if (eqIdx > 0 && eqIdx < pair.Length - 1) {
                var key = pair[..eqIdx].Trim().ToString();
                var value = pair[(eqIdx + 1)..].Trim().ToString();
                dict[key] = value;
            }
        }
        return dict.Count == 0 ? null : dict;
    }

    /// <summary>查找字段分隔逗号位置 — 跳过花括号{}和引号""内的逗号(支持 GraphQL 查询含逗号)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FindFieldSeparator(ReadOnlySpan<char> span) {
        var braceDepth = 0;
        var inString = false;
        for (var i = 0; i < span.Length; i++) {
            var c = span[i];
            if (c == '"') inString = !inString;
            else if (inString) continue;
            else if (c == '{') braceDepth++;
            else if (c == '}') braceDepth--;
            else if (c == ',' && braceDepth == 0) return i;
        }
        return -1;
    }

    /// <summary>
    /// GET 列表端点自动加 per_page=100 — 单个资源端点(以数字 ID 结尾)不加,避免 404
    /// </summary>
    private static IReadOnlyDictionary<string, string>? EnsurePerPageForListEndpoint(IReadOnlyDictionary<string, string>? query, HttpMethod method, string path) {
        if (method != HttpMethod.Get || (query is not null && query.ContainsKey("per_page"))) return query;
        var lastSlash = path.LastIndexOf('/');
        var lastSegment = lastSlash >= 0 ? path.AsSpan(lastSlash + 1).TrimEnd('/') : path.AsSpan().TrimEnd('/');
        if (lastSegment.IsEmpty || char.IsDigit(lastSegment[0])) return query;
        var q = new Dictionary<string, string>(StringComparer.Ordinal);
        if (query is not null) foreach (var kvp in query) q[kvp.Key] = kvp.Value;
        q["per_page"] = "100";
        return q;
    }

    /// <summary>
    /// 可探测的资源型路径 — 写方法 404 时对其发同路径 GET 判断资源是否存在。
    /// 排除 graphql（POST 到端点本身，GET 无意义）与 auto-merge（其 404 有专属语义提示）。
    /// </summary>
    private static bool IsProbeableResourcePath(string path)
        => !path.Equals("graphql", StringComparison.OrdinalIgnoreCase)
           && !path.Contains("auto-merge", StringComparison.OrdinalIgnoreCase)
           && path.StartsWith("repos/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 构建 API 错误诱导提示 — 根据端点模式 + 状态码给出"为什么失败 + 接下来怎么做"
    /// <para>原则(AGENTS.md 错误提示必须有诱导方式): 禁止纯拒绝无引导,否则 AI 不知道错误含义会换命令尝试</para>
    /// <para>writeProbeSucceeded: 写方法 404 时同路径 GET 是否成功 —— 成功说明资源存在、写方法被拦（TASK134 C1）</para>
    /// </summary>
    private static string BuildApiErrorHint(string path, int statusCode, string originalError, bool writeProbeSucceeded = false) {
        var hint = (statusCode, path) switch {
            (404, var p) when p.Contains("auto-merge", StringComparison.OrdinalIgnoreCase)
                => "404 Not Found — 可能原因: ① 仓库 Settings → General → Pull Requests 未勾选 Allow auto-merge ② PR 不存在 ③ 端点路径错误。建议: 启用用 gh_pr_merge <n> --auto_merge（GraphQL enablePullRequestAutoMerge）；禁用用 gh_pr_merge <n> --disable_auto（REST 无 DELETE 端点，gh api -X DELETE 命中 404 时本工具已自动降级 GraphQL）",
            (404, var p) when writeProbeSucceeded
                => $"404 Not Found — 同路径 GET 成功（资源存在），但写方法被拒。可能原因: 本机网络层拦截 REST 写方法（GET 正常、写方法被伪装 404）。建议: 改走 GraphQL POST（端点 graphql，mutation），或换用专用 gh 命令（如 gh_branch_sync_protection）。路径: {p}",
            (404, var p) when p.StartsWith("repos/", StringComparison.OrdinalIgnoreCase) && p.Count(c => c == '/') >= 2
                => $"404 Not Found — 可能原因: ① 仓库不存在或无权限 ② 端点路径错误。同路径 GET 也未找到资源。路径: {p}",
            (403, var p) when p.Contains("/merge", StringComparison.OrdinalIgnoreCase)
                => "403 Forbidden — 可能原因: ① 分支保护规则未满足(required checks 未通过/未匹配) ② Token 缺少 repo scope ③ 需 admin 强制合并。建议: gh pr checks 查 CI 状态, 或 gh_branch_sync_protection 同步 check 名",
            (403, _)
                => "403 Forbidden — 可能原因: ① Token 缺少所需 scope ② Rate limit 触发 ③ 资源无权限",
            (422, _)
                => $"422 Unprocessable Entity — 请求体格式错误或字段值非法。GitHub 返回: {originalError}\n提示: 用 --body 传完整 JSON 对象, 或用 --fields key=value 自动转为 JSON body(非 GET 请求)",
            (401, _)
                => "401 Unauthorized — Token 无效或已过期, 请检查 JCC_GITHUB_TOKEN / GITHUB_TOKEN 环境变量",
            _ => $"{statusCode} — {originalError}"
        };
        return hint;
    }

    /// <summary>
    /// auto-merge 禁用自动降级 — REST DELETE .../auto-merge 命中 404 后，改走 GraphQL disablePullRequestAutoMerge。
    /// <para>为何不在主路径直接用 GraphQL: gh api 是通用端点代理，先忠实转发用户给定方法；仅当 DELETE+auto-merge+404
    /// 这一确定语义时降级，避免改变其他端点行为（纵深防御 L1，ADR 0036）。</para>
    /// <para>返回 null 表示路径不是 pulls/{n}/auto-merge，交回原错误提示处理。</para>
    /// </summary>
    private async Task<ToolResult?> TryDisableAutoMergeFallbackAsync(IGitHubApiClient client, string path, CancellationToken ct) {
        // 期望形如 repos/{owner}/{repo}/pulls/{number}/auto-merge
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 6
            || !parts[0].Equals("repos", StringComparison.OrdinalIgnoreCase)
            || !parts[3].Equals("pulls", StringComparison.OrdinalIgnoreCase)
            || !parts[5].Contains("auto-merge", StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(parts[4], out _)) return null;

        var owner = parts[1];
        var repo = parts[2];
        var number = parts[4];
        _logger?.LogInformation("[gh] auto-merge REST DELETE 返回 404，自动降级 GraphQL disablePullRequestAutoMerge: {Path}", path);

        var (nodeId, nodeErr) = await GetPrNodeIdAsync(client, owner, repo, number, ct).ConfigureAwait(false);
        if (nodeErr is not null) return Fail($"自动降级 GraphQL 失败（获取 PR node_id）: {nodeErr}");

        var graphqlBody = $$"""{"query":"mutation { disablePullRequestAutoMerge(input: {pullRequestId: \"{{nodeId}}\"}) { pullRequest { number } } }"}""";
        var gql = await client.SendAsync(HttpMethod.Post, "graphql", graphqlBody, ct: ct).ConfigureAwait(false);
        if (CheckGraphQLError(gql.Body) is { } gqlErr) return gqlErr;
        if (!gql.Success) return Fail($"自动降级 GraphQL 失败: {gql.Error}");
        return Ok($"已为 PR {number} 禁用 auto-merge（REST DELETE 端点不存在，已自动降级 GraphQL disablePullRequestAutoMerge）");
    }

    // API 顶层路径段来自 resources/tools/gh_cli.yml，由 GhAliasData 解析并冻结。

    private static string UndoMsysPathConversion(string path) {
        if (path.Length < 3 || !char.IsLetter(path[0]) || path[1] != ':')
            return path.TrimStart('/');

        var segments = path.Replace('\\', '/').Split('/');
        for (var i = 0; i < segments.Length; i++) {
            if (GhAliasData.Default.ApiTopSegments.Contains(segments[i])) {
                return string.Join('/', segments.AsSpan(i));
            }
        }
        return path.TrimStart('/');
    }
}