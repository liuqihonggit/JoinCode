namespace Infrastructure.IO.Services.FileOps;

/// <summary>
/// 图像缩放/压缩结果
/// 对齐 TS: ResizeResult
/// </summary>
public sealed class ImageResizeResult {
    /// <summary>处理后的图像字节数据</summary>
    public required byte[] Buffer { get; init; }

    /// <summary>媒体类型（如 image/png、image/jpeg）</summary>
    public required MimeType MediaType { get; init; }

    /// <summary>原始宽度</summary>
    public int? OriginalWidth { get; init; }

    /// <summary>原始高度</summary>
    public int? OriginalHeight { get; init; }

    /// <summary>显示宽度（缩放后）</summary>
    public int? DisplayWidth { get; init; }

    /// <summary>显示高度（缩放后）</summary>
    public int? DisplayHeight { get; init; }
}

/// <summary>
/// 图像缩放/压缩服务。
/// 对齐 TS: imageResizer.ts — maybeResizeAndDownsampleImageBuffer
/// </summary>
public static class ImageResizer {
    /// <summary>
    /// 缩放和压缩图像缓冲区，使其满足大小和尺寸约束。
    /// 对齐 TS: maybeResizeAndDownsampleImageBuffer
    /// </summary>
    /// <param name="imageBuffer">原始图像字节数据</param>
    /// <param name="originalSize">原始文件大小</param>
    /// <param name="extension">文件扩展名（不含点，如 png、jpg）</param>
    /// <returns>缩放/压缩后的结果</returns>
    public static async Task<ImageResizeResult> ResizeAsync(
        byte[] imageBuffer, long originalSize, FileExtension extension) {
        if (imageBuffer.Length == 0) throw new InvalidOperationException("[HND001] 图像文件为空（0 字节）");
        try {
            using var bitmap = SKBitmap.Decode(imageBuffer);
            if (bitmap is null) throw new InvalidOperationException("无法解码图像");
            var format = DetectImageFormat(imageBuffer);
            var mediaType = GetNormalizedMediaType(format, extension);
            var originalWidth = bitmap.Width;
            var originalHeight = bitmap.Height;
            if (originalSize <= FileOperationConfig.ImageTargetRawSize && originalWidth <= FileOperationConfig.ImageMaxWidth && originalHeight <= FileOperationConfig.ImageMaxHeight) {
                return BuildResult(imageBuffer, mediaType, originalWidth, originalHeight, originalWidth, originalHeight);
            }
            var needsDimensionResize = originalWidth > FileOperationConfig.ImageMaxWidth || originalHeight > FileOperationConfig.ImageMaxHeight;
            var isPng = mediaType == PngMime;
            var needsCompressOnly = !needsDimensionResize && originalSize > FileOperationConfig.ImageTargetRawSize;
            var compressedOnly = TryCompressOnly(bitmap, needsCompressOnly, isPng, originalWidth, originalHeight);
            if (compressedOnly is not null) return compressedOnly;
            var (width, height) = ComputeTargetDimensions(originalWidth, originalHeight);
            using var resizedBitmap = ResizeBitmap(bitmap, width, height);
            var resizedBuffer = EncodeByFormat(resizedBitmap, format);
            if (resizedBuffer.Length > FileOperationConfig.ImageTargetRawSize) {
                return CompressResized(bitmap, resizedBitmap, resizedBuffer, isPng, originalWidth, originalHeight, width, height);
            }
            return BuildResult(resizedBuffer, mediaType, originalWidth, originalHeight, width, height);
        } catch (Exception) {
            return await FallbackResizeAsync(imageBuffer, originalSize, extension).ConfigureAwait(false);
        }
    }

    private static readonly MimeType PngMime = MimeType.Parse("image/png");
    private static readonly MimeType JpegMime = MimeType.Parse("image/jpeg");

    private static ImageResizeResult BuildResult(byte[] buffer, MimeType mediaType, int origWidth, int origHeight, int displayWidth, int displayHeight) => new() {
        Buffer = buffer, MediaType = mediaType, OriginalWidth = origWidth, OriginalHeight = origHeight, DisplayWidth = displayWidth, DisplayHeight = displayHeight
    };

    private static ImageResizeResult? TryCompressOnly(SKBitmap bitmap, bool needsCompressOnly, bool isPng, int originalWidth, int originalHeight) {
        if (needsCompressOnly && isPng) {
            var pngCompressed = EncodeToPng(bitmap);
            if (pngCompressed.Length <= FileOperationConfig.ImageTargetRawSize)
                return BuildResult(pngCompressed, PngMime, originalWidth, originalHeight, originalWidth, originalHeight);
        }
        if (!needsCompressOnly) return null;
        foreach (var quality in new[] { 80, 60, 40, 20 }) {
            var compressed = EncodeToJpeg(bitmap, quality);
            if (compressed.Length <= FileOperationConfig.ImageTargetRawSize)
                return BuildResult(compressed, JpegMime, originalWidth, originalHeight, originalWidth, originalHeight);
        }
        return null;
    }

