namespace JoinCode.Abstractions.Models.Skill;

/// <summary>
/// 技能文件加载失败记录 — 供 /skills 把无效技能的原因置顶展示（报错先浮顶）。
/// </summary>
public sealed record SkillLoadIssue {
    /// <summary>无效技能文件路径（内置资源为 <c>builtin:资源名</c>）。</summary>
    public required string FilePath { get; init; }

    /// <summary>无法加载的原因列表；每条都可直接指导修复。</summary>
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}
