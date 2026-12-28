namespace Composition.Tests.Commands;

/// <summary>
/// /config 命令单元测试 — 覆盖 get(取值/键不存在/缺参用法)/set(写入+已知键描述/缺参用法/remove(成功/不存在/别名)/
/// list 默认(空配置+已有配置渲染)/服务缺失抛 [APP004]
/// <para>IConfigurationService 经 DI 容器解析,用 Moq 注入</para>
/// </summary>
[Collection("command-output")]
public sealed class ConfigCommandTest {
    private static (ConfigCommand Command, Mock<IConfigurationService> Config, ChatCommandContext Context) Arrange(
        string arguments = "",
        Dictionary<string, string>? allConfig = null,
        Func<string, string?>? prompt = null) {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(allConfig ?? []);
        // 写入默认成功 —— ConfigCommand 现在会看 SetAsync 的返回值（写盘失败不再报「已设置」），
        // 默认 mock 返回 false 会让所有 set 用例走失败分支。需要失败场景的用例自己覆盖。
        config.Setup(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(config.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: arguments, prompt: prompt);
        return (new ConfigCommand(), config, context);
    }

    private static Func<string, string?> QueueAnswers(params string[] answers) {
        var index = 0;
        return _ => index < answers.Length ? answers[index++] : null;
    }

    private static int PublicIndex(string key) =>
        ConfigKeyRegistry.PublicKeys.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Key).ToList().IndexOf(key) + 1;

    [Fact]
    public async Task Execute_GetExistingKey_ShowsKeyValue() {
        var (cmd, config, context) = Arrange(arguments: "get theme");
        config.Setup(c => c.GetAsync("theme", It.IsAny<CancellationToken>())).ReturnsAsync("dark");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        output.Should().Contain("theme = dark");
    }

