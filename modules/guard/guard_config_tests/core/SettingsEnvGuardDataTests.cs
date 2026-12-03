namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="SettingsEnvGuardData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class SettingsEnvGuardDataTests {
    private const string MinimalYaml = """
        dangerous_keys:
          - "PATH"
          - "NODE_OPTIONS"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Configuration.SettingsEnvGuardData.Default;
        data.DangerousKeys.Should().HaveCount(34);
        data.DangerousKeys.Should().Contain("PATH");
        data.DangerousKeys.Should().Contain("NODE_OPTIONS");
        data.DangerousKeys.Should().Contain("HTTPS_PROXY");
    }

    [Fact]
    public void SettingsEnvGuard_Should_Delegate_To_Yml() {
        Core.Configuration.SettingsEnvGuard.IsDangerous("path").Should().BeTrue();
        Core.Configuration.SettingsEnvGuard.IsDangerous("LD_PRELOAD").Should().BeTrue();
        Core.Configuration.SettingsEnvGuard.IsDangerous("MY_VENDOR_KEY").Should().BeFalse();
    }

    [Fact]
    public void Parse_Should_Load_Custom_Keys() {
        var data = Core.Configuration.SettingsEnvGuardData.Parse(MinimalYaml, "test");
        data.DangerousKeys.Should().BeEquivalentTo(["PATH", "NODE_OPTIONS"]);
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Keys() {
        var act = () => Core.Configuration.SettingsEnvGuardData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*dangerous_keys*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Key() {
        const string yaml = """
            dangerous_keys:
              - "PATH"
              - "path"
            """;

        var act = () => Core.Configuration.SettingsEnvGuardData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
