namespace Abs.Tests.Prompts;

/// <summary>
/// Bot×Model 首次提示词目录（DSG069）— 锁定内嵌覆盖、四级回退、模型前缀剥离、归一化与加载期 fail-closed。
/// </summary>
[Trait("Category", "Deterministic")]
public class BotPromptCatalogTests {
    private static BotPromptCatalog BuildTwoLevelCatalog() {
        var sources = new List<PromptResourceSource> {
            new("_default.yml", """
                schema_version: 1
                bot: _default
                description: 全局兜底
                default: |-
                  GLOBAL_DEFAULT {{task}}
                models:
                  gpt-5: GLOBAL_GPT5 {{task}}
                """),
            new("code.yml", """
                schema_version: 1
                bot: code
                description: 代码 bot
                default: |-
                  CODE_DEFAULT {{task}} bot={{bot}}
                models:
                  gpt-5: CODE_GPT5 {{model}} / {{task}}
                """),
        };
        return BotPromptCatalog.Load(externalSources: sources);
    }

    [Fact]
    public void Embedded_HasGlobalDefaultAndAllBuiltInBots() {
        var catalog = BotPromptCatalog.Load();

        catalog.TryGet(BotPromptCatalog.DefaultBotKey).Should().NotBeNull();
        foreach (var bot in new[] {
            "coordinator", "code", "search", "explore", "plan", "doctor", "verification",
            "claude_code_guide", "context_compression", "teammate"
        }) {
            catalog.TryGet(bot).Should().NotBeNull($"内置 bot '{bot}' 必须有一份 resources/prompts/bots/{bot}.yml");
        }
        catalog.Resolve("unknown_bot", "unknown-model").Match.Should().Be(BotPromptMatch.GlobalDefault);
    }

    [Fact]
    public void Resolve_FollowsFourLevelFallbackChain() {
        var catalog = BuildTwoLevelCatalog();

        var botModel = catalog.Resolve("code", "gpt-5");
        botModel.Match.Should().Be(BotPromptMatch.BotModel);
        botModel.Prompt.Should().Be("CODE_GPT5 {{model}} / {{task}}");
        botModel.IsBotSpecific.Should().BeTrue();

        var botDefault = catalog.Resolve("code", "claude-sonnet-4-5");
        botDefault.Match.Should().Be(BotPromptMatch.BotDefault);
        botDefault.Prompt.Should().Be("CODE_DEFAULT {{task}} bot={{bot}}");

        var globalModel = catalog.Resolve("unknown_bot", "gpt-5");
        globalModel.Match.Should().Be(BotPromptMatch.GlobalModel);
        globalModel.Prompt.Should().Be("GLOBAL_GPT5 {{task}}");
        globalModel.IsBotSpecific.Should().BeFalse();

        var globalDefault = catalog.Resolve("unknown_bot", "claude-sonnet-4-5");
        globalDefault.Match.Should().Be(BotPromptMatch.GlobalDefault);
        globalDefault.Prompt.Should().Be("GLOBAL_DEFAULT {{task}}");

        catalog.Resolve(null, null).Match.Should().Be(BotPromptMatch.GlobalDefault);
    }

    [Fact]
    public void Resolve_ProviderPrefixedModel_StripsTailAndMatchesDictionary() {
        var catalog = BuildTwoLevelCatalog();

        var exact = catalog.Resolve("code", "anthropic/GPT-5");
        exact.Match.Should().Be(BotPromptMatch.BotModel);
        exact.Prompt.Should().Be("CODE_GPT5 {{model}} / {{task}}");

        // 字典键带 provider 前缀时优先完整键匹配。
        var prefixed = BotPromptCatalog.Load(externalSources: [
            new("code.yml", """
                schema_version: 1
                bot: code
                default: |-
                  CODE_DEFAULT
                models:
                  anthropic/gpt-5: PREFIXED
                  gpt-5: BARE
                """)
        ]);
        prefixed.Resolve("code", "anthropic/gpt-5").Prompt.Should().Be("PREFIXED");
        prefixed.Resolve("code", "openai/gpt-5").Prompt.Should().Be("BARE");
    }

