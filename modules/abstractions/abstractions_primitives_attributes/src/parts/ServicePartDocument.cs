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
}

/// <summary>
/// 一条服务零件配置：<c>id</c> + 可选 <c>type</c> / <c>service</c> / <c>enabled</c> / <c>lifetime</c> / <c>reason</c>。
/// </summary>
public sealed class ServicePartEntry {
    /// <summary>零件 ID，形如 <c>service/IFileSystem</c>（ADR 0179：多实现共享接口 ID；<c>IHostedService</c> 用实现短名）。</summary>
    public string Id { get; }

    /// <summary>
    /// 实现类型全限定名（ADR 0180）；外部覆盖文件通常不写，只有内嵌清单会写。
    /// <para>非空表示这条声明已由编译期生成器校验过 ID 与类型，运行期不必再查零件目录。</para>
    /// </summary>
    public string? Type { get; }

    /// <summary>
    /// 是否为 <c>factory:</c> / <c>instance:</c> 表达式条目（ADR 0182）。
    /// <para>
    /// 与 <see cref="Type"/> 同口径：ID 已由编译期生成器对着工厂返回类型/实例成员类型校验（<c>JCC4035</c>），
    /// 运行期不必再查零件目录 —— 声明所在程序集可能不在 Composition 的目录闭包里（如 Pipelines）。
    /// </para>
    /// </summary>
    public bool HasExpression { get; }

    /// <summary>开关；<see langword="null"/> 表示沿用默认。</summary>
    public bool? Enabled { get; }

    /// <summary>生命周期覆盖（<c>singleton|scoped|transient</c>）；<see langword="null"/> 表示沿用清单声明。</summary>
    public string? Lifetime { get; }

    /// <summary>禁用原因 —— 显式禁用必须写，否则启动 fail-closed。</summary>
    public string? Reason { get; }

    /// <summary>构造一条服务零件配置。</summary>
    /// <param name="id">零件 ID。</param>
    /// <param name="enabled">开关。</param>
    /// <param name="lifetime">生命周期覆盖。</param>
    /// <param name="reason">禁用原因。</param>
    /// <param name="type">实现类型全限定名；外部覆盖文件可为 <see langword="null"/>。</param>
    /// <param name="hasExpression">是否为 <c>factory:</c> / <c>instance:</c> 表达式条目。</param>
    public ServicePartEntry(string id, bool? enabled, string? lifetime, string? reason, string? type = null, bool hasExpression = false) {
        Id = id;
        Type = type;
        HasExpression = hasExpression;
        Enabled = enabled;
        Lifetime = lifetime;
        Reason = reason;
    }
}
