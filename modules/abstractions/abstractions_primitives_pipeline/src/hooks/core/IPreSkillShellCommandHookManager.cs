namespace JoinCode.Abstractions.Hooks;

/// <summary>技能内联 Shell 命令前置 Hook 管理器接口 — 技能 / 命令加载时询问是否允许其内联 Shell 命令（可拒绝）</summary>
public interface IPreSkillShellCommandHookManager {
    /// <summary>检查技能正文里的内联 Shell 命令是否被 hook 拒绝；返回处理后的正文（命中且剥离开关开时替换被拒命令）。</summary>
    /// <param name="skillName">技能 / 命令名。</param>
    /// <param name="content">技能正文（prompt 文本）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>处理结果（正文、被拒命令列表与消息）。</returns>
    Task<SkillShellDecision> CheckAsync(string skillName, string content, CancellationToken ct = default);
}

/// <summary>技能内联 Shell 命令检查结果 — 处理后的正文、被拒命令与 hook 消息。</summary>
/// <param name="Content">处理后的正文（未命中或未剥离时等于原正文）。</param>
/// <param name="Refused">被拒绝的内联 Shell 命令列表。</param>
/// <param name="Message">hook 拒绝消息（未拒绝为 null）。</param>
public sealed record SkillShellDecision(string Content, IReadOnlyList<string> Refused, string? Message);
