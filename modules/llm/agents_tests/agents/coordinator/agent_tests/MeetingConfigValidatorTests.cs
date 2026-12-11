namespace JoinCode.Agents.Tests.Coordinator;

/// <summary>
/// meeting.json 校验器关键点 — 只钉 DSG061 的 fail-closed 规则与错误诱导四要素，不测 getter。
/// </summary>
public sealed class MeetingConfigValidatorTests {
    [Fact]
    public void ValidMeeting_WithPerMemberEndpointsAndPorts_Passes() {
        var config = BuildConfig(members: [
            Member("alice", endpoint: "http://127.0.0.1:8001/v1", quota: 50m),
            Member("bob", endpoint: "https://proxy.internal:8443/openai/v1", quota: null),
        ]);

        var result = MeetingConfigValidator.Validate(config);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void MissingEndpoint_ReportsFieldPathAndFix() {
        var config = BuildConfig(members: [Member("alice", endpoint: null)]);

        var result = MeetingConfigValidator.Validate(config);

        result.IsValid.Should().BeFalse();
        var error = result.Errors.Should().ContainSingle().Subject;
        error.Field.Should().Be("members[0].endpoint");
        error.Expected.Should().Contain("http(s)://");
        error.Fix.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void EndpointWithoutScheme_IsRejected() {
        var config = BuildConfig(members: [Member("alice", endpoint: "127.0.0.1:8001/v1")]);

        MeetingConfigValidator.Validate(config).IsValid.Should().BeFalse();
    }

    [Fact]
    public void PlaintextKeyInApiKeyEnv_IsRejectedAndMasked() {
        var config = BuildConfig(members: [Member("alice", apiKeyEnv: "sk-live-9f8e7d6c5b4a")]);

        var result = MeetingConfigValidator.Validate(config);

        result.IsValid.Should().BeFalse();
        var error = result.Errors.Should().ContainSingle(e => e.Field == "members[0].api_key_env").Subject;
        error.Expected.Should().Contain("环境变量名");
        error.Actual.Should().NotContain("9f8e7d6c5b4a", "诊断只示形态，不回显疑似密钥");
    }

    [Fact]
    public void MissingApiKeyEnv_IsRejected() {
        var config = BuildConfig(members: [Member("alice", apiKeyEnv: null)]);

        MeetingConfigValidator.Validate(config).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UnknownProvider_FailsWhenPredicateSaysNotEnabled() {
        var config = BuildConfig(members: [Member("alice", provider: "ghost-vendor")]);

        var rejected = MeetingConfigValidator.Validate(config, name => name == "openai-compatible");
        var accepted = MeetingConfigValidator.Validate(config, _ => true);

        rejected.IsValid.Should().BeFalse();
        rejected.Errors.Should().Contain(e => e.Field == "members[0].provider");
        accepted.IsValid.Should().BeTrue();
    }

    [Fact]
    public void DuplicateMemberIds_AreRejected() {
        var config = BuildConfig(members: [Member("alice"), Member("alice")]);

        var result = MeetingConfigValidator.Validate(config);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Field == "members[1].id");
    }

    [Fact]
    public void NegativeQuota_RejectedWhileNullQuota_Passes() {
        MeetingConfigValidator.Validate(BuildConfig(members: [Member("alice", quota: -1m)])).IsValid.Should().BeFalse();
        MeetingConfigValidator.Validate(BuildConfig(members: [Member("alice", quota: null)])).IsValid.Should().BeTrue();
    }

    [Fact]
    public void NonPositiveBudget_IsRejected() {
        MeetingConfigValidator.Validate(BuildConfig(budgetUsd: 0m, members: [Member("alice")])).IsValid.Should().BeFalse();
    }

    [Fact]
    public void IllegalSpeakingMode_IsRejected() {
        MeetingConfigValidator.Validate(BuildConfig(speakingMode: "auction", members: [Member("alice")])).IsValid.Should().BeFalse();
    }

    [Fact]
    public void OmittedOptionalFields_FallBackToDefaults() {
        var config = BuildConfig(waterline: null, budgetUsd: null, speakingMode: null, members: [Member("alice")]);

        MeetingConfigValidator.Validate(config).IsValid.Should().BeTrue();
        MeetingConfigValidator.DefaultBudgetUsd.Should().Be(200m);
        MeetingConfigValidator.DefaultWaterline.Should().Be(3);
    }

    [Fact]
    public void EmptyMembers_IsRejected() {
        MeetingConfigValidator.Validate(BuildConfig(members: [])).IsValid.Should().BeFalse();
    }

    private static MeetingConfig BuildConfig(
        List<MeetingMemberConfig> members,
        int? waterline = 3,
        decimal? budgetUsd = 200m,
        string? speakingMode = "round_robin") => new() {
            MeetingName = "架构评审会",
            SpeakingMode = speakingMode,
            Waterline = waterline,
            BudgetUsd = budgetUsd,
            Members = members,
        };

    private static MeetingMemberConfig Member(
        string id,
        string? provider = "openai-compatible",
        string? endpoint = "http://127.0.0.1:8001/v1",
        string? apiKeyEnv = "ALICE_API_KEY",
        decimal? quota = null) => new() {
            Id = id,
            Model = "deepseek-chat",
            Provider = provider,
            Endpoint = endpoint,
            ApiKeyEnv = apiKeyEnv,
            QuotaUsd = quota,
        };
}
