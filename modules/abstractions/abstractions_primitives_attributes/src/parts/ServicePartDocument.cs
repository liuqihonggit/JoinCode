namespace JoinCode.Abstractions.Parts;

/// <summary>
/// 服务零件清单文档（<c>resources/composition/services/*.yaml</c> 的一份对应物）。
/// <para>
/// ADR 0178 D5：服务零件默认全开，YAML 只写**例外**（禁用 / 生命周期覆盖）。
/// 因此文档里出现一条 <c>enabled: true</c> 只是显式声明，不是必需写法。
/// </para>
/// </summary>
public sealed class ServicePartDocument {
    /// <summary>文档来源（<c>embedded</c> / <c>external</c> 加文件名），出错时用于定位。</summary>
    public string Source { get; }

    /// <summary>默认开关（<see langword="null"/> 表示不覆盖全局默认=全开）。</summary>
    public bool? DefaultEnabled { get; }

    /// <summary>逐条例外。</summary>
    public IReadOnlyList<ServicePartEntry> Parts { get; }

    /// <summary>构造一份服务零件清单。</summary>
    /// <param name="source">文档来源标识。</param>
    /// <param name="defaultEnabled">默认开关；<see langword="null"/> 表示不覆盖。</param>
    /// <param name="parts">逐条例外。</param>
    public ServicePartDocument(string source, bool? defaultEnabled, IReadOnlyList<ServicePartEntry> parts) {
        Source = source;
        DefaultEnabled = defaultEnabled;
        Parts = parts;
    }

    /// <summary>空文档（未提供 YAML 时的等价物：全部默认）。</summary>
    public static ServicePartDocument Empty { get; } = new("none", null, []);
}

/// <summary>
/// 一条服务零件配置：<c>id</c> + 可选 <c>enabled</c> / <c>lifetime</c> / <c>reason</c>。
/// </summary>
public sealed class ServicePartEntry {
    /// <summary>零件 ID，形如 <c>service/IFileSystem</c>（ADR 0179：多实现共享接口 ID；<c>IHostedService</c> 用实现短名）。</summary>
    public string Id { get; }

    /// <summary>开关；<see langword="null"/> 表示沿用默认。</summary>
    public bool? Enabled { get; }

    /// <summary>生命周期覆盖（<c>singleton|scoped|transient</c>）；<see langword="null"/> 表示沿用 <c>[Register]</c> 声明。</summary>
    public string? Lifetime { get; }

    /// <summary>禁用原因 —— 显式禁用必须写，否则启动 fail-closed。</summary>
    public string? Reason { get; }

    /// <summary>构造一条服务零件配置。</summary>
    /// <param name="id">零件 ID。</param>
    /// <param name="enabled">开关。</param>
    /// <param name="lifetime">生命周期覆盖。</param>
    /// <param name="reason">禁用原因。</param>
    public ServicePartEntry(string id, bool? enabled, string? lifetime, string? reason) {
        Id = id;
        Enabled = enabled;
        Lifetime = lifetime;
        Reason = reason;
    }
}
