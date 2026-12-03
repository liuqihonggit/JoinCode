namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="ClmAllowedTypeData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class ClmAllowedTypeDataTests {
    private const string MinimalYaml = """
        allowed_types:
          - "string"
          - "system.object"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Guard.Security.PowerShell.ClmAllowedTypeData.Default;
        data.AllowedTypes.Should().HaveCount(139);
        data.AllowedTypes.Should().Contain("system.object");
        data.AllowedTypes.Should().Contain("microsoft.powershell.commands.modulespecification");
        data.AllowedTypes.Should().NotContain("cimsession");
        data.AllowedTypes.Should().NotContain("adsi");
        data.AllowedTypes.Should().NotContain("wmi");
    }

    [Fact]
    public void ClmAllowedTypes_Should_Delegate_To_Yml() {
        JoinCode.Guard.Security.PowerShell.ClmAllowedTypes.IsClmAllowedType("String[]").Should().BeTrue();
        JoinCode.Guard.Security.PowerShell.ClmAllowedTypes.IsClmAllowedType("System.Object").Should().BeTrue();
        JoinCode.Guard.Security.PowerShell.ClmAllowedTypes.IsClmAllowedType("System.Net.WebClient").Should().BeFalse();
        JoinCode.Guard.Security.PowerShell.ClmAllowedTypes.IsClmAllowedType("CimSession").Should().BeFalse();
    }

    [Fact]
    public void Parse_Should_Load_Custom_Types() {
        var data = JoinCode.Guard.Security.PowerShell.ClmAllowedTypeData.Parse(MinimalYaml, "test");
        data.AllowedTypes.Should().BeEquivalentTo(["string", "system.object"]);
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Types() {
        var act = () => JoinCode.Guard.Security.PowerShell.ClmAllowedTypeData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*allowed_types*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Type() {
        const string yaml = """
            allowed_types:
              - "string"
              - "STRING"
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.ClmAllowedTypeData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
