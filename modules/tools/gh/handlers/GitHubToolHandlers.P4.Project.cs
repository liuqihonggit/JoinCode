namespace McpToolDispatch;

public partial class GitHubToolHandlers {
    /// <summary>
    /// 列出 Project — 调 GraphQL 查询 user.projectsV2 或 organization.projectsV2
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectList, "列出 Project(GraphQL v2)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhProjectListAsync(
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        [McpToolParameter(WellKnownParam.Limit)] int? limit = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        var first = Math.Min(limit ?? 30, 100);
        string graphql;
        if (!string.IsNullOrWhiteSpace(owner))
            graphql = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectsV2(first:{first}){{nodes{{number title url closed}}}}}}}}");
        else
            graphql = BuildGraphQL($"query{{viewer{{projectsV2(first:{first}){{nodes{{number title url closed}}}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeProjectList, "number,title,closed,url", common?.Jq, common?.SkipLines, common?.StartLine, "gh_project_list"));
    }

    /// <summary>精简 Project 列表 — 表格格式(number, title, state, url)</summary>
    private static string SummarizeProjectList(string json) {
        try {
            var sb = new StringBuilder(256);
            sb.AppendLine("编号\t标题\t状态\tURL");
            List<ProjectListItemResponse>? nodes = null;
            var orgResp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectListWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                nodes = orgResp.Data.Organization.ProjectsV2.Nodes;
            else {
                var viewerResp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectListWrapperResponse);
                nodes = viewerResp?.Data?.Viewer?.ProjectsV2.Nodes;
            }
            if (nodes is null) return json;
            foreach (var p in nodes) {
                sb.AppendLine($"{p.Number}\t{p.Title}\t{(p.Closed ? "closed" : "open")}\t{p.Url ?? ""}");
            }
            return sb.ToString();
        } catch (Exception ex) { return $"解析 Project 列表失败: {ex.Message}"; }
    }

    /// <summary>
    /// 查看 Project 详情 — 调 GraphQL 查询 organization.projectsV2(number)
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectView, "查看 Project 详情(GraphQL v2)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhProjectViewAsync(
        [McpToolParameter("Project 编号", Required = true)] int number,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        string graphql;
        if (!string.IsNullOrWhiteSpace(owner))
            graphql = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectV2(number:{number}){{title url closed items(first:20){{nodes{{content{{...on Issue{{number title}} ...on PullRequest{{number title}}}}}}}}}}}}");
        else
            graphql = BuildGraphQL($"query{{viewer{{projectV2(number:{number}){{title url closed items(first:20){{nodes{{content{{...on Issue{{number title}} ...on PullRequest{{number title}}}}}}}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        if (!result.Success) return Fail(result.Error);
        return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeProjectView, "title,url,closed,items", common?.Jq, common?.SkipLines, common?.StartLine, "gh_project_view"));
    }

    /// <summary>精简 Project 详情 — 人类可读文本</summary>
    private static string SummarizeProjectView(string json) {
        try {
            ProjectDetailResponse? proj = null;
            var orgResp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectV2DetailWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                proj = orgResp.Data.Organization.ProjectV2;
            else {
                var viewerResp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectV2DetailWrapperResponse);
                proj = viewerResp?.Data?.Viewer?.ProjectV2;
            }
            if (proj is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine($"Project: {proj.Title}");
            sb.AppendLine($"State: {(proj.Closed ? "closed" : "open")}  URL: {proj.Url ?? ""}");
            if (proj.Items.Nodes.Count > 0) {
                sb.AppendLine("Items:");
                foreach (var item in proj.Items.Nodes) {
                    if (item.Content is not null)
                        sb.AppendLine($"  #{item.Content.Number} {item.Content.Title}");
                }
            }
            return sb.ToString().TrimEnd();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_project_view", json, ex); }
    }

    /// <summary>
    /// 创建 Project — 调 GraphQL mutation createProjectV2
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectCreate, "创建 Project(GraphQL v2)", "github")]
    public async Task<ToolResult> GhProjectCreateAsync(
        [McpToolParameter("标题", Required = true)] string title,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        var escapedTitle = EscapeGraphQLString(title);
        string graphql;
        if (!string.IsNullOrWhiteSpace(owner))
            graphql = BuildGraphQL($"mutation{{createProjectV2(input:{{ownerId:\"{owner}\",title:\"{escapedTitle}\"}}){{projectV2{{number url}}}}}}");
        else {
            var viewerQuery = BuildGraphQL("query{viewer{id}}");
            var viewerResult = await _apiClient.SendAsync(HttpMethod.Post, "graphql", viewerQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(viewerResult.Body) is { } gqlError) return gqlError; }
            if (!viewerResult.Success) return Fail(viewerResult.Error);
            string? viewerId = null;
            try {
                var vResp = JsonSerializer.Deserialize(viewerResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseGraphQLNodeIdResponse);
                viewerId = vResp?.Data?.Viewer?.Id;
            } catch (Exception ex) { return Fail($"解析用户 ID 失败: {ex.Message}"); }
            if (viewerId is null) return Fail("无法获取用户 node_id");
            graphql = BuildGraphQL($"mutation{{createProjectV2(input:{{ownerId:\"{viewerId}\",title:\"{escapedTitle}\"}}){{projectV2{{number url}}}}}}");
        }
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return OkBrief(result.Body, $"已创建 Project: {title}");
    }

    /// <summary>
    /// 删除 Project — 调 GraphQL mutation deleteProjectV2
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectDelete, "删除 Project(GraphQL v2)", "github")]
    public async Task<ToolResult> GhProjectDeleteAsync(
        [McpToolParameter("Project 编号", Required = true)] int number,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        string idQuery;
        if (!string.IsNullOrWhiteSpace(owner))
            idQuery = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectV2(number:{number}){{id}}}}}}");
        else
            idQuery = BuildGraphQL($"query{{viewer{{projectV2(number:{number}){{id}}}}}}");
        var idResult = await _apiClient.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
        { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
        if (!idResult.Success) return Fail(idResult.Error);
        string? projectId = null;
        try {
            var orgResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectV2IdWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                projectId = orgResp.Data.Organization.ProjectV2?.Id;
            else {
                var viewerResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectV2IdWrapperResponse);
                projectId = viewerResp?.Data?.Viewer?.ProjectV2?.Id;
            }
        } catch (Exception ex) { return Fail($"解析 Project ID 失败: {ex.Message}"); }
        if (projectId is null) return Fail("无法获取 Project node_id");
        var mutation = BuildGraphQL($"mutation{{deleteProjectV2(input:{{projectId:\"{projectId}\"}}){{projectV2{{number}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return Ok($"已删除 Project #{number}");
    }

    /// <summary>
    /// 编辑 Project — 调 GraphQL mutation updateProjectV2
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectEdit, "编辑 Project(GraphQL v2)", "github")]
    public async Task<ToolResult> GhProjectEditAsync(
        [McpToolParameter("Project 编号", Required = true)] int number,
        [McpToolParameter("新标题(可选)", Required = false)] string? title = null,
        [McpToolParameter("新描述(可选)", Required = false)] string? description = null,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        string idQuery;
        if (!string.IsNullOrWhiteSpace(owner))
            idQuery = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectV2(number:{number}){{id}}}}}}");
        else
            idQuery = BuildGraphQL($"query{{viewer{{projectV2(number:{number}){{id}}}}}}");
        var idResult = await _apiClient.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
        { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
        if (!idResult.Success) return Fail(idResult.Error);
        string? projectId = null;
        try {
            var orgResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectV2IdWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                projectId = orgResp.Data.Organization.ProjectV2?.Id;
            else {
                var viewerResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectV2IdWrapperResponse);
                projectId = viewerResp?.Data?.Viewer?.ProjectV2?.Id;
            }
        } catch (Exception ex) { return Fail($"解析 Project ID 失败: {ex.Message}"); }
        if (projectId is null) return Fail("无法获取 Project node_id");
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(title)) parts.Add($"title:\"{EscapeGraphQLString(title)}\"");
        if (!string.IsNullOrWhiteSpace(description)) parts.Add($"shortDescription:\"{EscapeGraphQLString(description)}\"");
        if (parts.Count == 0) return Fail("需要 title 或 description 至少一个");
        var inputFields = string.Join(",", parts);
        var mutation = BuildGraphQL($"mutation{{updateProjectV2(input:{{projectId:\"{projectId}\",{inputFields}}}){{projectV2{{number url}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return OkBrief(result.Body, $"已编辑 Project #{number}");
    }

    /// <summary>
    /// 关闭 Project — 调 GraphQL mutation updateProjectV2(closed=true)
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectClose, "关闭 Project(GraphQL v2)", "github")]
    public async Task<ToolResult> GhProjectCloseAsync(
        [McpToolParameter("Project 编号", Required = true)] int number,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        string idQuery;
        if (!string.IsNullOrWhiteSpace(owner))
            idQuery = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectV2(number:{number}){{id}}}}}}");
        else
            idQuery = BuildGraphQL($"query{{viewer{{projectV2(number:{number}){{id}}}}}}");
        var idResult = await _apiClient.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
        { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
        if (!idResult.Success) return Fail(idResult.Error);
        string? projectId = null;
        try {
            var orgResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectV2IdWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                projectId = orgResp.Data.Organization.ProjectV2?.Id;
            else {
                var viewerResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectV2IdWrapperResponse);
                projectId = viewerResp?.Data?.Viewer?.ProjectV2?.Id;
            }
        } catch (Exception ex) { return Fail($"解析 Project ID 失败: {ex.Message}"); }
        if (projectId is null) return Fail("无法获取 Project node_id");
        var mutation = BuildGraphQL($"mutation{{updateProjectV2(input:{{projectId:\"{projectId}\",closed:true}}){{projectV2{{number url}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return OkBrief(result.Body, $"已关闭 Project #{number}");
    }

    // === Alias（本地配置，提示用系统 gh）===

    /// <summary>
    /// 列出别名 — 读写 gh config.yml 中 aliases 部分
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhAliasList, "列出别名(读写 config.yml)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhAliasListAsync(CancellationToken cancellationToken = default) {
        var configPath = GetGhConfigPath(false);
        if (!_fs.FileExists(configPath)) return Ok("（无别名：配置文件不存在）");
        var content = await _fs.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false);
        var aliases = ParseYamlSection(content, "aliases");
        if (aliases.Count == 0) return Ok("（无别名）");
        var sb = new StringBuilder(64);
        foreach (var (key, value) in aliases) sb.AppendLine($"{key}: {value}");
        return Ok(sb.ToString().TrimEnd());
    }

    /// <summary>
    /// 设置别名 — 读写 gh config.yml 中 aliases 部分
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhAliasSet, "设置别名(读写 config.yml)", "github")]
    public async Task<ToolResult> GhAliasSetAsync(
        [McpToolParameter("别名名", Required = true)] string alias,
        [McpToolParameter("命令内容", Required = true)] string command,
        [McpToolParameter("是否保存到 shell(可选)", Required = false)] bool? shell = null,
        CancellationToken cancellationToken = default) {
        var configPath = GetGhConfigPath(false);
        if (!_fs.FileExists(configPath)) return Fail($"gh 配置文件不存在: {configPath} — 请用系统 gh CLI 登录: gh auth login");
        var content = await _fs.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false);
        var updated = SetYamlSectionValue(content, "aliases", alias, shell == true ? $"!shell {command}" : command);
        await _fs.WriteAllTextAsync(configPath, updated, cancellationToken).ConfigureAwait(false);
        return Ok($"已设置别名 {alias} = {command}");
    }

    /// <summary>
    /// 删除别名 — 读写 gh config.yml 中 aliases 部分
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhAliasDelete, "删除别名(读写 config.yml)", "github")]
    public async Task<ToolResult> GhAliasDeleteAsync(
        [McpToolParameter("别名名", Required = true)] string alias,
        CancellationToken cancellationToken = default) {
        var configPath = GetGhConfigPath(false);
        if (!_fs.FileExists(configPath)) return Fail($"gh 配置文件不存在: {configPath} — 请用系统 gh CLI 登录: gh auth login");
        var content = await _fs.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false);
        var updated = DeleteYamlSectionValue(content, "aliases", alias);
        if (updated == content) return Fail($"别名不存在: {alias}");
        await _fs.WriteAllTextAsync(configPath, updated, cancellationToken).ConfigureAwait(false);
        return Ok($"已删除别名 {alias}");
    }

    // === Extension（list 扫描本地目录，install/upgrade/remove 提示用系统 gh）===

    /// <summary>
    /// 列出已安装扩展 — 扫描本地 gh extensions 目录
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhExtensionList, "列出已安装扩展(扫描本地目录)", "github", ConcurrencySafe = true)]
    public Task<ToolResult> GhExtensionListAsync(CancellationToken cancellationToken = default) {
        var extDir = GetGhExtensionsPath();
        if (!_fs.DirectoryExists(extDir)) return Task.FromResult(Ok("（无已安装扩展）"));
        var extensions = _fs.EnumerateDirectories(extDir, "gh-*", SearchOption.TopDirectoryOnly).ToList();
        if (extensions.Count == 0) return Task.FromResult(Ok("（无已安装扩展）"));
        var sb = new StringBuilder(64);
        foreach (var dir in extensions) sb.AppendLine(_fs.GetDirectoryName(dir));
        return Task.FromResult(Ok(sb.ToString().TrimEnd()));
    }

    /// <summary>
    /// 获取 gh extensions 目录路径
    /// </summary>
    internal static string GetGhExtensionsPath() {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(localAppData) && OperatingSystem.IsWindows()) return Path.Combine(localAppData, "gh", "extensions");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "share", "gh", "extensions");
    }

    /// <summary>
    /// 安装扩展 — git clone 扩展仓库到本地 extensions 目录
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhExtensionInstall, "安装扩展(git clone 到本地)", "github")]
    public async Task<ToolResult> GhExtensionInstallAsync(
        [McpToolParameter("扩展名(如 owner/gh-ext)", Required = true)] string extension,
        CancellationToken cancellationToken = default) {
        if (_git is null) return Fail("git 命令执行器未配置（IGitCommandRunner 未注入）");
        var extDir = GetGhExtensionsPath();
        if (!_fs.DirectoryExists(extDir)) _fs.CreateDirectory(extDir);
        var extName = extension.Contains('/') ? extension.Split('/')[1] : extension;
        var targetDir = Path.Combine(extDir, extName);
        if (_fs.DirectoryExists(targetDir)) return Fail($"扩展已存在: {extName}（目录: {targetDir}）— 如需升级请用 extension upgrade");
        var cloneResult = await _git.ExecuteAsync($"clone https://github.com/{extension}.git {extName}", DirectoryPath.From(extDir), cancellationToken).ConfigureAwait(false);
        return cloneResult.Success ? Ok($"已安装扩展 {extName}") : Fail($"安装扩展失败: {cloneResult.Error}");
    }

    /// <summary>
    /// 升级扩展 — git pull 更新扩展（extension 为空时升级所有）
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhExtensionUpgrade, "升级扩展(git pull)", "github")]
    public async Task<ToolResult> GhExtensionUpgradeAsync(
        [McpToolParameter("扩展名(可选,默认全部)", Required = false)] string? extension = null,
        CancellationToken cancellationToken = default) {
        if (_git is null) return Fail("git 命令执行器未配置（IGitCommandRunner 未注入）");
        var extDir = GetGhExtensionsPath();
        if (!_fs.DirectoryExists(extDir)) return Ok("（无已安装扩展）");
        if (!string.IsNullOrWhiteSpace(extension)) {
            var targetDir = Path.Combine(extDir, extension);
            if (!_fs.DirectoryExists(targetDir)) return Fail($"扩展不存在: {extension}");
            var pullResult = await _git.ExecuteAsync("pull", DirectoryPath.From(targetDir), cancellationToken).ConfigureAwait(false);
            return pullResult.Success ? Ok($"已升级扩展 {extension}") : Fail($"升级扩展失败: {pullResult.Error}");
        }
        var extensions = _fs.EnumerateDirectories(extDir, "gh-*", SearchOption.TopDirectoryOnly).ToList();
        if (extensions.Count == 0) return Ok("（无已安装扩展）");
        var sb = new StringBuilder(64);
        foreach (var dir in extensions) {
            var name = _fs.GetDirectoryName(dir);
            var pullResult = await _git.ExecuteAsync("pull", DirectoryPath.From(dir), cancellationToken).ConfigureAwait(false);
            sb.AppendLine(pullResult.Success ? $"已升级 {name}" : $"升级失败 {name}: {pullResult.Error}");
        }
        return Ok(sb.ToString().TrimEnd());
    }

    /// <summary>
    /// 移除扩展 — 移动到归档目录（AGENTS.md 禁止删除文件）
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhExtensionRemove, "移除扩展(移动到归档目录)", "github")]
    public Task<ToolResult> GhExtensionRemoveAsync(
        [McpToolParameter("扩展名", Required = true)] string extension,
        CancellationToken cancellationToken = default) {
        var extDir = GetGhExtensionsPath();
        var targetDir = Path.Combine(extDir, extension);
        if (!_fs.DirectoryExists(targetDir)) return Task.FromResult(Fail($"扩展不存在: {extension}"));
        var archiveBase = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), TrashDirectoryCatalog.Name);
        if (!_fs.DirectoryExists(archiveBase)) _fs.CreateDirectory(archiveBase);
        var archivePath = Path.Combine(archiveBase, $"{extension}.{DateTime.Now:yyyyMMddHHmmss}.del");
        _fs.MoveDirectory(targetDir, archivePath);
        return Task.FromResult(Ok($"已移除扩展 {extension}（归档到 {archivePath}）"));
    }

    // === Licenses（第三方许可证）===

    /// <summary>
    /// 查看可用许可证列表 — 调 REST API GET /licenses 获取 SPDX 许可证列表
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhLicenses, "查看可用开源许可证列表(API)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhLicensesAsync(
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return Fail("GitHub REST API 客户端未配置(IGitHubApiClient 未注入)");
        var result = await _apiClient.SendAsync(HttpMethod.Get, "licenses", ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeLicenses, "key,name,spdx_id", common?.Jq, common?.SkipLines, common?.StartLine, "gh_licenses"));
    }

    /// <summary>
    /// 精简许可证列表 JSON — 只保留 key/name/spdx_id，便于浏览
    /// </summary>
    private static string SummarizeLicenses(string json) {
        try {
            var licenses = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.ListLicenseResponse);
            if (licenses is null) return json;
            var sb = new StringBuilder(256);
            foreach (var license in licenses) {
                sb.AppendLine($"{license.Key} | {license.SpdxId} | {license.Name}");
            }
            return sb.ToString().TrimEnd();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_licenses", json, ex); }
    }
}
