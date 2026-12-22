namespace JoinCode.Hands.Desktop.Tests;

/// <summary>
/// Win32DesktopInputService 纯方法单元测试 — 验证标志映射/结构构造逻辑
/// </summary>
public sealed class Win32DesktopInputServiceTests {
    [Fact]
    public void MouseActionToFlags_Click_ReturnsLeftDownUp() {
        var (down, up) = Win32DesktopInputService.MouseActionToFlags(MouseAction.Click);

        down.Should().Be(NativeConstants.MOUSEEVENTF_LEFTDOWN);
        up.Should().Be(NativeConstants.MOUSEEVENTF_LEFTUP);
    }

    [Fact]
    public void MouseActionToFlags_RightClick_ReturnsRightDownUp() {
        var (down, up) = Win32DesktopInputService.MouseActionToFlags(MouseAction.RightClick);

        down.Should().Be(NativeConstants.MOUSEEVENTF_RIGHTDOWN);
        up.Should().Be(NativeConstants.MOUSEEVENTF_RIGHTUP);
    }

    [Fact]
    public void MouseActionToFlags_DoubleClick_ReturnsLeftDownUp() {
        var (down, up) = Win32DesktopInputService.MouseActionToFlags(MouseAction.DoubleClick);

        down.Should().Be(NativeConstants.MOUSEEVENTF_LEFTDOWN);
        up.Should().Be(NativeConstants.MOUSEEVENTF_LEFTUP);
    }

    [Fact]
    public void MouseActionToFlags_MiddleClick_ReturnsMiddleDownUp() {
        var (down, up) = Win32DesktopInputService.MouseActionToFlags(MouseAction.MiddleClick);

        down.Should().Be(NativeConstants.MOUSEEVENTF_MIDDLEDOWN);
        up.Should().Be(NativeConstants.MOUSEEVENTF_MIDDLEUP);
    }

    [Fact]
    public void MouseActionToFlags_LeftDown_ReturnsDownOnly() {
        var (down, up) = Win32DesktopInputService.MouseActionToFlags(MouseAction.LeftDown);

        down.Should().Be(NativeConstants.MOUSEEVENTF_LEFTDOWN);
        up.Should().Be(0u);
    }

    [Fact]
    public void MouseActionToFlags_LeftUp_ReturnsUpOnly() {
        var (down, up) = Win32DesktopInputService.MouseActionToFlags(MouseAction.LeftUp);

        down.Should().Be(0u);
        up.Should().Be(NativeConstants.MOUSEEVENTF_LEFTUP);
    }

    [Fact]
    public void MouseActionToFlags_Move_ReturnsZeroFlags() {
        var (down, up) = Win32DesktopInputService.MouseActionToFlags(MouseAction.Move);

        down.Should().Be(0u);
        up.Should().Be(0u);
    }

    [Fact]
    public void KeyModifierToVirtualKeys_None_ReturnsEmpty() {
        var keys = Win32DesktopInputService.KeyModifierToVirtualKeys(KeyModifier.None);

        keys.Should().BeEmpty();
    }

    [Fact]
    public void KeyModifierToVirtualKeys_SingleModifiers_ReturnCorrectVk() {
        Win32DesktopInputService.KeyModifierToVirtualKeys(KeyModifier.Shift).Should().Equal((ushort)0x10);
        Win32DesktopInputService.KeyModifierToVirtualKeys(KeyModifier.Control).Should().Equal((ushort)0x11);
        Win32DesktopInputService.KeyModifierToVirtualKeys(KeyModifier.Alt).Should().Equal((ushort)0x12);
        Win32DesktopInputService.KeyModifierToVirtualKeys(KeyModifier.Win).Should().Equal((ushort)0x5B);
    }

    [Fact]
    public void KeyModifierToVirtualKeys_CombinedModifiers_ReturnInShiftCtrlAltWinOrder() {
        var keys = Win32DesktopInputService.KeyModifierToVirtualKeys(KeyModifier.Control | KeyModifier.Shift | KeyModifier.Alt | KeyModifier.Win);

        keys.Should().Equal((ushort)0x10, (ushort)0x11, (ushort)0x12, (ushort)0x5B);
    }

    [Fact]
    public void BuildMouseInput_SetsTypeAndFlags() {
        var input = Win32DesktopInputService.BuildMouseInput(NativeConstants.MOUSEEVENTF_LEFTDOWN);

        input.type.Should().Be(NativeConstants.INPUT_MOUSE);
        input.u.mi.dwFlags.Should().Be(NativeConstants.MOUSEEVENTF_LEFTDOWN);
    }

    [Fact]
    public void BuildKeyInput_Down_SetsVkAndNoKeyUpFlag() {
        var input = Win32DesktopInputService.BuildKeyInput(0x0D, down: true);

        input.type.Should().Be(NativeConstants.INPUT_KEYBOARD);
        input.u.ki.wVk.Should().Be((ushort)0x0D);
        input.u.ki.dwFlags.Should().Be(0u);
    }