    private static (int Width, int Height) ComputeTargetDimensions(int originalWidth, int originalHeight) {
        var width = originalWidth;
        var height = originalHeight;
        if (width > FileOperationConfig.ImageMaxWidth) {
            height = (int)Math.Round((double)height * FileOperationConfig.ImageMaxWidth / width);
            width = FileOperationConfig.ImageMaxWidth;
        }
        if (height > FileOperationConfig.ImageMaxHeight) {
            width = (int)Math.Round((double)width * FileOperationConfig.ImageMaxHeight / height);
            height = FileOperationConfig.ImageMaxHeight;
        }
        return (width, height);
    }

    private static ImageResizeResult CompressResized(SKBitmap bitmap, SKBitmap resizedBitmap, byte[] resizedBuffer, bool isPng, int originalWidth, int originalHeight, int width, int height) {
        if (resizedBuffer.Length > FileOperationConfig.ImageTargetRawSize && isPng) {
            var pngCompressed = EncodeToPng(resizedBitmap);
            if (pngCompressed.Length <= FileOperationConfig.ImageTargetRawSize)
                return BuildResult(pngCompressed, PngMime, originalWidth, originalHeight, width, height);
        }
        foreach (var quality in new[] { 80, 60, 40, 20 }) {
            var compressed = EncodeToJpeg(resizedBitmap, quality);
            if (compressed.Length <= FileOperationConfig.ImageTargetRawSize)
                return BuildResult(compressed, JpegMime, originalWidth, originalHeight, width, height);
        }
        var smallerWidth = Math.Min(width, 1000);
        var smallerHeight = (int)Math.Round((double)height * smallerWidth / Math.Max(width, 1));
        using var finalBitmap = ResizeBitmap(bitmap, smallerWidth, smallerHeight);
        var finalBuffer = EncodeToJpeg(finalBitmap, 20);
        return BuildResult(finalBuffer, JpegMime, originalWidth, originalHeight, smallerWidth, smallerHeight);
    }

    /// <summary>
    /// 图像处理失败时的回退逻辑。
    /// 对齐 TS: maybeResizeAndDownsampleImageBuffer 的 catch 块
    /// </summary>
    private static Task<ImageResizeResult> FallbackResizeAsync(
        byte[] imageBuffer, long originalSize, FileExtension extension) {
        // 用 magic bytes 检测实际格式
        var detected = ImageMediaTypeHelper.DetectFromMagicBytes(imageBuffer);
        var mediaType = detected is not null
            ? MimeType.Parse(ImageMediaTypeHelper.GetMimeType(detected.Value))
            : MimeType.From($"image/{extension.Value}");

        // 计算 base64 大小
        var base64Size = (long)Math.Ceiling(originalSize * 4.0 / 3.0);

        // PNG 尺寸超限检查（对齐 TS: overDim）
        var overDim = IsPngOverDimensionLimit(imageBuffer);

        // base64 在 API 限制内且尺寸未超限，允许通过
        if (base64Size <= FileOperationConfig.ApiImageMaxBase64Size && !overDim) {
            return Task.FromResult(new ImageResizeResult {
                Buffer = imageBuffer,
                MediaType = mediaType,
            });
        }

        // 图像过大且压缩失败
        var message = overDim
            ? $"无法缩放图像 — 尺寸超过 {FileOperationConfig.ImageMaxWidth}x{FileOperationConfig.ImageMaxHeight}px 限制，且图像处理失败。请手动缩小图像尺寸。"
            : $"无法缩放图像（原始 {JoinCode.Abstractions.LLM.Chat.ContentReplacementConstants.FormatFileSize(originalSize)}，base64 {JoinCode.Abstractions.LLM.Chat.ContentReplacementConstants.FormatFileSize(base64Size)}）。图像超过 5MB API 限制且压缩失败。请使用更小的图像。";

        throw new InvalidOperationException(message);
    }

    /// <summary>
    /// 检查 PNG 图像是否超过尺寸限制。
    /// 对齐 TS: PNG header 尺寸检测（IHDR 在偏移 16-24 字节）
    /// </summary>
    private static bool IsPngOverDimensionLimit(byte[] buffer) {
        // PNG 签名 8 字节 + IHDR chunk: 长度(4) + 类型(4) + 宽度(4) + 高度(4)
        if (buffer.Length < 24) return false;
        if (buffer[0] != 0x89 || buffer[1] != 0x50 || buffer[2] != 0x4E || buffer[3] != 0x47)
            return false;

        // 读取 IHDR 中的宽度和高度（大端序）
        var width = ReadUInt32BigEndian(buffer, 16);
        var height = ReadUInt32BigEndian(buffer, 20);
        return width > FileOperationConfig.ImageMaxWidth || height > FileOperationConfig.ImageMaxHeight;
    }

