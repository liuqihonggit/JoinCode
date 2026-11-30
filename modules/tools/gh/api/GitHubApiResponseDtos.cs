namespace McpToolDispatch;

/// <summary>组织响应 — GET /user/orgs 或 GET /orgs/{org}</summary>
internal sealed class OrgResponse {
    /// <summary>组织登录名</summary>
    [JsonPropertyName("login")]
    public string Login { get; init; } = "";
    /// <summary>描述</summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }
    /// <summary>组织 ID</summary>
    [JsonPropertyName("id")]
    public RepoId Id { get; init; }
    /// <summary>组织 URL</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }
    /// <summary>组织主页</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
    /// <summary>组织名称(全称)</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }
    /// <summary>公司</summary>
    [JsonPropertyName("company")]
    public string? Company { get; init; }
    /// <summary>博客</summary>
    [JsonPropertyName("blog")]
    public string? Blog { get; init; }
    /// <summary>位置</summary>
    [JsonPropertyName("location")]
    public string? Location { get; init; }
    /// <summary>邮箱</summary>
    [JsonPropertyName("email")]
    public string? Email { get; init; }
    /// <summary>Twitter</summary>
    [JsonPropertyName("twitter_username")]
    public string? TwitterUsername { get; init; }
    /// <summary>公开仓库数</summary>
    [JsonPropertyName("public_repos")]
    public int PublicRepos { get; init; }
    /// <summary>公开 gist 数</summary>
    [JsonPropertyName("public_gists")]
    public int PublicGists { get; init; }
    /// <summary>关注者数</summary>
    [JsonPropertyName("followers")]
    public int Followers { get; init; }
    /// <summary>正在关注数</summary>
    [JsonPropertyName("following")]
    public int Following { get; init; }
    /// <summary>创建时间</summary>
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; init; }
    /// <summary>更新时间</summary>
    [JsonPropertyName("updated_at")]
    public string? UpdatedAt { get; init; }
    /// <summary>组织头像 URL</summary>
    [JsonPropertyName("avatar_url")]
    public string? AvatarUrl { get; init; }
    /// <summary>默认仓库权限</summary>
    [JsonPropertyName("default_repository_permission")]
    public string? DefaultRepositoryPermission { get; init; }
    /// <summary>是否可创建私有仓库</summary>
    [JsonPropertyName("can_create_private_repos")]
    public bool? CanCreatePrivateRepos { get; init; }
}
/// <summary>SSH Key 响应 — GET /user/keys</summary>
internal sealed class SshKeyResponse {
    /// <summary>Key ID</summary>
    [JsonPropertyName("id")]
    public SshKeyId Id { get; init; }
    /// <summary>Key 标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>SSH public key</summary>
    [JsonPropertyName("key")]
    public string? Key { get; init; }
}
/// <summary>GPG Key 响应 — GET /user/gpg_keys</summary>
internal sealed class GpgKeyResponse {
    /// <summary>Key ID</summary>
    [JsonPropertyName("id")]
    public GpgKeyId Id { get; init; }
    /// <summary>Key ID(hex)</summary>
    [JsonPropertyName("key_id")]
    public string KeyId { get; init; } = "";
    /// <summary>ASCII armored public key</summary>
    [JsonPropertyName("public_key")]
    public string? PublicKey { get; init; }
    /// <summary>是否可签名</summary>
    [JsonPropertyName("can_sign")]
    public bool CanSign { get; init; }
}
/// <summary>Secret 列表响应 — GET /actions/secrets</summary>
internal sealed class SecretListResponse {
    /// <summary>总数</summary>
    [JsonPropertyName("total_count")]
    public int TotalCount { get; init; }
    /// <summary>secret 列表</summary>
    [JsonPropertyName("secrets")]
    public List<SecretItemResponse> Secrets { get; init; } = new();
}
/// <summary>Secret 列表项</summary>
internal sealed class SecretItemResponse {
    /// <summary>名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>创建时间</summary>
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; init; }
}
/// <summary>公钥响应 — GET /actions/secrets/public-key</summary>
internal sealed class PublicKeyResponse {
    /// <summary>公钥 ID</summary>
    [JsonPropertyName("key_id")]
    public string KeyId { get; init; } = "";
    /// <summary>公钥(base64)</summary>
    [JsonPropertyName("key")]
    public string Key { get; init; } = "";
}
/// <summary>Variable 列表响应 — GET /actions/variables</summary>
internal sealed class VariableListResponse {
    /// <summary>总数</summary>
    [JsonPropertyName("total_count")]
    public int TotalCount { get; init; }
    /// <summary>variable 列表</summary>
    [JsonPropertyName("variables")]
    public List<VariableItemResponse> Variables { get; init; } = new();
}
/// <summary>Variable 列表项</summary>
internal sealed class VariableItemResponse {
    /// <summary>名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>值</summary>
    [JsonPropertyName("value")]
    public string Value { get; init; } = "";
    /// <summary>创建时间</summary>
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; init; }
    /// <summary>更新时间</summary>
    [JsonPropertyName("updated_at")]
    public string? UpdatedAt { get; init; }
}
/// <summary>Release asset 响应</summary>
internal sealed class ReleaseAssetResponse {
    /// <summary>Asset ID</summary>
    [JsonPropertyName("id")]
    public ReleaseAssetId Id { get; init; }
    /// <summary>Asset 名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>大小(字节)</summary>
    [JsonPropertyName("size")]
    public long Size { get; init; }
    /// <summary>下载 URL</summary>
    [JsonPropertyName("browser_download_url")]
    public string? BrowserDownloadUrl { get; init; }
    /// <summary>digest(attestation)</summary>
    [JsonPropertyName("digest")]
    public string? Digest { get; init; }
}
/// <summary>Release 响应 — GET /releases/{id} 或 /releases/tags/{tag}</summary>
internal sealed class ReleaseResponse {
    /// <summary>Release ID</summary>
    [JsonPropertyName("id")]
    public ReleaseId Id { get; init; }
    /// <summary>tag 名</summary>
    [JsonPropertyName("tag_name")]
    public string TagName { get; init; } = "";
    /// <summary>release 名</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>正文</summary>
    [JsonPropertyName("body")]
    public string? Body { get; init; }
    /// <summary>是否 draft</summary>
    [JsonPropertyName("draft")]
    public bool Draft { get; init; }
    /// <summary>是否预发布</summary>
    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; init; }
    /// <summary>创建时间</summary>
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; init; }
    /// <summary>发布时间</summary>
    [JsonPropertyName("published_at")]
    public string? PublishedAt { get; init; }
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
    /// <summary>目标 commitish</summary>
    [JsonPropertyName("target_commitish")]
    public string? TargetCommitish { get; init; }
    /// <summary>asset 列表</summary>
    [JsonPropertyName("assets")]
    public List<ReleaseAssetResponse> Assets { get; init; } = new();
}
/// <summary>generate-notes 响应 — POST /releases/generate-notes</summary>
internal sealed class ReleaseGenerateNotesResponse {
    /// <summary>生成的 notes 内容</summary>
    [JsonPropertyName("body")]
    public string? Body { get; init; }
}
/// <summary>Autolink 响应 — GET /keys/autolinks</summary>
internal sealed class AutolinkResponse {
    /// <summary>Autolink ID</summary>
    [JsonPropertyName("id")]
    public AutolinkId Id { get; init; }
    /// <summary>键前缀</summary>
    [JsonPropertyName("key_prefix")]
    public string KeyPrefix { get; init; } = "";
    /// <summary>URL 模板</summary>
    [JsonPropertyName("url_template")]
    public string UrlTemplate { get; init; } = "";
}
/// <summary>Deploy Key 响应 — GET /keys</summary>
internal sealed class DeployKeyResponse {
    /// <summary>Key ID</summary>
    [JsonPropertyName("id")]
    public DeployKeyId Id { get; init; }
    /// <summary>标题</summary>
    [JsonPropertyName("title")]
    public string Title { get; init; } = "";
    /// <summary>是否只读</summary>
    [JsonPropertyName("read_only")]
    public bool ReadOnly { get; init; }
    /// <summary>创建时间</summary>
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; init; }
}
/// <summary>Gitignore 模板列表响应 — GET /gitignore/templates</summary>
internal sealed class GitignoreListResponse {
    /// <summary>模板名列表</summary>
    [JsonPropertyName("names")]
    public List<string> Names { get; init; } = new();
}
/// <summary>Gitignore 模板内容响应 — GET /gitignore/templates/{name}</summary>
internal sealed class GitignoreTemplateResponse {
    /// <summary>模板内容</summary>
    [JsonPropertyName("source")]
    public string? Source { get; init; }
}
/// <summary>License 响应 — GET /licenses</summary>
internal sealed class LicenseResponse {
    /// <summary>License key</summary>
    [JsonPropertyName("key")]
    public string Key { get; init; } = "";
    /// <summary>License 名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>SPDX ID</summary>
    [JsonPropertyName("spdx_id")]
    public string SpdxId { get; init; } = "";
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
    /// <summary>描述</summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }
    /// <summary>许可证正文</summary>
    [JsonPropertyName("body")]
    public string? Body { get; init; }
}
/// <summary>用户引用(嵌套对象,只需 login)</summary>
internal sealed class UserRefResponse {
    /// <summary>登录名</summary>
    [JsonPropertyName("login")]
    public string Login { get; init; } = "";
}
/// <summary>Actions 缓存列表响应 — GET /actions/caches</summary>
internal sealed class CacheListResponse {
    /// <summary>总数</summary>
    [JsonPropertyName("total_count")]
    public int TotalCount { get; init; }
    /// <summary>缓存列表</summary>
    [JsonPropertyName("actions_caches")]
    public List<CacheItemResponse> ActionsCaches { get; init; } = new();
}
/// <summary>Actions 缓存项</summary>
internal sealed class CacheItemResponse {
    /// <summary>缓存 ID</summary>
    [JsonPropertyName("id")]
    public CacheId Id { get; init; }
    /// <summary>缓存 key</summary>
    [JsonPropertyName("key")]
    public string Key { get; init; } = "";
    /// <summary>ref</summary>
    [JsonPropertyName("ref")]
    public string Ref { get; init; } = "";
    /// <summary>大小(字节)</summary>
    [JsonPropertyName("size_in_bytes")]
    public long SizeInBytes { get; init; }
    /// <summary>最后使用时间</summary>
    [JsonPropertyName("last_used_at")]
    public string? LastUsedAt { get; init; }
}
/// <summary>规则集响应 — GET /rulesets 或 /rulesets/{id}</summary>
internal sealed class RulesetResponse {
    /// <summary>规则集 ID</summary>
    [JsonPropertyName("id")]
    public RulesetId Id { get; init; }
    /// <summary>名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>目标</summary>
    [JsonPropertyName("target")]
    public string? Target { get; init; }
    /// <summary>执行级别</summary>
    [JsonPropertyName("enforcement")]
    public string? Enforcement { get; init; }
    /// <summary>HTML URL</summary>
    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; init; }
}
/// <summary>Codespace 仓库引用(嵌套)</summary>
internal sealed class CodespaceRepositoryRefResponse {
    /// <summary>仓库全名</summary>
    [JsonPropertyName("full_name")]
    public string FullName { get; init; } = "";
}
/// <summary>Codespace git_status(嵌套)</summary>
internal sealed class CodespaceGitStatusResponse {
    /// <summary>ref</summary>
    [JsonPropertyName("ref")]
    public string? Ref { get; init; }
}
/// <summary>Codespace 项</summary>
internal sealed class CodespaceItemResponse {
    /// <summary>名称</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    /// <summary>显示名</summary>
    [JsonPropertyName("display_name")]
    public string? DisplayName { get; init; }
    /// <summary>仓库引用</summary>
    [JsonPropertyName("repository")]
    public CodespaceRepositoryRefResponse? Repository { get; init; }
    /// <summary>状态</summary>
    [JsonPropertyName("state")]
    public string? State { get; init; }
    /// <summary>git 状态</summary>
    [JsonPropertyName("git_status")]
    public CodespaceGitStatusResponse? GitStatus { get; init; }
}
/// <summary>Codespace 列表响应 — GET /user/codespaces</summary>
internal sealed class CodespaceListResponse {
    /// <summary>codespace 列表</summary>
    [JsonPropertyName("codespaces")]
    public List<CodespaceItemResponse> Codespaces { get; init; } = new();
}
/// <summary>Required status checks 响应 — GET /branches/{b}/protection/required_status_checks</summary>
internal sealed class RequiredStatusChecksResponse {
    /// <summary>contexts 列表</summary>
    [JsonPropertyName("contexts")]
    public List<string> Contexts { get; init; } = new();
}
/// <summary>附件上传响应</summary>
internal sealed class AttachmentUploadResponse {
    /// <summary>附件 URL</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }
}
/// <summary>node_id 提取响应(通用,只有 node_id 字段) — 用于从 REST API 响应提取 node_id 供 GraphQL mutation 使用</summary>
internal sealed class NodeIdResponse {
    /// <summary>node ID(GraphQL mutation 需要)</summary>
    [JsonPropertyName("node_id")]
    public string? NodeId { get; init; }
}
/// <summary>Auth 用户响应 — GET /user</summary>
internal sealed class AuthUserResponse {
    /// <summary>登录名</summary>
    [JsonPropertyName("login")]
    public string Login { get; init; } = "";
    /// <summary>显示名称</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}
/// <summary>通知列表项 — GET /notifications 数组元素</summary>
internal sealed class NotificationItemResponse {
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";
    [JsonPropertyName("unread")]
    public bool Unread { get; init; }
    [JsonPropertyName("reason")]
    public string? Reason { get; init; }
    [JsonPropertyName("subject")]
    public NotificationSubjectResponse? Subject { get; init; }
    [JsonPropertyName("repository")]
    public SearchRepoItemResponse? Repository { get; init; }
    [JsonPropertyName("updated_at")]
    public string? UpdatedAt { get; init; }
}
internal sealed class NotificationSubjectResponse {
    [JsonPropertyName("title")]
    public string? Title { get; init; }
    [JsonPropertyName("type")]
    public string? Type { get; init; }
    [JsonPropertyName("url")]
    public string? Url { get; init; }
}
/// <summary>团队列表项 — GET /orgs/{org}/teams 数组元素</summary>
internal sealed class TeamItemResponse {
    [JsonPropertyName("id")]
    public long Id { get; init; }
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
    [JsonPropertyName("slug")]
    public string? Slug { get; init; }
    [JsonPropertyName("description")]
    public string? Description { get; init; }
    [JsonPropertyName("privacy")]
    public string? Privacy { get; init; }
    [JsonPropertyName("permission")]
    public string? Permission { get; init; }
    [JsonPropertyName("members_count")]
    public int MembersCount { get; init; }
    [JsonPropertyName("repos_count")]
    public int ReposCount { get; init; }
}
/// <summary>协作者列表项 — GET /repos/{o}/{r}/collaborators 数组元素</summary>
internal sealed class CollaboratorItemResponse {
    [JsonPropertyName("login")]
    public string Login { get; init; } = "";
    [JsonPropertyName("permissions")]
    public CollaboratorPermissionsResponse? Permissions { get; init; }
}
internal sealed class CollaboratorPermissionsResponse {
    [JsonPropertyName("admin")]
    public bool Admin { get; init; }
    [JsonPropertyName("maintain")]
    public bool Maintain { get; init; }
    [JsonPropertyName("push")]
    public bool Push { get; init; }
    [JsonPropertyName("triage")]
    public bool Triage { get; init; }
    [JsonPropertyName("pull")]
    public bool Pull { get; init; }
}
