namespace McpToolDispatch;

public partial class GitHubToolHandlers {
    /// <summary>
    /// 列出 Discussion — 调 GraphQL 查询 repository.discussions
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionList, "列出 Discussion(GraphQL)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhDiscussionListAsync(
        [McpToolParameter(WellKnownParam.Limit)] int? limit = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var first = Math.Min(limit ?? 30, 100);
            var graphql = BuildGraphQL($"query{{repository(owner:\"{owner}\",name:\"{repoName}\"){{discussions(first:{first}){{nodes{{number title author{{login}} category{{name}} createdAt}}}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            if (!result.Success) return Fail(result.Error);
            return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeDiscussionList, "number,title,author,category,createdAt", common?.Jq, common?.SkipLines, common?.StartLine, "gh_discussion_list"));
        }).ConfigureAwait(false);

    /// <summary>精简 Discussion 列表 — 表格格式(number, title, author, category)</summary>
    private static string SummarizeDiscussionList(string json) {
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionListWrapperResponse);
            var nodes = resp?.Data?.Repository?.Discussions.Nodes;
            if (nodes is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine("编号\t标题\t作者\t分类\t创建时间");
            foreach (var d in nodes) {
                sb.AppendLine($"{d.Number}\t{d.Title}\t{d.Author?.Login ?? ""}\t{d.Category?.Name ?? ""}\t{d.CreatedAt ?? ""}");
            }
            return sb.ToString();
        } catch (Exception ex) { return $"解析 Discussion 列表失败: {ex.Message}"; }
    }

    /// <summary>
    /// 查看 Discussion 详情 — 调 GraphQL 查询 repository.discussion(number)
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionView, "查看 Discussion 详情(GraphQL)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhDiscussionViewAsync(
        [McpToolParameter("Discussion 编号", Required = true)] int number,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var graphql = BuildGraphQL($"query{{repository(owner:\"{owner}\",name:\"{repoName}\"){{discussion(number:{number}){{number title body author{{login}} category{{name}} createdAt url}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            if (!result.Success) return Fail(result.Error);
            return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeDiscussionView, "number,title,body,author,category,createdAt,url", common?.Jq, common?.SkipLines, common?.StartLine, "gh_discussion_view"));
        }).ConfigureAwait(false);

    /// <summary>精简 Discussion 详情 — 人类可读文本</summary>
    private static string SummarizeDiscussionView(string json) {
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionViewWrapperResponse);
            var node = resp?.Data?.Repository?.Discussion;
            if (node is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine($"#{node.Number} {node.Title}");
            sb.AppendLine($"By: @{node.Author?.Login ?? ""}");
            if (!string.IsNullOrEmpty(node.Body)) sb.AppendLine(node.Body);
            return sb.ToString().TrimEnd();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_discussion_view", json, ex); }
    }

    /// <summary>
    /// 创建 Discussion — 调 GraphQL mutation createDiscussion，需 discussion category ID
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionCreate, "创建 Discussion(GraphQL,需分类)", "github")]
    public async Task<ToolResult> GhDiscussionCreateAsync(
        [McpToolParameter("标题", Required = true)] string title,
        [McpToolParameter("正文", Required = true)] string body,
        [McpToolParameter("分类名(如 General/Q&A/Ideas)", Required = true)] string category,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var catQuery = BuildGraphQL($"query{{repository(owner:\"{owner}\",name=\"{repoName}\"){{discussionCategories(first:50){{nodes{{id name}}}}}}}}");
            var catResult = await client.SendAsync(HttpMethod.Post, "graphql", catQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(catResult.Body) is { } gqlError) return gqlError; }
            if (!catResult.Success) return Fail(catResult.Error);
            string? categoryId = null;
            try {
                var catResp = JsonSerializer.Deserialize(catResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionCategoryListWrapperResponse);
                var cats = catResp?.Data?.Repository?.DiscussionCategories.Nodes;
                if (cats is not null) {
                    foreach (var c in cats) {
                        if (c.Name == category) {
                            categoryId = c.Id;
                            break;
                        }
                    }
                }
            } catch (Exception ex) { return Fail($"解析分类失败: {ex.Message}"); }
            if (categoryId is null) return Fail($"未找到分类 '{category}'");
            var repoIdQuery = BuildGraphQL($"query{{repository(owner:\"{owner}\",name:\"{repoName}\"){{id}}}}");
            var repoIdResult = await client.SendAsync(HttpMethod.Post, "graphql", repoIdQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(repoIdResult.Body) is { } gqlError) return gqlError; }
            if (!repoIdResult.Success) return Fail(repoIdResult.Error);
            string? repoId = null;
            try {
                var ridResp = JsonSerializer.Deserialize(repoIdResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseGraphQLNodeIdResponse);
                repoId = ridResp?.Data?.Repository?.Id;
            } catch (Exception ex) { return Fail($"解析仓库 ID 失败: {ex.Message}"); }
            if (repoId is null) return Fail("无法获取仓库 node_id");
            var escapedTitle = EscapeGraphQLString(title);
            var escapedBody = EscapeGraphQLString(body);
            var mutation = BuildGraphQL($"mutation{{createDiscussion(input:{{repositoryId:\"{repoId}\",categoryId:\"{categoryId}\",title:\"{escapedTitle}\",body:\"{escapedBody}\"}}){{discussion{{number url}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            return OkBrief(result.Body, $"已创建 Discussion: {title}");
        }).ConfigureAwait(false);

    /// <summary>
    /// 编辑 Discussion — 调 GraphQL mutation updateDiscussion
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionEdit, "编辑 Discussion(GraphQL)", "github")]
    public async Task<ToolResult> GhDiscussionEditAsync(
        [McpToolParameter("Discussion 编号", Required = true)] int number,
        [McpToolParameter("新标题(可选)", Required = false)] string? title = null,
        [McpToolParameter("新正文(可选)", Required = false)] string? body = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var idQuery = BuildGraphQL($"query{{repository(owner:\"{owner}\",name=\"{repoName}\"){{discussion(number:{number}){{id}}}}}}");
            var idResult = await client.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
            if (!idResult.Success) return Fail(idResult.Error);
            string? discussionId = null;
            try {
                var idResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionSingleWrapperResponse);
                discussionId = idResp?.Data?.Repository?.Discussion?.Id;
            } catch (Exception ex) { return Fail($"解析 Discussion ID 失败: {ex.Message}"); }
            if (discussionId is null) return Fail("无法获取 Discussion node_id");
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(title)) parts.Add($"title:\"{EscapeGraphQLString(title)}\"");
            if (!string.IsNullOrWhiteSpace(body)) parts.Add($"body:\"{EscapeGraphQLString(body)}\"");
            if (parts.Count == 0) return Fail("需要 title 或 body 至少一个");
            var inputFields = string.Join(",", parts);
            var mutation = BuildGraphQL($"mutation{{updateDiscussion(input:{{discussionId:\"{discussionId}\",{inputFields}}}){{discussion{{number url}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            return OkBrief(result.Body, $"已编辑 Discussion #{number}");
        }).ConfigureAwait(false);

    /// <summary>
    /// 评论 Discussion — 调 GraphQL mutation addDiscussionComment
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionComment, "评论 Discussion(GraphQL)", "github")]
    public async Task<ToolResult> GhDiscussionCommentAsync(
        [McpToolParameter("Discussion 编号", Required = true)] int number,
        [McpToolParameter("评论内容", Required = true)] string body,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var idQuery = BuildGraphQL($"query{{repository(owner:\"{owner}\",name=\"{repoName}\"){{discussion(number:{number}){{id}}}}}}");
            var idResult = await client.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
            if (!idResult.Success) return Fail(idResult.Error);
            string? discussionId = null;
            try {
                var idResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionSingleWrapperResponse);
                discussionId = idResp?.Data?.Repository?.Discussion?.Id;
            } catch (Exception ex) { return Fail($"解析 Discussion ID 失败: {ex.Message}"); }
            if (discussionId is null) return Fail("无法获取 Discussion node_id");
            var escapedBody = EscapeGraphQLString(body);
            var mutation = BuildGraphQL($"mutation{{addDiscussionComment(input:{{discussionId:\"{discussionId}\",body:\"{escapedBody}\"}}){{comment{{id}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            return OkBrief(result.Body, $"已评论 Discussion #{number}");
        }).ConfigureAwait(false);

    // === Project（GraphQL）===

}
