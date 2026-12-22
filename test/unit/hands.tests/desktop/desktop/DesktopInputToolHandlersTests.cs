namespace JoinCode.Hands.Desktop.Tests;

/// <summary>
/// DesktopInputToolHandlers 纯方法单元测试 — 验证参数解析逻辑
/// </summary>
public sealed class DesktopInputToolHandlersTests {
    [Theory]
    [InlineData("click", MouseAction.Click)]
    [InlineData("right_click", MouseAction.RightClick)]
    [InlineData("double_click", MouseAction.DoubleClick)]
    [InlineData("triple_click", MouseAction.TripleClick)]
    [InlineData("TRIPLE_CLICK", MouseAction.TripleClick)]
    [InlineData("middle", MouseAction.MiddleClick)]
    [InlineData("middle_click", MouseAction.MiddleClick)]
    [InlineData("left_down", MouseAction.LeftDown)]
    [InlineData("left_up", MouseAction.LeftUp)]
    public void ParseMouseAction_KnownActions_ReturnCorrectEnum(string input, MouseAction expected) {
        DesktopInputToolHandlers.ParseMouseAction(input).Should().Be(expected);
    }

    [Fact]
    public void ParseMouseAction_CaseInsensitive_ReturnsClick() {
        DesktopInputToolHandlers.ParseMouseAction("CLICK").Should().Be(MouseAction.Click);
        DesktopInputToolHandlers.ParseMouseAction("RIGHT_CLICK").Should().Be(MouseAction.RightClick);
    }

    [Fact]
    public void ParseMouseAction_UnknownAction_DefaultsToClick() {
        DesktopInputToolHandlers.ParseMouseAction("foobar").Should().Be(MouseAction.Click);
    }

    [Fact]
    public void ParseKeyModifier_None_ReturnsNone() {
        DesktopInputToolHandlers.ParseKeyModifier("none").Should().Be(KeyModifier.None);
    }

    [Theory]
    [InlineData("shift", KeyModifier.Shift)]
    [InlineData("control", KeyModifier.Control)]
    [InlineData("ctrl", KeyModifier.Control)]
    [InlineData("alt", KeyModifier.Alt)]
    [InlineData("win", KeyModifier.Win)]
    [InlineData("windows", KeyModifier.Win)]
    public void ParseKeyModifier_SingleModifiers_ReturnCorrectEnum(string input, KeyModifier expected) {
        DesktopInputToolHandlers.ParseKeyModifier(input).Should().Be(expected);
    }

    [Fact]
    public void ParseKeyModifier_CombinedModifiers_ReturnBitwiseOr() {
        DesktopInputToolHandlers.ParseKeyModifier("shift|control").Should().Be(KeyModifier.Shift | KeyModifier.Control);
        DesktopInputToolHandlers.ParseKeyModifier("ctrl|alt|shift").Should().Be(KeyModifier.Control | KeyModifier.Alt | KeyModifier.Shift);
    }

    [Fact]
    public void ParseKeyModifier_CaseInsensitive() {
        DesktopInputToolHandlers.ParseKeyModifier("SHIFT").Should().Be(KeyModifier.Shift);
        DesktopInputToolHandlers.ParseKeyModifier("Ctrl").Should().Be(KeyModifier.Control);
    }

    [Fact]
    public void ParseKeyModifier_UnknownPart_Ignored() {
        DesktopInputToolHandlers.ParseKeyModifier("shift|foobar").Should().Be(KeyModifier.Shift);
    }

    [Fact]
    public void BuildProbePoints_ReturnsFourCornersAndCenter() {
        var pts = DesktopInputToolHandlers.BuildProbePoints(1920, 1080);

        pts.Should().HaveCount(5);
        pts[0].Should().Be((0, 0));
        pts[1].Should().Be((1919, 0));
        pts[2].Should().Be((0, 1079));
        pts[3].Should().Be((1919, 1079));
        pts[4].Should().Be((960, 540));
    }

    [Theory]
    [InlineData(0, 1080)]
    [InlineData(1920, 0)]
    [InlineData(1, 1)]
    [InlineData(-5, 1080)]
    public void BuildProbePoints_InvalidScreen_ReturnsEmpty(int w, int h) {
        DesktopInputToolHandlers.BuildProbePoints(w, h).Should().BeEmpty();
    }

    [Fact]
    public void BuildSelectTextSteps_IncludesHomeMoveAndShiftSelect() {
        var steps = DesktopInputToolHandlers.BuildSelectTextSteps(2, 2);

        steps.Should().Equal(
            (0x24, KeyModifier.Control, 1),
            (0x27, KeyModifier.None, 2),
            (0x27, KeyModifier.Shift, 2));
    }

    [Fact]
    public void BuildSelectTextSteps_StartZero_SkipsMoveStep() {
        var steps = DesktopInputToolHandlers.BuildSelectTextSteps(0, 3);

        steps.Should().Equal(
            (0x24, KeyModifier.Control, 1),
            (0x27, KeyModifier.Shift, 3));
    }

    [Fact]
    public async Task SelectTextAsync_InvalidRange_ReturnsErrorWithoutSendingKeys() {
        var input = new Mock<IDesktopInputService>(MockBehavior.Strict);
        var handler = new DesktopInputToolHandlers(input.Object);

        var result = await handler.SelectTextAsync(start: -1, length: 2);

        result.IsError.Should().BeTrue();
        result.Content[0].Text.Should().Contain("参数非法");
        input.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SelectTextAsync_ValidRange_SendsHomeMoveShiftSelect() {
        var calls = new List<(int Vk, KeyModifier Mod, int Repeat)>();
        var input = new Mock<IDesktopInputService>();
        input.Setup(i => i.KeyPressAsync(It.IsAny<int>(), It.IsAny<KeyModifier>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<int, KeyModifier, int, CancellationToken>((vk, mod, repeat, _) => calls.Add((vk, mod, repeat)))
            .ReturnsAsync((int vk, KeyModifier mod, int repeat, CancellationToken _) =>
                new DesktopOperation(DesktopOperationKind.KeyPress, 0, 0, null, null, mod, DateTimeOffset.UtcNow, true, null));
        var handler = new DesktopInputToolHandlers(input.Object);

        var result = await handler.SelectTextAsync(start: 2, length: 2);

        result.IsError.Should().BeFalse();
        calls.Should().Equal(
            (0x24, KeyModifier.Control, 1),
            (0x27, KeyModifier.None, 2),
            (0x27, KeyModifier.Shift, 2));
    }
}