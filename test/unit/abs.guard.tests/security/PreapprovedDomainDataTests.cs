namespace Abs.Tests.Security;

/// <summary>
/// <see cref="PreapprovedDomainData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public sealed class PreapprovedDomainDataTests {
    private const string MinimalYaml = """
        hosts:
          - "docs.python.org"
        path_prefixes:
          "github.com":
            - "/anthropics"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        PreapprovedDomainData.Default.Hosts.Should().Contain("docs.python.org");
        PreapprovedDomainData.Default.PathPrefixes["github.com"].Should().Equal("/anthropics");
        PreapprovedDomainData.Default.PathPrefixes["vercel.com"].Should().Equal("/docs");
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = PreapprovedDomainData.Parse(MinimalYaml, "test");
        data.Hosts.Should().Equal("docs.python.org");
        data.PathPrefixes["GitHub.com"].Should().Equal("/anthropics");
    }

    [Fact]
    public void Parse_Should_Fail_On_Empty_Hosts() {
        const string yaml = """
            hosts: []
            path_prefixes:
              "github.com":
                - "/anthropics"
            """;

        var act = () => PreapprovedDomainData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*hosts*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Empty_Path_Prefixes() {
        const string yaml = """
            hosts:
              - "docs.python.org"
            path_prefixes:
              "github.com": []
            """;

        var act = () => PreapprovedDomainData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*非空序列*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Invalid_Root() {
        var act = () => PreapprovedDomainData.Parse("- just\n- a\n- list", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*根节点必须是映射*");
    }
}
