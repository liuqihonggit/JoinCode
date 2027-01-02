namespace JoinCode.App.Protocol;

/// <summary>
/// JCC 统一协议配置入口（ADR 0271 / TASK424 P5 / P11）— 早期拦截 <c>--jcc-config</c>。
/// 投影/校验/敏感项拒绝/diff 复用 L0 <see cref="ProtocolConfigRuntime"/>；宿主 YamlDotNet 读写由
/// <see cref="ProtocolConfigStore"/> 适配，宿主输出与既有行为逐字一致。
/// </summary>
internal static class ProtocolConfigCommand {
    /// <summary>宿主配置存储适配 — 把既有 YamlDotNet 存储接到 L0 共享运行时。</summary>
    private sealed class HostConfigStore : IProtocolConfigStore {
        /// <inheritdoc/>
        public IReadOnlyList<JoinCode.Abstractions.Protocol.ProtocolConfigLayerFile> ResolveLayers(JccProtocol protocol) =>
            ProtocolConfigStore.ResolveLayers(protocol)
                .Select(static l => new JoinCode.Abstractions.Protocol.ProtocolConfigLayerFile { Layer = l.Layer, File = l.File, FallbackFile = l.FallbackFile })
                .ToArray();

        /// <inheritdoc/>
        public JoinCode.Abstractions.Protocol.ProtocolConfigHit? TryRead(string? file, string key) {
            var hit = ProtocolConfigStore.TryRead(file, key);
            return hit is null
                ? null
                : new JoinCode.Abstractions.Protocol.ProtocolConfigHit { Value = hit.Value, Line = hit.Line };
        }

        /// <inheritdoc/>
        public int WriteValue(string file, string key, string normalizedValue, ProtocolValueType type) =>
            ProtocolConfigStore.WriteValue(file, key, normalizedValue, type);
    }

    /// <summary>识别并处理协议参数；返回 true 时 <paramref name="exitCode"/> 即进程退出码。</summary>
    public static bool TryHandle(string[] args, out int exitCode) {
        exitCode = 0;
        if (Array.IndexOf(args, ProtocolConfigRuntime.ConfigFlag) < 0)
            return false;
        if (!JccFeatureFlags.JccProtocolEnabled || !JccFeatureFlags.JccProtocolConfigEnabled)
            return false;
        return ProtocolConfigRuntime.TryHandle(
            args, ProtocolRuntime.Model, new HostConfigStore(), new HostObjectRefValidator(), out exitCode);
    }
}
