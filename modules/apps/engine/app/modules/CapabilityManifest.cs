namespace JoinCode.App.Modules;

/// <summary>
/// 能力清单 — <c>resources/composition/capabilities.yaml</c> 的运行期视图（TASK169 P4）。
/// <para>
/// 此前「哪些能力存在」由 <c>CapabilityNodes</c> 常量、profile 消费点、<c>EngineServiceContext</c>
/// 的六个布尔量三处各写一遍；现在三者对账的依据收敛到本文件：
/// 能力 ID / 摘要 / 服务绑定 / 引擎上下文字段都在 YAML 里，改「关掉哪个能力会失去哪些服务」
/// 不必再改引擎代码。
/// </para>
/// <para>
/// fail-closed：内嵌资源缺失、外部目录缺失、YAML 非法、重复 id 一律抛错（启动失败），
/// 不做「解析失败就当空清单」的静默降级 —— 那会让所有能力悄悄变全关或全开。
/// </para>
/// </summary>
internal sealed class CapabilityManifest {
    /// <summary>内嵌资源逻辑名 — 必须与 Engine.csproj 的 EmbeddedResource LogicalName 一致。</summary>
    private const string ResourceName = "JoinCode.Engine.composition.capabilities.yaml";

    /// <summary>外部能力清单目录环境变量 — 目录内需有 <c>capabilities.yaml</c>，整体覆盖内嵌版本。</summary>
    internal const string ExternalDirectoryEnvVar = "JCC_CAPABILITIES_DIR";

    private static readonly Lazy<CapabilityManifest> LazyCurrent = new(static () => Load());

    /// <summary>当前生效的能力清单（首次访问时加载，加载失败异常会被 <see cref="Lazy{T}"/> 缓存）。</summary>
    internal static CapabilityManifest Current => LazyCurrent.Value;

    private readonly FrozenSet<string> _ids;

    private CapabilityManifest(IReadOnlyList<CapabilityEntry> capabilities, string source) {
        Capabilities = capabilities;
        Source = source;
        _ids = capabilities.Select(static c => c.Id).ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>能力条目（保持 YAML 声明顺序）。</summary>
    internal IReadOnlyList<CapabilityEntry> Capabilities { get; }

    /// <summary>来源标识（<c>embedded:...</c> 或 <c>external:...</c>）—— 打点与报错用。</summary>
    internal string Source { get; }

    /// <summary>判断能力 ID 是否在清单中声明。</summary>
    /// <param name="capabilityId">能力节点 ID。</param>
    /// <returns>已声明返回 <see langword="true"/>。</returns>
    internal bool Contains(string capabilityId) => _ids.Contains(capabilityId);

    /// <summary>
    /// 计算当前启用能力对应的引擎上下文字段集合 —— <c>EngineServiceContext</c> 只按这份集合决定解析哪些服务。
    /// </summary>
    /// <param name="capabilities">运行期能力视图（profile 驱动）。</param>
    /// <returns>启用能力声明的全部 context 字段名。</returns>
    internal IReadOnlySet<string> EnabledContextFields(Composition.NodeRegistry.CapabilitySet capabilities) {
        ArgumentNullException.ThrowIfNull(capabilities);
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capability in Capabilities) {
            if (!capabilities.IsEnabled(capability.Id)) continue;
            foreach (var field in capability.Context) fields.Add(field);
        }
        return fields;
    }

    /// <summary>
    /// 加载能力清单 — 默认内嵌资源；<c>JCC_CAPABILITIES_DIR</c> 指向外部目录时整体覆盖（fail-closed）。
    /// </summary>
    /// <param name="assembly">内嵌资源所在程序集；为空时用本类型所在程序集。</param>
    /// <param name="externalDirectory">外部目录；为空时读环境变量。</param>
    /// <returns>解析完成的能力清单。</returns>
    internal static CapabilityManifest Load(Assembly? assembly = null, string? externalDirectory = null) {
        var asm = assembly ?? typeof(CapabilityManifest).Assembly;
        var directory = externalDirectory ?? Environment.GetEnvironmentVariable(ExternalDirectoryEnvVar);

        string yaml;
        string source;
        if (!string.IsNullOrWhiteSpace(directory)) {
            if (!Directory.Exists(directory)) {
                throw new InvalidOperationException(
                    $"[COMPOSE-RESOURCE] 环境变量 {ExternalDirectoryEnvVar} 指向的目录不存在: {directory}。" +
                    "处置: 修正路径，或删除该环境变量以使用内嵌能力清单。");
            }

            var file = Path.Combine(directory, "capabilities.yaml");
            if (!File.Exists(file)) {
                throw new InvalidOperationException(
                    $"[COMPOSE-RESOURCE] 环境变量 {ExternalDirectoryEnvVar} 指向的目录里没有 capabilities.yaml: {directory}。" +
                    "处置: 放入清单文件，或删除该环境变量以使用内嵌能力清单。");
            }

            yaml = File.ReadAllText(file);
            source = "external:" + file;
        } else {
            using var stream = asm.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException(
                    $"[COMPOSE-RESOURCE] 未找到内嵌资源 '{ResourceName}'；检查 Engine.csproj 的 EmbeddedResource 声明。");
            using var reader = new StreamReader(stream);
            yaml = reader.ReadToEnd();
            source = "embedded:" + ResourceName;
        }

        var manifest = Parse(yaml, source);
        Diag.WriteLine($"[CAPS-MANIFEST] capabilities={manifest.Capabilities.Count} source={manifest.Source}");
        return manifest;
    }

    /// <summary>解析能力清单文本（YAML 语法错误与字段缺失统一带来源行列）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>解析结果。</returns>
    internal static CapabilityManifest Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var sequence = SimpleYaml.TryGetSequence(root, "capabilities", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'capabilities'（能力序列）");

        var result = new List<CapabilityEntry>(sequence.Children.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var child in sequence.Children) {
            if (child is not YamlMappingNode map) {
                throw SimpleYaml.Fail(source, child, "capabilities 的元素必须是映射");
            }

            var id = SimpleYaml.RequireScalar(map, "id", source);
            if (!seen.Add(id)) {
                throw SimpleYaml.Fail(source, map, $"能力 id '{id}' 重复声明");
            }

            var summary = SimpleYaml.TryGetScalar(map, "summary") ?? string.Empty;
            var services = SimpleYaml.GetScalarList(map, "services", source);
            var context = SimpleYaml.GetScalarList(map, "context", source);
            var plugin = SimpleYaml.TryGetScalar(map, "plugin");
            result.Add(new CapabilityEntry(id, summary, services, context, string.IsNullOrWhiteSpace(plugin) ? null : plugin));
        }

        return new CapabilityManifest(result, source);
    }
}

/// <summary>
/// 单个能力条目 — YAML 字段的一一映射。
/// </summary>
/// <param name="Id">能力节点 ID（与 profile capabilities 消费点、CapabilityNodes 常量一致）。</param>
/// <param name="Summary">能力摘要（诊断与文档之用，不参与装配）。</param>
/// <param name="Services">绑定到 P2 服务零件的 partId 列表（未启用 P2 目录时仅作声明）。</param>
/// <param name="Context"><c>EngineServiceContext</c> 中受该能力门控的属性名列表。</param>
/// <param name="Plugin">门控的插件 id（对应 plugins.yaml）；无插件时为空。</param>
internal sealed record CapabilityEntry(
    string Id,
    string Summary,
    IReadOnlyList<string> Services,
    IReadOnlyList<string> Context,
    string? Plugin);
