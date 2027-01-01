namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK418 思考态渐进文案 + 10s 转琥珀（C-05）测试。
/// 文案三档随帧按 elapsed 判定；琥珀色在阈值后经 StallFadeMs 窗口由灰线性暖向 Warning；
/// reduced motion 仍落 dim 静态着色；开关关时退回旧短语与固定灰。
/// 阈值取内嵌 yaml 默认值（deep=3000 / long=15000 / amber=10000），纯函数直测开关二值。
/// </summary>
public sealed class ThinkingPhases418Tests
{
    /// <summary>构造 Mode=Thinking、elapsed=elapsedMs 的 spinner（墙钟注入，暂停通道归零）。</summary>
    private static SpinnerItem ThinkingItem(long elapsedMs) => new()
    {
        Message = "Working…",
        Mode = SpinnerMode.Thinking,
        LoadingStartMs = 0,
        WallNowMs = elapsedMs,
    };

    [Fact]
    public void Phase_ShortThinking_KeepsDefaultPhrase()
    {
        using var screen = new Screen(40, 2);
        ThinkingItem(1_000).Render(screen, new Rect(0, 0, 40, 2), Theme.Dark);
        var text = RowText.Of(screen, 1, 0, 24);
        Assert.Contains("思考中", text);
        Assert.DoesNotContain("思考更多中", text);
        Assert.DoesNotContain("仍在思考", text);
    }

    [Fact]
    public void Phase_DeepThinking_ShowsMorePhrase()
    {
        using var screen = new Screen(40, 2);
        ThinkingItem(5_000).Render(screen, new Rect(0, 0, 40, 2), Theme.Dark);
        var text = RowText.Of(screen, 1, 0, 24);
        Assert.Contains("思考更多中", text);
        Assert.DoesNotContain("仍在思考", text);
    }

    [Fact]
    public void Phase_LongThinking_ShowsStillPhrase()
    {
        using var screen = new Screen(40, 2);
        ThinkingItem(20_000).Render(screen, new Rect(0, 0, 40, 2), Theme.Dark);
        var text = RowText.Of(screen, 1, 0, 24);
        Assert.Contains("仍在思考", text);
        Assert.DoesNotContain("思考更多中", text);
    }

    [Fact]
    public void Phase_Boundary_DeepThresholdIsInclusive()
    {
        Assert.Equal("思考更多中", SpinnerItem.ThinkingPhasePhrase(3_000, phaseEnabled: true));
        Assert.Equal("思考中", SpinnerItem.ThinkingPhasePhrase(2_999, phaseEnabled: true));
    }

    [Fact]
    public void Phase_Boundary_LongThresholdIsInclusive()
    {
        Assert.Equal("仍在思考", SpinnerItem.ThinkingPhasePhrase(15_000, phaseEnabled: true));
        Assert.Equal("思考更多中", SpinnerItem.ThinkingPhasePhrase(14_999, phaseEnabled: true));
    }

    [Fact]
    public void Phase_Disabled_KeepsDefaultPhraseRegardlessOfElapsed()
    {
        Assert.Equal("思考中", SpinnerItem.ThinkingPhasePhrase(5_000, phaseEnabled: false));
        Assert.Equal("思考中", SpinnerItem.ThinkingPhasePhrase(20_000, phaseEnabled: false));
    }

    [Fact]
    public void Amber_BelowThreshold_StaysGray()
    {
        var gray = Color.FromRgb(153, 153, 153);
        var before = SpinnerItem.ThinkingShimmerColor(Theme.Dark, animTimeMs: 0, elapsedMs: 0, phaseEnabled: true);
        Assert.Equal(gray, before);
    }

    [Fact]
    public void Amber_AfterWarmupWindow_WarmsToWarning()
    {
        var after = SpinnerItem.ThinkingShimmerColor(Theme.Dark, animTimeMs: 0, elapsedMs: 13_000, phaseEnabled: true);
        Assert.Equal(Theme.Dark.Warning, after);
    }

    [Fact]
    public void Amber_Disabled_StaysGrayEvenWhenLongRunning()
    {
        var gray = Color.FromRgb(153, 153, 153);
        var off = SpinnerItem.ThinkingShimmerColor(Theme.Dark, animTimeMs: 0, elapsedMs: 13_000, phaseEnabled: false);
        Assert.Equal(gray, off);
    }

    [Fact]
    public void Amber_MidTransition_ChannelsMoveTowardWarning()
    {
        var mid = SpinnerItem.ThinkingShimmerColor(Theme.Dark, animTimeMs: 0, elapsedMs: 11_000, phaseEnabled: true);
        Assert.True(mid.R > 153 && mid.R <= Theme.Dark.Warning.R);
        Assert.True(mid.B < 153 && mid.B >= Theme.Dark.Warning.B);
    }

    [Fact]
    public void ReducedMotion_Thinking_UsesDimStaticStyle()
    {
        using var screen = new Screen(40, 2);
        var item = ThinkingItem(20_000);
        item.ReducedMotion = true;
        item.Render(screen, new Rect(0, 0, 40, 2), Theme.Dark);
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        Assert.Equal(dim, screen[1, 12].StyleId);
    }
}

/// <summary>
/// TASK418 中文 spinner 动词表扩充（P-18）测试：规模 ≥60、去重、非空、采样命中表内、同种子确定。
/// </summary>
public sealed class SpinnerChineseVerbs418Tests
{
    [Fact]
    public void ChineseAll_HasAtLeastSixtyVerbs()
    {
        Assert.True(SpinnerVerbs.ChineseAll.Length >= 60);
    }

    [Fact]
    public void ChineseAll_NoEmptyOrDuplicateEntries()
    {
        Assert.All(SpinnerVerbs.ChineseAll, verb => Assert.False(string.IsNullOrWhiteSpace(verb)));
        Assert.Equal(SpinnerVerbs.ChineseAll.Length, SpinnerVerbs.ChineseAll.Distinct().Count());
    }

    [Fact]
    public void SampleChinese_ReturnsVerbFromTable()
    {
        var random = new Random(42);
        for (var i = 0; i < 20; i++)
        {
            Assert.Contains(SpinnerVerbs.SampleChinese(random), SpinnerVerbs.ChineseAll);
        }
    }

    [Fact]
    public void SampleChinese_DeterministicWithSameSeed()
    {
        Assert.Equal(SpinnerVerbs.SampleChinese(new Random(7)), SpinnerVerbs.SampleChinese(new Random(7)));
    }
}
