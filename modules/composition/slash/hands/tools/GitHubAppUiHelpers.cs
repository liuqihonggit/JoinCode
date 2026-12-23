namespace JoinCode.ChatCommands;

/// <summary>按职责从 InstallGitHubAppCommand 提取的通用 UI 辅助。</summary>
internal static class GitHubAppUiHelpers {
    /// <summary>
    /// 从 GitHub URL 提取 owner/repo — 支持 https/ssh/scp 格式与 git ssh 规范化(ssh://git@ssh.github.com:443/...),不校验(校验由 GitHubRepoNameValidator 统一负责)
    /// </summary>
    internal static string? ExtractRepoFromUrl(string url) {
        if (!url.Contains("github.com")) return null;
        var idx = url.IndexOf("github.com", StringComparison.Ordinal);
        var rest = url[(idx + "github.com".Length)..];
        // 跳过 :端口 或 :/ 或 / (scp 格式 git@github.com:owner/repo 与 https 格式 github.com/owner/repo)
        rest = rest.TrimStart(':', '/');
        // 跳过 ssh 规范化的端口段(如 443/owner/repo → owner/repo)
        var slashIdx = rest.IndexOf('/');
        if (slashIdx > 0 && int.TryParse(rest.AsSpan(0, slashIdx), out _)) {
            rest = rest[(slashIdx + 1)..];
        }
        // 移除 .git 后缀
        const string dotGitSuffix = ".git";
        if (rest.EndsWith(dotGitSuffix, StringComparison.OrdinalIgnoreCase)) {
            rest = rest[..^dotGitSuffix.Length];
        }
        rest = rest.TrimEnd('/');
        return string.IsNullOrEmpty(rest) ? null : rest;
    }

    /// <summary>
    /// 显示警告列表
    /// </summary>
    internal static void ShowWarnings(List<string> warnings) {
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Warning}⚠ 警告:{AnsiStyleEnumConstants.Reset}");
        foreach (var warning in warnings) {
            TerminalHelper.WriteLine($"  • {warning}");
        }
        TerminalHelper.NewLine();
    }

    /// <summary>
    /// 读取掩码输入（密码风格）
    /// </summary>
    internal static string ReadMaskedInput() {
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            return string.Empty;
        }

        var input = new StringBuilder();
        while (true) {
            var key = TerminalHelper.ReadKey(true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) {
                if (input.Length > 0) {
                    input.Remove(input.Length - 1, 1);
                    TerminalHelper.WriteRaw("\b \b");
                }
            } else if (key.Key == ConsoleKey.Escape) {
                return string.Empty;
            } else if (!char.IsControl(key.KeyChar)) {
                input.Append(key.KeyChar);
                TerminalHelper.WriteRaw('*');
            }
        }
        TerminalHelper.NewLine();
        return input.ToString();
    }

    /// <summary>
    /// 显示成功信息
    /// </summary>
    internal static void ShowSuccess(string repoName, bool hasWorkflow, GitHubActionsWorkflowProviderBase provider) {
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Success}✓ GitHub Actions 设置成功！{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.NewLine();

        if (hasWorkflow) {
            TerminalHelper.WriteLine("后续步骤:");
            TerminalHelper.WriteLine("  1. 在浏览器中查看并合并 Pull Request");
            TerminalHelper.WriteLine($"  2. 确保已安装 {provider.AppDisplayName}: {TerminalColors.Accent}{provider.AppInstallUrl}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("  3. 合并 PR 后工作流将自动启用");
        } else {
            TerminalHelper.WriteLine("后续步骤:");
            TerminalHelper.WriteLine($"  1. 确保已安装 {provider.AppDisplayName}: {TerminalColors.Accent}{provider.AppInstallUrl}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("  2. API Key 已配置到仓库 Secret");
        }

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"仓库: {TerminalColors.Accent}{repoName}{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 显示错误信息
    /// </summary>
    internal static void ShowError(string message, string? fixHint, GitHubActionsWorkflowProviderBase provider) {
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Error}✗ 设置失败: {message}{AnsiStyleEnumConstants.Reset}");
        if (!string.IsNullOrEmpty(fixHint)) {
            TerminalHelper.WriteLine($"  修复: {fixHint}");
        }
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"手动设置文档: {TerminalColors.Accent}{provider.DocsUrl}{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 判断文件名是否为 gh CLI
    /// </summary>
    internal static bool IsGh(string fileName) => fileName is "gh" or "gh.exe";
}