namespace JoinCode.App.Modules;

/// <summary>
/// 插件加载清单 — <c>resources/composition/plugins.yaml</c> 的运行期视图（TASK169 P4）。
/// <para>
/// 此前「加载哪 6 个插件、哪两个受能力门控、加载顺序」写死在 <c>McpInitModule.StartPluginLoads</c>；
/// 现在清单在 YAML 里，引擎只负责按清单查 <see cref="CapabilityPluginCatalog"/> 的静态工厂并加载。
/// 插件类型用 <c>type</c> 做声明式对账（与目录里的 TypeName 必须一致），但<b>不做字符串反射加载</b>——
/// NativeAOT 下反射构建泛型插件类型不可靠，工厂由编译期引用固定。
/// </para>
/// <para>
/// fail-closed 边界：清单缺失/非法、<c>required: true</c> 的插件没有工厂、门控能力未在
/// <c>capabilities.yaml</c> 声明，一律在启动装配阶段抛错（<see cref="Validate"/>）。
/// </para>
/// </summary>
internal sealed class PluginManifest {
    /// <summary>内嵌资源逻辑名 — 必须与 Engine.csproj 的 EmbeddedResource LogicalName 一致。</summary>
    private const string ResourceName = "JoinCode.Engine.composition.plugins.yaml";

    /// <summary>外部插件清单文件环境变量 — 整体覆盖内嵌版本（不提供目录形式，插件只有一张表）。</summary>
    internal const string ExternalFileEnvVar = "JCC_PLUGINS_FILE";

    private static readonly Lazy<PluginManifest> LazyCurrent = new(static () => Load());

    /// <summary>当前生效的插件清单（首次访问时加载，加载失败异常会被 <see cref="Lazy{T}"/> 缓存）。</summary>
    internal static PluginManifest Current => LazyCurrent.Value;

    private readonly FrozenSet<string> _ids;