    [Fact]
    public async Task Execute_GetKnownButUnsetKey_ShowsUnsetWithOptions() {
        var (cmd, config, context) = Arrange(arguments: "get editorMode");
        config.Setup(c => c.GetAsync("editorMode", It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("editorMode = (未设置)");
        output.Should().Contain("按键绑定模式");
        output.Should().Contain("default/vim");
        output.Should().NotContain("不存在", "已注册键只是没值，不应被说成拼错");
    }

    [Fact]
    public async Task Execute_GetMissingKey_ShowsNotExistMessage() {
        var (cmd, config, context) = Arrange(arguments: "get nope");
        config.Setup(c => c.GetAsync("nope", It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("配置项 'nope' 不存在");
    }

    [Fact]
    public async Task Execute_GetWithoutKey_ShowsUsage() {
        var (cmd, config, context) = Arrange(arguments: "get");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /config get <key>");
        config.Verify(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "缺参时不应触发任何读取");
    }

    [Fact]
    public async Task Execute_GetWithExtraArgs_RejectedWithoutReading() {
        var (cmd, config, context) = Arrange(arguments: "get theme extra");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知参数: extra");
        output.Should().Contain("用法: /config get <key>");
        config.Verify(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "多余参数不能在无提示的情况下被忽略");
    }

    [Fact]
    public async Task Execute_RemoveWithExtraArgs_RejectedWithoutRemoving() {
        var (cmd, config, context) = Arrange(arguments: "remove theme extra");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知参数: extra");
        output.Should().Contain("用法: /config remove <key>");
        config.Verify(c => c.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "多余参数不能触发删除");
    }

    [Fact]
    public async Task Execute_ListWithExtraArgs_RejectedWithoutReadingConfig() {
        var (cmd, config, context) = Arrange(arguments: "list extra");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知参数: extra");
        output.Should().Contain("用法: /config list");
        config.Verify(c => c.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never,
            "参数错误时不应读取配置");
    }

    [Fact]
    public async Task Execute_UnsetAlias_RemovesConfig() {
        var (cmd, config, context) = Arrange(arguments: "unset theme");
        config.Setup(c => c.RemoveAsync("theme", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已移除: theme");
        config.Verify(c => c.RemoveAsync("theme", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_SetKnownKey_PersistsAndShowsDescription() {
        var (cmd, config, context) = Arrange(arguments: "set theme dark");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已设置: theme = dark");
        output.Should().Contain("theme: UI 颜色主题", "已知配置项应展示唯一清单里的描述");
        config.Verify(c => c.SetAsync("theme", "dark", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_SetWhenPersistFails_ReportsFailure_NotSuccess() {
        var (cmd, config, context) = Arrange(arguments: "set theme dark");
        config.Setup(c => c.SetAsync("theme", "dark", It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("设置失败: theme", "写盘失败不能报「已设置」—— 用户会以为改动生效了");
        output.Should().NotContain("原因见上方日志", "CLI 上方没有日志，这句话等于没给原因");
        output.Should().NotContain("已设置: theme = dark");
    }

    [Fact]
    public async Task Execute_SetModelWithoutProfile_ExplainsChooseVendorFirst() {
        var (cmd, config, context) = Arrange(arguments: "set model gpt-4o");
        config.Setup(c => c.GetAsync("profile", It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("设置失败: model");
        output.Should().Contain("尚未选择供应商");
        output.Should().Contain("/vendor", "缺少供应商时应给出真正的下一步，而不是只让用户开 debug 日志");
        config.Verify(c => c.SetAsync("model", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "没有 profile 时写入必然失败，不应先写再报错");
    }

    [Fact]
    public async Task Execute_SetProfileUnknownVendor_RejectedWithoutWriting() {
        var (cmd, config, context) = Arrange(arguments: "set profile bogus");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知供应商: bogus");
        output.Should().Contain("/vendor");
        config.Verify(c => c.SetAsync("profile", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "未知供应商写进 profile 后 /vendor 无法切换，必须在写入前拦截");
    }

    [Fact]
    public async Task Execute_SetUnknownKeyWhenPersistFails_ExplainsKeyIsNotWritable() {
        var (cmd, config, context) = Arrange(arguments: "set bogus.key 1");
        config.Setup(c => c.SetAsync("bogus.key", "1", It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("设置失败: bogus.key");
        output.Should().Contain("该键不在已知配置项清单", "未知键的失败原因要指向可写键清单，而不是虚指「上方日志」");
        output.Should().NotContain("原因见上方日志");
    }

    [Fact]
    public async Task Execute_SetUnknownKeyWithTypo_SingleFailureMessageCarriesSuggestion() {
        var (cmd, config, context) = Arrange(arguments: "set them dark");
        config.Setup(c => c.SetAsync("them", "dark", It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("设置失败: them");
        output.Should().Contain("你是不是想用: theme？", "拼写建议应并入唯一的失败消息");
        output.Should().NotContain("写入可能失败", "不能在真正失败前先预告一条重复的「可能失败」");
    }

    [Fact]
    public async Task Execute_SetQuotedValue_StripsOuterQuotesBeforeValidation() {
        var (cmd, config, context) = Arrange(arguments: "set theme \"dark\"");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        config.Verify(c => c.SetAsync("theme", "dark", It.IsAny<CancellationToken>()), Times.Once,
            "引号是 shell 风格分隔符，不应导致合法候选值被拒");
        output.Should().Contain("已设置: theme = dark");
    }

    [Fact]
    public async Task Execute_SetWithSpacesInValue_JoinsRemainingArgs() {
        var (cmd, config, context) = Arrange(arguments: "set custom.note dark mode");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已设置: custom.note = dark mode", "value 应合并空格后的全部参数");
        config.Verify(c => c.SetAsync("custom.note", "dark mode", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_SetInvalidOptionValue_RejectsWithoutPersisting() {
        var (cmd, config, context) = Arrange(arguments: "set effortLevel bogus");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("无效取值: effortLevel = bogus");
        output.Should().Contain("low/medium/high/max/xhigh/auto/unset", "应给出可选值，用户能立即改正");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "非法枚举值不得写盘");
    }

    [Fact]
    public async Task Execute_SetInvalidPrivacySwitch_RejectsWithoutPersisting() {
        var (cmd, config, context) = Arrange(arguments: "set privacy.telemetry maybe");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("无效取值: privacy.telemetry = maybe");
        output.Should().Contain("on/off", "隐私开关只接受 on/off，非法值不得静默写入");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "非法隐私开关不得写盘");
    }

    [Fact]
    public async Task Execute_SetPluginListInvalidJson_RejectsWithoutPersisting() {
        var (cmd, config, context) = Arrange(arguments: "set plugins.disabledPlugins not-json");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("无效取值: plugins.disabledPlugins = not-json");
        output.Should().Contain("JSON 字符串数组");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "非法插件清单不得写盘，否则 /plugin 读取会失败");
    }

    [Fact]
    public async Task Execute_SetInvalidBooleanValue_RejectsWithoutPersisting() {
        var (cmd, config, context) = Arrange(arguments: "set autoCompactEnabled maybe");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("无效取值: autoCompactEnabled = maybe");
        output.Should().Contain("true/false");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "非法布尔值不得写盘");
    }

    [Fact]
    public async Task Execute_SetBooleanValueWithDifferentCase_NormalizesToLower() {
        var (cmd, config, context) = Arrange(arguments: "set autoCompactEnabled TRUE");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已设置: autoCompactEnabled = true");
        config.Verify(c => c.SetAsync("autoCompactEnabled", "true", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_SetOptionValueWithDifferentCase_NormalizesToCanonical() {
        var (cmd, config, context) = Arrange(arguments: "set effortLevel HIGH");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已设置: effortLevel = high", "大小写不敏感并写入规范值");
        config.Verify(c => c.SetAsync("effortLevel", "high", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_SetWithoutValue_ShowsUsage() {
        var (cmd, config, context) = Arrange(arguments: "set theme");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /config set <key> <value>");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_RemoveExistingKey_ConfirmsRemoval() {
        var (cmd, config, context) = Arrange(arguments: "remove theme");
        config.Setup(c => c.RemoveAsync("theme", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已移除: theme");
        config.Verify(c => c.RemoveAsync("theme", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("delete")]
    [InlineData("rm")]
    public async Task Execute_RemoveAliases_AllResolveToRemove(string alias) {
        var (cmd, config, context) = Arrange(arguments: $"{alias} theme");
        config.Setup(c => c.RemoveAsync("theme", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已移除: theme", $"别名 {alias} 应归一到 remove 语义");
    }

    [Fact]
    public async Task Execute_RemoveKnownButUnsetKey_ShowsUnsetNotMissing() {
        var (cmd, config, context) = Arrange(arguments: "remove editorMode");
        config.Setup(c => c.RemoveAsync("editorMode", It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前未设置，无需移除");
        output.Should().NotContain("不存在");
    }

    [Fact]
    public async Task Execute_RemoveMissingKey_ShowsWarning() {
        var (cmd, config, context) = Arrange(arguments: "remove nope");
        config.Setup(c => c.RemoveAsync("nope", It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("配置项 'nope' 不存在");
    }

    [Fact]
    public async Task Execute_RemoveWithoutKey_ShowsUsage() {
        var (cmd, _, context) = Arrange(arguments: "remove");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /config remove <key>");
    }

    [Fact]
    public async Task Execute_EmptyArgs_DefaultsToListWithEmptyConfig() {
        var (cmd, config, context) = Arrange(arguments: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        config.Verify(c => c.GetAllAsync(It.IsAny<CancellationToken>()), Times.Once, "空参默认走 list");
        output.Should().Contain("当前配置");
        output.Should().Contain("当前没有配置项");
        output.Should().Contain("已知配置项");
    }

    [Fact]
    public async Task Execute_List_ShowsSortedConfigWithDescriptions() {
        var (cmd, _, context) = Arrange(
            arguments: "ls",
            allConfig: new Dictionary<string, string> {
                ["theme"] = "dark",
                ["language"] = "zh",
                ["custom.key"] = "custom-value",
            });

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("custom.key = custom-value");
        output.Should().Contain("language = zh");
        output.Should().Contain("theme = dark");
        output.Should().Contain("(UI 颜色主题)", "已知键应附带唯一清单里的描述");
        output.Should().Contain("使用 /config set <key> <value> 设置配置");
    }

    [Fact]
    public async Task Execute_UnknownAction_ShowsUsageInsteadOfList() {
        var (cmd, config, context) = Arrange(arguments: "bogus");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        // 拼错的子命令不能静默回退成列表：/config sett 会看起来执行成功，实际什么都没改
        config.Verify(c => c.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never);
        output.Should().Contain("未知操作: bogus");
        output.Should().Contain("用法: /config");
    }

    [Fact]
    public async Task Execute_WithoutConfigService_ThrowsApp004() {
        var services = CommandTestHarness.CreateServices();
        var context = CommandTestHarness.CreateContext(services, arguments: "get theme");

        var act = () => CommandTestHarness.CaptureOutputAsync(() => new ConfigCommand().ExecuteAsync(context));

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*[APP004]*")
            .WithMessage("*IConfigurationService*");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new ConfigCommand();
        cmd.Name.Should().Be("config");
        cmd.Usage.Should().StartWith("/config");
        cmd.Aliases.Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_GuideDisabled_ShowsSwitchHintAndDoesNotPrompt() {
        var previous = Environment.GetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER");
        Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER", "false");
        try {
            var prompted = false;
            var (cmd, config, context) = Arrange(arguments: "guide", prompt: _ => { prompted = true; return "1"; });

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("JCC_UNIFIED_CONFIG_CENTER=false");
            prompted.Should().BeFalse();
            config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER", previous);
        }
    }

    [Fact]
    public async Task Execute_Guide_ParentOffChildOn_StillDisabled() {
        var previousParent = Environment.GetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER");
        var previousChild = Environment.GetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT");
        Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER", "false");
        Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT", "true");
        try {
            var prompted = false;
            var (cmd, _, context) = Arrange(arguments: "guide", prompt: _ => { prompted = true; return "1"; });

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("JCC_UNIFIED_CONFIG_CENTER=false");
            prompted.Should().BeFalse();
        } finally {
            Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER", previousParent);
            Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT", previousChild);
        }
    }

    [Fact]
    public async Task Execute_GuideNonInteractive_ShowsFallback() {
        var (cmd, _, context) = Arrange(arguments: "guide");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("非交互入口");
        output.Should().Contain("/config list");
    }

    [Fact]
    public async Task Execute_GuideInteractive_OptionIndexSetsCanonicalValue() {
        var (cmd, config, context) = Arrange(
            arguments: "guide",
            prompt: QueueAnswers(PublicIndex("theme").ToString(), "2"));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("通用配置引导");
        output.Should().Contain("已设置: theme = light");
        output.Should().Contain("手改位置:");
        config.Verify(c => c.SetAsync("theme", "light", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_GuideInteractive_RemoveRestoresDefault() {
        var (cmd, config, context) = Arrange(
            arguments: "guide",
            prompt: QueueAnswers(PublicIndex("theme").ToString(), "-"));
        config.Setup(c => c.GetAsync("theme", It.IsAny<CancellationToken>())).ReturnsAsync("dark");
        config.Setup(c => c.RemoveAsync("theme", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已恢复默认: theme");
        config.Verify(c => c.RemoveAsync("theme", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_GuideInvalidChoice_RejectsWithoutWriting() {
        var (cmd, config, context) = Arrange(arguments: "guide", prompt: QueueAnswers("999"));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("无效序号");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
