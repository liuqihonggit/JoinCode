namespace JoinCode.Abstractions.Security;

/// <summary>删除主管审核结论。</summary>
public enum DeletionReviewVerdict {
    /// <summary>允许执行删除。</summary>
    Approve,
    /// <summary>拒绝删除。</summary>
    Reject,
    /// <summary>先回显事实再决定（不执行）。</summary>
    NeedPreview,
}

/// <summary>
/// 主管审核所需的删除事实 — 只含定位与计量信息，禁止文件正文/密钥进入判定模型。
/// </summary>
public sealed record DeletionReviewFacts {
    /// <summary>解析后的绝对路径。</summary>
    public required string TargetPath { get; init; }
    /// <summary>总字节（扫描触顶时仅为下界）。</summary>
    public long TotalBytes { get; init; }
    /// <summary>文件数。</summary>
    public int FileCount { get; init; }
    /// <summary>子目录数。</summary>
    public int DirectoryCount { get; init; }
    /// <summary>子树命中的 ReparsePoint 数量。</summary>
    public int ReparsePointCount { get; init; }
    /// <summary>目标本身是否 ReparsePoint。</summary>
    public bool IsTargetReparsePoint { get; init; }
    /// <summary>枚举是否不完整。</summary>
    public bool IsIncomplete { get; init; }
    /// <summary>是否编译产物目录。</summary>
    public bool IsBuildArtifact { get; init; }
    /// <summary>容量是否仅为下界。</summary>
    public bool IsLowerBound { get; init; }
    /// <summary>清单指纹（可选）。</summary>
    public string? Fingerprint { get; init; }
}

/// <summary>主管审核请求 — 工具参数摘要 + 事实 + 用户意图。</summary>
public sealed record DeletionSupervisorRequest {
    /// <summary>工具名（delete_path / file_delete / bash / powershell）。</summary>
    public required string ToolName { get; init; }
    /// <summary>动态事实。</summary>
    public required DeletionReviewFacts Facts { get; init; }
    /// <summary>删除原因（来自工具参数，不可信数据）。</summary>
    public string? Reason { get; init; }
    /// <summary>Shell 命令摘要（仅 shell 路径，禁止全文密钥）。</summary>
    public string? CommandSummary { get; init; }
    /// <summary>工具参数白名单摘要（不含正文/密钥）。</summary>
    public string? ArgumentsSummary { get; init; }
    /// <summary>是否 shell 删除。</summary>
    public bool IsShellCommand { get; init; }
}

/// <summary>主管审核决策。</summary>
public sealed record DeletionSupervisorDecision {
    /// <summary>结论。</summary>
    public required DeletionReviewVerdict Verdict { get; init; }
    /// <summary>理由（回显给执行 AI）。</summary>
    public required string Reason { get; init; }
    /// <summary>可选项目经验（写入主管记忆）。</summary>
    public string? Note { get; init; }
    /// <summary>置信度 0–1（仅记录，不参与放行判断）。</summary>
    public double Confidence { get; init; }
}

/// <summary>
/// 删除主管 — 读开关/事实/项目记忆/审核提示词后判定。
/// 实现不可用（无模型/超时/解析失败）时返回 <see langword="null"/>，由调用方按回落策略处理。
/// </summary>
public interface IDeletionSupervisor {
    /// <summary>审核一次删除请求。</summary>
    /// <param name="request">请求（工具名 + 事实 + 意图）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>决策；不可用时返回 null。</returns>
    Task<DeletionSupervisorDecision?> ReviewAsync(DeletionSupervisorRequest request, CancellationToken ct = default);
}