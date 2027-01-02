namespace JoinCode.App.Protocol;

/// <summary>
/// JCC 统一协议对象入口（ADR 0271 / TASK424 P6 / P11 / P15b）— 早期拦截 <c>--jcc-object</c>。
/// 列表/详情/创建/更新/删除的投影、字段校验、ref 解析与 capability 判定全部复用 L0 <see cref="ProtocolObjectRuntime"/>；
/// 真实 Session/Plan 实体与持久化协议对象由 <see cref="HostObjectStore"/> 桥接，错误 ID 只返回明确错误，不暴露内部结构。
/// </summary>
internal static class ProtocolObjectCommand {
    private static readonly HostObjectStore Store = new();

    /// <summary>识别并处理协议对象入口；返回 true 时 <paramref name="exitCode"/> 即进程退出码。</summary>
    public static bool TryHandle(string[] args, out int exitCode) {
        exitCode = 0;
        if (Array.IndexOf(args, ProtocolObjectRuntime.ObjectFlag) < 0)
            return false;
        if (!JccFeatureFlags.JccProtocolEnabled || !JccFeatureFlags.JccProtocolObjectEnabled)
            return false;
        return ProtocolObjectRuntime.TryHandle(args, ProtocolRuntime.Model, Store, out exitCode);
    }
}
