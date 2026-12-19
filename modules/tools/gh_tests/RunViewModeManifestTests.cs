namespace Gh.Tests;

/// <summary>
/// RunView 模式清单测试 — 内嵌 YAML 严格解析、顺序即优先级、未知/重复/缺项 fail-closed。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class RunViewModeManifestTests {
    private const string ValidYaml = """
        version: 1
        modes:
          - filter_regex
          - expand_jobs
          - filter_failed
          - expand_failed
          - expand_failures
          - expand_steps
          - log
          - detail
        """;

    [Fact]
    public void Default_LoadsEmbeddedManifest_InDeclaredDispatchOrder() {
        var manifest = RunViewModeManifest.Default;

        manifest.Modes.Should().Equal(
            RunViewMode.FilterByRegex,
            RunViewMode.ExpandJobs,
            RunViewMode.FilterFailed,
            RunViewMode.ExpandFailed,
            RunViewMode.ExpandFailures,
            RunViewMode.ExpandSteps,
            RunViewMode.Log,
            RunViewMode.Detail);
    }

    [Fact]
    public void Parse_CustomOrder_PreservesYamlOrder() {
        var yaml = """
            version: 1
            modes:
              - detail
              - log
              - expand_steps
              - expand_failures
              - expand_failed
              - filter_failed
              - expand_jobs
              - filter_regex
            """;

        var manifest = RunViewModeManifest.Parse(yaml, "test");

        manifest.Modes.Should().Equal(
            RunViewMode.Detail,
            RunViewMode.Log,
            RunViewMode.ExpandSteps,
            RunViewMode.ExpandFailures,
            RunViewMode.ExpandFailed,
            RunViewMode.FilterFailed,
            RunViewMode.ExpandJobs,
            RunViewMode.FilterByRegex);
    }

    [Fact]
    public void Parse_UnknownModeId_Throws() {
        var yaml = ValidYaml.Replace("- detail", "- unknown", StringComparison.Ordinal);

        var act = () => RunViewModeManifest.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*未知模式 id 'unknown'*");
    }

    [Fact]
    public void Parse_MissingMode_Throws() {
        var yaml = ValidYaml.Replace("  - detail", string.Empty, StringComparison.Ordinal);

        var act = () => RunViewModeManifest.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少模式 'detail'*");
    }

    [Fact]
    public void Parse_DuplicateMode_Throws() {
        var yaml = ValidYaml.Replace("  - detail", "  - log\n  - detail", StringComparison.Ordinal);

        var act = () => RunViewModeManifest.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*模式 id 'log' 重复*");
    }

    [Fact]
    public void Parse_UnknownTopLevelKey_Throws() {
        var yaml = ValidYaml + "\nextra: 1\n";

        var act = () => RunViewModeManifest.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*未知顶层字段 'extra'*");
    }

    [Fact]
    public void Parse_WrongVersion_Throws() {
        var yaml = ValidYaml.Replace("version: 1", "version: 2", StringComparison.Ordinal);

        var act = () => RunViewModeManifest.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*version 必须为 1*");
    }
}
