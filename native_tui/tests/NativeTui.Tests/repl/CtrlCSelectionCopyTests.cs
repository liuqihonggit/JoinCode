// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace NativeTui.Tests.Repl;

/// <summary>
/// Ctrl+C 有选区时复制选中文本测试（TASK412 — 对齐 Kimi Code 2.6 全屏 Ctrl-C 复制选区）：
/// 选区存在且复制委托可用时 Ctrl+C 复制并清除选区（不打断回合、不触发退出确认），
/// 无选区时 Ctrl+C 保持既有打断语义。
/// </summary>
public sealed class CtrlCSelectionCopyTests
{
    private sealed class Harness
    {
        public readonly FakeReplEngine Engine = new();
        public readonly StringWriter Output = new();
        public readonly List<string> Copies = [];
        public readonly SelectionState Selection = new(static () => 0);
        public ReplShell Shell { get; }

        public Harness(IReadOnlyList<IScrollItem> seeds)
        {
            Shell = new ReplShell(Engine, new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"), Output,
                new ReplShellOptions
                {
                    Inline = true,
                    SizeSource = new FakeTerminalSizeSource(80, 24),
                    SeedMessages = seeds,
                    Selection = Selection,
                    CopySelection = Copies.Add,
                });
            Shell.SeedContent();
        }
    }

    private static KeyPress MouseKey(MouseKind kind, MouseButton button, int col, int row) =>
        new(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(kind, button, col, row, Shift: false, Meta: false, Ctrl: false));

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

        throw new InvalidOperationException($"渲染帧上未找到词 '{word}'");
    }

    /// <summary>拖选 hello → 按住 Ctrl+C：再复制一次选中文本并清选区；随后无选区再按 Ctrl+C 才走打断。</summary>
    [Fact]
    public void CtrlC_WithSelection_CopiesSelectedTextClearsSelection_ThenNextCtrlCInterrupts()
    {
        var harness = new Harness([new AssistantMessageItem("hello world 鼠标选区测试")]);
        harness.Shell.RenderAndFlush();
        var front = harness.Shell.FrontBuffer;
        Assert.NotNull(front);
        var (row, col) = LocateWord(front, "hello");

        // 选中并释放（copy-on-select 已复制一次）
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, col + 4, row));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col + 4, row));
        Assert.Equal(["hello"], harness.Copies);
        Assert.True(harness.Selection.HasSelection);

        // 选中后、回合运行中按 Ctrl+C → 复制选中文本并清选区，不打断
        harness.Engine.Events.Enqueue(new BridgeEvent.TurnStarted());
        harness.Shell.DrainEngine();
        harness.Shell.HandleRawKeyPress(new KeyPress(KeyKind.Char, "c", Ctrl: true));

        Assert.Equal(["hello", "hello"], harness.Copies);
        Assert.False(harness.Selection.HasSelection);
        Assert.Equal(0, harness.Engine.Interrupts);

        // 选区已清 — 再按 Ctrl+C 回落既有打断语义
        harness.Shell.HandleRawKeyPress(new KeyPress(KeyKind.Char, "c", Ctrl: true));
        Assert.Equal(1, harness.Engine.Interrupts);
    }

    /// <summary>无选区时 Ctrl+C 行为不变（忙时打断，不写剪贴板）。</summary>
    [Fact]
    public void CtrlC_WithoutSelection_StillInterruptsBusyTurn()
    {
        var harness = new Harness([new AssistantMessageItem("hello world 鼠标选区测试")]);
        harness.Shell.RenderAndFlush();
        harness.Engine.Events.Enqueue(new BridgeEvent.TurnStarted());
        harness.Shell.DrainEngine();

        harness.Shell.HandleRawKeyPress(new KeyPress(KeyKind.Char, "c", Ctrl: true));

        Assert.Empty(harness.Copies);
        Assert.Equal(1, harness.Engine.Interrupts);
    }
}
