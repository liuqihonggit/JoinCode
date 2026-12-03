namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="Core.Security.Interceptors.GitSecurityInterceptorData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class GitSecurityInterceptorDataTests {
    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Security.Interceptors.GitSecurityInterceptorData.Default;
        data.ScannedTools.Should().BeEquivalentTo(["git_commit", "git_add"]);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Table() {
        var data = Core.Security.Interceptors.GitSecurityInterceptorData.Parse(
            "scanned_tools: [\"git_commit\"]", "test");
        data.ScannedTools.Should().Equal("git_commit");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Table() {
        var act = () => Core.Security.Interceptors.GitSecurityInterceptorData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*scanned_tools*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Entry() {
        var act = () => Core.Security.Interceptors.GitSecurityInterceptorData.Parse(
            "scanned_tools: [\"git_add\", \"GIT_ADD\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
