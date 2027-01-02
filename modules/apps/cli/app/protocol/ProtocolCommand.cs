namespace JoinCode.App.Protocol;

/// <summary>
/// JCC 统一协议入口（ADR 0271 / TASK424 P1/P7）— 早期拦截 <c>--jcc-schema</c>，委托共享
/// <see cref="ProtocolEntry"/> 从 jcc.yaml 生成的协议 JSON 投影（含版本协商）；开关关闭时返回 false。
/// </summary>
internal static class ProtocolCommand {
    /// <summary>识别并处理协议参数；返回 true 时 <paramref name="exitCode"/> 即进程退出码。</summary>
    public static bool TryHandle(string[] args, out int exitCode) =>
        ProtocolEntry.TryHandle(args, JccProtocolDocument.ProtocolText, out exitCode);
}
