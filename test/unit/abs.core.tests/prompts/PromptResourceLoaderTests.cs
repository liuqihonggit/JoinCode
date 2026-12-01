namespace Abs.Tests.Prompts;

/// <summary>
/// 提示词资源加载器测试 — 覆盖内嵌加载、参数渲染、外部覆盖与全部 fail-closed 分支。
/// </summary>
[Trait("Category", "Deterministic")]
public class PromptResourceLoaderTests {
    [Fact]
    public void Load_ShouldContainEmbeddedPilotPrompt() {
        var catalog = PromptResourceLoader.Load();

        var resource = catalog.GetRequired("clarify_intent");
        resource.Kind.Should().Be(PromptResourceKind.DToT);
        resource.Name.Should().Be("clarify_intent");
        resource.Parameters.Should().BeEmpty();
        resource.Blocks.Should().ContainKey("questions");
        resource.Blocks["questions"].Should().Contain("意图");
        resource.Source.Should().StartWith("embedded:");
    }

    [Fact]
    public void Render_ShouldReplaceAllPlaceholders() {
        var catalog = LoadRenderProbe();

        var rendered = catalog.Render("render_probe", new Dictionary<string, string> {
            ["task_description"] = "实现 X 功能",
            ["history_evidence"] = "docs/implemented/TASK001 已记录",
            ["completion_verdict"] = "fully",
        });

        rendered.Should().Contain("实现 X 功能");
        rendered.Should().Contain("fully");
        rendered.Should().NotContain("{{");
    }

    [Fact]
    public void Render_ShouldThrow_WhenParameterMissing() {
        var catalog = LoadRenderProbe();

        var act = () => catalog.Render("render_probe", new Dictionary<string, string> {
            ["task_description"] = "只有一条参数",
        });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*PROMPT-ARG-MISSING*history_evidence*");
    }

    [Fact]
    public void Render_ShouldThrow_WhenUndeclaredParameterPassed() {
        var catalog = LoadRenderProbe();

        var act = () => catalog.Render("render_probe", new Dictionary<string, string> {
            ["task_description"] = "a",
            ["history_evidence"] = "b",
            ["completion_verdict"] = "c",
            ["surprise"] = "d",
        });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*PROMPT-ARG-UNKNOWN*surprise*");
    }

    [Fact]
    public void Load_ShouldOverrideEmbeddedPrompt_WithExternalSource() {
        var catalog = PromptResourceLoader.Load(externalSources: [
            new PromptResourceSource("/tmp/clarify_intent.yml", BuildYaml("clarify_intent", "dtot", 7, "覆盖后的正文"))
        ]);

        var resource = catalog.GetRequired("clarify_intent");
        resource.Version.Should().Be(7);
        resource.Content.Trim().Should().Be("覆盖后的正文");
        resource.Source.Should().Be("/tmp/clarify_intent.yml");
    }

    [Fact]
    public void Load_ShouldAddNewExternalPrompt() {
        var catalog = PromptResourceLoader.Load(externalSources: [
            new PromptResourceSource("/tmp/brand_new.yml", BuildYaml("brand_new", "section", 1, "新正文"))
        ]);

        catalog.GetRequired("brand_new").Kind.Should().Be(PromptResourceKind.Section);
    }

    [Fact]
    public void Load_ShouldThrow_WhenPlaceholderNotDeclaredInParams() {
        var text = """
            name: undeclared
            kind: section
            version: 1
            content: |
              正文引用了 {{missing_param}}
            """;

        var act = () => PromptResourceLoader.Load(externalSources: [
            new PromptResourceSource("/tmp/undeclared.yml", text)
        ]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*missing_param*未在 'params' 中声明*");
    }

    [Fact]
    public void Load_ShouldThrow_WhenNameDiffersFromFileName() {
        var act = () => PromptResourceLoader.Load(externalSources: [
            new PromptResourceSource("/tmp/actual_name.yml", BuildYaml("other_name", "section", 1, "正文"))
        ]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*文件名必须等于 name*");
    }

    [Fact]
    public void Load_ShouldThrow_WhenKindIsInvalid() {
        var text = """
            name: bad_kind
            kind: nonsense
            version: 1
            content: |
              正文
            """;

        var act = () => PromptResourceLoader.Load(externalSources: [
            new PromptResourceSource("/tmp/bad_kind.yml", text)
        ]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*kind*template / section / dtot*");
    }

    [Fact]
    public void Load_ShouldThrow_WhenExternalDuplicateNames() {
        var yaml = BuildYaml("dup_name", "section", 1, "正文");

        var act = () => PromptResourceLoader.Load(externalSources: [
            new PromptResourceSource("/a/dup_name.yml", yaml),
            new PromptResourceSource("/b/dup_name.yml", yaml),
        ]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*PROMPT-DUPLICATE*dup_name*");
    }

    [Fact]
    public void LoadFromDirectory_ShouldThrow_WhenDirectoryMissing() {
        var missing = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jcc_prompt_dir_" + Guid.NewGuid().ToString("N"));

        var act = () => PromptResourceLoader.LoadFromDirectory(assembly: null, missing);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*PROMPT-DIR-NOT-FOUND*");
    }

    [Fact]
    public void GetRequired_ShouldThrow_WithKnownNames_WhenMissing() {
        var catalog = PromptResourceLoader.Load();

        var act = () => catalog.GetRequired("definitely_not_exists");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*PROMPT-MISSING*definitely_not_exists*");
    }

    [Fact]
    public void SimpleYaml_ShouldReportLineNumber_OnSyntaxError() {
        var act = () => SimpleYaml.ParseRoot("name: [unclosed", "probe.yml");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*probe.yml*");
    }

    private static PromptResourceCatalog LoadRenderProbe() =>
        PromptResourceLoader.Load(externalSources: [
            new PromptResourceSource("/tmp/render_probe.yml", """
                name: render_probe
                kind: section
                version: 1
                params:
                  - task_description
                  - history_evidence
                  - completion_verdict
                content: |
                  任务: {{task_description}}
                  历史: {{history_evidence}}
                  完成度: {{completion_verdict}}
                """)
        ]);

    private static string BuildYaml(string name, string kind, int version, string content) => $"""
        name: {name}
        kind: {kind}
        version: {version}
        content: |
          {content}
        """;
}
