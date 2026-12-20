namespace Abs.Tests.Utils;

/// <summary>
/// StrictYaml 严格解析助手测试 — 覆盖 key 白名单、布尔/有限浮点/整数校验与错误文案契约（DSG067）。
/// </summary>
public sealed class StrictYamlTests {
    [Fact]
    public void EnsureOnlyKeys_KnownKeys_DoesNotThrow() {
        var root = SimpleYaml.ParseRoot("known: 1\nother: 2\n", "probe.yml");

        var act = () => StrictYaml.EnsureOnlyKeys(root, ["known", "other"], "probe.yml", "顶层");

        act.Should().NotThrow();
    }

    [Fact]
    public void EnsureOnlyKeys_UnknownKey_ThrowsWithScopeAndKey() {
        var root = SimpleYaml.ParseRoot("known: 1\nunknown: 2\n", "probe.yml");

        var act = () => StrictYaml.EnsureOnlyKeys(root, ["known"], "probe.yml", "顶层");

        var ex = act.Should().Throw<InvalidOperationException>()
            .WithMessage("*顶层 包含未知字段 'unknown'*").Which;
        ex.Message.Should().Contain("probe.yml:1:1");
    }

    [Fact]
    public void RequireBool_TrueAndFalse_ReturnsExpectedValue() {
        var root = SimpleYaml.ParseRoot("enabled: true\ndisabled: false\n", "probe.yml");

        StrictYaml.RequireBool(root, "enabled", "probe.yml").Should().BeTrue();
        StrictYaml.RequireBool(root, "disabled", "probe.yml").Should().BeFalse();
    }

    [Fact]
    public void RequireBool_InvalidValue_ThrowsWithFieldAndActual() {
        var root = SimpleYaml.ParseRoot("enabled: yes\n", "probe.yml");

        var act = () => StrictYaml.RequireBool(root, "enabled", "probe.yml");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*字段 'enabled' 必须是 true 或 false，实际为 'yes'*");
    }

    [Theory]
    [InlineData("ratio: 1.5\n", 1.5)]
    [InlineData("ratio: -2\n", -2.0)]
    public void RequireFiniteDouble_ValidNumber_ReturnsParsedValue(string yaml, double expected) {
        var root = SimpleYaml.ParseRoot(yaml, "probe.yml");

        StrictYaml.RequireFiniteDouble(root, "ratio", "probe.yml").Should().Be(expected);
    }

    [Theory]
    [InlineData("ratio: NaN\n")]
    [InlineData("ratio: Infinity\n")]
    [InlineData("ratio: abc\n")]
    public void RequireFiniteDouble_InvalidValue_ThrowsFailClosed(string yaml) {
        var root = SimpleYaml.ParseRoot(yaml, "probe.yml");

        var act = () => StrictYaml.RequireFiniteDouble(root, "ratio", "probe.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*必须是有限数字*");
    }

    [Fact]
    public void RequireNonNegativeDouble_Negative_Throws() {
        var root = SimpleYaml.ParseRoot("ratio: -0.1\n", "probe.yml");

        var act = () => StrictYaml.RequireNonNegativeDouble(root, "ratio", "probe.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*字段 'ratio' 不能为负数*");
    }

    [Fact]
    public void RequireInt_Missing_ThrowsWithScopePath() {
        var root = SimpleYaml.ParseRoot("profiles: {}\n", "probe.yml");
        var profiles = SimpleYaml.TryGetMapping(root, "profiles", "probe.yml")
            ?? throw new InvalidOperationException("fixture missing profiles");

        var act = () => StrictYaml.RequireInt(profiles, "max_retry_count", "probe.yml", "profiles.default");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*profiles.default.max_retry_count 必填且必须为整数*");
    }

    [Theory]
    [InlineData("count: 1\n", 1)]
    public void RequirePositiveInt_Positive_ReturnsValue(string yaml, int expected) {
        var root = SimpleYaml.ParseRoot(yaml, "probe.yml");

        StrictYaml.RequirePositiveInt(root, "count", "probe.yml").Should().Be(expected);
    }

    [Theory]
    [InlineData("count: 0\n")]
    [InlineData("count: -1\n")]
    public void RequirePositiveInt_NonPositive_Throws(string yaml) {
        var root = SimpleYaml.ParseRoot(yaml, "probe.yml");

        var act = () => StrictYaml.RequirePositiveInt(root, "count", "probe.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*字段 'count' 必须大于 0*");
    }

    [Fact]
    public void RequireNonNegativeInt_ZeroAllowedAndNegativeRejected() {
        var zeroRoot = SimpleYaml.ParseRoot("count: 0\n", "probe.yml");
        StrictYaml.RequireNonNegativeInt(zeroRoot, "count", "probe.yml").Should().Be(0);

        var negativeRoot = SimpleYaml.ParseRoot("count: -1\n", "probe.yml");
        var act = () => StrictYaml.RequireNonNegativeInt(negativeRoot, "count", "probe.yml");
        act.Should().Throw<InvalidOperationException>().WithMessage("*字段 'count' 不能为负数*");
    }
}