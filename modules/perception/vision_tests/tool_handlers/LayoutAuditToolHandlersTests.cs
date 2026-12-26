namespace Vision.Tests.ToolHandlers;

/// <summary>LayoutAuditToolHandlers 单元测试 — 4 个布局/像素审计工具（screenshot_diff / layout_audit / measure_radius / ui_grid_overlay）的关键规则</summary>
public sealed class LayoutAuditToolHandlersTests {
    private static string PngBase64(int width, int height, Action<SKCanvas>? draw = null) {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using (var canvas = new SKCanvas(bitmap)) {
            canvas.Clear(SKColors.White);
            draw?.Invoke(canvas);
            canvas.Flush();
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(data.ToArray());
    }

    private static string PngWithRect(int width, int height, SKRect rect, SKColor color, float radius = 0) {
        return PngBase64(width, height, canvas => {
            using var paint = new SKPaint { Color = color, Style = SKPaintStyle.Fill, IsAntialias = false };
            using var round = new SKRoundRect(rect, radius, radius);
            canvas.DrawRoundRect(round, paint);
        });
    }

    private static T ParseJson<T>(ToolResult result, JsonTypeInfo<T> typeInfo) where T : class
        => JsonSerializer.Deserialize(result.Content[0].Text ?? string.Empty, typeInfo) ?? throw new InvalidOperationException("工具返回的 JSON 无法反序列化");

    // ==================== screenshot_diff ====================

    [Fact]
    public async Task ScreenshotDiff_IdenticalImages_ReturnsIdentical() {
        var handlers = new LayoutAuditToolHandlers();
        var png = PngBase64(64, 64);

        var result = await handlers.ScreenshotDiffAsync(png, png);

        result.IsError.Should().BeFalse();
        var diff = ParseJson(result, VisionJsonContext.Default.ScreenshotDiffResult);
        diff.Verdict.Should().Be("identical");
        diff.DiffPixels.Should().Be(0);
        diff.Regions.Should().BeEmpty();
        diff.SameSize.Should().BeTrue();
    }

    [Fact]
    public async Task ScreenshotDiff_ChangedRegion_ReportsDiffPixelsAndRegion() {
        var baseline = PngBase64(64, 64);
        var current = PngWithRect(64, 64, new SKRect(16, 16, 32, 32), new SKColor(255, 0, 0));
        var handlers = new LayoutAuditToolHandlers();

        var result = await handlers.ScreenshotDiffAsync(baseline, current);

        result.IsError.Should().BeFalse();
        var diff = ParseJson(result, VisionJsonContext.Default.ScreenshotDiffResult);
        diff.Verdict.Should().Be("different");
        diff.DiffPixels.Should().Be(256);
        diff.MismatchPercent.Should().BeApproximately(6.25, 0.001);
        diff.Regions.Should().HaveCount(1);
        diff.Regions[0].X.Should().Be(16);
        diff.Regions[0].Y.Should().Be(16);
        diff.Regions[0].Width.Should().Be(16);
        diff.Regions[0].Height.Should().Be(16);
        diff.Regions[0].DiffPixels.Should().Be(256);
    }

    [Fact]
    public async Task ScreenshotDiff_IncludeDiffImage_ReturnsImageContent() {
        var baseline = PngBase64(64, 64);
        var current = PngWithRect(64, 64, new SKRect(16, 16, 32, 32), new SKColor(0, 0, 255));
        var handlers = new LayoutAuditToolHandlers();

        var result = await handlers.ScreenshotDiffAsync(baseline, current, includeDiffImage: true);

        result.IsError.Should().BeFalse();
        var diff = ParseJson(result, VisionJsonContext.Default.ScreenshotDiffResult);
        diff.Verdict.Should().Be("different");
        diff.DiffImageBase64.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task ScreenshotDiff_SizeMismatch_SetsVerdictAndNote() {
        var baseline = PngBase64(32, 32);
        var current = PngBase64(64, 64);
        var handlers = new LayoutAuditToolHandlers();

        var result = await handlers.ScreenshotDiffAsync(baseline, current);

        result.IsError.Should().BeFalse();
        var diff = ParseJson(result, VisionJsonContext.Default.ScreenshotDiffResult);
        diff.Verdict.Should().Be("sizeMismatch");
        diff.SameSize.Should().BeFalse();
        diff.Width.Should().Be(32);
        diff.Note.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task ScreenshotDiff_InvalidArguments_ReturnErrors() {
        var handlers = new LayoutAuditToolHandlers();
        var png = PngBase64(8, 8);

        var empty = await handlers.ScreenshotDiffAsync("", png);
        var badThreshold = await handlers.ScreenshotDiffAsync(png, png, threshold: 300);
        var badImage = await handlers.ScreenshotDiffAsync(Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }), png);

        empty.IsError.Should().BeTrue();
        empty.Content[0].Text.Should().Contain("[VIS500]");
        badThreshold.IsError.Should().BeTrue();
        badThreshold.Content[0].Text.Should().Contain("[VIS501]");
        badImage.IsError.Should().BeTrue();
        badImage.Content[0].Text.Should().Contain("[VIS503]");
    }

    // ==================== layout_audit ====================

    [Fact]
    public async Task LayoutAudit_OnGridAlignedBoxes_ReturnsOk() {
        var handlers = new LayoutAuditToolHandlers();
        const string boxes = """[{"name":"卡片","x":16,"y":16,"width":32,"height":32},{"name":"标题","x":56,"y":16,"width":64,"height":32}]""";

        var result = await handlers.LayoutAuditAsync(boxes);

        result.IsError.Should().BeFalse();
        var audit = ParseJson(result, VisionJsonContext.Default.LayoutAuditResult);
        audit.Ok.Should().BeTrue();
        audit.OffGridCount.Should().Be(0);
        audit.GapIssueCount.Should().Be(0);
        audit.GapCount.Should().Be(1);
        audit.AlignmentClusters.Should().Contain(cluster => cluster.Axis == "top" && cluster.Members.Count == 2);
        audit.AlignmentClusters.Should().Contain(cluster => cluster.Axis == "centerY" && cluster.Members.Count == 2);
    }

    [Fact]
    public async Task LayoutAudit_OffGridAndBadGap_ReportsIssues() {
        var handlers = new LayoutAuditToolHandlers();
        const string boxes = """[{"name":"a","x":0,"y":0,"width":32,"height":32},{"name":"b","x":42,"y":0,"width":32,"height":32}]""";

        var result = await handlers.LayoutAuditAsync(boxes);

        result.IsError.Should().BeFalse();
        var audit = ParseJson(result, VisionJsonContext.Default.LayoutAuditResult);
        audit.Ok.Should().BeFalse();
        audit.OffGridCount.Should().Be(2);
        audit.GridIssues.Should().OnlyContain(issue => issue.Name == "b" && issue.Delta == 2);
        audit.GapIssueCount.Should().Be(1);
        audit.GapIssues[0].Gap.Should().Be(10);
        audit.GapIssues[0].Axis.Should().Be("x");
        audit.GapIssues[0].Delta.Should().Be(2);
    }

    [Fact]
    public async Task LayoutAudit_InvalidInput_ReturnsErrors() {
        var handlers = new LayoutAuditToolHandlers();

        var empty = await handlers.LayoutAuditAsync(" ");
        var notJson = await handlers.LayoutAuditAsync("not json");
        var zeroSize = await handlers.LayoutAuditAsync("""[{"x":0,"y":0,"width":0,"height":32}]""");
        var badGrid = await handlers.LayoutAuditAsync("""[{"x":0,"y":0,"width":8,"height":8}]""", gridUnit: 0);

        empty.Content[0].Text.Should().Contain("[VIS510]");
        notJson.Content[0].Text.Should().Contain("[VIS513]");
        zeroSize.Content[0].Text.Should().Contain("[VIS515]");
        badGrid.Content[0].Text.Should().Contain("[VIS511]");
    }

    // ==================== measure_radius ====================

    [Fact]
    public async Task MeasureRadius_RoundedRect_ReturnsApproxRadius() {
        var png = PngWithRect(96, 64, new SKRect(8, 8, 72, 40), new SKColor(30, 90, 200), radius: 8);
        var handlers = new LayoutAuditToolHandlers();

        var result = await handlers.MeasureRadiusAsync(png, 8, 8, 64, 32, "tl");

        result.IsError.Should().BeFalse();
        var radius = ParseJson(result, VisionJsonContext.Default.RadiusMeasureResult);
        radius.Shape.Should().Be("rounded");
        radius.RadiusPx.Should().BeInRange(6, 10);
        radius.Confidence.Should().NotBe("low");
    }

    [Fact]
    public async Task MeasureRadius_SquareCorner_ReturnsZero() {
        var png = PngWithRect(96, 64, new SKRect(8, 8, 72, 40), new SKColor(30, 90, 200));
        var handlers = new LayoutAuditToolHandlers();

        var result = await handlers.MeasureRadiusAsync(png, 8, 8, 64, 32, "tl");

        var radius = ParseJson(result, VisionJsonContext.Default.RadiusMeasureResult);
        radius.Shape.Should().Be("square");
        radius.RadiusPx.Should().Be(0);
    }

    [Fact]
    public async Task MeasureRadius_Pill_ReturnsPill() {
        var png = PngWithRect(96, 64, new SKRect(8, 16, 88, 48), new SKColor(30, 90, 200), radius: 16);
        var handlers = new LayoutAuditToolHandlers();

        var result = await handlers.MeasureRadiusAsync(png, 8, 16, 80, 32, "tl");

        var radius = ParseJson(result, VisionJsonContext.Default.RadiusMeasureResult);
        radius.Shape.Should().Be("pill");
        radius.RadiusPx.Should().BeGreaterThanOrEqualTo(15);
    }

    [Fact]
    public async Task MeasureRadius_InvalidArguments_ReturnErrors() {
        var png = PngWithRect(64, 64, new SKRect(8, 8, 40, 40), new SKColor(30, 90, 200), radius: 8);
        var handlers = new LayoutAuditToolHandlers();

        var badCorner = await handlers.MeasureRadiusAsync(png, 8, 8, 32, 32, "xx");
        var outOfRange = await handlers.MeasureRadiusAsync(png, 40, 40, 32, 32, "tl");

        badCorner.Content[0].Text.Should().Contain("[VIS520]");
        outOfRange.Content[0].Text.Should().Contain("[VIS522]");
    }

    // ==================== ui_grid_overlay ====================

    [Fact]
    public async Task UiGridOverlay_ReturnsImageWithSameSize() {
        var png = PngBase64(32, 24);
        var handlers = new LayoutAuditToolHandlers();

        var result = await handlers.UiGridOverlayAsync(png, cell: 8, originX: 0, originY: 0, majorEvery: 4, alpha: 110);

        result.IsError.Should().BeFalse();
        result.Content[0].Text.Should().Contain("网格叠加完成");
        result.Content[1].Type.Should().Be(ToolContentType.Image);
        var bytes = Convert.FromBase64String(result.Content[1].Data ?? string.Empty);
        using var decoded = SKBitmap.Decode(bytes);
        decoded.Width.Should().Be(32);
        decoded.Height.Should().Be(24);
    }

    [Fact]
    public async Task UiGridOverlay_InvalidCell_ReturnsError() {
        var handlers = new LayoutAuditToolHandlers();

        var result = await handlers.UiGridOverlayAsync(PngBase64(8, 8), cell: 0);

        result.IsError.Should().BeTrue();
        result.Content[0].Text.Should().Contain("[VIS530]");
    }
}