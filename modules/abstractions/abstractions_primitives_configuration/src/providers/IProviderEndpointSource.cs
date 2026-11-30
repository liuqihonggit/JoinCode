namespace JoinCode.Abstractions.Configuration.Providers;

/// <summary>
/// 用户配置的供应商端点来源（TASK157）— 回答「这个供应商在配置文件里配的是哪个端点」。
/// <para><b>为什么需要单独一层</b>：<see cref="IProviderDefinitionRegistry"/> 只提供**定义**（含
/// <see cref="IProviderDefinition.DefaultEndpoint"/> 这个内置默认值），拿不到用户在
/// <c>settings.json</c> 的 <c>vendor.&lt;名称&gt;.endpoint</c> 里写的值；而那个值才是**用户意图**
/// （企业网关、区域代理、本地 mock）。运行期切换供应商时若只认定义默认值，就会把已生效的配置端点清空，
/// 请求退回协议内置的官方地址，用户却看到「已切换」。</para>
/// <para>优先级口径（与启动期 <c>SettingsMapper</c> 一致，见 ADR 0170 §7）：
/// <c>JCC_ENDPOINT</c> 环境变量 &gt; 配置端点 &gt; 定义默认值 &gt; 协议内置地址。</para>
/// </summary>
public interface IProviderEndpointSource {
    /// <summary>
    /// 尝试获取供应商在配置里显式写的端点。
    /// </summary>
    /// <param name="vendor">供应商名（与 <c>settings.json</c> 的 <c>vendor</c> 字典键一致，大小写不敏感）。</param>
    /// <param name="endpoint">命中时为配置的端点（非空）；未配置时为 <see cref="string.Empty"/>。</param>
    /// <returns>配置了非空端点返回 true；未配置或配置为空返回 false。</returns>
    bool TryGetEndpoint(string vendor, out string endpoint);
}
