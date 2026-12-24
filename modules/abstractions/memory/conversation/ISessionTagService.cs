
namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 会话标签服务接口 - 管理会话标签的增删查
/// </summary>
public interface ISessionTagService {
    /// <summary>
    /// 初始化 — 首次访问时加载持久化标签快照（重复调用复用同一加载任务）
    /// </summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 为会话添加标签
    /// </summary>
    bool AddTag(SessionId sessionId, string tag);

    /// <summary>
    /// 为会话移除标签
    /// </summary>
    bool RemoveTag(SessionId sessionId, string tag);

    /// <summary>
    /// 获取会话的所有标签
    /// </summary>
    IEnumerable<string> GetTags(SessionId sessionId);

    /// <summary>
    /// 获取所有会话的标签映射
    /// </summary>
    IReadOnlyDictionary<string, IReadOnlyList<string>> GetAllTags();
}