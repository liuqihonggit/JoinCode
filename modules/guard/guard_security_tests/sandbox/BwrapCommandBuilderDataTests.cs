namespace Guard.Security.Tests.Sandbox;

/// <summary>
/// <see cref="Core.Security.Sandbox.Providers.BwrapCommandBuilderData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class BwrapCommandBuilderDataTests {
    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Security.Sandbox.Providers.BwrapCommandBuilderData.Default;
        data.BaseSystemPaths.Should().Equal("/usr", "/bin", "/lib", "/lib64", "/sbin", "/etc");
    }

    [Fact]
    public void Parse_Should_Load_Custom_Table() {
        var data = Core.Security.Sandbox.Providers.BwrapCommandBuilderData.Parse(
            "base_system_paths: [\"/usr\", \"/opt\"]", "test");
        data.BaseSystemPaths.Should().Equal("/usr", "/opt");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Table() {
        var act = () => Core.Security.Sandbox.Providers.BwrapCommandBuilderData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*base_system_paths*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Entry() {
        var act = () => Core.Security.Sandbox.Providers.BwrapCommandBuilderData.Parse(
            "base_system_paths: [\"/usr\", \"/usr\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
