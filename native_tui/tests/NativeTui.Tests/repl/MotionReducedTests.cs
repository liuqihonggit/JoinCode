namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK427 — 全局降低动态（Reduced Motion）门面测试：
/// 默认 0 时 <see cref="TuiMotion"/> 逐字节保持旧方波相位 / 帧时间透传；env=1 时恒亮、相位归零；
/// 间隔非法防除零。环境变量经 try/finally 还原（测试项目已统一串行，进程内无并行串扰）。
/// </summary>
public sealed class MotionReducedFacadeTests
{
    /// <summary>在指定 Motion.ReducedMotion 取值下执行动作（try/finally 还原环境变量）。</summary>
    private static void WithReducedMotion(int value, Action action)
    {
        var envName = TuiParams.EnvNameOf("Motion.ReducedMotion");
        var previous = Environment.GetEnvironmentVariable(envName);
        Environment.SetEnvironmentVariable(envName, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }

    [Fact]
    public void Default_Disabled_KeepsPreviousBlinkPhaseAndPhaseTime()
    {
        WithReducedMotion(0, () =>
        {
            Assert.False(TuiMotion.ReducedMotionEnabled);
            // 600ms 方波：0/1200 亮、600 灭，与既有 animTimeMs / interval % 2 口径一致
            Assert.True(TuiMotion.BlinkOn(0, 600));
            Assert.False(TuiMotion.BlinkOn(600, 600));
            Assert.True(TuiMotion.BlinkOn(1200, 600));
            // 帧相位时间原样透传
            Assert.Equal(600L, TuiMotion.PhaseTime(600));
            Assert.Equal(0L, TuiMotion.PhaseTime(0));
        });
    }

    [Fact]
    public void Enabled_On_BlinkAlwaysLit_PhaseTimeZero()
    {
        WithReducedMotion(1, () =>
        {
            Assert.True(TuiMotion.ReducedMotionEnabled);
            Assert.True(TuiMotion.BlinkOn(0, 600));
            Assert.True(TuiMotion.BlinkOn(600, 600));
            Assert.True(TuiMotion.BlinkOn(1200, 600));
            Assert.Equal(0L, TuiMotion.PhaseTime(600));
            Assert.Equal(0L, TuiMotion.PhaseTime(99999));
        });
    }

    [Fact]
    public void BlinkOn_IntervalNonPositive_IsDivisionSafe()
    {
        WithReducedMotion(0, () =>
        {
            Assert.True(TuiMotion.BlinkOn(600, 0));
            Assert.True(TuiMotion.BlinkOn(600, -1));
        });
        WithReducedMotion(1, () => Assert.True(TuiMotion.BlinkOn(600, 0)));
    }
}

/// <summary>
/// TASK427 — 降低动态消费点接线测试：
/// BulletChar 活动态恒 ●、聚合摘要圆点不闪、权限加载点静态 "..."、全局搜索 spinner 静止首帧、
/// SpinnerItem reduced 静态稳定 glyph、协作体 spinner 随开关初始化。
/// </summary>
public sealed class MotionReducedRenderingTests
{
    /// <summary>在指定 Motion.ReducedMotion 取值下执行动作（try/finally 还原环境变量）。</summary>
    private static void WithReducedMotion(int value, Action action)
    {
        var envName = TuiParams.EnvNameOf("Motion.ReducedMotion");
        var previous = Environment.GetEnvironmentVariable(envName);
        Environment.SetEnvironmentVariable(envName, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }

    [Fact]
    public void BulletChar_OffPhase_HidesBullet_OnPhaseLit()
    {
        WithReducedMotion(0, () =>
        {
            Assert.Equal(" ", MessageRenderer.BulletChar(isActive: true, hasError: false, animTimeMs: 600));
            Assert.Equal("●", MessageRenderer.BulletChar(isActive: true, hasError: false, animTimeMs: 0));
            // 错误 / 完成原语义不变：恒显 ●
            Assert.Equal("●", MessageRenderer.BulletChar(isActive: true, hasError: true, animTimeMs: 600));
            Assert.Equal("●", MessageRenderer.BulletChar(isActive: false, hasError: false, animTimeMs: 600));
        });
    }

    [Fact]
    public void BulletChar_Reduced_ActiveAlwaysLit()
    {
        WithReducedMotion(1, () =>
        {
            Assert.Equal("●", MessageRenderer.BulletChar(true, false, 0));
            Assert.Equal("●", MessageRenderer.BulletChar(true, false, 600));
            Assert.Equal("●", MessageRenderer.BulletChar(true, false, 1200));
        });
    }

    [Fact]
    public void CollapsedSummary_OffPhase_BlinksBullet()
    {
        WithReducedMotion(0, () =>
        {
            using var screen = new Screen(60, 3);
            MessageRenderer.RenderCollapsedGroupSummary(
                screen, new Rect(0, 0, 60, 3), Theme.Dark, "读取 2 个文件", isActive: true, animTimeMs: 600);
            Assert.Equal(new Rune(' '), screen[0, 0].Value);
        });
    }

    [Fact]
    public void CollapsedSummary_Reduced_BulletStaysLit()
    {
        WithReducedMotion(1, () =>
        {
            using var screen = new Screen(60, 3);
            MessageRenderer.RenderCollapsedGroupSummary(
                screen, new Rect(0, 0, 60, 3), Theme.Dark, "读取 2 个文件", isActive: true, animTimeMs: 600);
            Assert.Equal(new Rune('●'), screen[0, 0].Value);
        });
    }

    [Fact]
    public void PermissionDots_Off_FollowAnimationClock()
    {
        WithReducedMotion(0, () =>
        {
            var coordinator = NewLoadingCoordinator();
            using var screen = RenderPermission(coordinator, animTimeMs: 900);
            Assert.Equal("   正在生成解释...", RowText.Of(screen, 7, 0, 60).TrimEnd());
        });
    }

    [Fact]
    public void PermissionDots_Reduced_StaticThreeDots()
    {
        WithReducedMotion(1, () =>
        {
            var coordinator = NewLoadingCoordinator();
            using var screen0 = RenderPermission(coordinator, animTimeMs: 0);
            Assert.Equal("   正在生成解释...", RowText.Of(screen0, 7, 0, 60).TrimEnd());

            using var screen900 = RenderPermission(coordinator, animTimeMs: 900);
            Assert.Equal("   正在生成解释...", RowText.Of(screen900, 7, 0, 60).TrimEnd());
        });
    }

    [Fact]
    public async Task GlobalSearchSpinner_Reduced_StaysFirstFrame()
    {
        var gate = new TaskCompletionSource();
        var dialog = new GlobalSearchDialog(
            Path.GetTempPath(),
            new GateSearchSource([new SearchMatch("a.ts", 7, "const x")]) { CompletionGate = gate });
        var searchTask = dialog.BeginSearchAsync("q");
        Assert.True(dialog.Searching);

        // 非 reduced 基线：AnimTimeMs=0 → 首帧 "·"
        dialog.AnimTimeMs = 0;
        using (var baseline = new Screen(40, 8))
        {
            dialog.Render(baseline, new Rect(0, 0, 40, 8), Theme.Dark);
            Assert.Equal("  ❯ q ·", RowText.Of(baseline, 3, 0, 40).TrimEnd());
        }

        WithReducedMotion(1, () =>
        {
            // 120ms 非 reduced 本应跳到次帧；reduced 经 PhaseTime(0) 静止首帧
            dialog.AnimTimeMs = 120;
            using var screen = new Screen(40, 8);
            dialog.Render(screen, new Rect(0, 0, 40, 8), Theme.Dark);
            Assert.Equal("  ❯ q ·", RowText.Of(screen, 3, 0, 40).TrimEnd());
        });

        gate.SetResult();
        await searchTask;
    }

    [Fact]
    public void SpinnerItem_ReducedMotion_GlyphStableAcrossFrames()
    {
        WithReducedMotion(1, () =>
        {
            var item = new SpinnerItem { Message = "Working…", ReducedMotion = true };

            item.AnimTimeMs = 0;
            using var screen0 = new Screen(40, 2);
            item.Render(screen0, new Rect(0, 0, 40, 2), Theme.Dark);
            Assert.Equal(new Rune('●'), screen0[1, 0].Value);

            item.AnimTimeMs = 1200;
            using var screen1 = new Screen(40, 2);
            item.Render(screen1, new Rect(0, 0, 40, 2), Theme.Dark);
            Assert.Equal(new Rune('●'), screen1[1, 0].Value);
        });
    }

    [Fact]
    public void CollaboratorsSpinner_ReducedMotionFollowsSwitch()
    {
        WithReducedMotion(0, () => Assert.False(new ReplRenderCollaborators().Spinner.ReducedMotion));
        WithReducedMotion(1, () => Assert.True(new ReplRenderCollaborators().Spinner.ReducedMotion));
    }

    /// <summary>构造处于解释加载态的权限协调器（与既有 PermissionRequestItem 测试同构）。</summary>
    private static PermissionCoordinator NewLoadingCoordinator()
    {
        var coordinator = new PermissionCoordinator { ExplanationEnabled = true };
        coordinator.Begin(new PermissionRequest("WebFetch", "是否允许访问？", string.Empty));
        coordinator.BeginExplanationLoading();
        return coordinator;
    }

    /// <summary>渲染权限项到独立 60 列 Screen（加载态行位 = 7）。</summary>
    private static Screen RenderPermission(PermissionCoordinator coordinator, long animTimeMs)
    {
        var item = new PermissionRequestItem(coordinator) { AnimTimeMs = animTimeMs };
        var screen = new Screen(cols: 60, rows: 15);
        item.Render(screen, new Rect(0, 0, 60, 15), Theme.Dark);
        return screen;
    }

    /// <summary>挂起门搜索源 — 首条产出前等待 gate，保持 Searching=true 观测中间态（禁 Task.Delay）。</summary>
    private sealed class GateSearchSource : ISearchSource
    {
        private readonly SearchMatch[] _matches;

        /// <summary>挂起门（非空 = 每条产出前等待）。</summary>
        public TaskCompletionSource? CompletionGate { get; init; }

        public GateSearchSource(SearchMatch[] matches) => _matches = matches;

        public bool IsAvailable { get; set; } = true;

        public async IAsyncEnumerable<SearchMatch> ExecuteAsync(
            string rootPath,
            string query,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var match in _matches)
            {
                if (CompletionGate is not null)
                {
                    await CompletionGate.Task;
                }

                yield return match;
            }
        }
    }
}
