namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK423 — 阻塞式对话框/选择器长文本折行收口：
/// - <see cref="MessageRenderer.WrapLongTextEnabled"/>（TuiParam <c>Dialog.WrapLongText</c>，默认 1）：
///   权限描述 / 问答题干与选项标签 / 模型描述 / 会话标题与元数据 / 全局搜索结果行文本按可用显示列宽折行，
///   宽字符按 2 列计量；<see cref="IScrollItem.MeasureHeight"/> 与 Render 用同一宽度扣除与同一折行 helper，
///   行数严格等于实际渲染占用行数，不压叠相邻项、不越右界；
/// - 开关 = 0：逐项回退旧单行高度与旧右缘裁剪（既有测试零破坏锚点）。
/// 覆盖五类对话框（PermissionRequest / AskQuestion / ModelPicker / SessionPicker / GlobalSearch），
/// 40 / 60 列窄屏 + 宽字符用例；开关回退旧骨架高度。
/// </summary>
public sealed class DialogWrapLongText423Tests
{
    // ---- 折行开关作用域 ----

    /// <summary>折行开关环境变量覆盖作用域（退出还原原值，避免串扰）。</summary>
    private static IDisposable WrapSwitch(int value)
    {
        var name = TuiParams.EnvNameOf("Dialog.WrapLongText");
        var previous = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value.ToString());
        return new EnvScope(name, previous);
    }

    /// <summary>环境变量还原作用域。</summary>
    private sealed class EnvScope(string name, string? previous) : IDisposable
    {
        /// <summary>退出作用域还原环境变量。</summary>
        public void Dispose() => Environment.SetEnvironmentVariable(name, previous);
    }

    // ---- 行文本/高度辅助 ----

    /// <summary>拼接已渲染区域内全部行文本（去行首尾空白与折行续行缩进空格 — 便于跨行断言片段连续可见）。</summary>
    private static string RenderedText(Screen screen, int rows)
    {
        var builder = new StringBuilder();
        for (var r = 0; r < rows; r++)
        {
            builder.Append(RowText.Of(screen, r, 0, screen.Cols).Replace(" ", string.Empty, StringComparison.Ordinal));
        }

        return builder.ToString();
    }

    /// <summary>实际占用行数 = 末个非空行号 + 1（内部空行计入占用区间）。</summary>
    private static int OccupiedRows(Screen screen, int rows)
    {
        var last = -1;
        for (var r = 0; r < rows; r++)
        {
            if (RowText.Of(screen, r, 0, screen.Cols).TrimEnd().Length > 0)
            {
                last = r;
            }
        }

        return last + 1;
    }

    /// <summary>末列不得被宽字符腰斩（全宽边框 ─ 行除外 — 边框故意铺满全宽；正文可合法用满末列）。</summary>
    private static void AssertLastColumnBlank(Screen screen, int rows)
    {
        var border = new string('─', screen.Cols);
        for (var r = 0; r < rows; r++)
        {
            if (RowText.Of(screen, r, 0, screen.Cols) == border)
            {
                continue;
            }

            Assert.NotEqual(CellWidth.SpacerTail, screen[r, screen.Cols - 1].Width);
        }
    }

    // ---- PermissionRequestItem ----

    /// <summary>权限长描述句（CJK + 结尾关键片段）。</summary>
    private const string PermissionDescription =
        "需要读取并汇总目录下多个日志文件，逐一比对时间戳后生成跨时段执行摘要，结尾关键片段必须完整可见。";

    /// <summary>构造挂起的权限请求（WebFetch 工具名 → Fallback 形态，不引入 Bash/File 额外行）。</summary>
    private static PermissionRequestItem PermissionDialog(string description)
    {
        var coordinator = new PermissionCoordinator();
        coordinator.Begin(new PermissionRequest("WebFetch", description, ""));
        return new PermissionRequestItem(coordinator);
    }

    /// <summary>40/60 列：长描述折行后完整关键片段可见、MeasureHeight 等于实际占用行数、不越界。</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    public void Permission_WrappedDescription_FragmentVisible_HeightMatches_NoOverflow(int cols)
    {
        using var wrapOn = WrapSwitch(1);
        var dialog = PermissionDialog(PermissionDescription);
        var height = dialog.MeasureHeight(cols);

        using var screen = new Screen(cols, height + 2);
        dialog.Render(screen, new Rect(0, 0, cols, height + 2), Theme.Dark);

        Assert.Equal(height, OccupiedRows(screen, height + 2));
        Assert.Contains("结尾关键片段必须完整可见", RenderedText(screen, height + 2));
        AssertLastColumnBlank(screen, height + 2);
    }

    /// <summary>宽字符（CJK）折行段按 2 列计量，段宽不超可用列宽。</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    public void Permission_WrappedSegments_RespectCjkWidth(int cols)
    {
        var avail = Math.Max(1, cols - ToolPermissionForms.CommandIndent);
        foreach (var segment in PermissionTextWrap.Wrap(PermissionDescription, avail))
        {
            Assert.True(RuneWidth.OfText(segment) <= avail, $"段 '{segment}' 超出可用 {avail} 列");
        }
    }

    /// <summary>开关 = 0：回退旧单行高度（12 骨架 + 1 描述行），长描述右缘裁剪、结尾片段不可达。</summary>
    [Fact]
    public void Permission_SwitchOff_OldSingleLineHeight_AndClip()
    {
        using var wrapOff = WrapSwitch(0);
        var dialog = PermissionDialog(PermissionDescription);

        Assert.Equal(13, dialog.MeasureHeight(40));
        Assert.Equal(13, dialog.MeasureHeight(60));

        using var screen = new Screen(40, 13);
        dialog.Render(screen, new Rect(0, 0, 40, 13), Theme.Dark);
        Assert.DoesNotContain("结尾关键片段必须完整可见", RenderedText(screen, 13));
    }

    // ---- AskQuestionDialogItem ----

    /// <summary>问答长题干/标题/选项标签。</summary>
    private const string AskQuestion = "请选择接下来最稳妥的执行方案，题干末尾的判断条件必须在窄屏上完整显示出来。";
    private const string AskHeader = "标题：本次任务涉及多个可选分支，需要你确认偏好后再继续推进。";
    private const string AskOption = "优先选择保守方案，先在隔离分支上完成验证再合并回主线，选项标签末尾标记必须可见。";

    /// <summary>构造挂起的问答题（单选、单题）。</summary>
    private static AskQuestionDialogItem AskDialog()
    {
        var coordinator = new AskQuestionCoordinator();
        coordinator.Begin([new TuiAskQuestion(
            AskQuestion,
            AskHeader,
            [new TuiAskOption(AskOption, string.Empty)],
            MultiSelect: false)]);
        return new AskQuestionDialogItem(coordinator);
    }

    /// <summary>40/60 列：题干/标题/选项标签折行后关键片段可见、高度等于占用行数、不越界。</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    public void AskQuestion_WrappedLines_FragmentVisible_HeightMatches_NoOverflow(int cols)
    {
        using var wrapOn = WrapSwitch(1);
        var dialog = AskDialog();
        var height = dialog.MeasureHeight(cols);

        using var screen = new Screen(cols, height + 2);
        dialog.Render(screen, new Rect(0, 0, cols, height + 2), Theme.Dark);

        Assert.Equal(height, OccupiedRows(screen, height + 2));
        var rendered = RenderedText(screen, height + 2);
        Assert.Contains("判断条件必须在窄屏上完整显示出来", rendered);
        Assert.Contains("选项标签末尾标记必须可见", rendered);
        AssertLastColumnBlank(screen, height + 2);
    }

    /// <summary>开关 = 0：回退旧骨架高度（8 + 1 选项），长标签右缘裁剪。</summary>
    [Fact]
    public void AskQuestion_SwitchOff_OldSingleLineHeight_AndClip()
    {
        using var wrapOff = WrapSwitch(0);
        var dialog = AskDialog();

        Assert.Equal(9, dialog.MeasureHeight(40));
        Assert.Equal(9, dialog.MeasureHeight(60));

        using var screen = new Screen(40, 9);
        dialog.Render(screen, new Rect(0, 0, 40, 9), Theme.Dark);
        Assert.DoesNotContain("选项标签末尾标记必须可见", RenderedText(screen, 9));
    }

    // ---- ModelPickerDialog ----

    /// <summary>模型长描述。</summary>
    private const string ModelDescription = "面向复杂推理与长上下文规划，支持多步任务分解，描述末尾的能力说明必须完整显示。";

    /// <summary>构造挂起的模型选择器（单模型、长副标题）。</summary>
    private static ModelPickerDialog ModelDialog()
    {
        var coordinator = new ModelPickerCoordinator();
        coordinator.Begin([new ModelPickerItem("model-long", "长上下文模型", ModelDescription, IsCurrent: false)]);
        return new ModelPickerDialog(coordinator, "选择模型", "切换模型（本次会话及后续会话生效），副标题末尾的说明在窄屏也要可读。");
    }

    /// <summary>40/60 列：模型描述折行后关键片段可见、高度等于占用行数、不越界。</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    public void ModelPicker_WrappedDescription_FragmentVisible_HeightMatches_NoOverflow(int cols)
    {
        using var wrapOn = WrapSwitch(1);
        var dialog = ModelDialog();
        var height = dialog.MeasureHeight(cols);

        using var screen = new Screen(cols, height + 2);
        dialog.Render(screen, new Rect(0, 0, cols, height + 2), Theme.Dark);

        Assert.Equal(height, OccupiedRows(screen, height + 2));
        Assert.Contains("描述末尾的能力说明必须完整显示", RenderedText(screen, height + 2));
        AssertLastColumnBlank(screen, height + 2);
    }

    /// <summary>开关 = 0：回退旧骨架高度（6 固定 + 名称 1 + 描述 1 + 快捷键 1 = 9），长描述右缘裁剪。</summary>
    [Fact]
    public void ModelPicker_SwitchOff_OldSingleLineHeight_AndClip()
    {
        using var wrapOff = WrapSwitch(0);
        var dialog = ModelDialog();

        Assert.Equal(9, dialog.MeasureHeight(40));
        Assert.Equal(9, dialog.MeasureHeight(60));

        using var screen = new Screen(40, 9);
        dialog.Render(screen, new Rect(0, 0, 40, 9), Theme.Dark);
        Assert.DoesNotContain("描述末尾的能力说明必须完整显示", RenderedText(screen, 9));
    }

    // ---- SessionPickerDialog ----

    /// <summary>会话长标题/元数据。</summary>
    private const string SessionTitle = "fix(login): 重构登录态刷新与重定向链路，标题末尾的分支信息必须在窄屏可见。";
    private const string SessionMetadata = "3 分钟前 · release/2.4.1 · 128 条消息 · 包含跨多个模块的改动，元数据末尾必须可读。";

    /// <summary>构造挂起的会话选择器（单会话）。</summary>
    private static SessionPickerDialog SessionDialog() =>
        new([new SessionPickerItem("abc1234567890", SessionTitle, SessionMetadata)], "选择会话（当前仓库）");

    /// <summary>40/60 列：会话标题/元数据折行后关键片段可见、高度等于占用行数、不越界。</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    public void SessionPicker_WrappedRows_FragmentVisible_HeightMatches_NoOverflow(int cols)
    {
        using var wrapOn = WrapSwitch(1);
        var dialog = SessionDialog();
        var height = dialog.MeasureHeight(cols);

        using var screen = new Screen(cols, height + 2);
        dialog.Render(screen, new Rect(0, 0, cols, height + 2), Theme.Dark);

        Assert.Equal(height, OccupiedRows(screen, height + 2));
        var rendered = RenderedText(screen, height + 2);
        Assert.Contains("标题末尾的分支信息必须在窄屏可见", rendered);
        Assert.Contains("元数据末尾必须可读", rendered);
        AssertLastColumnBlank(screen, height + 2);
    }

    /// <summary>开关 = 0：回退旧 2 行骨架（固定 7 + 2），长标题/元数据右缘裁剪。</summary>
    [Fact]
    public void SessionPicker_SwitchOff_OldTwoRowHeight_AndClip()
    {
        using var wrapOff = WrapSwitch(0);
        var dialog = SessionDialog();

        Assert.Equal(9, dialog.MeasureHeight(40));
        Assert.Equal(9, dialog.MeasureHeight(60));

        using var screen = new Screen(40, 9);
        dialog.Render(screen, new Rect(0, 0, 40, 9), Theme.Dark);
        Assert.DoesNotContain("元数据末尾必须可读", RenderedText(screen, 9));
    }

    // ---- GlobalSearchDialog ----

    /// <summary>全局搜索长行文本。</summary>
    private const string SearchText = "const summary = aggregate(logEntries, predicate); 行文本末尾的断言片段必须在窄屏折行后完整可见。";

    /// <summary>假搜索源（对齐 GlobalSearchDialogTests.FakeSearchSource — 不跑真 rg）。</summary>
    private sealed class FakeSearchSource : ISearchSource
    {
        private readonly IReadOnlyList<SearchMatch> _matches;

        /// <summary>构造假源。</summary>
        public FakeSearchSource(IReadOnlyList<SearchMatch> matches) => _matches = matches;

        /// <summary>后端恒可用。</summary>
        public bool IsAvailable => true;

        /// <summary>流式产出预设命中。</summary>
        public async IAsyncEnumerable<SearchMatch> ExecuteAsync(
            string rootPath, string query,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            foreach (var match in _matches)
            {
                yield return match;
            }
        }
    }

    /// <summary>构造挂起的全局搜索对话框并注入一条长命中。</summary>
    private static GlobalSearchDialog SearchDialog() =>
        new(Path.GetTempPath(), new FakeSearchSource([new SearchMatch("src/file.ts", 1, SearchText)]));

    /// <summary>40/60 列：结果行文本折行后关键片段可见、高度等于占用行数、不越界。</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    public async Task GlobalSearch_WrappedResult_FragmentVisible_HeightMatches_NoOverflow(int cols)
    {
        using var wrapOn = WrapSwitch(1);
        var dialog = SearchDialog();
        await dialog.BeginSearchAsync("summary");

        var height = dialog.MeasureHeight(cols);
        using var screen = new Screen(cols, height + 2);
        dialog.Render(screen, new Rect(0, 0, cols, height + 2), Theme.Dark);

        Assert.Equal(height, OccupiedRows(screen, height + 2));
        Assert.Contains("行文本末尾的断言片段必须在窄屏折行后完整可见", RenderedText(screen, height + 2));
        AssertLastColumnBlank(screen, height + 2);
    }

    /// <summary>开关 = 0：回退旧单行高度（7 固定 + 1 结果行），长行右缘裁剪。</summary>
    [Fact]
    public async Task GlobalSearch_SwitchOff_OldSingleRowHeight_AndClip()
    {
        using var wrapOff = WrapSwitch(0);
        var dialog = SearchDialog();
        await dialog.BeginSearchAsync("summary");

        Assert.Equal(8, dialog.MeasureHeight(40));
        Assert.Equal(8, dialog.MeasureHeight(60));

        using var screen = new Screen(40, 8);
        dialog.Render(screen, new Rect(0, 0, 40, 8), Theme.Dark);
        Assert.DoesNotContain("行文本末尾的断言片段必须在窄屏折行后完整可见", RenderedText(screen, 8));
    }
}
