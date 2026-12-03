namespace Abs.Tests.Security;

/// <summary>
/// <see cref="SecurityPatternsData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验、派生集合与扫描行为一致。
/// </summary>
public sealed class SecurityPatternsDataTests {
    private const string MinimalYaml = """
        sensitive_file_patterns:
          env-files:
            - ".env"
        sensitive_path_segments:
          - ".ssh"
        gitleaks_rules:
          - id: github-pat
            pattern: "ghp_[0-9a-zA-Z]{36}"
        secret_prefixes:
          - "ghp_"
        rule_id_labels:
          github: "GitHub"
        legacy_secret_regexes:
          - "ghp_[a-zA-Z0-9]{36}"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = SecurityPatternsData.Default;
        data.SensitiveFilePatternsByCategory.Should().HaveCount(6);
        data.SensitiveFilePatternsByCategory[SensitiveFilePattern.EnvFiles].Should().HaveCount(5);
        data.SensitivePathSegments.Should().HaveCount(10);
        data.GitleaksRules.Should().HaveCount(35);
        data.SecretPrefixes.Should().HaveCount(39);
        data.RuleIdLabels.Should().HaveCount(27);
        data.LegacySecretRegexPatterns.Should().HaveCount(9);
        data.GitleaksRules.Should().Contain(r => r.Id == "slack-app-token" && r.Flags == "i");
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = SecurityPatternsData.Parse(MinimalYaml, "test");
        data.SensitiveFilePatternsByCategory[SensitiveFilePattern.EnvFiles].Should().Equal(".env");
        data.SensitivePathSegments.Should().Contain(".ssh");
        data.GitleaksRules.Should().ContainSingle().Which.Id.Should().Be("github-pat");
        data.SecretPrefixes.Should().Equal("ghp_");
        data.RuleIdLabels["GITHUB"].Should().Be("GitHub");
        data.LegacySecretRegexPatterns.Should().Equal("ghp_[a-zA-Z0-9]{36}");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Categories() {
        var act = () => SecurityPatternsData.Parse(
            "sensitive_path_segments: ['.ssh']\ngitleaks_rules: []\nsecret_prefixes: ['x']\nrule_id_labels: {a: A}\nlegacy_secret_regexes: ['x']",
            "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*sensitive_file_patterns*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Unknown_Category() {
        var act = () => SecurityPatternsData.Parse(
            MinimalYaml.Replace("env-files", "unknown-category", StringComparison.Ordinal), "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*unknown-category*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Invalid_Regex() {
        const string yaml = """
            sensitive_file_patterns:
              env-files:
                - ".env"
            sensitive_path_segments:
              - ".ssh"
            gitleaks_rules:
              - id: broken
                pattern: "(["
            secret_prefixes:
              - "x"
            rule_id_labels:
              github: "GitHub"
            legacy_secret_regexes:
              - "ghp_[a-zA-Z0-9]{36}"
            """;

        var act = () => SecurityPatternsData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*不是合法正则*");
    }

    [Fact]
    public void Patterns_Should_Derive_From_Yml() {
        SecurityPatterns.IsSensitiveFileName(".env.local").Should().BeTrue();
        SecurityPatterns.IsSensitiveFileName("appsettings.json").Should().BeFalse();
        SecurityPatterns.IsPrivateKeyFile("id_dsa").Should().BeTrue();
        SecurityPatterns.IsPrivateKeyFile("notes.key").Should().BeTrue();
        SecurityPatterns.IsCredentialFile(".npmrc").Should().BeTrue();
        SecurityPatterns.IsSensitivePathSegment(".ssh").Should().BeTrue();
        SecurityPatterns.RuleIdToLabel("github-pat").Should().Be("GitHub PAT");
        SecurityPatterns.GetCompiledGitleaksRules().Should().HaveCount(35);
        SecurityPatterns.GetPatternsForCategory(SensitiveFilePattern.VcsInternal)
            .Should().Equal(VcsDirectoryExclusions.GlobPatterns);
    }

    [Fact]
    public void ScanForSecretMatches_Should_Use_Yml_Rules() {
        var matches = SecurityPatterns.ScanForSecretMatches("token=ghp_012345678901234567890123456789012345");
        matches.Should().ContainSingle().Which.RuleId.Should().Be("github-pat");
        SecurityPatterns.RedactSecrets("token=ghp_012345678901234567890123456789012345")
            .Should().Contain("[REDACTED]");
        SecurityPatterns.ScanForSecretMatches("nothing secret here").Should().BeEmpty();
    }
}
