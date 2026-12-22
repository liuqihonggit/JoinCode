namespace Abs.Tests.FeatureFlags;

/// <summary>
/// 参数目录（ADR 0213 扩展）— parameters 段加载、double/float 解析、两段查找、fail-closed，
/// 以及默认目录条目结构/枚举对账属性测试（ADR 0235，不硬编码条目总数）。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class FeatureFlagCatalogParametersTests {
    [Fact]
    public void Default_Parameters_NotEmpty() {
        FeatureFlagCatalog.Default.Parameters.Should().NotBeEmpty("feature_flags.yaml 应含 parameters 段");
    }

    [Fact]
    public void Default_AllSections_LoadWithoutThrow() {
        var data = FeatureFlagCatalog.Default;
        data.Flags.Should().NotBeEmpty();
        data.Thresholds.Should().NotBeEmpty();
        data.Parameters.Should().NotBeEmpty();
    }

    /// <summary>目录条目属性测试数据：逐项驱动，新增开关/阈值/参数自动纳入覆盖，不依赖固定总数。</summary>
    public static IEnumerable<object[]> CatalogEntries() {
        var data = FeatureFlagCatalog.Default;
        foreach (var key in data.Flags.Keys.Order(StringComparer.Ordinal)) {
            yield return ["flags", key];
        }
        foreach (var key in data.Thresholds.Keys.Order(StringComparer.Ordinal)) {
            yield return ["thresholds", key];
        }
        foreach (var key in data.Parameters.Keys.Order(StringComparer.Ordinal)) {
            yield return ["parameters", key];
        }
    }

    [Theory]
    [MemberData(nameof(CatalogEntries))]
    public void Entry_SatisfiesTypeAndDefaultInvariants(string section, string key) {
        var data = FeatureFlagCatalog.Default;
        var entries = section switch {
            "flags" => data.Flags,
            "thresholds" => data.Thresholds,
            "parameters" => data.Parameters,
            _ => throw new ArgumentOutOfRangeException(nameof(section), section, "未知目录段"),
        };
        entries.Should().ContainKey(key);
        var definition = entries[key];

        definition.Key.Should().Be(key);
        definition.Env.Should().MatchRegex("^JCC_[A-Z0-9_]+$");
        definition.Group.Should().NotBeNullOrWhiteSpace();
        definition.Description.Should().NotBeNullOrWhiteSpace();
        switch (section) {
            case "flags":
                definition.Type.Should().Be("bool");
                break;
            default:
                definition.Type.Should().BeOneOf("int", "long", "double", "float", "decimal");
                break;
        }
        DefaultValueParses(definition).Should().BeTrue($"{section}.{key} 默认值 '{definition.DefaultValue}' 必须可按 {definition.Type} 解析");
    }

    [Fact]
    public void Default_Flags_MatchJccFeatureFlagEnumExactly() {
        var data = FeatureFlagCatalog.Default;
        var enumNames = Enum.GetNames<JccFeatureFlag>();

        enumNames.Should().OnlyHaveUniqueItems();
        Enum.GetValues<JccFeatureFlag>().Should().OnlyHaveUniqueItems();
        data.Flags.Keys.Should().BeEquivalentTo(enumNames);
    }

    [Fact]
    public void Default_EnvNames_AreGloballyUnique() {
        var data = FeatureFlagCatalog.Default;
        var envs = data.Flags.Values
            .Concat(data.Thresholds.Values)
            .Concat(data.Parameters.Values)
            .Select(static definition => definition.Env)
            .ToArray();

        envs.Should().OnlyHaveUniqueItems();
    }

    private static bool DefaultValueParses(FeatureFlagDefinition definition) => definition.Type switch {
        "bool" => bool.TryParse(definition.DefaultValue, out _),
        "int" => int.TryParse(definition.DefaultValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
        "long" => long.TryParse(definition.DefaultValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
        "double" => double.TryParse(definition.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
        "float" => float.TryParse(definition.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
        "decimal" => decimal.TryParse(definition.DefaultValue, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out _),
        _ => false,
    };

    [Fact]
    public void GetDouble_PreRequestBudget_ReadsYamlDefault() {
        // EmergencyThreshold 在 PreRequestBudgetGuardMiddleware，默认 1.0
        var value = FeatureFlagCatalog.GetDouble("PreRequestBudgetGuardMiddleware.EmergencyThreshold");
        value.Should().BeApproximately(1.0, 1e-9);
    }

    [Fact]
    public void GetInt_FromParameters_ReadsYamlDefault() {
        // MinVerifierLength 在 PkceGenerator，默认 43
        var value = FeatureFlagCatalog.GetInt("PkceGenerator.MinVerifierLength");
        value.Should().Be(43);
    }

    [Fact]
    public void GetDecimal_BudgetAndPricingDefault_ReadsYamlDefault() {
        // decimal 类型参数（阶段三补齐）：会议预算默认值 / 兜底计费单价
        FeatureFlagCatalog.GetDecimal("MeetingConfigValidator.DefaultBudgetUsd").Should().Be(200m);
        FeatureFlagCatalog.GetDecimal("ModelPricingTable.DefaultCompletionCostPer1K").Should().Be(0.03m);
    }

    [Fact]
    public void GetTimeSpan_FromParameters_ReadsYamlDefault() {
        // 时长参数（long 毫秒，key 以 Ms 结尾）经 GetTimeSpan 转为 TimeSpan
        FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.PortCheckTimeoutMs").Should().Be(TimeSpan.FromSeconds(2));
        FeatureFlagCatalog.GetTimeSpan("AttentionFatigueDetector.CumulativeWindowMs").Should().Be(TimeSpan.FromDays(3650));
    }

    [Fact]
    public void GetTimeSpan_UnknownKey_Throws() {
        var act = () => FeatureFlagCatalog.GetTimeSpan("NoSuchParam.__missing_ms__");
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GetInt_UnknownKey_Throws() {
        var act = () => FeatureFlagCatalog.GetInt("NoSuchParam.__missing__");
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Default_FlagParents_ResolveAndAreAcyclic() {
        var flags = FeatureFlagCatalog.Default.Flags;
        flags.Values.Should().Contain(definition => definition.Parent != null, "多级开关模型应至少有子开关");

        foreach (var flag in flags.Values) {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var current = flag;
            while (current.Parent is { Length: > 0 } parent) {
                flags.Should().ContainKey(parent);
                seen.Add(current.Key).Should().BeTrue($"{flag.Key} 的 parent 链不得成环");
                current = flags[parent];
            }
        }
    }
}