    [Theory]
    [InlineData("claudeCodeGuide", "claude_code_guide")]
    [InlineData("contextCompression", "context_compression")]
    [InlineData("Code", "code")]
    [InlineData("code-reviewer", "code_reviewer")]
    [InlineData("  explorer  ", "explorer")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void NormalizeBotKey_UsesSnakeCase(string? raw, string expected) {
        BotPromptCatalog.NormalizeBotKey(raw).Should().Be(expected);
    }

    [Fact]
    public void Render_ReplacesOnlyAllowedPlaceholders() {
        var rendered = BotPromptCatalog.Render(
            "bot={{bot}} model={{model}} task={{task}} keep={{unknown}}",
            "修复登录", "claudeCodeGuide", "anthropic/GPT-5");

        rendered.Should().Be("bot=claude_code_guide model=anthropic/gpt-5 task=修复登录 keep={{unknown}}");
    }

    [Fact]
    public void Load_RejectsMismatchedBotFileName() {
        var act = () => BotPromptCatalog.Load(externalSources: [
            new("code.yml", """
                schema_version: 1
                bot: explore
                default: |-
                  X
                """)
        ]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*文件名必须等于 bot*");
    }

    [Fact]
    public void Resolve_Personality_UsesBotOwnThenGlobalFallback() {
        var catalog = BotPromptCatalog.Load(externalSources: [
            new("_default.yml", """
                schema_version: 1
                bot: _default
                default: GLOBAL
                models: {}
                personality:
                  likes:
                    - 先证据后结论
                  dislikes:
                    - 未复现就下 bug 结论
                """),
            new("code.yml", """
                schema_version: 1
                bot: code
                default: CODE
                models: {}
                personality:
                  likes:
                    - 先读现有实现再改
                  dislikes:
                    - 把猜测当已复现 bug
                """),
            new("plan.yml", """
                schema_version: 1
                bot: plan
                default: PLAN
                models: {}
                """),
        ]);

        var code = catalog.Resolve("code", null);
        var plan = catalog.Resolve("plan", null);

        var codePersonality = code.Personality;
        Assert.NotNull(codePersonality);
        codePersonality.Likes.Should().ContainSingle().Which.Should().Be("先读现有实现再改");
        codePersonality.Dislikes.Should().ContainSingle().Which.Should().Be("把猜测当已复现 bug");
        var planPersonality = plan.Personality;
        Assert.NotNull(planPersonality);
        planPersonality.Likes.Should().ContainSingle().Which.Should().Be("先证据后结论");
    }

    [Fact]
    public void AppendPersonality_RendersPreferencesAndEvidenceDiscipline() {
        var personality = new BotPersonality(["先证据后结论"], ["未复现就下 bug 结论"]);

        var withPersonality = BotPromptCatalog.AppendPersonality("BASE", personality);
        var withoutPersonality = BotPromptCatalog.AppendPersonality("BASE", null);

        withPersonality.Should().StartWith("BASE\n偏好：先证据后结论\n不喜欢：未复现就下 bug 结论\n纪律：");
        withPersonality.Should().Contain("有测试或真机证据才下 bug 结论");
        withoutPersonality.Should().Be("BASE");
    }

    [Fact]
    public void Load_RejectsUnknownPlaceholder() {
        var act = () => BotPromptCatalog.Load(externalSources: [
            new("code.yml", """
                schema_version: 1
                bot: code
                default: |-
                  坏了 {{oops}}
                """)
        ]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*未声明占位符*");
    }

    [Fact]
    public void Load_RejectsNonLowercaseModelKey() {
        var act = () => BotPromptCatalog.Load(externalSources: [
            new("code.yml", """
                schema_version: 1
                bot: code
                default: |-
                  X
                models:
                  GPT-5: Y
                """)
        ]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*必须为小写*");
    }

    [Fact]
    public void Load_RejectsWrongSchemaVersion() {
        var act = () => BotPromptCatalog.Load(externalSources: [
            new("code.yml", """
                schema_version: 2
                bot: code
                default: |-
                  X
                """)
        ]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*schema_version*");
    }
}