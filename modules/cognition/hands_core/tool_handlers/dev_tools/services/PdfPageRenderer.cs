namespace Infrastructure.IO.Services.FileOps;

/// <summary>
/// PDF 页面渲染结果
/// </summary>
public sealed class PdfPageImage {
    /// <summary>页码（1-indexed）</summary>
    public required int PageNumber { get; init; }

    /// <summary>JPEG 编码的图像数据</summary>
    public required byte[] JpegBytes { get; init; }

    /// <summary>图像宽度</summary>
    public required int Width { get; init; }

    /// <summary>图像高度</summary>
    public required int Height { get; init; }
}

/// <summary>
/// PDF 页面提取结果
/// 对齐 TS: pdf.ts ExtractPDFResult
/// </summary>
public sealed class PdfExtractResult {
    /// <summary>是否成功</summary>
    public required bool Success { get; init; }

    /// <summary>提取的页面图像（成功时）</summary>
    public IReadOnlyList<PdfPageImage> Pages { get; init; } = [];

    /// <summary>PDF 总页数</summary>
    public int? TotalPageCount { get; init; }

    /// <summary>原始文件大小</summary>
    public long? OriginalSize { get; init; }

    /// <summary>错误原因（失败时）</summary>
    public string? ErrorReason { get; init; }

    /// <summary>错误消息（失败时）</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>获取 Pages，操作失败时抛出异常</summary>
    /// <returns>提取的页面图像集合</returns>
    public IEnumerable<PdfPageImage> GetPages() =>
        Pages ?? throw new InvalidOperationException("Pages is not available. Check Success before calling this method.");

    /// <summary>构造成功结果</summary>
    /// <param name="pages">提取的页面图像列表</param>
    /// <param name="totalCount">PDF 总页数</param>
    /// <param name="originalSize">原始文件大小</param>
    /// <returns>成功的 PdfExtractResult</returns>
    public static PdfExtractResult Ok(IReadOnlyList<PdfPageImage> pages, int? totalCount, long originalSize) =>
        new() { Success = true, Pages = pages, TotalPageCount = totalCount, OriginalSize = originalSize };

    /// <summary>构造失败结果</summary>
    /// <param name="reason">错误原因标识</param>
    /// <param name="message">错误消息</param>
    /// <returns>失败的 PdfExtractResult</returns>
    public static PdfExtractResult Fail(string reason, string message) =>
        new() { Success = false, ErrorReason = reason, ErrorMessage = message };
}

/// <summary>
/// PDF 页面渲染器。
/// 使用 Docnet.Core（PDFium P/Invoke）将 PDF 页面渲染为 JPEG 图像。
/// 对齐 TS: pdf.ts extractPDFPages — TS 使用 pdftoppm，C# 使用 PDFium
/// </summary>
public static class PdfPageRenderer {
    /// <summary>
    /// 渲染目标宽度，对齐 TS: pdftoppm -r 100
    /// US Letter (8.5") 在 100 DPI 下约 850 像素宽
    /// </summary>
    private static readonly int RenderWidth = FeatureFlagCatalog.GetInt("PdfPageRenderer.RenderWidth"); // yaml默认 850

    /// <summary>
    /// 渲染目标高度，对齐 TS: pdftoppm -r 100
    /// US Letter (11") 在 100 DPI 下约 1100 像素高
    /// </summary>
    private static readonly int RenderHeight = FeatureFlagCatalog.GetInt("PdfPageRenderer.RenderHeight"); // yaml默认 1100

    /// <summary>
    /// JPEG 编码质量，对齐 TS: sharp jpeg quality 80
    /// </summary>
    private static readonly int JpegQuality = FeatureFlagCatalog.GetInt("PdfPageRenderer.JpegQuality"); // yaml默认 80

    /// <summary>
    /// 提取 PDF 页面为 JPEG 图像。
    /// 对齐 TS: extractPDFPages — 渲染指定页码范围的 PDF 页面为 JPEG
    /// </summary>
    /// <param name="filePath">PDF 文件路径</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="firstPage">起始页（1-indexed），null 表示从第1页</param>
    /// <param name="lastPage">结束页（1-indexed），null 表示到最后一页</param>
    /// <param name="cancellationToken">取消令牌</param>
    public static Task<PdfExtractResult> ExtractPagesAsync(
        string filePath, IFileSystem fs, int? firstPage = null, int? lastPage = null,
        CancellationToken cancellationToken = default) {
        return Task.Run(() => ExtractPagesCoreAsync(filePath, fs, firstPage, lastPage), cancellationToken);
    }

