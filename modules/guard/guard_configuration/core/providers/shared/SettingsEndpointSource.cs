namespace Core.Configuration.Providers;

/// <summary>
/// 从配置文件取「供应商 → 端点」映射（TASK157 / ADR 0170 §7）。
/// <para><b>数据源与启动期同源</b>：走 <see cref="SettingsLoader.LoadAllSourcesAsync"/>，即
/// User → Project → Local → Flag → Policy 五层合并 + <c>providers_llm/</c> 子文件合并，
/// 与 <c>ConfigLoader</c> 启动时喂给 <c>SettingsMapper</c> 的是同一份解析结果，
/// 不是第二套 JSON 解析。</para>
/// <para><b>为什么懒加载</b>：只有用户真的切换供应商时才需要它（<c>/vendor</c>、TUI 选择器）；
/// 从不切换的进程不该为此多读一次磁盘。首次读取后缓存 —— 与
/// <see cref="ProviderDefinitionRegistry"/> 同样是启动期快照口径，运行期改 settings.json 需重启生效。</para>
/// <para><b>为什么不复用注册表</b>：注册表只留定义（<see cref="IProviderDefinition.DefaultEndpoint"/> 是内置默认值），
/// 用户在 <c>vendor.&lt;名称&gt;.endpoint</c> 写的值属于用户意图，两者不能互相顶替。</para>
/// </summary>
public sealed class SettingsEndpointSource : IProviderEndpointSource {
    private readonly IFileSystem _fs;
    private readonly ILogger? _logger;
    private readonly Lazy<FrozenDictionary<string, string>> _endpoints;

    /// <summary>
    /// 初始化端点来源。
    /// </summary>
    /// <param name="fs">文件系统抽象（缺省为物理文件系统）。</param>
    /// <param name="logger">可选日志（读取失败只降级不抛：切换本身不该因配置文件读不动而失败）。</param>
    public SettingsEndpointSource(IFileSystem? fs = null, ILogger? logger = null) {
        _fs = fs ?? new IO.FileSystem.PhysicalFileSystem();
        _logger = logger;
        _endpoints = new Lazy<FrozenDictionary<string, string>>(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public bool TryGetEndpoint(string vendor, out string endpoint) {
        if (string.IsNullOrWhiteSpace(vendor) || !_endpoints.Value.TryGetValue(vendor.Trim(), out var found)) {
            endpoint = string.Empty;
            return false;
        }

        endpoint = found;
        return true;
    }

    private FrozenDictionary<string, string> Load() {
        try {
            // style-allow: sync-block — 切换是同步命令契约（IProviderSwitchService.SwitchTo），
            // 且首次读取后即缓存；物理文件系统 UTF-8 走 mmap 同步完成，实际不阻塞。
            var settings = SettingsLoader
                .LoadAllSourcesAsync(_fs, projectDir: _fs.GetCurrentDirectory(), logger: _logger)
                .GetAwaiter().GetResult();
            return ExtractConfiguredEndpoints(settings);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "SettingsEndpointSource: 读取供应商端点失败，切换将退回定义默认值");
            return Empty();
        }
    }

    /// <summary>
    /// 从合并后的设置里抽出「供应商 → 端点」—— 纯函数，便于单测（不做 IO）。
    /// <para>端点为空串 / 空白视为「没配」：否则会把空字符串写进 <c>provider.Endpoint</c>，
    /// 请求侧拼出的地址就少了一段。</para>
    /// </summary>
    internal static FrozenDictionary<string, string> ExtractConfiguredEndpoints(SettingsJson? settings) {
        if (settings?.Vendor is not { Count: > 0 } vendors) return Empty();

        var map = new Dictionary<string, string>(vendors.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (vendor, profile) in vendors) {
            if (!string.IsNullOrWhiteSpace(profile?.Endpoint)) {
                map[vendor] = profile.Endpoint.Trim();
            }
        }

        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static FrozenDictionary<string, string> Empty()
        => new Dictionary<string, string>(0, StringComparer.OrdinalIgnoreCase).ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
}
