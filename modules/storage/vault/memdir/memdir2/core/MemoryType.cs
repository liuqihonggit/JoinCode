namespace Core.Memdir;

/// <summary>
/// 记忆类型枚举
/// 定义四种记忆分类：用户、反馈、项目、参考
/// </summary>
public enum MemoryType {
    /// <summary>
    /// 用户记忆 - 用户直接输入或确认的信息
    /// </summary>
    [EnumValue("user")]
    User,

    /// <summary>
    /// 反馈记忆 - 用户对AI输出的反馈
    /// </summary>
    [EnumValue("feedback")]
    Feedback,

    /// <summary>
    /// 项目记忆 - 项目相关的上下文信息
    /// </summary>
    [EnumValue("project")]
    Project,

    /// <summary>
    /// 参考记忆 - 参考资料、文档等
    /// </summary>
    [EnumValue("reference")]
    Reference
}

/// <summary>
/// 记忆类型属性 — TTL 与相关性权重聚合
/// </summary>
public readonly record struct MemoryTypeProfile(TimeSpan Ttl, double RelevanceWeight);

/// <summary>
/// 记忆类型 Profile 扩展方法 — TTL/权重/名称
/// FromValue/ToValue/IsDefined 由源码生成器 EnumMetadataGenerator 生成到 MemoryTypeExtensions
/// </summary>
public static class MemoryTypeProfiles {
    private static readonly FrozenDictionary<MemoryType, MemoryTypeProfile> Profiles = new Dictionary<MemoryType, MemoryTypeProfile> {
        [MemoryType.User] = new(FeatureFlagCatalog.GetTimeSpan("MemoryType.UserRetentionMs"), 1.0),
        [MemoryType.Feedback] = new(FeatureFlagCatalog.GetTimeSpan("MemoryType.FeedbackRetentionMs"), 0.9),
        [MemoryType.Project] = new(FeatureFlagCatalog.GetTimeSpan("MemoryType.ProjectRetentionMs"), 0.8),
        [MemoryType.Reference] = new(FeatureFlagCatalog.GetTimeSpan("MemoryType.ReferenceRetentionMs"), 0.6)
    }.ToFrozenDictionary();

    private static readonly MemoryTypeProfile DefaultProfile = new(FeatureFlagCatalog.GetTimeSpan("MemoryType.DurationMs"), 0.5);

    /// <summary>
    /// 获取记忆类型名称
    /// </summary>
    public static string GetName(this MemoryType type) {
        return type.ToString();
    }

    /// <summary>
    /// 获取默认 TTL
    /// </summary>
    public static TimeSpan GetDefaultTtl(this MemoryType type) {
        return Profiles.GetValueOrDefault(type, DefaultProfile).Ttl;
    }

    /// <summary>
    /// 获取基础相关性权重
    /// </summary>
    public static double GetBaseRelevanceWeight(this MemoryType type) {
        return Profiles.GetValueOrDefault(type, DefaultProfile).RelevanceWeight;
    }
}