    /// <summary>
    /// 检查 PDF 渲染功能是否可用（PDFium 原生库是否加载成功）
    /// </summary>
    /// <returns>PDFium 原生库加载成功返回 true，否则返回 false</returns>
    public static bool IsAvailable() {
        try {
            _ = DocLib.Instance;
            using var probeBmp = new SKBitmap(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var probeImg = SKImage.FromBitmap(probeBmp);
            using var probeData = probeImg.Encode(SKEncodedImageFormat.Jpeg, 1);
            _ = probeData.ToArray();
            return true;
        } catch {
            return false;
        }
    }

    private static (int StartPage, int EndPage, PdfExtractResult? Error) ResolvePageRange(int? firstPage, int? lastPage, int totalPages) {
        // 确定要渲染的页码范围（1-indexed → 0-indexed）
        var startPage = Math.Max((firstPage ?? 1) - 1, 0);
        var endPage = Math.Min((lastPage ?? totalPages) - 1, totalPages - 1);

        if (startPage >= totalPages) {
            return (startPage, endPage, PdfExtractResult.Fail("out_of_range",
                $"Requested page {firstPage} exceeds total pages ({totalPages})."));
        }

        return (startPage, endPage, null);
    }

    private static async Task<(long Size, PdfExtractResult? Error)> ReadAndValidatePdfSizeAsync(string filePath, IFileSystem fs) {
        long originalSize;
        await using (var sizeStream = fs.OpenRead(filePath)) {
            originalSize = sizeStream.Length;
        }

        if (originalSize == 0) {
            return (originalSize, PdfExtractResult.Fail("empty", $"PDF file is empty: {filePath}"));
        }

        // 对齐 TS: PDF_MAX_EXTRACT_SIZE = 100MB
        if (originalSize > 100 * 1024 * 1024) {
            return (originalSize, PdfExtractResult.Fail("too_large",
                $"PDF file exceeds maximum extract size of 100MB."));
        }

        return (originalSize, null);
    }

    private static async Task<PdfExtractResult> ExtractPagesCoreAsync(string filePath, IFileSystem fs, int? firstPage, int? lastPage) {
        try {
            if (!fs.FileExists(filePath)) {
                return PdfExtractResult.Fail("not_found", $"PDF file not found: {filePath}");
            }

            var (originalSize, sizeError) = await ReadAndValidatePdfSizeAsync(filePath, fs).ConfigureAwait(false);
            if (sizeError is not null) {
                return sizeError;
            }

            using var docLib = DocLib.Instance;

            // 对齐 TS: pdftoppm -r 100 — DPI=100 决定输出像素尺寸
            // PageDimensions 控制渲染分辨率（像素宽高，非 DPI）
            using var docReader = docLib.GetDocReader(filePath, new PageDimensions(RenderWidth, RenderHeight));

            var totalPages = docReader.GetPageCount();

            var (startPage, endPage, rangeError) = ResolvePageRange(firstPage, lastPage, totalPages);
            if (rangeError is not null) {
                return rangeError;
            }

            var pages = new List<PdfPageImage>();

            for (var i = startPage; i <= endPage; i++) {
                using var pageReader = docReader.GetPageReader(i);

                var width = pageReader.GetPageWidth();
                var height = pageReader.GetPageHeight();
                var rawBytes = pageReader.GetImage(); // BGRA 格式

                // 将 BGRA 原始像素转换为 JPEG
                var jpegBytes = await BgraToJpegAsync(rawBytes, width, height).ConfigureAwait(false);

                pages.Add(new PdfPageImage {
                    PageNumber = i + 1, // 1-indexed
                    JpegBytes = jpegBytes,
                    Width = width,
                    Height = height,
                });
            }

            return PdfExtractResult.Ok(pages, totalPages, originalSize);
        } catch (Exception ex) when (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase)) {
            return PdfExtractResult.Fail("password_protected",
                "This PDF is password protected and cannot be read.");
        } catch (Exception ex) when (ex.Message.Contains("corrupt", StringComparison.OrdinalIgnoreCase)
              || ex.Message.Contains("damaged", StringComparison.OrdinalIgnoreCase)
              || ex.Message.Contains("invalid", StringComparison.OrdinalIgnoreCase)) {
            return PdfExtractResult.Fail("corrupted",
                $"PDF file appears to be corrupted: {ex.Message}");
        } catch (Exception ex) {
            return PdfExtractResult.Fail("unknown", ex.Message);
        }
    }

    /// <summary>
    /// 将 BGRA 原始像素数据编码为 JPEG。
    /// Docnet.Core 返回 BGRA 格式（4字节/像素：Blue, Green, Red, Alpha）
    /// SkiaSharp 的 Bgra8888 格式正好匹配
    /// </summary>
    private static Task<byte[]> BgraToJpegAsync(byte[] bgraData, int width, int height) {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixelsHandle = GCHandle.Alloc(bgraData, GCHandleType.Pinned);
        try {
            bitmap.SetPixels(pixelsHandle.AddrOfPinnedObject());
        } finally {
            pixelsHandle.Free();
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return Task.FromResult(data.ToArray());
    }
}