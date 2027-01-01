namespace NativeTui.Tests.Repl;

/// <summary>
/// 题号标签栏测试 — AskQuestionCoordinator 切题/已答集合/边界 clamp + AskQuestionDialogItem
/// 三态渲染（已答 ✓ / 当前 [n] / 待答 dim）、长标题截断与窄屏降级、ShowTabs=0 旧形态一致；
/// ReplShell 模态 ←/→ 切题保留答案；审批弹窗底部数字/方向键提示渲染。
/// </summary>
public sealed class AskQuestionTabsTests
{
    private static TuiAskQuestion Question(string question, string header, params string[] labels) =>
        new(question, header, labels.Select(l => new TuiAskOption(l, string.Empty)).ToList(), MultiSelect: false);

    private static (ReplShell Shell, FakeReplEngine Engine) CreateShell()
    {
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), new StringWriter(),
            new ReplShellOptions { SizeSource = new FakeTerminalSizeSource(80, 24) });
        shell.SeedContent();
        return (shell, engine);
    }

    private static void Press(ReplShell shell, ConsoleKey key, char c = '\0') =>
        shell.HandleKey(new ConsoleKeyInfo(key is ConsoleKey.Enter ? '\r' : c, key,
            shift: false, alt: false, control: false));

    private static AskQuestionCoordinator PendingCoordinator(params TuiAskQuestion[] questions)
    {
        var coordinator = new AskQuestionCoordinator();
        coordinator.Begin(questions);
        return coordinator;
    }

    // ---- 协调器状态 ----

    /// <summary>多题 — MoveQuestion 在题间移动，首末题 clamp 不环绕；切换不丢已填答案。</summary>
    [Fact]
    public void Coordinator_MoveQuestion_ClampsAndKeepsAnswers()
    {
        var coordinator = PendingCoordinator(
            Question("第一题", "标题一", "A", "B"),
            Question("第二题", "标题二", "C", "D"),
            Question("第三题", "标题三", "E", "F"));

        coordinator.MoveQuestion(1);
        Assert.Equal(1, coordinator.QuestionIndex);
        coordinator.MoveQuestion(1);
        Assert.Equal(2, coordinator.QuestionIndex);
        coordinator.MoveQuestion(1);
        Assert.Equal(2, coordinator.QuestionIndex); // 末题 clamp

        coordinator.MoveQuestion(-1);
        Assert.Equal(1, coordinator.QuestionIndex);
        coordinator.MoveQuestion(-1);
        Assert.Equal(0, coordinator.QuestionIndex);
        coordinator.MoveQuestion(-1);
        Assert.Equal(0, coordinator.QuestionIndex); // 首题 clamp

        Assert.True(coordinator.Submit());
        Assert.True(coordinator.IsAnswered(0));
        Assert.Equal("A", coordinator.Answers["第一题"]);

        coordinator.MoveQuestion(-1);
        Assert.Equal(0, coordinator.QuestionIndex);
        Assert.Equal("A", coordinator.Answers["第一题"]); // 答案保留
    }

    /// <summary>单题 — MoveQuestion 空操作，不改变焦点。</summary>
    [Fact]
    public void Coordinator_SingleQuestion_MoveQuestionNoOp()
    {
        var coordinator = PendingCoordinator(Question("唯一题", "标题", "A", "B"));

        coordinator.MoveQuestion(1);
        Assert.Equal(0, coordinator.QuestionIndex);
        coordinator.MoveQuestion(-1);
        Assert.Equal(0, coordinator.QuestionIndex);
    }

    // ---- 标签栏渲染 ----

    /// <summary>三态渲染 — 当前题 [1] Suggestion；提交后已答 ✓ 1、当前题推进到 [2]。</summary>
    [Fact]
    public void Render_Tabs_RendersAnsweredCurrentPending()
    {
        var coordinator = PendingCoordinator(
            Question("第一题问题", "标题一", "A", "B"),
            Question("第二题问题", "标题二", "C", "D"),
            Question("第三题问题", "标题三", "E", "F"));
        var item = new AskQuestionDialogItem(coordinator);

        using (var screen = new Screen(cols: 60, rows: 12))
        {
            item.Render(screen, new Rect(0, 0, 60, 12), Theme.Dark);
            var tabs = RowText.Of(screen, 3, 0, 60);
            Assert.Contains("[1]", tabs);
            Assert.Contains("2", tabs);
            Assert.DoesNotContain("✓", tabs);
        }

        coordinator.SelectNumber(1); // 提交第一题，推进到第二题
        using (var screen = new Screen(cols: 60, rows: 12))
        {
            item.Render(screen, new Rect(0, 0, 60, 12), Theme.Dark);
            var tabs = RowText.Of(screen, 3, 0, 60);
            Assert.Contains("✓ 1", tabs);
            Assert.Contains("[2]", tabs);
        }
    }

    /// <summary>ShowTabs=0 — 不渲染标签栏，高度与旧版一致（8 + 选项数），标签行留空。</summary>
    [Fact]
    public void Render_ShowTabsDisabled_OldFormUnchanged()
    {
        var coordinator = PendingCoordinator(
            Question("第一题问题", "标题一", "A", "B"),
            Question("第二题问题", "标题二", "C", "D"));
        coordinator.ShowTabs = false;
        var item = new AskQuestionDialogItem(coordinator);

        Assert.Equal(10, item.MeasureHeight(60)); // 8 + 2 选项

        using var screen = new Screen(cols: 60, rows: 12);
        item.Render(screen, new Rect(0, 0, 60, 12), Theme.Dark);
        var rows = Enumerable.Range(0, 12).Select(r => RowText.Of(screen, r, 0, 60)).ToArray();
        Assert.Contains("标题一", rows[3]); // 旧形态：无标签栏，Header 直接占第 4 行
        Assert.DoesNotContain(rows, r => r.Contains("[1]") || r.Contains("✓ 1"));
    }

    /// <summary>单题 — 即使开关开启也不渲染标签栏（旧形态）。</summary>
    [Fact]
    public void Render_SingleQuestion_NoTabsRow()
    {
        var coordinator = PendingCoordinator(Question("唯一题问题", "标题", "A", "B"));
        var item = new AskQuestionDialogItem(coordinator);

        Assert.Equal(10, item.MeasureHeight(60));
        using var screen = new Screen(cols: 60, rows: 12);
        item.Render(screen, new Rect(0, 0, 60, 12), Theme.Dark);
        var rows = Enumerable.Range(0, 12).Select(r => RowText.Of(screen, r, 0, 60)).ToArray();
        Assert.Contains("标题", rows[3]);
        Assert.DoesNotContain(rows, r => r.Contains("[1]") || r.Contains("✓ 1"));
    }

    /// <summary>长标题 — 标签内短标题按显示列宽截断（CJK 2 列），不越界。</summary>
    [Fact]
    public void Render_LongTitle_TruncatedToDisplayWidth()
    {
        var longHeader = "这是一个非常非常长的题目标题用于验证标签栏截断逻辑是否正确生效";
        var coordinator = PendingCoordinator(
            Question("第一题问题", longHeader, "A", "B"),
            Question("第二题问题", "短标题", "C", "D"));
        var item = new AskQuestionDialogItem(coordinator);

        using var screen = new Screen(cols: 60, rows: 12);
        item.Render(screen, new Rect(0, 0, 60, 12), Theme.Dark);
        var tabs = RowText.Of(screen, 3, 0, 60);

        Assert.Contains("[1]", tabs);
        Assert.Contains("…", tabs);
        Assert.DoesNotContain(longHeader, tabs);
    }

    /// <summary>窄屏 — 标题装不下时降级为纯序号，整行不越过帧宽。</summary>
    [Fact]
    public void Render_NarrowScreen_FallsBackToNumbersOnly()
    {
        var coordinator = PendingCoordinator(
            Question("第一题问题", "较长的标题一", "A", "B"),
            Question("第二题问题", "较长的标题二", "C", "D"),
            Question("第三题问题", "较长的标题三", "E", "F"));
        var item = new AskQuestionDialogItem(coordinator);

        using var screen = new Screen(cols: 24, rows: 12);
        item.Render(screen, new Rect(0, 0, 24, 12), Theme.Dark);
        var tabs = RowText.Of(screen, 3, 0, 24);

        Assert.Contains("[1]", tabs);
        Assert.DoesNotContain("较长的标题", tabs);
        Assert.True(RuneWidth.OfText(tabs.TrimEnd()) <= 24);
    }

    // ---- 按键路由（ReplShell 模态）----

    /// <summary>←/→ 切题 — 切换后保留答案；首末题 clamp；走完两题提交成功。</summary>
    [Fact]
    public async Task Shell_ArrowKeys_SwitchQuestionsAndKeepAnswers()
    {
        var (shell, _) = CreateShell();
        shell.BeginAskQuestions([
            Question("第一题", "标题一", "A", "B"),
            Question("第二题", "标题二", "C", "D"),
        ]);
        var task = shell.AskQuestions.Wait();

        Press(shell, ConsoleKey.RightArrow);
        Assert.Equal(1, shell.AskQuestions.QuestionIndex);
        Press(shell, ConsoleKey.LeftArrow);
        Assert.Equal(0, shell.AskQuestions.QuestionIndex);

        Press(shell, ConsoleKey.Enter); // 提交第一题 → 推进到第二题
        Assert.Equal(1, shell.AskQuestions.QuestionIndex);

        Press(shell, ConsoleKey.LeftArrow); // 返回第一题
        Assert.Equal(0, shell.AskQuestions.QuestionIndex);
        Assert.Equal("A", shell.AskQuestions.Answers["第一题"]);

        Press(shell, ConsoleKey.RightArrow);
        Press(shell, ConsoleKey.Enter);

        var result = await task;
        Assert.True(result.Succeeded);
        Assert.Equal("A", result.Answers["第一题"]);
        Assert.Equal("C", result.Answers["第二题"]);
    }

    /// <summary>边界 — 首题左移不动，末题右移不动（clamp 不环绕）。</summary>
    [Fact]
    public async Task Shell_ArrowKeys_ClampAtBoundaries()
    {
        var (shell, _) = CreateShell();
        shell.BeginAskQuestions([
            Question("第一题", "标题一", "A", "B"),
            Question("第二题", "标题二", "C", "D"),
        ]);
        var task = shell.AskQuestions.Wait();

        Press(shell, ConsoleKey.LeftArrow);
        Assert.Equal(0, shell.AskQuestions.QuestionIndex);

        Press(shell, ConsoleKey.RightArrow);
        Press(shell, ConsoleKey.RightArrow);
        Assert.Equal(1, shell.AskQuestions.QuestionIndex);

        Press(shell, ConsoleKey.Escape);
        Assert.True((await task).Cancelled);
    }

    /// <summary>问答提示行 — 含数字键直选说明；多题时附 ←/→ 切换题目。</summary>
    [Fact]
    public void Render_Hint_IncludesDigitAndArrowNavigation()
    {
        var coordinator = PendingCoordinator(
            Question("第一题", "标题一", "A", "B"),
            Question("第二题", "标题二", "C", "D"));
        var item = new AskQuestionDialogItem(coordinator);

        using var screen = new Screen(cols: 60, rows: 12);
        item.Render(screen, new Rect(0, 0, 60, 12), Theme.Dark);
        var hint = RowText.Of(screen, 10, 0, 60);

        Assert.Contains("数字键", hint);
        Assert.Contains("←/→ 切换题目", hint);
    }

    // ---- 审批弹窗数字提示 ----

    /// <summary>审批弹窗底部 — 合并数字键快速选择 / ↑↓ 选择 / Enter 确认提示；原 Esc 取消保留。</summary>
    [Fact]
    public void Permission_Footer_HasDigitAndDirectionHint()
    {
        var coordinator = new PermissionCoordinator();
        coordinator.Begin(new PermissionRequest("Bash", "run tests"));

        using var screen = new Screen(cols: 72, rows: 13);
        new PermissionRequestItem(coordinator).Render(screen, new Rect(0, 0, 72, 13), Theme.Dark);
        var footer = RowText.Of(screen, 12, 0, 72);

        Assert.StartsWith(" Esc 取消", footer);
        Assert.Contains("数字键 快速选择", footer);
        Assert.Contains("↑↓ 选择", footer);
        Assert.Contains("Enter 确认", footer);
    }
}
