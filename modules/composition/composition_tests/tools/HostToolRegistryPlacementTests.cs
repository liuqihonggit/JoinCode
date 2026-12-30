namespace JoinCode.Composition.Tests.Tools;

/// <summary>
/// 宿主注册表放置不变量：process 放置工具由独立分组 exe 实现，不得进入 jcc 的宿主工具目录；
/// 静态基础工具（如 bash/read）必须保留。见 ADR 0267 第 4 节。
/// </summary>
public sealed class HostToolRegistryPlacementTests {
    [Fact]
    public void GeneratedCompositionCatalog_ExcludesProcessTools_ExceptStaticBase() {
        var assembly = typeof(CompositionServiceRegistration).Assembly;
        var registrationType = assembly.GetType(
            "McpToolDispatch.GeneratedToolHandlerRegistration_JoinCode_Composition",
            throwOnError: false);
        Assert.NotNull(registrationType);
        var catalogField = registrationType!.GetField(
            "ToolCatalogJson",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(catalogField);
        var catalogJson = Assert.IsType<string>(catalogField!.GetValue(null));

        using var document = System.Text.Json.JsonDocument.Parse(catalogJson);
        var names = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateArray()) {
            var name = entry.GetProperty("n").GetString();
            if (!string.IsNullOrEmpty(name))
                names.Add(name);
        }

        Assert.Contains("bash", names);
        Assert.Contains("read", names);
        Assert.DoesNotContain("git_status", names);
        Assert.DoesNotContain("desktop_click", names);
        Assert.DoesNotContain("file_delete", names);
    }
}