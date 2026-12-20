namespace Core.Tests.Configuration;

/// <summary>
/// DSG070 配置地图登记表 ↔ 代码/文档对齐测试：
/// AppDataPaths 派生出的每个顶层名称都必须能在 ConfigSurfaceCatalog 找到；README 表与公开键表由同一份代码生成。
/// </summary>
public sealed class ConfigSurfaceCatalogTests {
    [Fact]
    [Trait("Category", "Deterministic")]
    public void Catalog_CoversEveryTopLevelNameDerivedFromAppDataPaths() {
        var root = Path.Combine(Path.GetTempPath(), "jcc-catalog-root");
        var paths = AppDataPaths.CreateForTest(appDataFolder: root);
        var rootFull = Path.GetFullPath(root);
        var prefix = rootFull.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var missing = new List<string>();
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in typeof(AppDataPaths).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)) {
            if (prop.PropertyType != typeof(string) || prop.GetIndexParameters().Length > 0) continue;
            string? value;
            try {
                value = prop.GetValue(paths) as string;
            } catch (System.Reflection.TargetInvocationException) {
                continue;
            }
            if (string.IsNullOrEmpty(value)) continue;
            var full = Path.GetFullPath(value);
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

            var relative = Path.GetRelativePath(rootFull, full);
            var top = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)[0];
            covered.Add(top);
            if (!ConfigSurfaceCatalog.IsKnown(top))
                missing.Add($"{prop.Name} -> {top}");
        }

        covered.Should().Contain(["settings.yml", "sessions", "analytics", "runtime"], "防止反射枚举失效后测试虚绿");
        missing.Should().BeEmpty("AppDataPaths 派生出的每个 ~/.jcc 顶层名称都必须登记到 ConfigSurfaceCatalog");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void Readme_ContainsEveryCatalogEntryAndEveryPublicKey() {
        var readme = ConfigSurfaceCatalog.BuildReadmeMarkdown();

        readme.Should().Contain(ConfigSurfaceDocumenter.Marker);
        foreach (var entry in ConfigSurfaceCatalog.All)
            readme.Should().Contain($"`{entry.Name}`");
        foreach (var (key, _) in ConfigKeyRegistry.PublicKeys)
            readme.Should().Contain($"`{key}`");
        readme.Should().Contain("名称归纳").And.Contain("dsh-*").And.Contain("providers_*");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void StartupSummary_ListsConfigEntryExtensionsAndReadme() {
        var lines = ConfigSurfaceCatalog.BuildStartupSummary();

        lines.Should().HaveCount(4);
        lines[0].Should().Contain("settings.yml").And.Contain("auth.yml");
        lines[1].Should().Contain("rules").And.Contain("providers_llm").And.Contain("不改配置键");
        lines[2].Should().Contain("状态/缓存").And.Contain("sessions");
        lines[3].Should().Contain("README.md");
    }
}
