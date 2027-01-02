namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK428 — 降低动态收口审计测试：Motion.ReducedMotion=1 下多帧 AnimTimeMs 渲染关键动效面
/// 逐文本/逐字节一致（无闪烁、无位移、无色相脉动）：工具/组头/子代理组头状态圆点恒亮、
/// 权限加载点静态 "..."、全局搜索 spinner 静止首帧、SpinnerItem 静态 glyph、输入框边框流光
/// 退化为静态 PromptBorder；另覆盖 TuiMotion.BlinkOn/PhaseTime/ShouldAnimate 边界。
/// 环境变量经 try/finally 还原（测试项目已统一串行，进程内无并行串扰）。
/// </summary>
public sealed class MotionAuditTests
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
    public void BulletChar_Reduced_ActiveLitAcrossFrames()
    {
        WithReducedMotion(1, () =>
        {
            Assert.Equal("●", MessageRenderer.BulletChar(isActive: true, hasError: false, animTimeMs: 0));
            Assert.Equal("●", MessageRenderer.BulletChar(isActive: true, hasError: false, animTimeMs: 600));
            Assert.Equal("●", MessageRenderer.BulletChar(isActive: true, hasError: false, animTimeMs: 1_200));
            Assert.Equal("●", MessageRenderer.BulletChar(isActive: true, hasError: false, animTimeMs: 1_800));
        });
    }

    [Fact]
    public void CollapsedSummary_Reduced_RowTextIdenticalAcrossFrames()
    {
        WithReducedMotion(1, () =>
        {
            string RowAt(long animTimeMs)
            {
                using var screen = new Screen(60, 3);
                MessageRenderer.RenderCollapsedGroupSummary(
                    screen, new Rect(0, 0, 60, 3), Theme.Dark, "读取 2 个文件", isActive: true, animTimeMs);
                return RowText.Of(screen, 0, 0, 60);
            }

            var frame0 = RowAt(0);
            Assert.Equal(frame0, RowAt(600));
            Assert.Equal(frame0, RowAt(1_200));
            Assert.Equal("●", MessageRenderer.BulletChar(true, false, 600));
        });
    }

    [Fact]
    public void SubagentHeader_Reduced_BulletLitAndRowTextIdenticalAcrossFrames()
    {
        WithReducedMotion(1, () =>
        {
            string RowAt(long animTimeMs)
            {
                using var screen = new Screen(60, 3);
                MessageRenderer.RenderSubagentHeader(
                    screen, new Rect(0, 0, 60, 3), Theme.Dark, "Running 2 agents…", isDone: false, hasError: false, animTimeMs);
                return RowText.Of(screen, 0, 0, 60);
            }

            var frame0 = RowAt(0);
            Assert.Equal(frame0, RowAt(600));
            Assert.Equal(frame0, RowAt(1_200));
            Assert.StartsWith("●", frame0);
        });
    }

    [Fact]
    public void PermissionDots_Reduced_IdenticalStaticDotsAcrossFrames()
    {
        WithReducedMotion(1, () =>
        {
            var coordinator = NewLoadingCoordinator();

            string RowAt(long animTimeMs)
            {
                using var screen = RenderPermission(coordinator, animTimeMs);
                return RowText.Of(screen, 7, 0, 60).TrimEnd();
            }

            var frame0 = RowAt(0);
            Assert.Equal("   正在生成解释...", frame0);
            Assert.Equal(frame0, RowAt(300));
            Assert.Equal(frame0, RowAt(900));
        });
    }

    [Fact]
    public async Task GlobalSearchSpinner_Reduced_GlyphIdenticalAcrossFrames()
    {
        var gate = new TaskCompletionSource();
        var dialog = new GlobalSearchDialog(
            Path.GetTempPath(),
            new GateSearchSource([new SearchMatch("a.ts", 7, "const x")]) { CompletionGate = gate });
        var searchTask = dialog.BeginSearchAsync("q");
        Assert.True(dialog.Searching);

        WithReducedMotion(1, () =>
        {
            string RowAt(long animTimeMs)
            {
                dialog.AnimTimeMs = animTimeMs;
                using var screen = new Screen(40, 8);
                dialog.Render(screen, new Rect(0, 0, 40, 8), Theme.Dark);
                return RowText.Of(screen, 3, 0, 40).TrimEnd();
            }

            var frame0 = RowAt(0);
            Assert.Equal("  ❯ q ·", frame0);
            Assert.Equal(frame0, RowAt(120));
            Assert.Equal(frame0, RowAt(600));
        });

        gate.SetResult();
        await searchTask;
    }

    [Fact]
    public void SpinnerItem_Reduced_GlyphIdenticalAcrossFrames()
    {
        WithReducedMotion(1, () =>
        {
            var item = new SpinnerItem { Message = "Working…", ReducedMotion = true };

            item.AnimTimeMs = 0;
            using var screen0 = new Screen(40, 2);
            item.Render(screen0, new Rect(0, 0, 40, 2), Theme.Dark);
            var glyph0 = screen0[1, 0].Value;

            item.AnimTimeMs = 1_200;
            using var screen1 = new Screen(40, 2);
            item.Render(screen1, new Rect(0, 0, 40, 2), Theme.Dark);

            Assert.Equal(glyph0, screen1[1, 0].Value);
            Assert.Equal(new Rune('●'), glyph0);
        });
    }

    [Fact]
    public void InputBoxBorder_Reduced_StaticPromptBorderAcrossFrames()
    {
        WithReducedMotion(1, () =>
        {
            Color ForegroundAt(long animTimeMs)
            {
                using var screen = new Screen(40, 3);
                new PromptInputBox().Render(screen, new Rect(0, 0, 40, 3), Theme.Dark, "", cursorCol: 0, busy: true, animTimeMs: animTimeMs, reduceMotion: true);
                return screen.Styles.Get(screen[0, 0].StyleId).Foreground;
            }

            var border0 = ForegroundAt(0);
            Assert.Equal(Theme.Dark.PromptBorder, border0);
            Assert.Equal(border0, ForegroundAt(600));
            Assert.Equal(border0, ForegroundAt(1_200));
        });
    }

    [Fact]
    public void Facade_BlinkOnPhaseTimeShouldAnimate_Boundaries()
    {
        WithReducedMotion(1, () =>
        {
            Assert.False(TuiMotion.ShouldAnimate);
            Assert.True(TuiMotion.ReducedMotionEnabled);

            // 方波恒亮；非法间隔防除零恒亮
            Assert.True(TuiMotion.BlinkOn(0, 600));
            Assert.True(TuiMotion.BlinkOn(600, 600));
            Assert.True(TuiMotion.BlinkOn(1_200, 600));
            Assert.True(TuiMotion.BlinkOn(600, 0));
            Assert.True(TuiMotion.BlinkOn(600, -1));

            // 相位时间归零（静止首帧），任意时钟取值
            Assert.Equal(0L, TuiMotion.PhaseTime(0));
            Assert.Equal(0L, TuiMotion.PhaseTime(600));
            Assert.Equal(0L, TuiMotion.PhaseTime(99_999));
        });

        WithReducedMotion(0, () =>
        {
            Assert.True(TuiMotion.ShouldAnimate);
            Assert.False(TuiMotion.ReducedMotionEnabled);

            // 现状回退：方波 600ms 灭相位、相位时间原样透传
            Assert.False(TuiMotion.BlinkOn(600, 600));
            Assert.True(TuiMotion.BlinkOn(0, 600));
            Assert.Equal(600L, TuiMotion.PhaseTime(600));
        });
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
