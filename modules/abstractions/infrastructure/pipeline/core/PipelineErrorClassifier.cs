namespace Infrastructure.Pipeline;

/// <summary>
/// 管道异常分类 — 区分「用户可预期的上游失败」与「程序缺陷」。
/// <para>上游 HTTP 拒绝、超时属于正常失败路径：只在 Debug 留完整堆栈，也不写入崩溃快照；
/// 未知异常仍按 Error 记录并生成快照。</para>
/// </summary>
internal static class PipelineErrorClassifier {
    /// <summary>是否为可预期的上游模型/网络失败。</summary>
    public static bool IsExpectedUpstream(Exception ex)
        => ex is HttpRequestException or TimeoutException or TaskCanceledException;
}