    private PluginManifest(IReadOnlyList<PluginEntry> plugins, string source) {
        Plugins = plugins;
        Source = source;
        _ids = plugins.Select(static p => p.Id).ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>插件条目（保持 YAML 声明顺序 — 诊断与加载顺序一致）。</summary>
    internal IReadOnlyList<PluginEntry> Plugins { get; }

    /// <summary>来源标识（<c>embedded:...</c> 或 <c>external:...</c>）。</summary>
    internal string Source { get; }

    /// <summary>判断插件 id 是否已登记。</summary>
    /// <param name="pluginId">插件 id。</param>
    /// <returns>已登记返回 <see langword="true"/>。</returns>
    internal bool Contains(PluginId pluginId) => _ids.Contains(pluginId.Value);

    /// <summary>
    /// 装配前校验 — 清单之间的交叉引用必须闭合，否则启动失败（不做静默跳过）。
    /// </summary>
    /// <param name="capabilities">已加载的能力清单。</param>
    /// <exception cref="InvalidOperationException">门控能力未声明 / required 插件无工厂 / 能力声明的插件未登记。</exception>
    internal void Validate(CapabilityManifest capabilities) {
        ArgumentNullException.ThrowIfNull(capabilities);

        foreach (var plugin in Plugins) {
            if (plugin.Capability is { } gate && !capabilities.Contains(gate)) {
                throw new InvalidOperationException(
                    $"[COMPOSE] plugins.yaml 的插件 '{plugin.Id}' 门控能力 '{gate}' 未在 capabilities.yaml 声明。" +
                    "处置: 在 capabilities.yaml 补该能力，或修正 plugins.yaml 的 capability 字段。");
            }

            if (plugin.Required && !CapabilityPluginCatalog.TryGet(PluginId.From(plugin.Id), out _)) {
                throw new InvalidOperationException(
                    $"[COMPOSE] required 插件 '{plugin.Id}' 没有实现工厂（type: {plugin.Type}）。" +
                    "处置: 在 CapabilityPluginCatalog 登记工厂，或把该条从 plugins.yaml 删除。");
            }
        }

        foreach (var capability in capabilities.Capabilities) {
            if (capability.Plugin is { } pluginId && !Contains(PluginId.From(pluginId))) {
                throw new InvalidOperationException(
                    $"[COMPOSE] capabilities.yaml 的能力 '{capability.Id}' 声明的插件 '{pluginId}' 未在 plugins.yaml 登记。" +
                    "处置: 在 plugins.yaml 补该插件，或删除能力上的 plugin 字段。");
            }
        }
    }

    /// <summary>
    /// 加载插件清单 — 默认内嵌资源；<c>JCC_PLUGINS_FILE</c> 指向外部文件时整体覆盖（fail-closed）。
    /// </summary>
    /// <param name="assembly">内嵌资源所在程序集；为空时用本类型所在程序集。</param>
    /// <param name="externalFile">外部文件路径；为空时读环境变量。</param>
    /// <returns>解析完成的插件清单。</returns>
    internal static PluginManifest Load(Assembly? assembly = null, string? externalFile = null) {
        var asm = assembly ?? typeof(PluginManifest).Assembly;
        var file = externalFile ?? Environment.GetEnvironmentVariable(ExternalFileEnvVar);

        string yaml;
        string source;
        if (!string.IsNullOrWhiteSpace(file)) {
            if (!File.Exists(file)) {
                throw new InvalidOperationException(
                    $"[COMPOSE-RESOURCE] 环境变量 {ExternalFileEnvVar} 指向的文件不存在: {file}。" +
                    "处置: 修正路径，或删除该环境变量以使用内嵌插件清单。");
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
        Diag.WriteLine($"[CAPS-MANIFEST] plugins={manifest.Plugins.Count} source={manifest.Source}");
        return manifest;
    }

    /// <summary>解析插件清单文本（YAML 语法错误与字段缺失统一带来源行列）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>解析结果。</returns>
    internal static PluginManifest Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var sequence = SimpleYaml.TryGetSequence(root, "plugins", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'plugins'（插件序列）");

        var result = new List<PluginEntry>(sequence.Children.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var child in sequence.Children) {
            if (child is not YamlMappingNode map) {
                throw SimpleYaml.Fail(source, child, "plugins 的元素必须是映射");
            }

            var id = SimpleYaml.RequireScalar(map, "id", source);
            if (!seen.Add(id)) {
                throw SimpleYaml.Fail(source, map, $"插件 id '{id}' 重复声明");
            }

            var type = SimpleYaml.RequireScalar(map, "type", source);
            // name 是 /plugin list|disable|enable 展示与持久化使用的名称（与 plugin.Name 一致）；
            // 缺省回退 id，兼容旧清单与测试清单。
            var displayName = SimpleYaml.TryGetScalar(map, "name");
            var capability = SimpleYaml.TryGetScalar(map, "capability");
            var required = ParseBool(SimpleYaml.TryGetScalar(map, "required"), defaultValue: false, map, source, "required");
            var load = ParseLoadMode(SimpleYaml.TryGetScalar(map, "load"), map, source);
            result.Add(new PluginEntry(
                id,
                string.IsNullOrWhiteSpace(displayName) ? id : displayName.Trim(),
                type,
                string.IsNullOrWhiteSpace(capability) ? null : capability,
                required,
                load));
        }

        return new PluginManifest(result, source);
    }

    private static bool ParseBool(string? raw, bool defaultValue, YamlMappingNode map, string source, string field) {
        if (string.IsNullOrWhiteSpace(raw)) return defaultValue;
        return bool.TryParse(raw, out var value)
            ? value
            : throw SimpleYaml.Fail(source, map, $"字段 '{field}' 必须是 true/false，实际为 '{raw}'");
    }

    private static PluginLoadMode ParseLoadMode(string? raw, YamlMappingNode map, string source) {
        if (string.IsNullOrWhiteSpace(raw)) return PluginLoadMode.Background;
        return raw.Trim().ToLowerInvariant() switch {
            "background" => PluginLoadMode.Background,
            "foreground" => PluginLoadMode.Foreground,
            "ondemand" => PluginLoadMode.OnDemand,
            _ => throw SimpleYaml.Fail(source, map,
                $"字段 'load' 必须是 background/foreground/ondemand，实际为 '{raw}'")
        };
    }
}

/// <summary>插件加载时机。</summary>
internal enum PluginLoadMode {
    /// <summary>后台并行加载（默认 — 启动不等插件墙钟，工具就绪后自动补齐）。</summary>
    Background,
    /// <summary>启动关键路径等待加载完成；失败且 required 时启动失败。</summary>
    Foreground,
    /// <summary>不主动加载（由使用方按需解析）。</summary>
    OnDemand
}

/// <summary>
/// 单个插件条目 — YAML 字段的一一映射。
/// </summary>
/// <param name="Id">插件 id（与 <see cref="CapabilityPluginCatalog"/> 的工厂 id 一致）。</param>
/// <param name="Name">展示名（与运行时 <c>plugin.Name</c> 一致，配置 <c>plugins.disabledPlugins</c> 按此匹配）。</param>
/// <param name="Type">插件类型全名（仅做静态对账，不做反射加载）。</param>
/// <param name="Capability">门控能力 id；为空表示无条件加载。</param>
/// <param name="Required">缺少实现或加载失败是否 fail-closed。</param>
/// <param name="Load">加载时机。</param>
internal sealed record PluginEntry(
    string Id,
    string Name,
    string Type,
    string? Capability,
    bool Required,
    PluginLoadMode Load);
