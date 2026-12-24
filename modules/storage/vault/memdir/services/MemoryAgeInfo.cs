namespace Core.Memdir;

/// <summary>
/// 记忆年龄信息
/// </summary>
public sealed record MemoryAgeInfo {
    /// <summary>
    /// 记忆ID
    /// </summary>
    public required MemoryId MemoryId { get; init; }

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>
    /// 最后访问时间
    /// </summary>
    public DateTime LastAccessedAt { get; init; }

    /// <summary>
    /// 访问次数
    /// </summary>
    public int AccessCount { get; init; }

    /// <summary>
    /// 记忆年龄（天）
    /// </summary>
    public double AgeInDays => (DateTime.UtcNow - CreatedAt).TotalDays;

    /// <summary>
    /// 未访问天数
    /// </summary>
    public double DaysSinceLastAccess => (DateTime.UtcNow - LastAccessedAt).TotalDays;

    /// <summary>
    /// 记忆健康分数（0-100，越高越重要）
    /// </summary>
    public double HealthScore => CalculateHealthScore();

    /// <summary>
    /// 是否应该归档
    /// </summary>
    public bool ShouldArchive => DaysSinceLastAccess > 90 && AccessCount < 3;

    /// <summary>
    /// 是否应该删除
    /// </summary>
    public bool ShouldDelete => DaysSinceLastAccess > 180 && AccessCount < 2;

    private double CalculateHealthScore() {
        // 基于访问频率和新鲜度计算健康分数
        var recencyScore = Math.Exp(-DaysSinceLastAccess / 30.0) * 50; // 30天内访问得高分
        var frequencyScore = Math.Min(AccessCount * 10, 50); // 访问次数得分，最高50
        return recencyScore + frequencyScore;
    }
}
