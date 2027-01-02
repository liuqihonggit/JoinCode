namespace Abstractions.Protocol.Tests;

/// <summary>P5 配置空间：codingMap 投影脱敏、来源层级、类型校验与帮助同源。</summary>
public sealed class ProtocolConfigTests {
    [Fact]
    public void Project_ResolvesEffectiveValuesAndRedactsSecrets() {
        var protocol = BuildProtocol();
        var resolved = new Dictionary<string, ResolvedConfigValue>(StringComparer.Ordinal) {
            ["demo.timeout"] = new() { Value = "42", Layer = "user", File = "settings.yml", Line = 7 },
            ["demo.token"] = new() { Value = "super-secret", Layer = "user", File = "settings.yml", Line = 9 },
        };

        var list = ProtocolConfigProjector.Project(protocol, entry => resolved.GetValueOrDefault(entry.Key));

        Assert.Equal("demo", list.Name);
        var timeout = list.Entries.Single(e => e.Key == "demo.timeout");
        Assert.Equal("42", timeout.Value);
        Assert.Equal("user", timeout.Source.Layer);
        Assert.Equal(7, timeout.Source.Line);
        var secret = list.Entries.Single(e => e.Key == "demo.token");
        Assert.Equal(ProtocolConfigProjector.RedactedText, secret.Value);
        Assert.True(secret.IsSensitive);
        Assert.DoesNotContain("super-secret", JccProtocolJson.Serialize(list), StringComparison.Ordinal);
        var fallback = list.Entries.Single(e => e.Key == "demo.mode");
        Assert.Equal("auto", fallback.Value);
        Assert.Equal("default", fallback.Source.Layer);
        Assert.Null(fallback.Source.File);
    }

    [Fact]
    public void NormalizeValue_EnforcesDeclaredTypeAndEnum() {
        var protocol = BuildProtocol();
        var timeout = ProtocolConfigProjector.FindEntry(protocol, "demo.timeout");
        var mode = ProtocolConfigProjector.FindEntry(protocol, "demo.mode");
        Assert.NotNull(timeout);
        Assert.NotNull(mode);

        Assert.True(ProtocolConfigProjector.TryNormalizeValue(timeout, "007", out var intValue, out _));
        Assert.Equal("7", intValue);
        Assert.False(ProtocolConfigProjector.TryNormalizeValue(timeout, "abc", out _, out var intError));
        Assert.Contains("整数", intError, StringComparison.Ordinal);
        Assert.True(ProtocolConfigProjector.TryNormalizeValue(mode, "manual", out var enumValue, out _));
        Assert.Equal("manual", enumValue);
        Assert.False(ProtocolConfigProjector.TryNormalizeValue(mode, "turbo", out _, out var enumError));
        Assert.Contains("auto/manual", enumError, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderConfig_AndJsonViews_ShareCodingMapTruth() {
        var protocol = BuildProtocol();

        var text = ProtocolHelpRenderer.RenderConfig(protocol, HelpFormat.Text);
        var markdown = ProtocolHelpRenderer.RenderConfig(protocol, HelpFormat.Markdown);
        var diff = new ConfigSetDiff { Name = "demo", Key = "demo.timeout", Layer = "user", File = "settings.yml", Line = 7, Before = "3", After = "42", Changed = true };
        var wire = JccProtocolJson.Serialize(diff);

        foreach (var entry in ProtocolConfigProjector.Flatten(protocol)) {
            Assert.Contains(entry.Key, text, StringComparison.Ordinal);
            Assert.Contains(entry.Summary, text, StringComparison.Ordinal);
        }
        Assert.Contains("demo.token", text, StringComparison.Ordinal);
        Assert.Contains("[敏感]", text, StringComparison.Ordinal);
        Assert.Contains("## 配置空间", markdown, StringComparison.Ordinal);
        Assert.Contains("\"isSecret\": true", JccProtocolJson.Serialize(ProtocolConfigProjector.Project(protocol, _ => null)), StringComparison.Ordinal);
        Assert.Contains("\"before\": \"3\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"changed\": true", wire, StringComparison.Ordinal);
    }

    private static JccProtocol BuildProtocol() => new() {
        ProtocolVersion = new ProtocolVersion("1.1"),
        Exe = new ExeDescriptor { Name = "demo", Version = SemanticVersion.Parse("1.0.0"), Summary = "演示" },
        Root = new CommandNode { Name = "demo", Summary = "根", Examples = [new Example { Description = "根示例", CommandLine = CommandLine.Parse("demo") }] },
        CodingMap = new CodingMap {
            Layers = [
                new ConfigLayer { Name = "default", Rank = 0, Origin = "embedded", Writable = false },
                new ConfigLayer { Name = "user", Rank = 10, Origin = "~/.jcc/settings.yml", Writable = true },
            ],
            Entries = [
                new ConfigEntry { Key = "demo.timeout", Type = ProtocolValueType.Int, Summary = "超时秒数", DefaultValue = "3", RelatedCommands = ["demo"] },
                new ConfigEntry { Key = "demo.mode", Type = ProtocolValueType.EnumType, Summary = "运行模式", DefaultValue = "auto", EnumValues = ["auto", "manual"] },
                new ConfigEntry { Key = "demo.token", Type = ProtocolValueType.String, Summary = "访问令牌", IsSensitive = true },
            ],
        },
    };
}
