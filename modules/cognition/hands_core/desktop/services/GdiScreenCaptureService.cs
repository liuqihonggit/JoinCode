namespace JoinCode.Hands.Desktop;

/// <summary>
/// 屏幕截图服务 — GDI BitBlt + GetDIBits + SkiaSharp PNG 编码，返回 base64
/// </summary>
public sealed partial class GdiScreenCaptureService : ServiceEntity, IScreenCaptureService {
    private readonly ILogger<GdiScreenCaptureService>? _logger;

    /// <summary>构造屏幕截图服务实例。</summary>
    /// <param name="logger">可选的日志记录器，传入 null 时静默运行。</param>
    public GdiScreenCaptureService(ILogger<GdiScreenCaptureService>? logger = null) => _logger = logger;

    /// <summary>全屏截图</summary>
    public Task<string> CaptureFullScreenAsync(CancellationToken cancellationToken = default) {
        var width = User32NativeMethods.GetSystemMetrics(NativeConstants.SM_CXSCREEN);
        var height = User32NativeMethods.GetSystemMetrics(NativeConstants.SM_CYSCREEN);
        return CaptureRegionAsync(0, 0, width, height, cancellationToken);
    }

    /// <summary>指定窗口客户区截图（按窗口矩形从屏幕截取）</summary>
    public Task<string> CaptureWindowAsync(IntPtr hWnd, CancellationToken cancellationToken = default) {
        if (!User32NativeMethods.GetWindowRect(hWnd, out var rect))
            return Task.FromResult(string.Empty);
        return CaptureRegionAsync(rect.Left, rect.Top, rect.Width, rect.Height, cancellationToken);
    }

    /// <summary>指定屏幕区域截图</summary>
    public async Task<string> CaptureRegionAsync(int x, int y, int width, int height, CancellationToken cancellationToken = default) {
        if (width <= 0 || height <= 0) return string.Empty;
        return await CaptureRegionCoreAsync(x, y, width, height).ConfigureAwait(false);
    }

    /// <summary>释放屏幕截图服务资源 — 无外部资源需释放。</summary>
    public override void Dispose() => base.Dispose();

    private async Task<string> CaptureRegionCoreAsync(int x, int y, int width, int height) {
        var hdcScreen = User32NativeMethods.GetDC(IntPtr.Zero);
        if (hdcScreen == IntPtr.Zero) return string.Empty;

        var hdcMem = IntPtr.Zero;
        var hBitmap = IntPtr.Zero;
        var hOld = IntPtr.Zero;

        try {
            hdcMem = Gdi32NativeMethods.CreateCompatibleDC(hdcScreen);
            if (hdcMem == IntPtr.Zero) return string.Empty;

            hBitmap = Gdi32NativeMethods.CreateCompatibleBitmap(hdcScreen, width, height);
            if (hBitmap == IntPtr.Zero) return string.Empty;

            hOld = Gdi32NativeMethods.SelectObject(hdcMem, hBitmap);
            if (Gdi32NativeMethods.BitBlt(hdcMem, 0, 0, width, height, hdcScreen, x, y, NativeConstants.SRCCOPY) == IntPtr.Zero)
                return string.Empty;

            var bytes = CapturePixels(hdcMem, hBitmap, width, height);
            return EncodePngBase64(bytes, width, height);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "截图失败: ({X},{Y},{W},{H})", x, y, width, height);
            return string.Empty;
        } finally {
            if (hOld != IntPtr.Zero && hdcMem != IntPtr.Zero) Gdi32NativeMethods.SelectObject(hdcMem, hOld);
            if (hBitmap != IntPtr.Zero) Gdi32NativeMethods.DeleteObject(hBitmap);
            if (hdcMem != IntPtr.Zero) Gdi32NativeMethods.DeleteDC(hdcMem);
            User32NativeMethods.ReleaseDC(IntPtr.Zero, hdcScreen);
        }
    }

    private static byte[] CapturePixels(IntPtr hdcMem, IntPtr hBitmap, int width, int height) {
        var bmi = new BITMAPINFO {
            bmiHeader = new BITMAPINFOHEADER {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
                biSizeImage = (uint)(width * height * 4)
            }
        };

        var bytes = new byte[width * height * 4];
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try {
            Gdi32NativeMethods.GetDIBits(hdcMem, hBitmap, 0, height, pinned.AddrOfPinnedObject(), ref bmi, NativeConstants.DIB_RGB_COLORS);
        } finally {
            pinned.Free();
        }

        for (var i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
        return bytes;
    }

    private static string EncodePngBase64(byte[] bytes, int width, int height) {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixelsHandle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try {
            bitmap.SetPixels(pixelsHandle.AddrOfPinnedObject());
        } finally {
            pixelsHandle.Free();
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(data.ToArray());
    }
}