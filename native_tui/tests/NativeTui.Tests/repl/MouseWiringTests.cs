namespace NativeTui.Tests.Repl;

/// <summary>
/// ReplShell 鼠标事件接线测试（TASK066 板块 C 连线 C5+C6 — 滚轮滚动 + 选区交互 + 选中即复制）：
/// HandleKeyPress 顶部鼠标拦截吞掉不进按键链（对齐 FocusIn/Out 焦点拦截先例）；
/// 滚轮 WheelUp/WheelDown → 滚动区行滚动（C5 P3 加速度 ramp — 40ms 窗内连发乘数 +0.3 递增
/// cap max(6, base×2)、首事件/超窗回 base 1 — 基准 computeWheelStep :255-265；base =
/// readScrollSpeedBase 默认 1，ScrollKeybindingHandler.tsx:305-310；wheelup/wheeldown 经键位
/// 系统绑 scroll:lineUp/lineDown，defaultBindings.ts:200-201；离散测试事件序列乘数 floor 后
/// 前 4 事件仍 1 行 — 既有断言不破坏）；模态挂起期间鼠标全吞（权限挂起滚轮无效果）；
/// 左键拖拽选中 + Release 后选中即复制（基准 useCopyOnSelect.ts:44-80 — 选区 settled
///（isDragging=false &amp;&amp; hasSelection）才复制，拖拽中/无选区不复制，空白选区跳过 ：74-77）；
/// 双击词选中复制（多击判定 500ms/1cell — App.tsx:92-93，恒定时钟注入确定性）；
/// ESC 清选区（基准 ScrollKeybindingHandler.tsx:595-598）；无选区 Release 不复制；
/// copySelection 委托未注入降级（选区交互仍可用仅不复制）；transcript 激活时滚轮走
/// transcript 内滚动、其余鼠标吞掉。
/// Harness 形态对齐 TerminalStatusWiringTests（FakeReplEngine + FakeTerminalSizeSource +
/// StringWriter 捕获渲染输出 + 复制捕获通道）。
/// </summary>
public sealed class MouseWiringTests
{
    private sealed class Harness
    {
        public readonly FakeReplEngine Engine = new();
        public readonly StringWriter Output = new();
        public readonly List<string> Copies = [];
        public readonly List<string> OpenedUrls = [];
        public readonly List<string> OpenedFiles = [];
        public readonly SelectionState Selection = new(static () => 0);
        public ReplShell Shell = null!;

        public static Harness Create(bool inline = true, IReadOnlyList<IScrollItem>? seeds = null)
        {
            var harness = new Harness();
            harness.Shell = new ReplShell(harness.Engine, new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"), harness.Output, new ReplShellOptions { Inline = inline, SizeSource = new FakeTerminalSizeSource(80, 24), SeedMessages = seeds, Selection = harness.Selection, CopySelection = harness.Copies.Add, OpenUrl = harness.OpenedUrls.Add, OpenFile = harness.OpenedFiles.Add });
            harness.Shell.SeedContent();
            return harness;
        }
    }

    /// <summary>鼠标键注入 helper（KeyKind.Mouse + MouseEvent 载荷 — C1 通道直达）。</summary>
    private static KeyPress MouseKey(MouseKind kind, MouseButton button, int col, int row) =>
        new(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(kind, button, col, row, Shift: false, Meta: false, Ctrl: false));

    /// <summary>高内容种子（viewport 滚动测试 — 内容超出 24 行视口保证 maxScroll &gt; 0）。</summary>
    private static IReadOnlyList<IScrollItem> TallSeeds(int count) =>
        Enumerable.Range(1, count).Select(static i => (IScrollItem)new AssistantMessageItem($"第 {i} 条消息 — 鼠标滚动测试填充内容")).ToList();

    /// <summary>渲染帧上词定位（FrontBuffer 逐 cell 拼行文本动态查找 — 免维护渲染布局前缀/wrap 细节；
    /// 补充平面 scalar 投影空格与 FrontLineAt 投影约定一致）。</summary>
    private static (int Row, int Col) LocateWord(Screen screen, string word)
    {
        for (var row = 0; row < screen.Rows; row++)
        {
            var line = new StringBuilder();
            for (var col = 0; col < screen.Cols; col++)
            {
                var scalar = screen[row, col].Value.Value;
                line.Append(scalar > 0xFFFF ? ' ' : (char)scalar);
            }

            var index = line.ToString().IndexOf(word, StringComparison.Ordinal);
            if (index >= 0)
            {
                return (row, index);
            }
        }

        throw new InvalidOperationException($"渲染帧上未找到词 '{word}'（布局变化需核对 AssistantMessageItem 渲染）");
    }

