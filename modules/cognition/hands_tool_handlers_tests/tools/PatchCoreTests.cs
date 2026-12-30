namespace Core.Tests;

/// <summary>apply_patch 纯核关键契约 — 宿主 ApplyPatchLogic / FileToolHandlers.Patch 与 jcc-tool-file 的共同基准。</summary>
public class PatchCoreTests {

    private const string SamplePatch = """
        diff --git a/a.txt b/a.txt
        --- a/a.txt
        +++ b/a.txt
        @@ -1,3 +1,3 @@
         line1
        -line2
        +LINE2
         line3
        --- a/b.txt
        +++ b/b.txt
        @@ -5,1 +5,2 @@
         tail
        +extra
        """;

    [Fact]
    public void ParsePatch_ExtractsMultipleFilesAndHunks() {
        var hunks = JoinCode.ToolCore.File.PatchCore.ParsePatch(SamplePatch.ReplaceLineEndings("\r\n"));

        Assert.Equal(2, hunks.Count);
        Assert.Equal("a.txt", hunks[0].FilePath);
        Assert.Equal(1, hunks[0].StartLine);
        Assert.Equal([" line1", "-line2", "+LINE2", " line3"], hunks[0].Lines);
        Assert.Equal("b.txt", hunks[1].FilePath);
        Assert.Equal(5, hunks[1].StartLine);
    }

    [Fact]
    public void ExtractPatchTargetPaths_MatchesParsePatchFiles() {
        Assert.Equal(["a.txt", "b.txt"], JoinCode.ToolCore.File.PatchCore.ExtractPatchTargetPaths(SamplePatch));
        Assert.Empty(JoinCode.ToolCore.File.PatchCore.ExtractPatchTargetPaths("no diff here"));
    }

    [Fact]
    public void VerifyContextAndApplyHunk_ReplacesAndAddsLines() {
        var hunks = JoinCode.ToolCore.File.PatchCore.ParsePatch(SamplePatch);
        var lines = JoinCode.ToolCore.File.PatchCore.SplitLinesForRoundTrip("line1\nline2\nline3\n");

        var first = hunks[0];
        Assert.True(JoinCode.ToolCore.File.PatchCore.VerifyContext(lines, first.StartLine - 1, first));
        var (updated, removed, added) = JoinCode.ToolCore.File.PatchCore.ApplyHunk(lines, first.StartLine - 1, first);
        Assert.Equal((1, 1), (removed, added));
        Assert.Equal("line1\nLINE2\nline3\n", string.Join("\n", updated));

        var second = hunks[1];
        var tailLines = JoinCode.ToolCore.File.PatchCore.SplitLinesForRoundTrip("t1\nt2\nt3\nt4\ntail\n");
        Assert.True(JoinCode.ToolCore.File.PatchCore.VerifyContext(tailLines, second.StartLine - 1, second));
        var (tailUpdated, _, _) = JoinCode.ToolCore.File.PatchCore.ApplyHunk(tailLines, second.StartLine - 1, second);
        Assert.Equal("t1\nt2\nt3\nt4\ntail\nextra\n", string.Join("\n", tailUpdated));
    }

    [Fact]
    public void VerifyContext_OutOfRangeStart_ReturnsFalse() {
        var hunk = JoinCode.ToolCore.File.PatchCore.ParsePatch(SamplePatch)[0];
        Assert.False(JoinCode.ToolCore.File.PatchCore.VerifyContext(["line1"], -1, hunk));
        Assert.False(JoinCode.ToolCore.File.PatchCore.VerifyContext(["line1", "line2"], 0, hunk));
    }

    [Fact]
    public void BuildContextMismatchMessage_ShowsExpectedAndActual_AndRespectsLimits() {
        var hunk = JoinCode.ToolCore.File.PatchCore.ParsePatch(SamplePatch)[0];
        var message = JoinCode.ToolCore.File.PatchCore.BuildContextMismatchMessage("a.txt", hunk, ["line1", "DIFFERENT", "line3"], 0, 5, 8);

        Assert.Contains("FAIL a.txt:1: context mismatch", message, StringComparison.Ordinal);
        Assert.Contains("期望:", message, StringComparison.Ordinal);
        Assert.Contains("实际:", message, StringComparison.Ordinal);
        Assert.Contains("DIFFEREN...[truncated]", message, StringComparison.Ordinal);
    }

    [Fact]
    public void SplitLinesForRoundTrip_PreservesTrailingNewline() {
        Assert.Equal(["a", "b", ""], JoinCode.ToolCore.File.PatchCore.SplitLinesForRoundTrip("a\r\nb\r\n"));
        Assert.Equal("a\nb\n", string.Join("\n", JoinCode.ToolCore.File.PatchCore.SplitLinesForRoundTrip("a\r\nb\r\n")));
        Assert.Equal(JoinCode.ToolCore.File.FileTextCore.SplitLines("a\nb\n"), JoinCode.ToolCore.File.PatchCore.SplitLinesForRoundTrip("a\nb\n")[..2]);
    }

    [Fact]
    public void ResolvePath_RespectsRootedAndEmptyWorkingDirectory() {
        Assert.Equal("/abs/x.txt", JoinCode.ToolCore.File.PatchCore.ResolvePath("/abs/x.txt", "/work"));
        Assert.Equal("x.txt", JoinCode.ToolCore.File.PatchCore.ResolvePath("x.txt", null));
        Assert.Equal("/work/x.txt", JoinCode.ToolCore.File.PatchCore.ResolvePath("x.txt", "/work"));
        Assert.Equal("/work/x.txt", JoinCode.ToolCore.File.PatchCore.ResolvePath("x.txt", "/work/"));
    }
}
