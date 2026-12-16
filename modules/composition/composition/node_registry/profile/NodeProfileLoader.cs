namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// 从内嵌资源加载 NodeProfile YAML 文件
/// Profile 文件位于 resources/profiles/ 目录，编译时嵌入为 EmbeddedResource
/// </summary>
/// <remarks>
/// P0（ADR 0178 D2）：profile 按域分片，<c>base.yaml</c> 只留 <c>name</c> + <c>includes-files</c>，
/// 节点清单落在 <c>resources/profiles/base/*.yaml</c>。分片是并行施工的硬前提：
/// 每个工作流独占自己的分片文件，避免同时改一份清单互相冲突。
/// <para>
/// 合并语义（全部 fail-closed，消息带 <c>[PROFILE-FRAGMENT]</c>）：
/// 同一 consumer 出现在多个分片 → 合并节点列表；同一 <c>consumer:node</c> 重复 → 启动失败；
/// 缺文件 / 循环 include / 空分片 → 启动失败并列出完整 include 链。
/// </para>
/// </remarks>
public static class NodeProfileLoader {
    private const string ResourcePrefix = "JoinCode.Composition.Profiles.";

    /// <summary>
    /// 从程序集内嵌资源加载所有 Profile，并按需叠加外部目录覆盖。
    /// <para>
    /// TASK100 S5：此前 profile 只存在于 EmbeddedResource（<c>Composition.csproj</c> 编译时嵌入），
    /// 改一行节点顺序都要重编译 —— 四问的第④条（不改代码改配置）因此全局不成立。
    /// 现在可通过 <c>JCC_PROFILE_DIR</c> 指定外部目录：<b>同名文件整体覆盖内嵌版本</b>，新名字则新增。
    /// </para>
    /// <para>
    /// 为什么是「整体覆盖」而不是字段级合并：yaml 本身已有 <c>inherits</c> / <c>overrides</c> / <c>excludes</c>
    /// 三个局部改写机制，想要局部改就写个小文件 <c>inherits: base</c>，比隐式的深合并可预测得多。
    /// </para>
    /// <para>
    /// P0 起外部目录同时是分片覆盖点：外部 <c>base.yaml</c> 的 <c>includes-files</c> 先按相对路径在外部目录找
    /// （同名分片整体覆盖内嵌版本），找不到再回落到内嵌分片。新增文件即新增分片。
    /// </para>
    /// </summary>
    /// <param name="assembly">内嵌资源所在程序集（默认当前程序集）。</param>
    /// <param name="fileSystem">读外部目录用的文件系统抽象；不读外部目录时可传 null。</param>
    /// <param name="externalDirectory">外部 profile 目录；为 null 时读环境变量 <c>JCC_PROFILE_DIR</c>。</param>
    /// <returns>profile 名 → 解析结果</returns>
    public static FrozenDictionary<string, NodeProfile> LoadFromResources(
        Assembly? assembly = null,
        IFileSystem? fileSystem = null,
        string? externalDirectory = null) {
        var asm = assembly ?? Assembly.GetExecutingAssembly();
        var directory = externalDirectory ?? Environment.GetEnvironmentVariable(JccEnvVar.NodeProfileDir.ToValue());
        var resources = IndexProfileResources(asm);

        var profiles = new Dictionary<string, NodeProfile>(StringComparer.Ordinal);
        foreach (var name in resources.Keys
                     .Where(static rel => !rel.Contains('/'))
                     .Select(static rel => rel[..^5])
                     .OrderBy(static n => n, StringComparer.Ordinal)) {
            try {
                var profile = LoadProfileCore(asm, resources, name, fileSystem, directory, [name]);
                if (profile is not null) profiles[name] = profile;
            } catch (Exception ex) {
                throw new InvalidOperationException($"Failed to load profile '{name}': {ex.Message}", ex);
            }
        }

        ApplyExternalOverlay(profiles, asm, resources, fileSystem, directory);
        return profiles.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// 内嵌资源索引 — 相对路径（<c>base.yaml</c> / <c>base/chat.yaml</c>）→ 逻辑资源名。
    /// <para>
    /// 归一化的理由：<c>%(RecursiveDir)</c> 在 Windows 上带反斜杠，而 include 声明写的是正斜杠；
    /// 不归一化就会出现「声明能找到、加载找不到」的平台差异。
    /// </para>
    /// </summary>
    private static Dictionary<string, string> IndexProfileResources(Assembly asm) {
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var resource in asm.GetManifestResourceNames()) {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal)) continue;
            if (!resource.EndsWith(".yaml", StringComparison.Ordinal)) continue;
            var relative = resource[ResourcePrefix.Length..].Replace('\\', '/');
            if (relative.Length <= 5) continue;
            index[relative] = resource;
        }
        return index;
    }

    /// <summary>
    /// 叠加外部 profile 目录 — 同名覆盖、新名新增；目录不存在或文件解析失败一律抛错（fail-closed）。
    /// </summary>
    /// <param name="profiles">已加载的内嵌 profile（就地修改）。</param>
    /// <param name="asm">内嵌资源所在程序集（分片回落用）。</param>
    /// <param name="resources">内嵌资源索引。</param>
    /// <param name="fileSystem">文件系统抽象（JCC9001：本程序集不得直接触盘）。</param>
    /// <param name="directory">外部目录；空则不做任何事。</param>
    private static void ApplyExternalOverlay(
        Dictionary<string, NodeProfile> profiles,
        Assembly asm,
        Dictionary<string, string> resources,
        IFileSystem? fileSystem,
        string? directory) {
        if (string.IsNullOrWhiteSpace(directory))
            return;

        if (fileSystem is null) {
            throw new InvalidOperationException(
                $"[PROFILE-DIR-NO-FS] 已通过 {JccEnvVar.NodeProfileDir.ToValue()} 指定外部 profile 目录，但当前入口没有 IFileSystem。" +
                "处置: 用宿主入口（含 DI）运行，或去掉该环境变量。");
        }

        if (!fileSystem.DirectoryExists(directory)) {
            throw new InvalidOperationException(
                $"[PROFILE-DIR-NOT-FOUND] 环境变量 {JccEnvVar.NodeProfileDir.ToValue()} 指向的目录不存在: {directory}。" +
                "处置: 修正路径，或删除该环境变量以使用内嵌 profile。");
        }

        var applied = 0;
        foreach (var file in fileSystem.EnumerateFiles(directory, "*.yaml", SearchOption.TopDirectoryOnly)
                     .OrderBy(static path => path, StringComparer.Ordinal)) {
            var name = Path.GetFileNameWithoutExtension(file);
            var yaml = string.Join("\n", fileSystem.ReadAllLines(file));
            NodeProfile profile;
            try {
                profile = ParseYaml(name, yaml);
                profile = ApplyIncludesFiles(
                    profile,
                    yaml,
                    sourceName: file,
                    resolve: relative => {
                        var external = TryReadExternalFragment(fileSystem, directory, relative);
                        if (external is not null) return ParseFragment(relative, external);
                        var embedded = TryReadEmbeddedFragment(asm, resources, relative);
                        return embedded is null ? null : ParseFragment(relative, embedded);
                    },
                    chain: [name]);
            } catch (Exception ex) {
                throw new InvalidOperationException($"[PROFILE-DIR-PARSE] 外部 profile '{file}' 解析失败: {ex.Message}", ex);
            }

            var action = profiles.ContainsKey(name) ? "override" : "add";
            profiles[name] = profile;
            applied++;
            Diag.WriteLine($"[PROFILE] external {action}: {name} <- {file}");
        }

        if (applied == 0) {
            throw new InvalidOperationException(
                $"[PROFILE-DIR-EMPTY] 外部 profile 目录里没有任何 .yaml: {directory}。" +
                "处置: 放入 profile 文件，或删除该环境变量。");
        }
    }

    /// <summary>加载单个内嵌 Profile（含分片展开）。</summary>
    /// <param name="asm">内嵌资源所在程序集。</param>
    /// <param name="name">profile 名（不含扩展名）。</param>
    /// <returns>解析结果；资源不存在返回 <see langword="null"/>。</returns>
    public static NodeProfile? LoadProfile(Assembly asm, string name) =>
        LoadProfileCore(asm, IndexProfileResources(asm), name, fileSystem: null, externalDirectory: null, chain: [name]);

    /// <summary>
    /// 枚举各 profile 声明的分片及其消费点数 —— <c>--dump-nodes --json</c> 的 <c>fragments</c> 段数据源。
    /// <para>
    /// 只读诊断：不参与装配决策，找不到分片时如实返回 <c>consumers=0</c> 而不是抛错
    /// （装配路径上的 fail-closed 由 <see cref="LoadProfileCore"/> 负责，两处职责不混）。
    /// </para>
    /// </summary>
    /// <param name="assembly">内嵌资源所在程序集（默认当前程序集）。</param>
    /// <param name="fileSystem">外部目录文件系统（可为 null）。</param>
    /// <param name="externalDirectory">外部 profile 目录；为 null 时读环境变量 <c>JCC_PROFILE_DIR</c>。</param>
    /// <returns>分片描述列表（按 profile、文件路径序数排序）。</returns>
    public static IReadOnlyList<ProfileFragmentInfo> DescribeFragments(
        Assembly? assembly = null,
        IFileSystem? fileSystem = null,
        string? externalDirectory = null) {
        var asm = assembly ?? Assembly.GetExecutingAssembly();
        var directory = externalDirectory ?? Environment.GetEnvironmentVariable(JccEnvVar.NodeProfileDir.ToValue());
        var resources = IndexProfileResources(asm);

        var result = new List<ProfileFragmentInfo>();
        foreach (var relative in resources.Keys.Where(static rel => !rel.Contains('/')).OrderBy(static rel => rel, StringComparer.Ordinal)) {
            var profileName = relative[..^5];
            var yaml = string.IsNullOrWhiteSpace(directory)
                ? TryReadEmbeddedFragment(asm, resources, relative)
                : TryReadExternalFragment(fileSystem, directory, relative) ?? TryReadEmbeddedFragment(asm, resources, relative);
            if (yaml is null) continue;

            foreach (var fragment in ReadIncludesFiles(yaml)) {
                var text = (string.IsNullOrWhiteSpace(directory) ? null : TryReadExternalFragment(fileSystem, directory, fragment))
                           ?? TryReadEmbeddedFragment(asm, resources, fragment);
                var consumers = 0;
                if (text is not null) {
                    try {
                        consumers = ParseYaml(fragment, text).Consumers.Count;
                    } catch (InvalidOperationException) {
                        consumers = 0;
                    }
                }
                result.Add(new ProfileFragmentInfo(profileName, fragment, consumers));
            }
        }

        return result
            .OrderBy(static f => f.Profile, StringComparer.Ordinal)
            .ThenBy(static f => f.File, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 加载单个内嵌 Profile 并展开 <c>includes-files</c>。
    /// </summary>
    /// <param name="asm">内嵌资源所在程序集。</param>
    /// <param name="resources">内嵌资源索引。</param>
    /// <param name="name">profile 名。</param>
    /// <param name="fileSystem">外部目录文件系统（可能为 null）。</param>
    /// <param name="externalDirectory">外部 profile 目录（可能为空）。</param>
    /// <param name="chain">已展开的 include 链（循环检测与错误提示）。</param>
    /// <returns>解析结果；资源不存在返回 <see langword="null"/>。</returns>
    private static NodeProfile? LoadProfileCore(
        Assembly asm,
        Dictionary<string, string> resources,
        string name,
        IFileSystem? fileSystem,
        string? externalDirectory,
        List<string> chain) {
        var relative = $"{name}.yaml";
        if (!resources.TryGetValue(relative, out var resourceName)) return null;

        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        var yaml = reader.ReadToEnd();

        var profile = ParseYaml(name, yaml);

        // 外部目录里的同名分片优先（整体覆盖语义），否则用内嵌分片。
        NodeProfile? ResolveFragment(string fragmentRelative) {
            if (!string.IsNullOrWhiteSpace(externalDirectory)) {
                var external = TryReadExternalFragment(fileSystem, externalDirectory, fragmentRelative);
                if (external is not null) return ParseFragment(fragmentRelative, external);
            }
            var embedded = TryReadEmbeddedFragment(asm, resources, fragmentRelative);
            return embedded is null ? null : ParseFragment(fragmentRelative, embedded);
        }

        return ApplyIncludesFiles(profile, yaml, sourceName: resourceName, resolve: ResolveFragment, chain: chain);
    }

    /// <summary>按 include 路径读外部目录中的分片。</summary>
    private static string? TryReadExternalFragment(IFileSystem? fileSystem, string? directory, string relative) {
        if (fileSystem is null || string.IsNullOrWhiteSpace(directory)) return null;
        var path = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
        if (!fileSystem.FileExists(path)) return null;
        return string.Join("\n", fileSystem.ReadAllLines(path));
    }

    /// <summary>按 include 路径读内嵌资源中的分片。</summary>
    private static string? TryReadEmbeddedFragment(Assembly asm, Dictionary<string, string> resources, string relative) {
        if (!resources.TryGetValue(relative, out var resourceName)) return null;
        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// 解析一个分片文件 — 分片必须只含 <c>consumers:</c>，不得自带拓扑改写或再嵌套分片，
    /// 否则「谁改写了整条链」会变得不可追踪。
    /// </summary>
    private static NodeProfile ParseFragment(string relative, string yaml) {
        var fragment = ParseYaml(relative, yaml);
        if (fragment.Inherits is not null || fragment.Excludes.Count > 0 || fragment.Overrides.Count > 0
            || fragment.Includes.Count > 0 || ReadIncludesFiles(yaml).Count > 0)
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} 分片 '{relative}' 只允许声明 consumers:，" +
                "不得含 inherits/excludes/overrides/includes/includes-files。处置: 把拓扑改写放进 profile 本体（base.yaml）。");

        if (fragment.Consumers.Count == 0)
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} 分片 '{relative}' 为空（没有任何 consumer）。" +
                "处置: 删除 includes-files 里的该条，或补上节点清单。");
        return fragment;
    }

    /// <summary>
    /// 展开 <c>includes-files</c> 并把分片节点并入 profile 本体。
    /// </summary>
    /// <param name="profile">已解析的 profile 本体。</param>
    /// <param name="yaml">profile 原文（用于读 includes-files）。</param>
    /// <param name="sourceName">来源名（内嵌逻辑名或外部路径，错误提示用）。</param>
    /// <param name="resolve">分片解析器；返回 null 表示找不到该分片。</param>
    /// <param name="chain">include 链（循环检测与错误提示）。</param>
    /// <returns>合并后的 profile。</returns>
    private static NodeProfile ApplyIncludesFiles(
        NodeProfile profile,
        string yaml,
        string sourceName,
        Func<string, NodeProfile?> resolve,
        List<string> chain) {
        var includeFiles = ReadIncludesFiles(yaml);
        if (includeFiles.Count == 0) return profile;

        if (chain.Count >= 16)
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} include 链过深（链: {string.Join(" -> ", chain)}）。处置: 收敛分片层级。");

        var consumers = new Dictionary<string, ConsumerConfig>(profile.Consumers, StringComparer.Ordinal);
        var origins = new Dictionary<string, string>(StringComparer.Ordinal);
        var totalNodes = 0;

        foreach (var relative in includeFiles) {
            var fragment = ResolveFragment(relative, sourceName, resolve, chain);

            chain.Add(relative);
            try {
                totalNodes += MergeFragment(consumers, origins, relative, sourceName, fragment);
            } finally {
                chain.RemoveAt(chain.Count - 1);
            }
        }

        Diag.WriteLine(
            $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} profile={profile.Name} fragments={includeFiles.Count} nodes={totalNodes}");

        return profile with { Consumers = consumers.ToFrozenDictionary(StringComparer.Ordinal) };
    }

    private static NodeProfile ResolveFragment(
        string relative,
        string sourceName,
        Func<string, NodeProfile?> resolve,
        List<string> chain) {
        if (chain.Contains(relative, StringComparer.Ordinal))
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} include 出现循环：{string.Join(" -> ", chain)} -> {relative}。" +
                "处置: 去掉环上的一个 includes-files 条目。");

        NodeProfile? fragment;
        try {
            fragment = resolve(relative);
        } catch (InvalidOperationException) {
            throw;
        } catch (Exception ex) {
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} 分片 '{relative}' 解析失败（来源: {sourceName}）: {ex.Message}", ex);
        }

        if (fragment is null)
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} 分片不存在: '{relative}'" +
                $"（由 {sourceName} 声明，链: {string.Join(" -> ", chain)}）。" +
                "处置: 核对 includes-files 的相对路径与文件名大小写，或补上该分片文件。");
        return fragment;
    }

    private static int MergeFragment(
        Dictionary<string, ConsumerConfig> consumers,
        Dictionary<string, string> origins,
        string relative,
        string sourceName,
        NodeProfile fragment) {
        var totalNodes = 0;
        foreach (var (consumerId, config) in fragment.Consumers) {
            totalNodes += config.Nodes.Count;
            if (!consumers.TryGetValue(consumerId, out var existing)) {
                consumers[consumerId] = config;
                origins[consumerId] = relative;
                continue;
            }

            if (!string.Equals(existing.Contract, config.Contract, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} 消费点 '{consumerId}' 在多个分片里契约不一致：" +
                    $"'{existing.Contract}'（{origins.GetValueOrDefault(consumerId, sourceName)}） vs " +
                    $"'{config.Contract}'（{relative}）。处置: 只在一个分片里声明 contract。");

            var seen = new HashSet<string>(existing.Nodes.Select(static n => n.Id), StringComparer.Ordinal);
            foreach (var node in config.Nodes) {
                if (!seen.Add(node.Id))
                    throw new InvalidOperationException(
                        $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} 节点重复声明: '{consumerId}:{node.Id}' 同时出现在 " +
                        $"'{origins.GetValueOrDefault(consumerId, sourceName)}' 与 '{relative}'。" +
                        "处置: 同一 consumer:node 只能声明一次（静默去重会掩盖真实拼写错误）。");
            }

            consumers[consumerId] = existing with { Nodes = [.. existing.Nodes, .. config.Nodes] };
        }
        return totalNodes;
    }

    /// <summary>
    /// 读取 <c>includes-files:</c> 序列（相对路径，正斜杠）。
    /// <para>
    /// 单独读取而不塞进 <c>NodeProfile</c> 的理由：该记录属「抽象组合层」公共契约，
    /// P0 不扩大其字段面（分片是装配层概念，运行期只有解析结果有意义）。
    /// </para>
    /// </summary>
    /// <param name="yaml">profile 原文。</param>
    /// <returns>分片相对路径列表（保持声明顺序）。</returns>
    private static List<string> ReadIncludesFiles(string yaml) {
        var result = new List<string>();
        var yamlStream = new YamlStream();
        yamlStream.Load(new StringReader(yaml));
        if (yamlStream.Documents.Count == 0) return result;
        if (yamlStream.Documents[0].RootNode is not YamlMappingNode root) return result;
        if (!root.Children.TryGetValue("includes-files", out var node)) return result;
        if (node is not YamlSequenceNode sequence)
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} 'includes-files' 必须是序列（- base/chat.yaml）。");

        foreach (var item in sequence.Children) {
            var value = item.ToString();
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(
                    $"{JoinCode.Abstractions.Parts.PartDiagTags.ProfileFragment} 'includes-files' 含空条目。");
            result.Add(value.Replace('\\', '/').Trim());
        }
        return result;
    }

    /// <summary>解析 YAML 文本为 NodeProfile</summary>
    public static NodeProfile ParseYaml(string name, string yaml) {
        var yamlStream = new YamlStream();
        yamlStream.Load(new StringReader(yaml));

        if (yamlStream.Documents.Count == 0) throw new InvalidOperationException($"Profile '{name}' YAML 为空");
        if (yamlStream.Documents[0].RootNode is not YamlMappingNode root) throw new InvalidOperationException($"Profile '{name}' YAML root node must be a mapping, got {yamlStream.Documents[0].RootNode.GetType().Name}");

        var inherits = root.Children.TryGetValue("inherits", out var inheritsNode) ? inheritsNode.ToString() : null;

        return new NodeProfile(
            Name: name,
            Inherits: inherits,
            Consumers: ParseConsumers(root, name).ToFrozenDictionary(StringComparer.Ordinal),
            Excludes: ParseExcludes(root),
            Overrides: ParseOverrides(root, name),
            Includes: ParseIncludes(root, name)
        );
    }

    private static Dictionary<string, ConsumerConfig> ParseConsumers(YamlMappingNode root, string name) {
        var consumers = new Dictionary<string, ConsumerConfig>(StringComparer.Ordinal);
        if (!root.Children.TryGetValue("consumers", out var consumersNode)) {
            return consumers;
        }
        if (consumersNode is not YamlMappingNode consumersMapping)
            throw new InvalidOperationException($"Profile '{name}': 'consumers' must be a mapping, got {consumersNode.GetType().Name}");
        foreach (var (key, value) in consumersMapping.Children) {
            var consumerId = key.ToString() ?? "";
            if (string.IsNullOrEmpty(consumerId))
                throw new InvalidOperationException($"Profile '{name}': consumer has empty key");
            var nodes = ParseConsumerNodes(value, name);
            consumers[consumerId] = new ConsumerConfig(consumerId, nodes.ToArray(), ParseContract(value, name, consumerId));
        }
        return consumers;
    }

    private static FrozenSet<string> ParseExcludes(YamlMappingNode root) {
        if (root.Children.TryGetValue("excludes", out var excludesNode) && excludesNode is YamlSequenceNode excludesSeq) {
            return excludesSeq.Children.Select(n => n.ToString() ?? "").ToFrozenSet(StringComparer.Ordinal);
        }
        return FrozenSet<string>.Empty;
    }

    private static NodeProfileOverride[] ParseOverrides(YamlMappingNode root, string name) {
        if (!root.Children.TryGetValue("overrides", out var overridesNode) || overridesNode is not YamlSequenceNode overridesSeq) {
            return Array.Empty<NodeProfileOverride>();
        }
        var overrideList = new List<NodeProfileOverride>();
        foreach (var item in overridesSeq.Children) {
            if (item is not YamlMappingNode overrideMap) continue;
            var consumer = overrideMap.Children.TryGetValue("consumer", out var c) ? c.ToString() ?? "" : "";
            var node = overrideMap.Children.TryGetValue("node", out var n) ? n.ToString() ?? "" : "";
            var priority = overrideMap.Children.TryGetValue("priority", out var p)
                ? int.TryParse(p.ToString(), out var pv) ? pv : throw new InvalidOperationException($"Profile '{name}': override for consumer '{consumer}', node '{node}' has invalid priority value '{p}'")
                : (int?)null;
            var config = overrideMap.Children.TryGetValue("config", out var cfg) && cfg is YamlMappingNode cfgMap
                ? cfgMap.Children.ToFrozenDictionary(k => k.Key.ToString() ?? "", v => v.Value.ToString() ?? "", StringComparer.Ordinal)
                : null;
            overrideList.Add(new NodeProfileOverride(consumer, node, priority, config));
        }
        return overrideList.ToArray();
    }

    private static FrozenDictionary<string, ConsumerConfig> ParseIncludes(YamlMappingNode root, string name) {
        if (!root.Children.TryGetValue("includes", out var includesNode) || includesNode is not YamlMappingNode includesMap) {
            return FrozenDictionary<string, ConsumerConfig>.Empty;
        }
        var includeDict = new Dictionary<string, ConsumerConfig>(StringComparer.Ordinal);
        foreach (var (key, value) in includesMap.Children) {
            var consumerId = key.ToString() ?? "";
            if (string.IsNullOrEmpty(consumerId))
                throw new InvalidOperationException($"Profile '{name}': include consumer has empty key");
            var nodes = ParseConsumerNodes(value, name);
            includeDict[consumerId] = new ConsumerConfig(consumerId, nodes.ToArray(), ParseContract(value, name, consumerId));
        }
        return includeDict.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// 解析消费点的节点列表 — 支持两种 YAML 格式：
    /// 1. { nodes: [...] } — mapping 包含 nodes 字段（标准格式）
    /// 2. [...] — 直接是序列（简写格式）
    /// </summary>
    private static List<NodeEntryConfig> ParseConsumerNodes(YamlNode value, string profileName) {
        if (value is YamlMappingNode mapping) {
            if (mapping.Children.TryGetValue("nodes", out var nodesNode))
                return ParseNodeList(nodesNode, profileName);
            return new List<NodeEntryConfig>();
        }
        return ParseNodeList(value, profileName);
    }

    /// <summary>
    /// 解析消费点的装配契约 — 未声明返回 <see langword="null"/>（交由继承链决定），
    /// 非法值直接报错并列出合法清单，避免拼错后静默降级为 middleware。
    /// </summary>
    /// <param name="value">消费点 YAML 节点（mapping 或简写序列）。</param>
    /// <param name="profileName">Profile 名（错误提示用）。</param>
    /// <param name="consumerId">消费点 ID（错误提示用）。</param>
    /// <returns>规范化后的契约值；未声明返回 <see langword="null"/>。</returns>
    private static string? ParseContract(YamlNode value, string profileName, string consumerId) {
        if (value is not YamlMappingNode mapping) return null;
        if (!mapping.Children.TryGetValue("contract", out var contractNode)) return null;

        var raw = contractNode.ToString() ?? "";
        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException(
                $"Profile '{profileName}': 消费点 '{consumerId}' 的 contract 为空。合法值: {string.Join(", ", NodeContract.All)}");

        if (!NodeContract.IsValid(raw))
            throw new InvalidOperationException(
                $"Profile '{profileName}': 消费点 '{consumerId}' 的 contract '{raw}' 非法。" +
                $"合法值: {string.Join(", ", NodeContract.All)}。" +
                $"正确写法: consumers.{consumerId}.contract: {NodeContract.Middleware}|{NodeContract.Guard}|{NodeContract.Provider}|{NodeContract.Role}|{NodeContract.Capability}|{NodeContract.CommandGroup}");

        return NodeContract.Normalize(raw);
    }

    private static List<NodeEntryConfig> ParseNodeList(YamlNode node, string profileName) {
        var result = new List<NodeEntryConfig>();
        if (node is not YamlSequenceNode seq) return result;

        foreach (var item in seq.Children) {
            if (item is not YamlMappingNode map) continue;
            var id = map.Children.TryGetValue("id", out var idNode) ? idNode.ToString() ?? "" : "";
            if (string.IsNullOrEmpty(id))
                throw new InvalidOperationException($"Profile '{profileName}': node entry has empty or missing 'id' field");
            var priority = map.Children.TryGetValue("priority", out var priNode)
                ? int.TryParse(priNode.ToString(), out var p) ? p : throw new InvalidOperationException($"Profile '{profileName}': node '{id}' has invalid priority value '{priNode}'")
                : 0;
            var enabledWhen = map.Children.TryGetValue("enabled-when", out var enNode) ? enNode.ToString() : null;
            var config = map.Children.TryGetValue("config", out var cfgNode) && cfgNode is YamlMappingNode cfgMap
                ? cfgMap.Children.ToFrozenDictionary(k => k.Key.ToString() ?? "", v => v.Value.ToString() ?? "", StringComparer.Ordinal)
                : FrozenDictionary<string, string>.Empty;
            result.Add(new NodeEntryConfig(id, priority, enabledWhen, config));
        }
        return result;
    }
}
