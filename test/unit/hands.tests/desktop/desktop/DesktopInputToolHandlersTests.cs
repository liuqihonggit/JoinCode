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

    [Theory]
    [InlineData(10, 20, 99, 88, 10, 20)]
    [InlineData(null, 20, 99, 88, 99, 20)]
    [InlineData(10, null, 99, 88, 10, 88)]
    [InlineData(null, null, 99, 88, 99, 88)]
    public void ResolvePoint_MissingCoordinate_FallsBackToCurrentCursor(int? x, int? y, int cursorX, int cursorY, int expectedX, int expectedY) {
        var point = DesktopInputToolHandlers.ResolvePoint(x, y, cursorX, cursorY);

        point.Should().Be((expectedX, expectedY));
    }

    [Theory]
    [InlineData(KeyModifier.None, "none", "")]
    [InlineData(KeyModifier.Shift, "shift", "+shift")]
    [InlineData(KeyModifier.Control | KeyModifier.Alt, "control|alt", "+control|alt")]
    public void FormatModifierSuffix_OnlyNonNoneAddsSuffix(KeyModifier modifiers, string raw, string expected) {
        DesktopInputToolHandlers.FormatModifierSuffix(modifiers, raw).Should().Be(expected);
    }

    [Fact]
    public async Task MouseClickAsync_WithModifiers_PassesModifierAndReportsSuffix() {
        var input = new Mock<IDesktopInputService>();
        input.Setup(i => i.ClickAsync(10, 20, MouseAction.Click, KeyModifier.Shift, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DesktopOperation(DesktopOperationKind.Click, 10, 20, null, MouseAction.Click, KeyModifier.Shift, DateTimeOffset.UtcNow, true, null));
        var handler = new DesktopInputToolHandlers(input.Object);

        var result = await handler.MouseClickAsync(10, 20, "click", "shift");

        result.IsError.Should().BeFalse();
        result.Content[0].Text.Should().Contain("(10,20)+shift");
        input.Verify(i => i.ClickAsync(10, 20, MouseAction.Click, KeyModifier.Shift, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task MouseDragAsync_WithModifiers_PassesModifierToService() {
        var input = new Mock<IDesktopInputService>();
        input.Setup(i => i.DragAsync(1, 2, 3, 4, null, KeyModifier.Control, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DesktopOperation(DesktopOperationKind.Drag, 3, 4, null, null, KeyModifier.Control, DateTimeOffset.UtcNow, true, null));
        var handler = new DesktopInputToolHandlers(input.Object);

        var result = await handler.MouseDragAsync(1, 2, 3, 4, null, "control");

        result.IsError.Should().BeFalse();
        result.Content[0].Text.Should().Contain("(1,2)→(3,4)+control");
        input.Verify(i => i.DragAsync(1, 2, 3, 4, null, KeyModifier.Control, It.IsAny<CancellationToken>()), Times.Once);
    }
}