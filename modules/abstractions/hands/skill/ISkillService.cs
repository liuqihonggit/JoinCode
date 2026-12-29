
namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 技能服务接口，提供技能执行和管理功能
/// </summary>
public interface ISkillService : IAsyncDisposable {
    /// <summary>
    /// 执行技能
    /// </summary>
    Task<SkillResult> ExecuteAsync(
        string skillName,
        Dictionary<string, JsonElement>? parameters,
        ExecutionContext ctx,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取所有可用技能
    /// </summary>
    Task<IReadOnlyList<SkillDefinition>> GetAvailableSkillsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取技能定义
    /// </summary>
    Task<SkillDefinition?> GetSkillAsync(string skillName, CancellationToken cancellationToken = default);

    /// <summary>
    /// 检查技能是否存在
    /// </summary>
    bool SkillExists(string skillName);

    /// <summary>
    /// 重新加载技能
    /// </summary>
    Task<bool> ReloadAsync(string? skillName, ExecutionContext ctx, CancellationToken cancellationToken = default);

    /// <summary>
    /// 注册技能
    /// </summary>
    void RegisterSkill(SkillDefinition skill);

    /// <summary>
    /// 注销技能
    /// </summary>
    bool UnregisterSkill(string skillName);

    /// <summary>
    /// 获取技能文件加载失败记录 — /skills 据此把无效技能原因置顶展示（报错先浮顶）。
    /// </summary>
    IReadOnlyList<JoinCode.Abstractions.Models.Skill.SkillLoadIssue> GetLoadIssues();
}