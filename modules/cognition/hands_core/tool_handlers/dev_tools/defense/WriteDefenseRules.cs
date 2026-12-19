namespace Tools.Handlers;

/// <summary>
/// 写入防御操作类型 — 与 <c>resources/guard/write_defense.yml</c> 中的操作键一一对应（DSG062 P1-1 / TASK317）。
/// </summary>
public enum WriteDefenseOperation {
    /// <summary>file_write 工具</summary>
    FileWrite,
    /// <summary>file_edit 工具（完整编辑校验链）</summary>
    FileEdit,
    /// <summary>正则编辑</summary>
    FileEditRegex,
    /// <summary>插入行</summary>
    FileInsertLines,
    /// <summary>删除行（不引入新内容，无密钥检测）</summary>
    FileDeleteLines,
    /// <summary>批量编辑</summary>
    FileBatchEdit,
    /// <summary>apply_patch</summary>
    FilePatch,
    /// <summary>删除前路径校验（UNC + 沙箱解析）</summary>
    FileDelete,
    /// <summary>删除审批后的写前备份</summary>
    FileDeleteBackup,
    /// <summary>BundledSkill 单文件替换</summary>
    SkillFileReplace,
    /// <summary>BundledSkill 单文件删除</summary>
    SkillFileDelete,
}

/// <summary>
/// 写入防御规则数据 — <c>resources/guard/write_defense.yml</c> 唯一加载入口（DSG062 P1-1 / TASK317）。
/// </summary>
internal sealed class WriteDefenseRules {
    /// <summary>内嵌资源逻辑名。</summary>
    public const string ResourceName = "JoinCode.Hands.Core.write_defense.yml";

    private static readonly Lazy<WriteDefenseRules> LazyDefault = new(LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>默认规则（内嵌 YAML 严格加载）。</summary>
    public static WriteDefenseRules Default => LazyDefault.Value;

    /// <summary>操作键（kebab-case）→ 步骤 id 列表。</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Operations { get; init; }

    /// <summary>枚举操作与 YAML 操作键映射。</summary>
    /// <param name="operation">操作类型。</param>
    /// <returns>kebab-case 操作键。</returns>
    public static string KeyOf(WriteDefenseOperation operation) => operation switch {
        WriteDefenseOperation.FileWrite => "file-write",
        WriteDefenseOperation.FileEdit => "file-edit",
        WriteDefenseOperation.FileEditRegex => "file-edit-regex",
        WriteDefenseOperation.FileInsertLines => "file-insert-lines",
        WriteDefenseOperation.FileDeleteLines => "file-delete-lines",
        WriteDefenseOperation.FileBatchEdit => "file-batch-edit",
        WriteDefenseOperation.FilePatch => "file-patch",
        WriteDefenseOperation.FileDelete => "file-delete",
        WriteDefenseOperation.FileDeleteBackup => "file-delete-backup",
        WriteDefenseOperation.SkillFileReplace => "skill-file-replace",
        WriteDefenseOperation.SkillFileDelete => "skill-file-delete",
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "未知写入防御操作类型")
    };

    /// <summary>全部操作类型（用于启动期校验 YAML 覆盖完整）。</summary>
    public static IReadOnlyList<WriteDefenseOperation> AllOperations { get; } = [
        WriteDefenseOperation.FileWrite,
        WriteDefenseOperation.FileEdit,
        WriteDefenseOperation.FileEditRegex,
        WriteDefenseOperation.FileInsertLines,
        WriteDefenseOperation.FileDeleteLines,
        WriteDefenseOperation.FileBatchEdit,
        WriteDefenseOperation.FilePatch,
        WriteDefenseOperation.FileDelete,
        WriteDefenseOperation.FileDeleteBackup,
        WriteDefenseOperation.SkillFileReplace,
        WriteDefenseOperation.SkillFileDelete,
    ];

    /// <summary>
    /// 从 YAML 文本解析规则；版本不符、未知键、空操作表、空步骤、重复步骤均抛错。
    /// </summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>解析后的规则对象。</returns>
    public static WriteDefenseRules Parse(string yaml, string source) {
        ArgumentException.ThrowIfNullOrEmpty(source);
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, source, ["version", "operations"]);

        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 0;
        if (version != 1)
            throw SimpleYaml.Fail(source, root, $"不支持的 version={version}（期望 1）");

        var operationsNode = SimpleYaml.TryGetMapping(root, "operations", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填映射 'operations'");
        if (operationsNode.Children.Count == 0)
            throw SimpleYaml.Fail(source, operationsNode, "operations 不能为空");

        var operations = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var allowedKeys = new HashSet<string>(AllOperations.Select(KeyOf), StringComparer.Ordinal);
        foreach (var pair in operationsNode.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value))
                throw SimpleYaml.Fail(source, pair.Key, "operations 的键必须是非空标量");
            var key = keyScalar.Value;
            if (!allowedKeys.Contains(key))
                throw SimpleYaml.Fail(source, pair.Key, $"未知操作 '{key}'");
            if (pair.Value is not YamlMappingNode operationMap)
                throw SimpleYaml.Fail(source, pair.Value, $"operations.{key} 必须是映射");
            EnsureOnlyKeys(operationMap, source, ["steps"], $"operations.{key}");
            var steps = SimpleYaml.GetScalarList(operationMap, "steps", source);
            if (steps.Count == 0)
                throw SimpleYaml.Fail(source, operationMap, $"operations.{key}.steps 不能为空（fail-closed：空链等于关掉该操作全部防护）");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var step in steps) {
                if (!seen.Add(step))
                    throw SimpleYaml.Fail(source, operationMap, $"operations.{key}.steps 含重复步骤 '{step}'");
            }
            operations.Add(key, steps);
        }

        foreach (var op in AllOperations) {
            var key = KeyOf(op);
            if (!operations.ContainsKey(key))
                throw SimpleYaml.Fail(source, operationsNode, $"operations 缺少必需操作 '{key}'");
        }

        return new WriteDefenseRules { Operations = operations };
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, string source, string[] allowed, string? prefix = null) {
        foreach (var keyNode in map.Children.Keys) {
            if (keyNode is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
                throw SimpleYaml.Fail(source, keyNode, "映射的键必须是非空标量");
            if (Array.IndexOf(allowed, scalar.Value) < 0)
                throw SimpleYaml.Fail(source, keyNode, $"未知字段 '{(prefix is null ? scalar.Value : $"{prefix}.{scalar.Value}")}'");
        }
    }

    private static WriteDefenseRules LoadDefault() {
        using var stream = typeof(WriteDefenseRules).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[WRITE-DEFENSE] 缺少内嵌资源 {ResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd(), ResourceName);
    }
}