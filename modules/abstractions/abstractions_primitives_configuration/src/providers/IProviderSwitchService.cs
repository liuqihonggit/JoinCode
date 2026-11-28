
namespace JoinCode.Abstractions.Configuration.Providers;

/// <summary>
/// 运行期供应商切换（ADR 0170）— 唯一入口。
/// <para>此前 `/vendor` 与 TUI 供应商选择器各写一半：只改 <see cref="ProviderConfig.Vendor"/> 与
/// <see cref="ProviderConfig.ModelId"/>，而 <see cref="ProviderConfig.Protocol"/> /
/// <see cref="ProviderConfig.Endpoint"/> / <see cref="ProviderConfig.Definition"/> 是启动期定型，
/// 于是切换后请求带着新供应商的模型名打到旧供应商的端点（TASK150 §6.1）。</para>
/// <para>实现负责把这六项一次写齐；协议变了由 <c>ProviderRoutingQueryService</c> 按指纹重建实现，
/// 调用方拿到的 <c>IQueryService</c> 引用不变。</para>
/// </summary>
public interface IProviderSwitchService {
    /// <summary>
    /// 切换到目标供应商 — 同步完成（TUI 供应商选择在 UI 线程调用）。
    /// </summary>
    /// <param name="vendor">目标供应商标识（<see cref="VendorKind"/> 的枚举值）。</param>
    /// <returns>切换结果：是否生效、实际生效模型、可读的附加说明或拒绝原因。</returns>
    ProviderSwitchResult SwitchTo(string vendor);
}

/// <summary>
/// 一次供应商切换的结果。
/// <para><see cref="Error"/> 非空表示**未生效**（配置未被改动），<see cref="Notes"/> 是生效后
/// 仍需告知用户的事（快速模式被关、API Key 缺失等）。</para>
/// </summary>
/// <param name="Applied">是否已生效。</param>
/// <param name="Vendor">生效后的供应商。</param>
/// <param name="ModelId">生效后的主模型。</param>
/// <param name="Error">拒绝原因（未生效时非空）。</param>
/// <param name="Notes">附加说明。</param>
public readonly record struct ProviderSwitchResult(
    bool Applied,
    string Vendor,
    string ModelId,
    string? Error,
    IReadOnlyList<string> Notes) {
    /// <summary>拒绝切换 — 配置保持原样。</summary>
    /// <param name="error">可读原因。</param>
    public static ProviderSwitchResult Rejected(string error)
        => new(false, string.Empty, string.Empty, error, []);

    /// <summary>切换已生效。</summary>
    /// <param name="vendor">生效后的供应商。</param>
    /// <param name="modelId">生效后的主模型。</param>
    /// <param name="notes">附加说明。</param>
    public static ProviderSwitchResult Switched(string vendor, string modelId, IReadOnlyList<string> notes)
        => new(true, vendor, modelId, null, notes);
}
