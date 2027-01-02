namespace JoinCode.App.Protocol;

/// <summary>运行时协议模型单例 — 由构建期内嵌 JSON 反序列化一次，所有出口共享同一份模型（ADR 0271）。</summary>
internal static class ProtocolRuntime {
    private static readonly Lazy<JccProtocol> Cached = new(static () =>
        JccProtocolJson.Parse(JccProtocolDocument.ProtocolText));

    /// <summary>当前 exe 的协议模型。</summary>
    public static JccProtocol Model => Cached.Value;
}
