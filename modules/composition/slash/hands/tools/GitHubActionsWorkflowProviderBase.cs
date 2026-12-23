namespace JoinCode.ChatCommands;

/// <summary>工作流文件生成结果（文件名 + 完整 YAML 内容）。</summary>
/// <param name="FileName">目标文件名。</param>
/// <param name="Content">完整 YAML 内容。</param>
public sealed record GitHubWorkflowFile(string FileName, string Content);

/// <summary>工作流选择项 — 父类流程按此渲染选择器，文案与 key 由供应商子类提供。</summary>
/// <param name="Display">展示给用户的说明。</param>
/// <param name="Key">工作流标识（用于文件名与内容生成）。</param>
public sealed record GitHubWorkflowChoice(string Display, string Key);

/// <summary>
/// GitHub Actions 工作流供应商抽象 — 父类流程只依赖此契约，具体工作流模板、App 地址、密钥名与分支前缀全部由子类提供。
/// </summary>
public abstract class GitHubActionsWorkflowProviderBase {
    /// <summary>供应商标识（诊断用）。</summary>
    public abstract string Id { get; }

    /// <summary>GitHub App 展示名称。</summary>
    public abstract string AppDisplayName { get; }

    /// <summary>GitHub App 安装地址。</summary>
    public abstract string AppInstallUrl { get; }

    /// <summary>供应商 GitHub Actions 文档地址。</summary>
    public abstract string DocsUrl { get; }

    /// <summary>自动创建分支的前缀（不带时间戳）。</summary>
    public abstract string BranchPrefix { get; }

    /// <summary>API Key 环境变量名。</summary>
    public abstract string ApiKeyEnvVar { get; }

    /// <summary>写入仓库 Secret 时使用的 API Key Secret 名。</summary>
    public abstract string ApiKeySecretName { get; }

    /// <summary>OAuth Token 在仓库 Secret 中的名称。</summary>
    public abstract string OAuthSecretName { get; }

    /// <summary>非交互/默认选中的工作流 key 列表。</summary>
    public abstract IReadOnlyList<string> DefaultWorkflows { get; }

    /// <summary>可选工作流列表。</summary>
    public abstract IReadOnlyList<GitHubWorkflowChoice> WorkflowChoices { get; }

    /// <summary>生成指定工作流文件的内容。</summary>
    /// <param name="workflow">工作流 key。</param>
    /// <param name="secretName">用户选择的 API Key Secret 名。</param>
    /// <param name="authType">认证方式（api_key / oauth_token）。</param>
    /// <returns>文件名与完整 YAML 内容。</returns>
    public abstract GitHubWorkflowFile BuildWorkflowFile(string workflow, string secretName, string authType);
}