namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 命令历史耗时记忆 — 让"这个任务通常要多久"成为系统知识，而不是模型上下文里的记忆（ADR 0172）
/// <para>
/// 上下文压缩会忘掉上一次"dotnet build 跑了 4 分钟"，于是下一次又从工具默认 3 分钟起步，
/// 到点转后台、再被杀、再由主代理手动改 timeout 重跑一遍。把耗时落盘后，
/// 下次同类命令的默认超时直接从中位数推出来，模型不需要记得。
/// </para>
/// </summary>
public interface IToolDurationHistory {
    /// <summary>
    /// 按历史耗时推荐超时（毫秒）— 无历史时原样返回 <paramref name="fallbackMs"/>
    /// </summary>
    /// <param name="signature">命令特征（见 <c>ToolDurationHistory.Signature</c>）</param>
    /// <param name="fallbackMs">调用方默认超时</param>
    /// <returns>推荐超时（不小于默认值，且不超过安全上界）</returns>
    int SuggestTimeoutMs(string signature, int fallbackMs);

    /// <summary>
    /// 记录一次真实耗时（仅前台跑完的命令；后台化/被中断的不算时长样本）
    /// </summary>
    /// <param name="signature">命令特征</param>
    /// <param name="elapsedMs">实际耗时（毫秒）</param>
    void Record(string signature, int elapsedMs);

    /// <summary>
    /// 查询典型耗时（毫秒）— 无历史返回 null，供提示语直接引用
    /// </summary>
    /// <param name="signature">命令特征</param>
    /// <returns>典型耗时；无样本为 null</returns>
    int? TypicalMs(string signature);
}
