namespace JoinCode.ChatCommands;

/// <summary>
/// Anthropic GitHub Actions 供应商实现 — Claude GitHub App 安装地址、OAuth/API Key 认证与两套工作流模板都在此收敛。
/// </summary>
public sealed class AnthropicGitHubActionsProvider : GitHubActionsWorkflowProviderBase {
    /// <summary>无状态单例。</summary>
    public static AnthropicGitHubActionsProvider Instance { get; } = new();

    /// <inheritdoc />
    public override string Id => "anthropic";

    /// <inheritdoc />
    public override string AppDisplayName => "Claude GitHub App";

    /// <inheritdoc />
    public override string AppInstallUrl => ClaudeCompatConstants.GitHubAppUrl;

    /// <inheritdoc />
    public override string DocsUrl => ClaudeCompatConstants.GitHubDocsUrl;

    /// <inheritdoc />
    public override string BranchPrefix => "add-claude-github-actions";

    /// <inheritdoc />
    public override string ApiKeyEnvVar => ProviderEnvVar.AnthropicApiKey.ToValue();

    /// <inheritdoc />
    public override string ApiKeySecretName => ProviderEnvVarEnumConstants.AnthropicApiKey;

    /// <inheritdoc />
    public override string OAuthSecretName => "JCC_OAUTH_TOKEN";

    /// <inheritdoc />
    public override IReadOnlyList<string> DefaultWorkflows => ["claude", "claude-review"];

    /// <inheritdoc />
    public override IReadOnlyList<GitHubWorkflowChoice> WorkflowChoices =>
    [
        new($"claude - PR/Issue 评论触发的 {BrandConstants.ProductName} 助手", "claude"),
        new("claude-review - PR 创建时自动 Code Review", "claude-review"),
    ];

    /// <inheritdoc />
    public override GitHubWorkflowFile BuildWorkflowFile(string workflow, string secretName, string authType) {
        var secretRef = authType == "oauth_token"
            ? $"JCC_OAUTH_TOKEN: ${{ secrets.{ClaudeCompatConstants.GitHubSecretOAuthToken} }}"
            : $"anthropic_api_key: ${{ secrets.{secretName} }}";

        return workflow switch {
            "claude" => new GitHubWorkflowFile("claude.yml", $"""
name: JoinCode
on:
  issue_comment:
    types: [created]
  pull_request_review_comment:
    types: [created]
  issues:
    types: [opened, assigned]
  pull_request_review:
    types: [submitted]

jobs:
  claude:
    if: |
      (github.event_name == 'issue_comment' && contains(github.event.comment.body, '@claude')) ||
      (github.event_name == 'pull_request_review_comment' && contains(github.event.comment.body, '@claude')) ||
      (github.event_name == 'pull_request_review' && contains(github.event.review.body, '@claude')) ||
      (github.event_name == 'issues' && contains(github.event.issue.body, '@claude'))
    runs-on: ubuntu-latest
    steps:
      - uses: {ClaudeCompatConstants.GitHubActionBaseAction}
        with:
          {secretRef}
"""),
            "claude-review" => new GitHubWorkflowFile("claude-review.yml", $"""
name: JoinCode Review
on:
  pull_request:
    types: [opened, synchronize, ready_for_review, reopened]

jobs:
  claude-review:
    if: github.event.pull_request.draft == false
    runs-on: ubuntu-latest
    steps:
      - uses: {ClaudeCompatConstants.GitHubActionBaseAction}
        with:
          {secretRef}
"""),
            _ => new GitHubWorkflowFile("claude.yml", ""),
        };
    }
}