    /// <summary>滚轮上 — 视口模式滚动区上滚 1 行（sticky 钉底态 ScrollTop 减 1；
    /// 首事件步长 base 1 — C5 P3 ramp 首事件重置回 base，基准 readScrollSpeedBase 默认 1
    /// 行/事件，ScrollKeybindingHandler.tsx:305-310 + computeWheelStep :255-265）。</summary>
    [Fact]
    public void WheelUp_ViewportMode_ScrollsUpOneRow()
    {
        var harness = Harness.Create(inline: false, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var before = harness.Shell.View.Messages.ScrollTop;
        Assert.True(before > 0, "前置：内容超出视口（sticky 钉底 ScrollTop > 0）");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));

        Assert.Equal(before - 1, harness.Shell.View.Messages.ScrollTop);
    }

    /// <summary>滚轮下 — 上滚两行后下滚两行回补（P3 弹跳新语义：上滚×2 净 -2；下滚第一发
    /// 方向翻转 defer 返回 0 行（基准 :208-217 翻转判定窗），第二发提交真翻转回 base 1 行 —
    /// 净 -2 +1 = -1 对称回补；ramp 乘数 floor 后均 1 免疫）。</summary>
    [Fact]
    public void PageUpPageDown_ViewportMode_ScrollMainByPage()
    {
        var harness = Harness.Create(inline: false, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var before = harness.Shell.View.Messages.ScrollTop;
        Assert.True(before > 0, "前置：内容超出视口（sticky 钉底 ScrollTop > 0）");

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageUp));
        harness.Shell.RenderAndFlush();
        var afterUp = harness.Shell.View.Messages.ScrollTop;
        Assert.True(afterUp < before, $"PageUp 应上翻: {before} -> {afterUp}");
        Assert.False(harness.Shell.View.Messages.Sticky);

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageDown));
        harness.Shell.RenderAndFlush();
        var afterDown = harness.Shell.View.Messages.ScrollTop;
        Assert.True(afterDown > afterUp, $"PageDown 应下翻: {afterUp} -> {afterDown}");
    }

    [Fact]
    public void InlineBrowse_ScrollKeysStayInBrowse_CtrlEndReturnsBottom()
    {
        var harness = Harness.Create(inline: true, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        Assert.True(harness.Shell.View.Messages.Sticky);

        // 滚轮上翻进入 inline 浏览态（实时视图 PageUp 保留输入行首旧契约）
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        harness.Shell.RenderAndFlush();
        harness.Shell.RenderAndFlush();
        Assert.False(harness.Shell.View.Messages.Sticky);
        var before = harness.Shell.View.Messages.ScrollTop;

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageUp));
        harness.Shell.RenderAndFlush();
        Assert.False(harness.Shell.View.Messages.Sticky);
        Assert.True(harness.Shell.View.Messages.ScrollTop < before, "inline 浏览态 PageUp 应继续上翻");

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.End, ctrl: true));
        Assert.True(harness.Shell.View.Messages.Sticky);
        harness.Shell.RenderAndFlush();
        Assert.True(harness.Shell.View.Messages.Sticky);
    }

    [Fact]
    public void WheelDown_AfterWheelUp_ScrollsBackDown()
    {
        var harness = Harness.Create(inline: false, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var before = harness.Shell.View.Messages.ScrollTop;

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        // 第一发下滚：翻转 defer（0 行 — 弹跳防误判）
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelDown, MouseButton.Left, 0, 0));
        Assert.Equal(before - 2, harness.Shell.View.Messages.ScrollTop);
        // 第二发下滚：真翻转提交 base 1 行
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelDown, MouseButton.Left, 0, 0));
        Assert.Equal(before - 1, harness.Shell.View.Messages.ScrollTop);
    }

    /// <summary>权限挂起 — 鼠标全吞（模态期间不可交互）：滚轮无滚动效果（模态互斥）。</summary>
    [Fact]
    public void PermissionPending_WheelEventsSwallowed()
    {
        var harness = Harness.Create(inline: false, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var before = harness.Shell.View.Messages.ScrollTop;

        harness.Shell.Permission.Begin(new PermissionRequest("Read", "a.cs 预览"));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelDown, MouseButton.Left, 0, 0));

        Assert.Equal(before, harness.Shell.View.Messages.ScrollTop);
    }

    /// <summary>左键拖拽选中 + Release 选中即复制 — 拖拽中不复制（基准 useCopyOnSelect.ts:49-51
    /// isDragging 等待）、Release 固化后复制（:58-79 settled 才触发）；复制文本 = 选区提取
    ///（5 cell 字符粒度选区 "hello"）。</summary>
    [Fact]
    public void DragSelect_CopiesSelectedTextOnRelease()
    {
        var harness = Harness.Create(seeds: [new AssistantMessageItem("hello world 鼠标选区测试")]);
        harness.Shell.RenderAndFlush();
        var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "hello");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        // 拖拽中 — 未 Release 不复制（基准 isDragging 等待语义）
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, col + 4, row));
        Assert.Empty(harness.Copies);

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col + 4, row));

        Assert.True(harness.Selection.HasSelection);
        Assert.Equal("hello", Assert.Single(harness.Copies));
    }

    /// <summary>双击词选中 + Release 复制 — 多击判定（恒定时钟注入 — 时间差 0 在 500ms 窗口内，
    /// 基准 App.tsx:92-93）+ 词粒度扩展（同类字符 run — 基准 selection.ts:240-254）。</summary>
    [Fact]
    public void DoubleClick_SelectsWordAndCopiesOnRelease()
    {
        var harness = Harness.Create(seeds: [new AssistantMessageItem("alpha beta gamma")]);
        harness.Shell.RenderAndFlush();
        var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "beta");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col + 1, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col + 1, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col + 1, row));

        Assert.Equal("beta", Assert.Single(harness.Copies));
    }

    /// <summary>双击 CJK 字符 — 词粒度走 ReplShell cell 投影（CellAt+CellTailAt），
    /// 不能按 FrontLineAt 的占位空格把一个汉字当成一个词；连续汉字整段复制。</summary>
    [Fact]
    public void DoubleClickCjk_SelectsWideCharacterRun()
    {
        var harness = Harness.Create(seeds: [new AssistantMessageItem("默认回复。")]);
        harness.Shell.RenderAndFlush();
        var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "默");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col, row));

        Assert.Equal("默认回复", Assert.Single(harness.Copies));
    }

    /// <summary>双击落在宽字符 SpacerTail — host 的 CellTailAt 必须让词扫描回退到 head，
    /// 否则占位 cell 会被当作空格 run（CJK 双击第二列选不中字）。</summary>
    [Fact]
    public void DoubleClickCjkSpacerTail_SelectsWideCharacterRun()
    {
        var harness = Harness.Create(seeds: [new AssistantMessageItem("默认回复。")]);
        harness.Shell.RenderAndFlush();
        var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "默");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col + 1, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col + 1, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col + 1, row));

        Assert.Equal("默认回复", Assert.Single(harness.Copies));
    }

    /// <summary>ESC 清选区 — 拖拽固化选区后 HandleEscape 清空（基准
    /// ScrollKeybindingHandler.tsx:595-598 escape → clearSelection）。</summary>
    [Fact]
    public void Escape_ClearsSelection()
    {
        var harness = Harness.Create(seeds: [new AssistantMessageItem("escape 清选区测试")]);
        harness.Shell.RenderAndFlush();
        var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "escape");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, col + 5, row));
        Assert.True(harness.Selection.HasSelection);

        harness.Shell.HandleEscape();

        Assert.False(harness.Selection.HasSelection);
    }

    /// <summary>TASK106 真机缺陷 — 键入即清选区：Release 后高亮保留（留观），但一旦开始打字必须让位，
    /// 否则高亮压住输入框边框，看起来像"边框断了一截/渲染残留"。</summary>
    [Fact]
    public void Typing_ClearsSelectionHighlight()
    {
        var harness = Harness.Create(seeds: [new AssistantMessageItem("typing 清选区测试")]);
        harness.Shell.RenderAndFlush();
        var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "typing");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, col + 5, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col + 5, row));
        Assert.True(harness.Selection.HasSelection);

        harness.Shell.HandleRawKeyPress(new KeyPress(KeyKind.Char, "x"));

        Assert.False(harness.Selection.HasSelection);
        Assert.Equal("x", harness.Shell.Input.Text);
    }

    /// <summary>无选区 Release 不复制 — 单击（无拖动）focus 为 null → hasSelection=false
    ///（基准 useCopyOnSelect.ts:53-56 !has 重置不触发）。</summary>
    [Fact]
    public void ReleaseWithoutSelection_DoesNotCopy()
    {
        var harness = Harness.Create(seeds: [new AssistantMessageItem("单击无选区测试")]);
        harness.Shell.RenderAndFlush();
        var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "单击");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col, row));

        Assert.False(harness.Selection.HasSelection);
        Assert.Empty(harness.Copies);
    }

    /// <summary>回归：点击 Markdown 回复中的超链接触发 OpenUrl，且 JCC_NO_CLICK_EXPAND=1 时关闭。</summary>
    [Fact]
    public void ClickLink_InvokesOpenUrl_AndRespectsClickExpandSwitch()
    {
        var prev = Environment.GetEnvironmentVariable("JCC_NO_CLICK_EXPAND");
        try {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", null);
            var doc = new MarkdownDocument([
                new MarkdownParagraph([new MarkdownSegment("项目文档", MarkdownStyle.Link, "https://github.com/")]),
            ]);
            var harness = Harness.Create(seeds: [new MarkdownMessageItem(doc)]);
            harness.Shell.RenderAndFlush();
            var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "项目");

            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
            Assert.Equal(["https://github.com/"], harness.OpenedUrls);

            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", "1");
            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
            Assert.Single(harness.OpenedUrls);
        } finally {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", prev);
        }
    }

    /// <summary>回归：点击工具调用行原地展开/收起紧随其后的工具结果块。</summary>
    [Fact]
    public void ClickToolCall_TogglesPairedToolResultExpand()
    {
        var prev = Environment.GetEnvironmentVariable("JCC_NO_CLICK_EXPAND");
        try {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", null);
            var call = new ToolCallItem("Read", "notes.txt");
            var result = new ToolResultItem("summary", null, "line1\nline2\nline3\nline4\nline5", hiddenLines: 2);
            var harness = Harness.Create(seeds: [call, result]);
            harness.Shell.RenderAndFlush();
            var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "Read");

            Assert.False(result.IsExpanded);
            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
            Assert.True(result.IsExpanded);

            harness.Shell.RenderAndFlush();
            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
            Assert.False(result.IsExpanded);
        } finally {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", prev);
        }
    }

    /// <summary>回归：点击带思考摘要的助手消息原地展开/收起思考块。</summary>
    [Fact]
    public void ClickThinkingSummary_TogglesThinkingExpand()
    {
        var prev = Environment.GetEnvironmentVariable("JCC_NO_CLICK_EXPAND");
        try {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", null);
            var msg = new AssistantMessageItem("最终回答", thinkingDurationMs: 1200, thinkingContent: "内部推理步骤", messageId: 7);
            var harness = Harness.Create(seeds: [msg]);
            harness.Shell.RenderAndFlush();
            var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "思考");

            Assert.False(msg.IsThinkingExpanded);
            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
            Assert.True(msg.IsThinkingExpanded);
        } finally {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", prev);
        }
    }

    /// <summary>回归：Hover 工具调用行叠加下划线，移开后清除；拖选高亮保留单元格原有前景色。</summary>
    [Fact]
    public void HoverToolCall_UnderlinesRow_AndSelectionPreservesOriginalForeground()
    {
        var prevHover = Environment.GetEnvironmentVariable("JCC_NO_HOVER");
        var prevClick = Environment.GetEnvironmentVariable("JCC_NO_CLICK_EXPAND");
        try {
            Environment.SetEnvironmentVariable("JCC_NO_HOVER", null);
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", null);
            var call = new ToolCallItem("Read", "notes.txt") { Status = ToolCallStatus.Success };
            var result = new ToolResultItem("summary", null, "line1\nline2", hiddenLines: 0);
            var harness = Harness.Create(seeds: [call, result]);
            harness.Shell.RenderAndFlush();
            var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "Read");

            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Move, MouseButton.Left, col, row));
            Assert.True(call.IsHovered);
            harness.Shell.RenderAndFlush();
            var cell = harness.Shell.FrontBuffer![row, col];
            Assert.True(harness.Shell.FrontBuffer!.Styles.Get(cell.StyleId).Underline);

            // 按住 Shift 拖选覆盖带绿色状态圆点的行：反色同时必须保留原有前景色
            harness.Shell.HandleRawKeyPress(new KeyPress(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(MouseKind.Press, MouseButton.Left, 0, row, Shift: true, Meta: false, Ctrl: false)));
            harness.Shell.HandleRawKeyPress(new KeyPress(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(MouseKind.Drag, MouseButton.Left, 4, row, Shift: true, Meta: false, Ctrl: false)));
            harness.Shell.HandleRawKeyPress(new KeyPress(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(MouseKind.Release, MouseButton.Left, 4, row, Shift: true, Meta: false, Ctrl: false)));
            harness.Shell.RenderAndFlush();
            // TASK422：主列左右留白后状态圆点位于主列左缘（col = MainXOffset），不是屏幕 col 0。
            var front = harness.Shell.FrontBuffer;
            Assert.NotNull(front);
            var bulletCol = harness.Shell.View.MainXOffset(front.Cols);
            var bulletStyle = front.Styles.Get(front[row, bulletCol].StyleId);
            Assert.True(bulletStyle.Inverse);
            Assert.Equal(Theme.Dark.Success, bulletStyle.Foreground);
        } finally {
            Environment.SetEnvironmentVariable("JCC_NO_HOVER", prevHover);
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", prevClick);
        }
    }

    /// <summary>回归：点击 Markdown 行内代码中的工作区文件路径触发 OpenFile。</summary>
    [Fact]
    public void ClickInlineCodeFilePath_InvokesOpenFile()
    {
        var prev = Environment.GetEnvironmentVariable("JCC_NO_CLICK_EXPAND");
        var root = Path.Combine(Path.GetTempPath(), "jcc-clickfile-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "README.md");
        File.WriteAllText(file, "# hi");
        try {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", null);
            var doc = new MarkdownDocument([
                new MarkdownParagraph([new MarkdownSegment("README.md", MarkdownStyle.Code)]),
            ]);
            var harness = Harness.Create(seeds: [new MarkdownMessageItem(doc, workspaceRoot: root)]);
            harness.Shell.RenderAndFlush();
            var (row, col) = LocateWord(harness.Shell.FrontBuffer!, "README");

            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
            Assert.Equal([file], harness.OpenedFiles);
        } finally {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", prev);
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>copySelection 未注入降级 — 选区交互仍可用仅不复制（null = 复制能力降级无操作，
    /// 对齐 clipboard 注入先例）。</summary>
    [Fact]
    public void CopySelectionNotInjected_StillSelectsWithoutCopy()
    {
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), new StringWriter(), new ReplShellOptions { SizeSource = new FakeTerminalSizeSource(80, 24), SeedMessages = [new AssistantMessageItem("null 降级测试")], Selection = new SelectionState(static () => 0) });
        shell.SeedContent();
        shell.RenderAndFlush();
        var (row, col) = LocateWord(shell.FrontBuffer!, "降级");

        shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, col + 1, row));
        shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col + 1, row));

        Assert.True(shell.Selection.HasSelection);
    }

    /// <summary>transcript 激活 — 滚轮走 transcript 内滚动（基准滚轮经键位系统路由 ScrollBox
    /// 行滚动，App.tsx:543-545 注释）+ 拖拽在 transcript 全屏坐标选区并复制
    ///（TASK077 鼠标增强起第二屏支持选区 — transcript 渲染坐标与 _back 一致）。</summary>
    [Fact]
    public void TranscriptActive_WheelScrollsTranscriptAndDragSelects()
    {
        var harness = Harness.Create(seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        harness.Shell.HandleKey(new ConsoleKeyInfo('\x0f', ConsoleKey.O, false, false, false));
        harness.Shell.RenderAndFlush();
        Assert.True(harness.Shell.IsTranscriptMode);
        var offsetBefore = harness.Shell.Transcript.ScrollOffset;
        Assert.True(offsetBefore > 0, "前置：transcript 快照超出视口（进入时滚到底）");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        Assert.Equal(offsetBefore - 1, harness.Shell.Transcript.ScrollOffset);

        // 拖拽 — transcript 第二屏选区交互（跨行选区非空）+ Release 选中即复制
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, 3, 2));
        Assert.True(harness.Selection.IsSelecting);
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, 8, 4));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, 8, 4));
        Assert.False(string.IsNullOrEmpty(Assert.Single(harness.Copies)));
    }

    /// <summary>TASK109 P19 — inline 主屏滚轮不再 no-op：上滚进入浏览态（帧高 = 视口 − 1，
    /// 消息区拿到真实滚动窗口），按键退出恢复全量帧。
    /// 修复前：应用开着 DECSET ?1000h（终端把滚轮交给应用）+ ScrollIfViewport 在 inline 下 no-op
    /// → 滚轮彻底失效。</summary>
    [Fact]
    public void WheelUp_InlineMode_EntersBrowseThenKeyExits()
    {
        var harness = Harness.Create(inline: true, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        Assert.NotNull(harness.Shell.BackBuffer);
        var fullRows = harness.Shell.BackBuffer!.Rows;
        Assert.True(fullRows > 24, $"前置：inline 帧高 = 内容高（实际 {fullRows}）");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        harness.Shell.RenderAndFlush(); // 帧高切换帧：maxScroll 在此结算，pending 位移在 Render 后施加
        harness.Shell.RenderAndFlush(); // 呈现滚动结果

        Assert.NotNull(harness.Shell.BackBuffer);
        Assert.Equal(23, harness.Shell.BackBuffer!.Rows);
        Assert.True(harness.Shell.View.Messages.ScrollTop > 0, "浏览态消息区应已上滚");

        harness.Shell.HandleKey(new ConsoleKeyInfo('a', ConsoleKey.A, false, false, false));
        harness.Shell.RenderAndFlush();

        Assert.NotNull(harness.Shell.BackBuffer);
        Assert.Equal(fullRows, harness.Shell.BackBuffer!.Rows);
    }

    /// <summary>TASK109 P19 — 浏览态下滚回底部自动退出（恢复全量帧；下一次渲染不再走视口帧）。</summary>
    [Fact]
    public void WheelDown_InlineMode_ReturnsToFullFrameAtBottom()
    {
        var harness = Harness.Create(inline: true, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        Assert.NotNull(harness.Shell.BackBuffer);
        var fullRows = harness.Shell.BackBuffer!.Rows;

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        harness.Shell.RenderAndFlush();
        harness.Shell.RenderAndFlush();
        Assert.NotNull(harness.Shell.BackBuffer);
        Assert.Equal(23, harness.Shell.BackBuffer!.Rows);

        for (var i = 0; i < 5; i++)
        {
            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelDown, MouseButton.Left, 0, 0));
            harness.Shell.RenderAndFlush();
        }

        Assert.NotNull(harness.Shell.BackBuffer);
        Assert.Equal(fullRows, harness.Shell.BackBuffer!.Rows);
    }

    /// <summary>对话框打开期间滚轮不再被吞 — 合成 ↑/↓ 走既有模态按键链：模型选择器焦点随滚轮移动，
    /// 主视图滚动区保持不动（模态互斥仍成立）。</summary>
    [Fact]
    public void DialogOpen_WheelMovesModelPickerFocus_AndDoesNotScrollMain()
    {
        var harness = Harness.Create(inline: false, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var top = harness.Shell.View.Messages.ScrollTop;
        harness.Shell.BeginModelPicker([
            new ModelPickerItem("m0", "模型0", "", IsCurrent: true),
            new ModelPickerItem("m1", "模型1", "", IsCurrent: false),
            new ModelPickerItem("m2", "模型2", "", IsCurrent: false),
        ]);
        Assert.Equal(0, harness.Shell.ModelPicker.FocusIndex);

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelDown, MouseButton.Left, 0, 0));
        Assert.Equal(1, harness.Shell.ModelPicker.FocusIndex);

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        Assert.Equal(0, harness.Shell.ModelPicker.FocusIndex);
        Assert.Equal(top, harness.Shell.View.Messages.ScrollTop);
    }

    /// <summary>权限对话框挂起期间滚轮同样走模态链（焦点档位上下移动 — 与方向键一致）。</summary>
    [Fact]
    public void PermissionPending_WheelMovesFocusOption()
    {
        var harness = Harness.Create(inline: false);
        harness.Shell.RenderAndFlush();
        harness.Shell.Permission.Begin(new PermissionRequest("Read", "a.cs 预览"));
        var before = harness.Shell.Permission.FocusIndex;

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelDown, MouseButton.Left, 0, 0));

        Assert.NotEqual(before, harness.Shell.Permission.FocusIndex);
    }
}