    /// <summary>
    /// 大端序读取 32 位无符号整数
    /// </summary>
    private static uint ReadUInt32BigEndian(byte[] buffer, int offset)
        => (uint)(buffer[offset] << 24 | buffer[offset + 1] << 16 | buffer[offset + 2] << 8 | buffer[offset + 3]);

    /// <summary>
    /// 检测图像编码格式 — 迁移自 ImageSharp IImageFormat 检测
    /// </summary>
    private static SKEncodedImageFormat? DetectImageFormat(byte[] buffer) {
        using var stream = new MemoryStream(buffer);
        using var codec = SKCodec.Create(stream);
        return codec?.EncodedFormat;
    }

    /// <summary>
    /// 规范化媒体类型（jpg → jpeg）— 迁移自 ImageSharp IImageFormat.DefaultMimeType
    /// </summary>
    private static MimeType GetNormalizedMediaType(SKEncodedImageFormat? format, FileExtension extension) {
        if (format is { } f) {
            var mime = f switch {
                SKEncodedImageFormat.Jpeg => "image/jpeg",
                SKEncodedImageFormat.Png => "image/png",
                SKEncodedImageFormat.Webp => "image/webp",
                SKEncodedImageFormat.Gif => "image/gif",
                SKEncodedImageFormat.Bmp => "image/bmp",
                SKEncodedImageFormat.Ico => "image/x-icon",
                SKEncodedImageFormat.Wbmp => "image/wbmp",
                _ => null,
            };
            if (mime is not null)
                return MimeType.Parse(mime);
        }

        // 从扩展名推断
        var ext = extension.Value;
        if (ext == "jpg") ext = "jpeg";
        return MimeType.From($"image/{ext}");
    }