    [Fact]
    public void BuildKeyInput_Up_SetsVkAndKeyUpFlag() {
        var input = Win32DesktopInputService.BuildKeyInput(0x0D, down: false);

        input.u.ki.wVk.Should().Be((ushort)0x0D);
        input.u.ki.dwFlags.Should().Be(NativeConstants.KEYEVENTF_KEYUP);
    }

    [Fact]
    public void BuildUnicodeInput_SetsScanAndUnicodeFlag() {
        var input = Win32DesktopInputService.BuildUnicodeInput((ushort)'A', down: true);

        input.type.Should().Be(NativeConstants.INPUT_KEYBOARD);
        input.u.ki.wVk.Should().Be((ushort)0);
        input.u.ki.wScan.Should().Be((ushort)'A');
        input.u.ki.dwFlags.Should().Be(NativeConstants.KEYEVENTF_UNICODE);
    }

    [Fact]
    public void BuildUnicodeInput_Up_SetsScanAndUnicodeKeyUpFlag() {
        var input = Win32DesktopInputService.BuildUnicodeInput((ushort)'中', down: false);

        input.u.ki.wScan.Should().Be((ushort)'中');
        input.u.ki.dwFlags.Should().Be(NativeConstants.KEYEVENTF_UNICODE | NativeConstants.KEYEVENTF_KEYUP);
    }

    [Theory]
    [InlineData(ScrollDirection.Up, 1, 0x0800u, 120)]
    [InlineData(ScrollDirection.Down, 2, 0x0800u, -240)]
    [InlineData(ScrollDirection.Left, 1, 0x1000u, -120)]
    [InlineData(ScrollDirection.Right, 3, 0x1000u, 360)]
    public void ScrollToWheelInput_MapsDirectionAndAmount(ScrollDirection dir, int amount, uint expectedFlags, int expectedData) {
        var (flags, mouseData) = Win32DesktopInputService.ScrollToWheelInput(dir, amount);

        flags.Should().Be(expectedFlags);
        mouseData.Should().Be(expectedData);
    }

    [Theory]
    [InlineData(MouseAction.Click, 0)]
    [InlineData(MouseAction.DoubleClick, 1)]
    [InlineData(MouseAction.TripleClick, 2)]
    [InlineData(MouseAction.MiddleClick, 0)]
    [InlineData(MouseAction.RightClick, 0)]
    public void ExtraClickCount_OnlyMultiClickNeedsExtraRounds(MouseAction action, int expected) {
        Win32DesktopInputService.ExtraClickCount(action).Should().Be(expected);
    }

    [Fact]
    public void MouseActionToFlags_TripleClick_UsesLeftDownUp() {
        var (down, up) = Win32DesktopInputService.MouseActionToFlags(MouseAction.TripleClick);

        down.Should().Be(NativeConstants.MOUSEEVENTF_LEFTDOWN);
        up.Should().Be(NativeConstants.MOUSEEVENTF_LEFTUP);
    }

    [Fact]
    public void BuildWheelInput_PlacesSignedDeltaIntoMouseData() {
        var input = Win32DesktopInputService.BuildWheelInput(NativeConstants.MOUSEEVENTF_WHEEL, -120);

        input.type.Should().Be(NativeConstants.INPUT_MOUSE);
        input.u.mi.dwFlags.Should().Be(NativeConstants.MOUSEEVENTF_WHEEL);
        input.u.mi.mouseData.Should().Be(unchecked((uint)-120));
    }

    [Theory]
    [InlineData(100, 200, 100, 200, true)]
    [InlineData(100, 200, 101, 200, false)]
    [InlineData(100, 200, 100, 201, false)]
    [InlineData(0, 0, 1, 6, false)]
    public void IsCoordinateMatch_ComparesExactly(int tx, int ty, int ax, int ay, bool expected) {
        Win32DesktopInputService.IsCoordinateMatch(tx, ty, ax, ay).Should().Be(expected);
    }

    [Fact]
    public void FormatCoordinateMismatch_IncludesTargetAndActual() {
        var msg = Win32DesktopInputService.FormatCoordinateMismatch(100, 200, 85, 96);

        msg.Should().Contain("target=(100,200)").And.Contain("actual=(85,96)");
    }

    [Theory]
    [InlineData(0x27, true)]
    [InlineData(0x24, true)]
    [InlineData(0x23, true)]
    [InlineData(0x2E, true)]
    [InlineData(0x0D, false)]
    [InlineData(0x43, false)]
    [InlineData(0x10, false)]
    public void IsExtendedVirtualKey_ClassifiesNavigationKeys(ushort vk, bool expected) {
        Win32DesktopInputService.IsExtendedVirtualKey(vk).Should().Be(expected);
    }

    [Fact]
    public void BuildKeyInput_ExtendedKey_SetsExtendedFlagOnDownAndUp() {
        Win32DesktopInputService.BuildKeyInput(0x27, down: true).u.ki.dwFlags
            .Should().Be(NativeConstants.KEYEVENTF_EXTENDEDKEY);
        Win32DesktopInputService.BuildKeyInput(0x27, down: false).u.ki.dwFlags
            .Should().Be(NativeConstants.KEYEVENTF_EXTENDEDKEY | NativeConstants.KEYEVENTF_KEYUP);
    }
}