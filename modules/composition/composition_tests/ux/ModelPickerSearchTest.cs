namespace Composition.Tests.Commands;

/// <summary>
/// /model 选择器搜索框（Claude Code 2.1.334）纯函数与渲染测试 — 阈值判定、关键字过滤、按键编辑、选中项夹取、
/// 搜索行匹配计数/无匹配提示/提示子开关关闭时的渲染，以及环境变量开关读取（总开关默认关、提示子开关挂父开关）。
/// </summary>
[Collection("command-output")]
public sealed class ModelPickerSearchTest {
    private static (string? Master, string? Hint) SetPickerSwitches(string? master, string? hint) {
        var previous = (
            Environment.GetEnvironmentVariable("JCC_PICKER_SEARCH"),
            Environment.GetEnvironmentVariable("JCC_PICKER_SEARCH_HINT"));
        Environment.SetEnvironmentVariable("JCC_PICKER_SEARCH", master);
        Environment.SetEnvironmentVariable("JCC_PICKER_SEARCH_HINT", hint);
        return previous;
    }

    private static void RestorePickerSwitches((string? Master, string? Hint) previous) {
        Environment.SetEnvironmentVariable("JCC_PICKER_SEARCH", previous.Master);
        Environment.SetEnvironmentVariable("JCC_PICKER_SEARCH_HINT", previous.Hint);
    }

    private static ModelEntry[] CreateEntries() => [
        new("gpt-5-codex", "GPT Five", 200_000, "reasoning powerhouse"),
        new("claude-opus-4", "Claude Opus", 200_000),
        new("deepseek-chat", "DeepSeek Chat", 128_000),
    ];

    private static string RenderPicker(ModelEntry[] visible, ModelPickerSearchView? view) =>
        new JoinCode.Cli.ModelPicker().Render(visible, 0, "claude-opus-4", "OpenAI", EffortLevel.Auto, false, view);

    [Fact]
    public void Flags_MasterOff_HidesSearchAndGatesHintChild() {
        var previous = SetPickerSwitches(null, "1");
        try {
            JccFeatureFlags.PickerSearchEnabled.Should().BeFalse("总开关默认关闭");
            JccFeatureFlags.PickerSearchHintEnabled.Should().BeFalse("父开关关闭时子开关不可用");
            ModelPickerSearch.ShouldShow(JccFeatureFlags.PickerSearchEnabled, 30).Should().BeFalse();
        } finally {
            RestorePickerSwitches(previous);
        }
    }

    [Fact]
    public void Flags_MasterOnHintOff_SearchOnButHintOff() {
        var previous = SetPickerSwitches("1", "0");
        try {
            JccFeatureFlags.PickerSearchEnabled.Should().BeTrue();
            JccFeatureFlags.PickerSearchHintEnabled.Should().BeFalse();
            ModelPickerSearch.ShouldShow(JccFeatureFlags.PickerSearchEnabled, 26).Should().BeTrue();
        } finally {
            RestorePickerSwitches(previous);
        }
    }

    [Fact]
    public void Flags_BothOn_BothEnabled() {
        var previous = SetPickerSwitches("1", "1");
        try {
            JccFeatureFlags.PickerSearchEnabled.Should().BeTrue();
            JccFeatureFlags.PickerSearchHintEnabled.Should().BeTrue();
        } finally {
            RestorePickerSwitches(previous);
        }
    }

    [Fact]
    public void ShouldShow_MasterOff_AlwaysFalseEvenAboveThreshold() {
        ModelPickerSearch.ShouldShow(false, 100).Should().BeFalse();
    }

    [Fact]
    public void ShouldShow_ThresholdBoundary_Exactly25False_26True() {
        ModelPickerSearch.ShouldShow(true, 25).Should().BeFalse("阈值为严格大于：25 个模型时不出现搜索框");
        ModelPickerSearch.ShouldShow(true, 26).Should().BeTrue("超过 25 个模型时出现搜索框");
    }

    [Fact]
    public void Filter_BlankKeyword_ReturnsInputArrayUnchanged() {
        var entries = CreateEntries();
        ModelPickerSearch.Filter(entries, null).Should().BeSameAs(entries);
        ModelPickerSearch.Filter(entries, "   ").Should().BeSameAs(entries);
    }

    [Fact]
    public void Filter_MatchesIdDisplayNameAndDescription_CaseInsensitive() {
        var entries = CreateEntries();
        ModelPickerSearch.Filter(entries, "CODEX").Select(e => e.Id).Should().Equal("gpt-5-codex");
        ModelPickerSearch.Filter(entries, "five").Select(e => e.Id).Should().Equal("gpt-5-codex");
        ModelPickerSearch.Filter(entries, "power").Select(e => e.Id).Should().Equal("gpt-5-codex");
        ModelPickerSearch.Filter(entries, " chat ").Select(e => e.Id).Should().Equal("deepseek-chat");
    }

