namespace Composition.Tests.Commands;

/// <summary>
/// plugin.yaml 清单校验测试 — 对齐 Claude Code plugin validate：
/// 缺失/非法 YAML、必填字段（name / node-id）报错误；assembly-path / entry-type / methods 缺失与
/// optional-dependencies 悬空报警告；optional-dependencies 检查可开关。
/// </summary>
public sealed class PluginManifestValidatorTests {
    private static IFileSystem NewFs() => TestFileSystem.Current;

    private const string ValidManifest = """
        name: my-plugin
        version: 1.2.0
        node-id: shell
        assembly-path: MyPlugin.dll
        entry-type: MyPlugin.Handlers
        methods:
          - name: hello
            entry-method: ExecuteAsync
        """;

    [Fact]
    public async Task Validate_MissingManifest_ReportsError() {
        var fs = NewFs();

        var issues = await PluginManifestValidator.ValidateAsync(fs, "/plug-empty");

        issues.Should().ContainSingle();
        issues[0].IsError.Should().BeTrue();
        issues[0].Text.Should().Contain("未找到 plugin.yaml");
    }

    [Fact]
    public async Task Validate_CompleteManifest_NoIssues() {
        var fs = NewFs();
        await fs.WriteAllTextAsync("/plug-ok/plugin.yaml", ValidManifest);
        await fs.WriteAllTextAsync("/plug-ok/MyPlugin.dll", "bin");

        var issues = await PluginManifestValidator.ValidateAsync(fs, "/plug-ok");

        issues.Should().BeEmpty();
    }

    [Fact]
    public async Task Validate_MissingNameAndNodeId_ReportsTwoErrors() {
        var fs = NewFs();
        await fs.WriteAllTextAsync("/plug-bad/plugin.yaml", "version: 1.0.0");

        var issues = await PluginManifestValidator.ValidateAsync(fs, "/plug-bad");

        issues.Count(i => i.IsError).Should().Be(2);
        issues.Should().Contain(i => i.IsError && i.Text.Contains("缺少必填字段 name"));
        issues.Should().Contain(i => i.IsError && i.Text.Contains("缺少必填字段 node-id"));
    }

    [Fact]
    public async Task Validate_AssemblyMissingFileAndMethods_ReportsWarnings() {
        var fs = NewFs();
        await fs.WriteAllTextAsync("/plug-warn/plugin.yaml", """
            name: w
            node-id: shell
            assembly-path: Missing.dll
            """);

        var issues = await PluginManifestValidator.ValidateAsync(fs, "/plug-warn");

        issues.Should().OnlyContain(i => !i.IsError);
        issues.Should().Contain(i => i.Text.Contains("assembly-path 指向的程序集不存在: Missing.dll"));
        issues.Should().Contain(i => i.Text.Contains("未声明 entry-type"));
        issues.Should().Contain(i => i.Text.Contains("未声明 methods"));
    }

    [Fact]
    public async Task Validate_MethodMissingEntryMethod_ReportsWarning() {
        var fs = NewFs();
        await fs.WriteAllTextAsync("/plug-method/plugin.yaml", """
            name: m
            node-id: shell
            assembly-path: M.dll
            entry-type: M.Handlers
            methods:
              - name: hello
            """);
        await fs.WriteAllTextAsync("/plug-method/M.dll", "bin");

        var issues = await PluginManifestValidator.ValidateAsync(fs, "/plug-method");

        issues.Should().Contain(i => !i.IsError && i.Text.Contains("methods 第 1 项缺少 entry-method"));
    }

    [Fact]
    public async Task Validate_OptionalDependencyMissingSibling_ReportsWarning_UnlessCheckDisabled() {
        var fs = NewFs();
        await fs.WriteAllTextAsync("/plug-dep/plugin.yaml", """
            name: dep-owner
            node-id: shell
            assembly-path: D.dll
            entry-type: D.Handlers
            methods:
              - name: hello
                entry-method: ExecuteAsync
            optional-dependencies:
              - dep-a
              - dep-b
            """);
        await fs.WriteAllTextAsync("/plug-dep/D.dll", "bin");

        var withCheck = await PluginManifestValidator.ValidateAsync(fs, "/plug-dep", ["dep-b"]);
        var skipped = await PluginManifestValidator.ValidateAsync(fs, "/plug-dep", ["dep-b"], checkOptionalDependencies: false);

        withCheck.Should().ContainSingle(i => i.Text.Contains("optional-dependencies 声明的插件未安装: dep-a"));
        withCheck.Should().NotContain(i => i.Text.Contains("dep-b"));
        skipped.Should().BeEmpty("optionalDependencies 子开关关闭时跳过可选依赖检查");
    }

    [Fact]
    public async Task Validate_InvalidYaml_ReportsError() {
        var fs = NewFs();
        await fs.WriteAllTextAsync("/plug-yaml/plugin.yaml", "name: [unclosed");

        var issues = await PluginManifestValidator.ValidateAsync(fs, "/plug-yaml");

        issues.Should().ContainSingle();
        issues[0].IsError.Should().BeTrue();
        issues[0].Text.Should().Contain("不是合法 YAML");
    }
}
