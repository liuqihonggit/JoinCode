namespace NativeTui.Core.Repl;

/// <summary>
/// 最小 PNG 解码器（TASK407 — 工作区图片预览；纯 BCL，无第三方图片库依赖）：
/// 支持 8-bit RGB/RGBA、非隔行的 PNG；其余格式返回 null（宿主降级为文字提示）。
/// </summary>
public static class WorkspacePngDecoder
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>最大支持边长（参数 Workspace.PngMaxDimension，默认 4096 — 防解码内存放大）。</summary>
    public static readonly int MaxDimension = TuiParams.GetInt("Workspace.PngMaxDimension");

    /// <summary>尝试解码 PNG 字节；失败返回 null（error 给人类可读原因）。</summary>
    public static WorkspaceImageData? TryDecode(byte[]? bytes, out string? error)
    {
        error = null;
        if (bytes is null || bytes.Length < 33 || !bytes.AsSpan(0, 8).SequenceEqual(Signature))
        {
            error = "不是有效的 PNG 文件";
            return null;
        }

        var pos = 8;
        var width = 0;
        var height = 0;
        var bitDepth = 0;
        var colorType = 0;
        var interlace = 0;
        var idat = new List<(int Offset, int Count)>();
        var idatTotal = 0;
        while (pos + 12 <= bytes.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos, 4));
            if (length < 0 || pos + 12 + length > bytes.Length)
            {
                error = "PNG 数据块长度非法";
                return null;
            }
            var type = bytes.AsSpan(pos + 4, 4);
            if (type.SequenceEqual("IHDR"u8) && length >= 13)
            {
                var data = bytes.AsSpan(pos + 8, length);
                width = BinaryPrimitives.ReadInt32BigEndian(data[0..4]);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..8]);
                bitDepth = data[8];
                colorType = data[9];
                interlace = data[12];
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                idat.Add((pos + 8, length));
                idatTotal += length;
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }
            pos += 12 + length;
        }

        if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension)
        {
            error = $"PNG 宽高非法（{width}x{height}，上限 {MaxDimension}）";
            return null;
        }
        if (bitDepth != 8 || (colorType != 2 && colorType != 6) || interlace != 0)
        {
            error = $"不支持的 PNG 格式（bitDepth={bitDepth} colorType={colorType} interlace={interlace}，仅支持 8-bit RGB/RGBA 非隔行）";
            return null;
        }
        if (idat.Count == 0)
        {
            error = "PNG 缺少图像数据";
            return null;
        }

        var channels = colorType == 6 ? 4 : 3;
        var stride = width * channels;
        var rowBytes = stride + 1;
        var raw = new byte[(long)rowBytes * height];
        using var compressed = idat.Count == 1
            ? new MemoryStream(bytes, idat[0].Offset, idat[0].Count, writable: false)
            : new MemoryStream(Concat(bytes, idat, idatTotal), writable: false);
        using (var z = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionMode.Decompress))
        {
            var read = 0;
            while (read < raw.Length)
            {
                var n = z.Read(raw, read, raw.Length - read);
                if (n == 0)
                {
                    break;
                }
                read += n;
            }
            if (read < raw.Length)
            {
                error = "PNG 图像数据不完整";
                return null;
            }
        }

        var pixels = new byte[width * height * 4];
        var prev = new byte[stride];
        var cur = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var rp = y * rowBytes;
            var filter = raw[rp];
            Buffer.BlockCopy(raw, rp + 1, cur, 0, stride);
            UnfilterRow(filter, cur, y == 0 ? null : prev, stride, channels);
            if (channels == 4)
            {
                Buffer.BlockCopy(cur, 0, pixels, y * width * 4, stride);
            }
            else
            {
                for (var x = 0; x < width; x++)
                {
                    var src = x * 3;
                    var dst = (y * width + x) * 4;
                    pixels[dst] = cur[src];
                    pixels[dst + 1] = cur[src + 1];
                    pixels[dst + 2] = cur[src + 2];
                    pixels[dst + 3] = 255;
                }
            }
            (prev, cur) = (cur, prev);
        }

        return new WorkspaceImageData(width, height, pixels);
    }

    private static byte[] Concat(byte[] src, List<(int Offset, int Count)> chunks, int total)
    {
        var buffer = new byte[total];
        var offset = 0;
        foreach (var (start, count) in chunks)
        {
            Buffer.BlockCopy(src, start, buffer, offset, count);
            offset += count;
        }
        return buffer;
    }

    private static void UnfilterRow(int filter, byte[] cur, byte[]? prev, int stride, int bpp)
    {
        switch (filter)
        {
            case 0:
                return;
            case 1:
                for (var i = bpp; i < stride; i++)
                    cur[i] = (byte)(cur[i] + cur[i - bpp]);
                return;
            case 2:
                if (prev is null) return;
                for (var i = 0; i < stride; i++)
                    cur[i] = (byte)(cur[i] + prev[i]);
                return;
            case 3:
                for (var i = 0; i < stride; i++)
                {
                    var left = i >= bpp ? cur[i - bpp] : 0;
                    var up = prev is null ? 0 : prev[i];
                    cur[i] = (byte)(cur[i] + ((left + up) >> 1));
                }
                return;
            case 4:
                for (var i = 0; i < stride; i++)
                {
                    var a = i >= bpp ? cur[i - bpp] : 0;
                    var b = prev is null ? 0 : prev[i];
                    var c = i >= bpp && prev is not null ? prev[i - bpp] : 0;
                    var p = a + b - c;
                    var pa = Math.Abs(p - a);
                    var pb = Math.Abs(p - b);
                    var pc = Math.Abs(p - c);
                    cur[i] = (byte)(cur[i] + (pa <= pb && pa <= pc ? a : pb <= pc ? b : c));
                }
                return;
            default:
                return;
        }
    }
}
