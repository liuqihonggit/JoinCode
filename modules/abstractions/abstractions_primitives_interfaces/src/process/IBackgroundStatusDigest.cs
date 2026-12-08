namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 后台现状投影 — 每轮注入的"后台有什么"摘要与轮次闸门 6 的句柄校验（ADR 0198）。
/// <para>
/// 数据面与 <c>shell_background_list</c> 同一口径：shell 后台注册表 + 前台进程生命周期表 +
/// 托管工具任务 + 后台子代理。只回答"现在有没有东西在跑"，不复用列表的完整审计视图 ——
/// 每轮注入必须保持紧凑，零句柄时零注入。
/// </para>
/// </summary>
public interface IBackgroundStatusDigest {
    /// <summary>
    /// 摘要消息的开头标记 — 持久化层据此识别并丢弃这份临时投影：
    /// 摘要只服务当轮，落库会在历史里累积过期快照（ADR 0198 不落库）。
    /// </summary>
    public const string MessageOpenTag = "<background-status>";

    /// <summary>构建后台现状摘要；没有任何运行中句柄时返回 null（不注入空摘要）。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>形如 <c>&lt;background-status&gt;…</c> 的注入文本；无句柄时为 null。</returns>
    Task<string?> BuildDigestAsync(CancellationToken cancellationToken = default);

    /// <summary>是否存在可等待的运行中后台句柄 — 闸门 6「等候后台」的运行时校验依据。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>存在任意运行中句柄返回 true。</returns>
    Task<bool> HasRunningHandleAsync(CancellationToken cancellationToken = default);
}
