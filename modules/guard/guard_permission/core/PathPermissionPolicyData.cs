namespace Core.Permission;

/// <summary>内部可读目录条目 — 来自 <c>resources/guard/path_permission.yml</c>。</summary>
internal sealed record InternalReadableDir(string Id, string RelativePath, string Reason);

/// <summary>
/// 路径权限内建策略链数据 — 严格解析 YAML；默认加载失败时退化为空内部白名单（更严格 Ask），不放过。
/// </summary>
internal sealed class PathPermissionPolicyData {
    internal const string ResourceName = "JoinCode.Guard.Permission.path_permission.yml";

    internal static readonly IReadOnlyList<string> ExpectedReadChain = [
        "unc-path", "suspicious-windows-path", "read-deny-override", "read-ask-override",
        "write-implies-read", "working-directory", "internal-readable-dirs",
        "read-allow-rule", "external-path-existence", "default-ask",
    ];

    internal static readonly IReadOnlyList<string> ExpectedWriteChain = [
        "unc-path", "suspicious-windows-path", "edit-deny-override", "edit-ask-override",
        "working-directory", "edit-allow-rule", "default-ask",
    ];

    private static readonly Lazy<PathPermissionPolicyData> SharedLazy = new(LoadSafe, LazyThreadSafetyMode.ExecutionAndPublication);

    private PathPermissionPolicyData(IReadOnlyList<string> readChain, IReadOnlyList<string> writeChain, IReadOnlyList<InternalReadableDir> internalDirs) {
        ReadChain = readChain;
        WriteChain = writeChain;
        InternalReadableDirs = internalDirs;
    }

    internal static PathPermissionPolicyData Default => SharedLazy.Value;

    internal IReadOnlyList<string> ReadChain { get; }
    internal IReadOnlyList<string> WriteChain { get; }
    internal IReadOnlyList<InternalReadableDir> InternalReadableDirs { get; }

    private static PathPermissionPolicyData LoadSafe() {
        try {
            var assembly = typeof(PathPermissionPolicyData).Assembly;
            using var stream = assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
        } catch (Exception ex) {
            Diag.WriteLine($"[PATH-PERMISSION] 内建策略配置加载失败，内部可读目录降级为空: {ex.Message}");
            return new PathPermissionPolicyData(ExpectedReadChain, ExpectedWriteChain, []);
        }
    }

    internal static PathPermissionPolicyData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        foreach (var key in root.Children.Keys) {
            if (key is not YamlScalarNode { Value: "version" or "read_chain" or "write_chain" or "internal_readable_dirs" }) {
                throw SimpleYaml.Fail(source, root, $"未知顶层字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        if (SimpleYaml.RequireScalar(root, "version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "version 必须为 1");
        }
        var readChain = ParseChain(root, "read_chain", ExpectedReadChain, source);
        var writeChain = ParseChain(root, "write_chain", ExpectedWriteChain, source);
        var dirs = ParseDirs(root, source);
        return new PathPermissionPolicyData(readChain, writeChain, dirs);
    }

    private static IReadOnlyList<string> ParseChain(YamlMappingNode root, string key, IReadOnlyList<string> expected, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (!values.SequenceEqual(expected, StringComparer.Ordinal)) {
            throw SimpleYaml.Fail(source, root, $"'{key}' 必须与已注册策略集合一致且无重复/缺项/未知 id");
        }
        return values;
    }

    private static List<InternalReadableDir> ParseDirs(YamlMappingNode root, string source) {
        var seq = SimpleYaml.TryGetSequence(root, "internal_readable_dirs", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'internal_readable_dirs'");
        var result = new List<InternalReadableDir>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in seq) {
            if (item is not YamlMappingNode map) throw SimpleYaml.Fail(source, item, "internal_readable_dirs 条目必须是映射节点");
            foreach (var key in map.Children.Keys) {
                if (key is not YamlScalarNode { Value: "id" or "relative_path" or "reason" }) {
                    throw SimpleYaml.Fail(source, map, $"未知字段 '{(key as YamlScalarNode)?.Value}'");
                }
            }
            var id = SimpleYaml.RequireScalar(map, "id", source);
            var relativePath = SimpleYaml.RequireScalar(map, "relative_path", source);
            var reason = SimpleYaml.RequireScalar(map, "reason", source);
            if (id.Length == 0 || relativePath.Length == 0 || reason.Length == 0) throw SimpleYaml.Fail(source, map, "id/relative_path/reason 不允许为空");
            if (Path.IsPathRooted(relativePath) || relativePath.Contains("..", StringComparison.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"relative_path 必须是 appDataRoot 下的相对路径: '{relativePath}'");
            }
            if (!ids.Add(id)) throw SimpleYaml.Fail(source, map, $"内部可读目录 id '{id}' 重复");
            result.Add(new InternalReadableDir(id, relativePath, reason));
        }
        return result;
    }
}