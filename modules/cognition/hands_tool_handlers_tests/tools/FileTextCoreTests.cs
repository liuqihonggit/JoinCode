namespace Core.Tests;

/// <summary>file 工具纯核关键契约 — 宿主 FileEditLogic 与 jcc-tool-file 的行为共同基准。</summary>
public class FileTextCoreTests {
    [Fact]
    public void SplitLines_MixedLineEndings_NoTrailingEmptyLine() {
        Assert.Equal(["a", "b", "c"], JoinCode.ToolCore.File.FileTextCore.SplitLines("a\r\nb\nc\r"));
        Assert.Equal(["a", "b"], JoinCode.ToolCore.File.FileTextCore.SplitLines("a\rb\n"));
        Assert.Empty(JoinCode.ToolCore.File.FileTextCore.SplitLines(""));
    }

    [Fact]
    public void InsertLinesAt_AfterIndex_AndTail() {
        var lines = new[] { "a", "b", "c" };
        Assert.Equal(["a", "x", "b", "c"], JoinCode.ToolCore.File.FileTextCore.InsertLinesAt(lines, 1, "x"));
        Assert.Equal(["a", "b", "c", "x"], JoinCode.ToolCore.File.FileTextCore.InsertLinesAt(lines, 3, "x"));
        Assert.Equal(["x"], JoinCode.ToolCore.File.FileTextCore.InsertLinesAt([], 0, "x"));
    }

    [Fact]
    public void DeleteLines_ClampsEnd_AndKeepsOthers() {
        var lines = new[] { "a", "b", "c", "d" };
        Assert.Equal(["a"], JoinCode.ToolCore.File.FileTextCore.DeleteLines(lines, 2, 99));
        Assert.Equal(["a", "d"], JoinCode.ToolCore.File.FileTextCore.DeleteLines(lines, 2, 3));
        Assert.Equal(["a", "b", "c", "d"], JoinCode.ToolCore.File.FileTextCore.DeleteLines(lines, 5, 6));
    }

    [Fact]
    public void Replace_RespectsReplaceAll_AndCountsNonOverlapping() {
        Assert.Equal("a-X-a", JoinCode.ToolCore.File.FileTextCore.Replace("a-b-a", "b", "X", false));
        Assert.Equal("X-X", JoinCode.ToolCore.File.FileTextCore.Replace("a-a", "a", "X", true));
        Assert.Equal(2, JoinCode.ToolCore.File.FileTextCore.CountOccurrences("aaaa", "aa"));
        Assert.Equal("A-a", JoinCode.ToolCore.File.FileTextCore.Replace("a-a", "a", "A", false));
    }
}