    /// <summary>
    /// 高质量缩放图像 — 迁移自 ImageSharp image.Clone(ctx => ctx.Resize(Lanczos3))
    /// </summary>
    private static SKBitmap ResizeBitmap(SKBitmap source, int width, int height) {
        var resized = new SKBitmap(width, height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(resized);
        canvas.DrawBitmap(source, new SKRectI(0, 0, width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        canvas.Flush();
        return resized;
    }

    /// <summary>
    /// 按原始格式编码到字节数组 — 迁移自 ImageSharp EncodeToBufferAsync
    /// </summary>
    private static byte[] EncodeByFormat(SKBitmap bitmap, SKEncodedImageFormat? format) {
        var (fmt, quality) = format switch {
            SKEncodedImageFormat.Jpeg => (SKEncodedImageFormat.Jpeg, 80),
            SKEncodedImageFormat.Png => (SKEncodedImageFormat.Png, 100),
            SKEncodedImageFormat.Webp => (SKEncodedImageFormat.Webp, 80),
            _ => (SKEncodedImageFormat.Jpeg, 80),
        };
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(fmt, quality);
        return data.ToArray();
    }

    /// <summary>
    /// PNG 编码 — 迁移自 ImageSharp EncodeToPngPaletteAsync（SkiaSharp 无调色板模式，用标准 PNG）
    /// 对齐 TS: png({ compressionLevel: 9, palette: true })
    /// </summary>
    private static byte[] EncodeToPng(SKBitmap bitmap) {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// JPEG 压缩 — 迁移自 ImageSharp EncodeToJpegAsync
    /// 对齐 TS: jpeg({ quality })
    /// </summary>
    private static byte[] EncodeToJpeg(SKBitmap bitmap, int quality) {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
    }

    /// <summary>
    /// Token 驱动的激进压缩 — 对齐 TS compressImageBufferWithTokenLimit
    /// 当标准压缩后 token 估算仍超预算时，应用渐进缩放+格式优化
    /// </summary>
    /// <param name="imageBuffer">标准压缩后的图像字节数据</param>
    /// <param name="maxTokens">最大 token 预算</param>
    /// <param name="extension">文件扩展名（不含点）</param>
    /// <returns>压缩后的结果；若无法满足预算则返回 null</returns>
    public static Task<ImageResizeResult?> CompressWithTokenBudgetAsync(
        byte[] imageBuffer, int maxTokens, FileExtension extension) {
        if (imageBuffer.Length == 0) return Task.FromResult<ImageResizeResult?>(null);
        var maxBase64Chars = (int)Math.Floor(maxTokens / 0.125);
        var maxBytes = (int)Math.Floor(maxBase64Chars * 0.75);
        try {
            using var bitmap = SKBitmap.Decode(imageBuffer);
            if (bitmap is null) return Task.FromResult<ImageResizeResult?>(null);
            var originalWidth = bitmap.Width;
            var originalHeight = bitmap.Height;
            var result = TryProgressiveResize(bitmap, originalWidth, originalHeight, maxBytes)
                ?? TryFixedResize(bitmap, originalWidth, originalHeight, 800, PngMime, 0, maxBytes)
                ?? TryFixedResize(bitmap, originalWidth, originalHeight, 600, JpegMime, 50, maxBytes)
                ?? TryFixedResize(bitmap, originalWidth, originalHeight, 400, JpegMime, 20, maxBytes);
            return Task.FromResult(result);
        } catch {
            return Task.FromResult<ImageResizeResult?>(null);
        }
    }

    private static ImageResizeResult? TryProgressiveResize(SKBitmap bitmap, int originalWidth, int originalHeight, int maxBytes) {
        var scaleFactors = new[] { 1.0, 0.75, 0.5, 0.25 };
        foreach (var scale in scaleFactors) {
            var targetWidth = (int)Math.Round(originalWidth * scale);
            var targetHeight = (int)Math.Round(originalHeight * scale);
            if (targetWidth < 50 || targetHeight < 50) break;
            using var scaled = ResizeBitmap(bitmap, targetWidth, targetHeight);
            var pngBuffer = EncodeToPng(scaled);
            if (pngBuffer.Length <= maxBytes) return BuildResizeResult(pngBuffer, PngMime, originalWidth, originalHeight, targetWidth, targetHeight);
            var jpegBuffer = EncodeToJpeg(scaled, 80);
            if (jpegBuffer.Length <= maxBytes) return BuildResizeResult(jpegBuffer, JpegMime, originalWidth, originalHeight, targetWidth, targetHeight);
        }
        return null;
    }

    private static ImageResizeResult? TryFixedResize(SKBitmap bitmap, int originalWidth, int originalHeight, int maxWidth, MimeType mediaType, int jpegQuality, int maxBytes) {
        var targetWidth = Math.Min(originalWidth, maxWidth);
        var targetHeight = (int)Math.Round((double)originalHeight * targetWidth / Math.Max(originalWidth, 1));
        using var resized = ResizeBitmap(bitmap, targetWidth, targetHeight);
        var buffer = jpegQuality > 0 ? EncodeToJpeg(resized, jpegQuality) : EncodeToPng(resized);
        return buffer.Length <= maxBytes ? BuildResizeResult(buffer, mediaType, originalWidth, originalHeight, targetWidth, targetHeight) : null;
    }

    private static ImageResizeResult BuildResizeResult(byte[] buffer, MimeType mediaType, int originalWidth, int originalHeight, int displayWidth, int displayHeight) => new() {
        Buffer = buffer,
        MediaType = mediaType,
        OriginalWidth = originalWidth,
        OriginalHeight = originalHeight,
        DisplayWidth = displayWidth,
        DisplayHeight = displayHeight,
    };

    /// <summary>
    /// 创建图像元数据文本，包含缩放比例和坐标映射信息。
    /// 对齐 TS: createImageMetadataText — imageResizer.ts L835-879
    /// 格式: [Image: source: {path}, original {w}x{h}, displayed at {dw}x{dh}. Multiply coordinates by {scale} to map to original image.]
    /// </summary>
    /// <param name="result">图像缩放结果</param>
    /// <param name="sourcePath">图像来源路径（可选）</param>
    /// <returns>元数据文本；若无需生成则返回 null</returns>
    public static string? CreateImageMetadataText(ImageResizeResult result, string? sourcePath = null) {
        var originalWidth = result.OriginalWidth;
        var originalHeight = result.OriginalHeight;
        var displayWidth = result.DisplayWidth;
        var displayHeight = result.DisplayHeight;

        // 无效维度检查（含零值防除零）— 对齐 TS: 无效维度时仅返回 source
        if (originalWidth is not > 0 || originalHeight is not > 0 ||
            displayWidth is not > 0 || displayHeight is not > 0) {
            if (sourcePath is not null)
                return $"[Image source: {sourcePath}]";
            return null;
        }

        // 判断是否被缩放
        var wasResized = originalWidth != displayWidth || originalHeight != displayHeight;

        // 未缩放且无 sourcePath → 不生成
        if (!wasResized && sourcePath is null)
            return null;

        // 构建元数据
        var parts = new List<string>(2);
        if (sourcePath is not null)
            parts.Add($"source: {sourcePath}");

        if (wasResized) {
            var scaleFactor = (double)originalWidth.Value / displayWidth.Value;
            parts.Add(
                $"original {originalWidth}x{originalHeight}, displayed at {displayWidth}x{displayHeight}. " +
                $"Multiply coordinates by {scaleFactor:F2} to map to original image.");
        }

        return $"[Image: {string.Join(", ", parts)}]";
    }
}
