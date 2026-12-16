namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 感知源 — 只读快照契约（ADR 0217）。
/// <para>
/// 实现约束：禁止等待任何后台任务完成、禁止在收集内启动长任务、禁止把源失败伪装成空结果。
/// 超时与降级由 <c>PerceptionSession</c> 统一负责；源自身只负责尽快返回当前事实。
/// </para>
/// </summary>
public interface IPerceptionSource {
    /// <summary>源名称 — 诊断与降级提示的唯一标识。</summary>
    string Name { get; }

    /// <summary>源类别。</summary>
    PerceptionSourceKind Kind { get; }

    /// <summary>收集当前快照 — 有界、只读、可取消。</summary>
    /// <param name="cancellationToken">取消令牌（超时由调用方预算控制）。</param>
    /// <returns>句柄与事件快照；源不可用时标记 <see cref="PerceptionSourceResult.Unavailable"/>。</returns>
    Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default);
}