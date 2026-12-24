namespace JccAuditCli;

/// <summary>
/// 根清单 roots.yaml 配置（受限 YAML 子集：顶层列表 + contract.projects/types）。
/// </summary>
internal sealed class DeadCodeRootsConfig {
    /// <summary>获取或设置版本号。</summary>
    public int Version { get; set; } = 1;
    /// <summary>获取入口符号（方法/类型前缀）。</summary>
    public List<string> Entries { get; } = [];
    /// <summary>获取契约项目名列表。</summary>
    public List<string> ContractProjects { get; } = [];
    /// <summary>获取契约类型显示名列表。</summary>
    public List<string> ContractTypes { get; } = [];
    /// <summary>获取装配/动态实例化类型列表。</summary>
    public List<string> Assemblies { get; } = [];
    /// <summary>获取 YAML 装配清单目录/文件列表（type/factory 自动转装配根与入口）。</summary>
    public List<string> Manifests { get; } = [];
    /// <summary>获取测试项目名列表。</summary>
    public List<string> TestProjects { get; } = [];
    /// <summary>获取或设置是否读取项目属性 JccApiVisibility=public 作为契约项目。</summary>
    public bool UseProjectProperty { get; set; } = true;
    /// <summary>获取配置文件路径。</summary>
    public string SourcePath { get; set; } = string.Empty;

    /// <summary>加载根清单。</summary>
    /// <param name="path">YAML 文件路径。</param>
    /// <returns>根清单配置。</returns>
    public static DeadCodeRootsConfig Load(string path) {
        var config = new DeadCodeRootsConfig { SourcePath = Path.GetFullPath(path) };
        var lines = File.ReadAllLines(path);
        var section = string.Empty;
        var subSection = string.Empty;
        foreach (var raw in lines) {
            var content = StripComment(raw).Trim();
            if (content.Length == 0) continue;
            if (content.StartsWith("- ", StringComparison.Ordinal)) {
                ApplyListItem(config, section, subSection, Unquote(content[2..]));
                continue;
            }
            var colon = content.IndexOf(':');
            if (colon < 0) continue;
            var key = content[..colon].Trim();
            var value = Unquote(content[(colon + 1)..]);
            if (value.Length == 0 || value == "[]") {
                if (section == "contract" && (key == "projects" || key == "types")) subSection = key;
                else { section = key; subSection = string.Empty; }
                continue;
            }
            ApplyScalar(config, section, key, value);
        }
        LoadManifestRoots(config);
        return config;
    }

    private static void LoadManifestRoots(DeadCodeRootsConfig config) {
        if (config.Manifests.Count == 0) return;
        var repoRoot = DeadCodePaths.FindRepoRoot();
        foreach (var manifest in config.Manifests) {
            var path = Path.IsPathRooted(manifest) ? manifest : Path.Combine(repoRoot, manifest);
            if (Directory.Exists(path)) {
                foreach (var file in Directory.GetFiles(path, "*.yaml").OrderBy(f => f, StringComparer.Ordinal)) {
                    AddManifestRoots(config, file);
                }
            } else if (File.Exists(path)) {
                AddManifestRoots(config, path);
            }
        }
    }

    private static void AddManifestRoots(DeadCodeRootsConfig config, string file) {
        foreach (var raw in File.ReadLines(file)) {
            var content = StripComment(raw).Trim();
            if (!TryReadManifestEntry(content, "type", out var typeName)
                && !TryReadManifestEntry(content, "factory", out typeName)) continue;
            if (content.StartsWith("type:", StringComparison.Ordinal)) AddUnique(config.Assemblies, typeName);
            else AddUnique(config.Entries, typeName);
        }
    }

    private static bool TryReadManifestEntry(string content, string key, out string value) {
        value = string.Empty;
        if (!content.StartsWith(key + ":", StringComparison.Ordinal)) return false;
        value = Unquote(content[(key.Length + 1)..]);
        return value.Length > 0;
    }

    private static void AddUnique(List<string> list, string value) {
        if (!list.Contains(value, StringComparer.Ordinal)) list.Add(value);
    }

    private static void ApplyListItem(DeadCodeRootsConfig config, string section, string subSection, string value) {
        if (value.Length == 0) return;
        if (section == "entries") config.Entries.Add(value);
        else if (section == "assemblies") config.Assemblies.Add(value);
        else if (section == "manifests") config.Manifests.Add(value);
        else if (section == "testProjects") config.TestProjects.Add(value);
        else if (section == "contract" && subSection == "projects") config.ContractProjects.Add(value);
        else if (section == "contract" && subSection == "types") config.ContractTypes.Add(value);
    }

    private static void ApplyScalar(DeadCodeRootsConfig config, string section, string key, string value) {
        if (section.Length == 0 && key == "version" && int.TryParse(value, out var version)) config.Version = version;
        else if (section == "contract" && key == "useProjectProperty") {
            config.UseProjectProperty = !value.Equals("false", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string StripComment(string line) {
        var inQuote = false;
        for (var i = 0; i < line.Length; i++) {
            if (line[i] == '"') inQuote = !inQuote;
            else if (line[i] == '#' && !inQuote) return line[..i];
        }
        return line;
    }

    private static string Unquote(string value) {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"') return trimmed[1..^1];
        if (trimmed.Length >= 2 && trimmed[0] == '\'' && trimmed[^1] == '\'') return trimmed[1..^1];
        return trimmed;
    }
}

/// <summary>
/// 死代码根清单与仓库路径解析辅助。
/// </summary>
internal static class DeadCodePaths {
    /// <summary>解析根清单路径：显式参数优先，否则使用仓库约定配置。</summary>
    /// <param name="rootsOption">--roots 参数。</param>
    /// <returns>根清单路径；无则返回 null。</returns>
    public static string? ResolveRootsPath(string? rootsOption) {
        if (!string.IsNullOrWhiteSpace(rootsOption)) return Path.GetFullPath(rootsOption);
        var repoRoot = FindRepoRoot();
        var defaultPath = Path.Combine(repoRoot, "non_deliverables_tools", "jcc_audit_ast_cli", "configs", "deadcode-roots.yaml");
        return File.Exists(defaultPath) ? defaultPath : null;
    }

    internal static string FindRepoRoot() {
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir)) {
            if (File.Exists(Path.Combine(dir, "Directory.Build.props"))) return dir;
            dir = Path.GetDirectoryName(dir);
        }
        return Directory.GetCurrentDirectory();
    }
}