    [Fact]
    public void Filter_KeepsOrderAcrossMultipleMatches() {
        var entries = CreateEntries();
        ModelPickerSearch.Filter(entries, "e").Select(e => e.Id).Should().Equal("gpt-5-codex", "claude-opus-4", "deepseek-chat");
    }

    [Fact]
    public void Filter_NoMatch_ReturnsEmpty() {
        ModelPickerSearch.Filter(CreateEntries(), "zzz").Should().BeEmpty();
    }

    [Fact]
    public void TryEdit_PrintableChar_Appends() {
        var changed = ModelPickerSearch.TryEdit("gp", new ConsoleKeyInfo('t', ConsoleKey.T, false, false, false), out var updated);
        changed.Should().BeTrue();
        updated.Should().Be("gpt");
    }

    [Fact]
    public void TryEdit_Backspace_RemovesLastChar() {
        var changed = ModelPickerSearch.TryEdit("gpt", new ConsoleKeyInfo('\b', ConsoleKey.Backspace, false, false, false), out var updated);
        changed.Should().BeTrue();
        updated.Should().Be("gp");
    }

    [Fact]
    public void TryEdit_BackspaceOnEmpty_NoChange() {
        ModelPickerSearch.TryEdit("", new ConsoleKeyInfo('\b', ConsoleKey.Backspace, false, false, false), out var updated).Should().BeFalse();
        updated.Should().BeEmpty();
    }

    [Fact]
    public void TryEdit_ControlKey_Ignored() {
        ModelPickerSearch.TryEdit("gpt", new ConsoleKeyInfo('\0', ConsoleKey.LeftArrow, false, false, false), out var updated).Should().BeFalse();
        updated.Should().Be("gpt");
    }

    [Fact]
    public void ClampSelection_ClampsToVisibleRangeOrZeroWhenEmpty() {
        ModelPickerSearch.ClampSelection(5, 3).Should().Be(2);
        ModelPickerSearch.ClampSelection(-1, 3).Should().Be(0);
        ModelPickerSearch.ClampSelection(2, 0).Should().Be(0);
        ModelPickerSearch.ClampSelection(1, 3).Should().Be(1);
    }

    [Fact]
    public void Render_WithoutSearch_KeepsLegacyOutput() {
        var output = RenderPicker(CreateEntries(), null);

        output.Should().Contain("模型选择 (OpenAI)");
        output.Should().Contain("> GPT Five");
        output.Should().Contain("↑↓ 选择 | ←→ 推理力度 | Enter 确认 | Esc 取消");
        output.Should().NotContain("搜索:");
        output.Should().NotContain("输入关键字过滤");
    }

    [Fact]
    public void Render_WithSearch_ShowsSearchLineCounterAndFilterHint() {
        var visible = new[] { CreateEntries()[0] };
        var output = RenderPicker(visible, new ModelPickerSearchView("gpt", 30, true));

        output.Should().Contain("搜索: gpt");
        output.Should().Contain("匹配 1/30");
        output.Should().Contain("输入关键字过滤 | Backspace 删除");
        output.Should().Contain("GPT Five");
        output.Should().NotContain("Claude Opus", "只渲染过滤后的可见条目");
    }

    [Fact]
    public void Render_WithSearch_EmptyResult_ShowsNoMatchMessage() {
        var output = RenderPicker([], new ModelPickerSearchView("zzz", 30, true));

        output.Should().Contain("搜索: zzz");
        output.Should().Contain("匹配 0/30");
        output.Should().Contain("没有匹配「zzz」的模型");
    }

    [Fact]
    public void Render_WithSearch_HintOff_HidesCounterAndNoMatchMessage() {
        var output = RenderPicker([], new ModelPickerSearchView("zzz", 30, false));

        output.Should().Contain("搜索: zzz");
        output.Should().NotContain("匹配 0/30");
        output.Should().NotContain("没有匹配");
    }

    [Fact]
    public void Render_WithSearch_EmptyKeyword_ShowsPlaceholderOnlyWhenHintOn() {
        var hintOn = RenderPicker(CreateEntries(), new ModelPickerSearchView("", 3, true));
        var hintOff = RenderPicker(CreateEntries(), new ModelPickerSearchView("", 3, false));

        hintOn.Should().Contain("搜索: （输入关键字过滤）");
        hintOn.Should().Contain("匹配 3/3");
        hintOff.Should().Contain("搜索: ");
        hintOff.Should().NotContain("输入关键字过滤）");
        hintOff.Should().NotContain("匹配 3/3");
    }
}
