namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// PowerShell 删除防御规则集 — 从 <c>deletion_guard.yml</c> 的 <c>powershell</c> 节加载（ADR 0228）。
/// </summary>
public sealed class PowerShellDeletionRules {
    /// <summary>删除命令词表（remove-item / ri / rm 等）。</summary>
    public required FrozenSet<string> DeletionCommands { get; init; }

    /// <summary>编码脚本旗标（-EncodedCommand / -enc）。</summary>
    public required FrozenSet<string> EncodedCommandFlags { get; init; }

    /// <summary>脚本文件旗标（-File）。</summary>
    public required FrozenSet<string> FileScriptFlags { get; init; }

    /// <summary>递归旗标（-Recurse / -r / /s）。</summary>
    public required FrozenSet<string> RecursiveFlags { get; init; }

    /// <summary>过滤旗标（-Include / -Filter / -Exclude）。</summary>
    public required FrozenSet<string> FilterFlags { get; init; }

    /// <summary>脚本内容扫描正则（预编译，带 200ms 超时）。</summary>
    public required IReadOnlyList<Regex> ScriptDeletionPatterns { get; init; }

    /// <summary>脚本内容扫描正则原文（供诊断/测试断言）。</summary>
    public required IReadOnlyList<string> ScriptDeletionPatternTexts { get; init; }
}

/// <summary>
/// 删除保护规则数据 — <c>resources/guard/deletion_guard.yml</c> 的唯一加载入口（ADR 0228）。
/// <para>
/// 路径黑名单、编译产物目录段与 PowerShell 删除词表统一从本对象读取；加载失败/空表按 fail-closed 抛错，
/// 不允许各消费点再维护私有硬编码副本。
/// </para>
/// </summary>
public sealed class DeletionGuardRules {
    /// <summary>内嵌资源逻辑名。</summary>
    public const string ResourceName = "JoinCode.Guard.deletion_guard.yml";

    private static readonly Lazy<DeletionGuardRules> LazyDefault = new(LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>默认规则（内嵌 YAML 加载）。</summary>
    public static DeletionGuardRules Default => LazyDefault.Value;

    /// <summary>禁止删除的路径段（如 .git）。</summary>
    public required FrozenSet<string> DenySegments { get; init; }

    /// <summary>禁止删除的数据库扩展名。</summary>
    public required FrozenSet<string> DatabaseExtensions { get; init; }

    /// <summary>用户主目录下受保护的敏感子目录名。</summary>
    public required FrozenSet<string> SensitiveUserSubdirectories { get; init; }

    /// <summary>系统临时目录下是否跳过系统目录保护（盘根/.git/数据库仍生效）。</summary>
    public required bool ExemptSystemRootsUnderTemp { get; init; }

    /// <summary>可再生编译产物目录段。</summary>
    public required FrozenSet<string> BuildArtifactSegments { get; init; }

    /// <summary>PowerShell 删除防御规则。</summary>
    public required PowerShellDeletionRules PowerShell { get; init; }

    /// <summary>从 YAML 文本解析规则；缺字段/空表/非法正则抛错（fail-closed）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（错误信息用）。</param>
    /// <returns>解析后的规则对象。</returns>
    public static DeletionGuardRules Parse(string yaml, string source) {
        ArgumentException.ThrowIfNullOrEmpty(source);
        var root = SimpleYaml.ParseRoot(yaml, source);
        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 0;
        if (version != 1) {
            throw SimpleYaml.Fail(source, root, $"不支持的 version={version}（期望 1）");
        }

        var protectedPaths = SimpleYaml.TryGetMapping(root, "protected_paths", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填映射 'protected_paths'");
        var denySegments = RequireList(protectedPaths, "deny_segments", source);
        var databaseExtensions = RequireList(protectedPaths, "database_extensions", source);
        var sensitiveSubdirectories = RequireList(protectedPaths, "sensitive_user_subdirectories", source);
        var exemptTemp = ParseBool(protectedPaths, "exempt_system_roots_under_temp", source, defaultValue: true);
        var buildArtifacts = RequireList(root, "build_artifact_segments", source);
        var powerShell = ParsePowerShell(root, source);

        return new DeletionGuardRules {
            DenySegments = denySegments.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            DatabaseExtensions = databaseExtensions.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            SensitiveUserSubdirectories = sensitiveSubdirectories.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            ExemptSystemRootsUnderTemp = exemptTemp,
            BuildArtifactSegments = buildArtifacts.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            PowerShell = powerShell,
        };
    }

    private static PowerShellDeletionRules ParsePowerShell(YamlMappingNode root, string source) {
        var map = SimpleYaml.TryGetMapping(root, "powershell", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填映射 'powershell'");
        var patterns = RequireList(map, "script_deletion_patterns", source);
        var timeoutMs = FeatureFlagCatalog.GetInt("DeletionGuardRules.RegexTimeoutMs");
        var timeout = TimeSpan.FromMilliseconds(timeoutMs > 0 ? timeoutMs : 200);
        var compiled = new List<Regex>(patterns.Count);
        foreach (var pattern in patterns) {
            try {
                compiled.Add(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, timeout));
            } catch (ArgumentException ex) {
                throw SimpleYaml.Fail(source, map, $"script_deletion_patterns 含非法正则 '{pattern}'：{ex.Message}");
            }
        }
        return new PowerShellDeletionRules {
            DeletionCommands = RequireList(map, "deletion_commands", source)
                .ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            EncodedCommandFlags = RequireList(map, "encoded_command_flags", source)
                .ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            FileScriptFlags = RequireList(map, "file_script_flags", source)
                .ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            RecursiveFlags = RequireList(map, "recursive_flags", source)
                .ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            FilterFlags = RequireList(map, "filter_flags", source)
                .ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            ScriptDeletionPatterns = compiled,
            ScriptDeletionPatternTexts = patterns,
        };
    }

    private static IReadOnlyList<string> RequireList(YamlMappingNode map, string key, string source) {
        var values = SimpleYaml.GetScalarList(map, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须是非空序列（fail-closed：缺表等于关掉一层防护）");
        }
        return values;
    }

    private static bool ParseBool(YamlMappingNode map, string key, string source, bool defaultValue) {
        var raw = SimpleYaml.TryGetScalar(map, key);
        if (raw is null) return defaultValue;
        if (bool.TryParse(raw, out var value)) return value;
        throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须是 true/false，实际为 '{raw}'");
    }

    private static DeletionGuardRules LoadDefault() {
        using var stream = typeof(DeletionGuardRules).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[DELETION-GUARD] 缺少内嵌资源 {ResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd(), ResourceName);
    }
}