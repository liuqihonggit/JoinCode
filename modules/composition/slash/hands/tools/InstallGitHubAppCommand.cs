namespace JoinCode.ChatCommands;

/// <summary>
/// /install-github-app 命令 — 设置 JoinCode GitHub Actions 工作流，包含多步分支交互。
/// 通用流程在 <see cref="InstallGitHubAppCommandBase"/>，本类只绑定 Anthropic 工作流供应商实现。
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.InstallGitHubApp, Description = "设置 JoinCode GitHub Actions 工作流", Usage = "/install-github-app", Category = ChatCommandCategory.Tools)]
public sealed class InstallGitHubAppCommand : InstallGitHubAppCommandBase {
    /// <summary>构造 install-github-app 命令实例。</summary>
    /// <param name="gitHubRunner">可选的 GitHub 命令执行器</param>
    /// <param name="gitHubApiClient">可选的 GitHub API 客户端</param>
    /// <param name="processService">可选的进程服务 — 用于 git 命令执行</param>
    public InstallGitHubAppCommand(IGitHubCommandRunner? gitHubRunner = null, IGitHubApiClient? gitHubApiClient = null, IProcessService? processService = null)
        : base(gitHubRunner, gitHubApiClient, processService) { }

    /// <inheritdoc />
    protected override GitHubActionsWorkflowProviderBase Provider => AnthropicGitHubActionsProvider.Instance;
}
