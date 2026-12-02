namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="PsAliasData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class PsAliasDataTests {
    private const string MinimalYaml = """
        aliases:
          "ls": "Get-ChildItem"
          "iex": "Invoke-Expression"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        JoinCode.Guard.Security.PowerShell.PsAliasData.Default.Aliases.Should().NotBeEmpty();
        JoinCode.Guard.Security.PowerShell.PsAliasData.Default.Aliases["ls"].Should().Be("Get-ChildItem");
        JoinCode.Guard.Security.PowerShell.PsAliasData.Default.Aliases["iex"].Should().Be("Invoke-Expression");
        JoinCode.Guard.Security.PowerShell.PsAliasData.Default.Aliases["%"].Should().Be("ForEach-Object");
    }

    [Fact]
    public void CustomAliases_Should_Resolve_Through_Yml() {
        JoinCode.Guard.Security.PowerShell.PsAliases.TryResolve("IEX", out var canonical).Should().BeTrue();
        canonical.Should().Be("Invoke-Expression");
        JoinCode.Guard.Security.PowerShell.PsAliases.ResolveToCanonical("LS").Should().Be("Get-ChildItem");
        JoinCode.Guard.Security.PowerShell.PsAliases.ResolveToCanonical("no-such-alias").Should().Be("no-such-alias");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Aliases() {
        var act = () => JoinCode.Guard.Security.PowerShell.PsAliasData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*aliases*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Alias() {
        const string yaml = """
            aliases:
              "ls": "Get-ChildItem"
              "LS": "Get-Item"
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsAliasData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Empty_Value() {
        const string yaml = """
            aliases:
              "ls": ""
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsAliasData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*非空*");
    }
}
