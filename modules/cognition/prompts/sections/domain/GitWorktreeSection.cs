
namespace Core.Prompts.Sections;

/// <summary>
/// Git Worktree部分 - 关于Git工作树的说明
/// </summary>
[PromptSection(Name = "git_worktree")]
public static class GitWorktreeSection {
    /// <summary>
    /// 获取 git_worktree 部分内容；工作树隔离说明，非 worktree 时返回 null
    /// （正文见 resources/prompts/sections/domain/git_worktree.yml）。
    /// </summary>
    public static string? GetContent() {
        var isWorktree = PromptConfigSnapshot.Current.IsGitWorktree;
        if (!isWorktree) {
            return null;
        }

        return SectionResources.Content("git_worktree");
    }

    /// <summary>
    /// 创建 git_worktree 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("git_worktree", GetContent);
}