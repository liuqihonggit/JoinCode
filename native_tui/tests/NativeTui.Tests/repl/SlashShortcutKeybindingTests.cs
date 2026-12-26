namespace NativeTui.Tests.Repl;

/// <summary>
/// 键位快捷方式分派测试（chat:modelPicker / chat:fastMode — 默认表 meta+p / meta+o）：
/// 表命中后经 DispatchCtrlAction 等价键入对应斜杠命令并回车，走 SubmitCore 全链到达引擎；
/// 用户表未绑定该动作时同一按键不再触发（键位表是唯一真相，代码里不写死键）。
/// </summary>
public sealed class SlashShortcutKeybindingTests
{
    private sealed class FixedSizeSource(int cols, int rows) : ITerminalSizeSource
    {
        public (int Cols, int Rows) Current => (cols, rows);
    }

    private static (ReplShell Shell, FakeReplEngine Engine) CreateShell(KeybindingProfile keybindings)
    {
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("0.0.0", "m", "b", "C:\\"), new StringWriter(),
            new ReplShellOptions { SizeSource = new FixedSizeSource(80, 30), Keybindings = keybindings });
        shell.SeedContent();
        return (shell, engine);
    }

    [Theory]
    [InlineData(KeybindingContext.Chat, KeybindingAction.ChatModelPicker, "alt+p", "p", "/model")]
    [InlineData(KeybindingContext.Chat, KeybindingAction.ChatFastMode, "alt+o", "o", "/fast")]
    [InlineData(KeybindingContext.Chat, KeybindingAction.AppToggleBrief, "alt+b", "b", "/brief")]
    public void BoundMetaKey_SubmitsEquivalentSlashCommand(KeybindingContext context, KeybindingAction action, string keys, string letter, string expected)
    {
        var (shell, engine) = CreateShell(KeybindingProfile.Of([(context, action, KeyChord.Parse(keys))]));

        shell.HandleRawKeyPress(new KeyPress(KeyKind.Char, letter, Meta: true));
        shell.DrainEngine();

        Assert.Equal([expected], engine.Submits);
        Assert.Equal(string.Empty, shell.Input.Text);
    }

    [Fact]
    public void UnboundMetaKey_DoesNotSubmit()
    {
        var (shell, engine) = CreateShell(KeybindingProfile.Of([(KeybindingContext.Chat, KeybindingAction.ChatImagePaste, KeyChord.Parse("alt+v"))]));

        shell.HandleRawKeyPress(new KeyPress(KeyKind.Char, "p", Meta: true));
        shell.HandleRawKeyPress(new KeyPress(KeyKind.Char, "o", Meta: true));
        shell.DrainEngine();

        Assert.Empty(engine.Submits);
    }
}
