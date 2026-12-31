// 纯 BCL PNG 编解码 — 替代 SkiaSharp 的 SKBitmap.Decode/Encode。
// PNG = 签名 + IHDR + IDAT(zlib 压缩的扫描行, 每行首字节 filter) + IEND；CRC32 校验。
// zlib 用 System.IO.Compression.ZLibStream（BCL），不引任何第三方库。

namespace JoinCode.CliNode.Media;

/// <summary>RGBA 像素图 — 宽/高/row-major 像素（每像素 4 字节 R,G,B,A）。</summary>
internal sealed class RgbaImage {
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] Pixels { get; init; } = [];
    public byte[] Row(int y) => Pixels.AsSpan(y * Width * 4, Width * 4).ToArray();
}

internal static class BclPng {
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>CRC32 查表（slicing-by-8）：8 张 256 项子表平铺，每轮消费 8 字节，替代逐位循环。</summary>
    private static readonly uint[] CrcTables = BuildCrcTables();

    public static RgbaImage Decode(string base64) => Decode(Convert.FromBase64String(base64));

    public static RgbaImage Decode(byte[] bytes) {
        if (bytes.Length < 33 || !bytes.AsSpan(0, 8).SequenceEqual(Signature))
            throw new ArgumentException("无效 PNG：签名不匹配");

        var pos = 8;
        int width = 0, height = 0, bitDepth = 0, colorType = 0, interlace = 0;
        var idatChunks = new List<(int Offset, int Length)>();
        var idatTotal = 0;
        while (pos + 12 <= bytes.Length) {
            var len = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos, 4));
            var type = bytes.AsSpan(pos + 4, 4);
            var data = bytes.AsSpan(pos + 8, len);
            if (type.SequenceEqual("IHDR"u8)) {
                width = BinaryPrimitives.ReadInt32BigEndian(data[0..4]);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..8]);
                bitDepth = data[8]; colorType = data[9]; interlace = data[12];
            } else if (type.SequenceEqual("IDAT"u8)) {
                idatChunks.Add((pos + 8, len));
                idatTotal += len;
            } else if (type.SequenceEqual("IEND"u8)) break;
            pos += 12 + len;
        }
        if (width <= 0 || height <= 0) throw new ArgumentException("无效 PNG：IHDR 宽高非法");
        if (bitDepth != 8 || (colorType != 2 && colorType != 6) || interlace != 0)
            throw new ArgumentException($"不支持的 PNG 格式：bitDepth={bitDepth} colorType={colorType} interlace={interlace}（需 8-bit RGB/RGBA 非隔行）");

        var channels = colorType == 6 ? 4 : 3;
        var stride = width * channels;
        var rowBytes = stride + 1;
        var raw = new byte[rowBytes * height]; // 每行 1 字节 filter + stride 字节扫描线
        // 单 IDAT（最常见）直接把切片包成只读 MemoryStream 零拷贝；多 IDAT 才拼接到连续缓冲。
        using var compressed = idatChunks.Count == 1
            ? new MemoryStream(bytes, idatChunks[0].Offset, idatChunks[0].Length, writable: false)
            : new MemoryStream(ConcatChunks(bytes, idatChunks, idatTotal), writable: false);
        using (var z = new ZLibStream(compressed, CompressionMode.Decompress)) {
            var read = 0;
            while (read < raw.Length) {
                var n = z.Read(raw, read, raw.Length - read);
                if (n == 0) break;
                read += n;
            }
        }

        var pixels = new byte[width * height * 4];
        if (channels == 4) {
            // RGBA：扫描线在 raw 内就地反滤波，再整行拷进像素缓冲（不再每行 new byte[]）。
            for (var y = 0; y < height; y++) {
                var rp = y * rowBytes;
                if (y == 0) UnfilterRow(raw[rp], raw, rp + 1, null, 0, stride, 4);
                else UnfilterRow(raw[rp], raw, rp + 1, raw, rp + 1 - rowBytes, stride, 4);
                Buffer.BlockCopy(raw, rp + 1, pixels, y * stride, stride);
            }
        } else {
            // RGB：复用两块行缓冲做反滤波，再展开成 RGBA（alpha=255）。
            var prev = new byte[stride];
            var cur = new byte[stride];
            for (var y = 0; y < height; y++) {
                var rp = y * rowBytes;
                var filter = raw[rp];
                Buffer.BlockCopy(raw, rp + 1, cur, 0, stride);
                if (y == 0) UnfilterRow(filter, cur, 0, null, 0, stride, 3);
                else UnfilterRow(filter, cur, 0, prev, 0, stride, 3);
                ExpandRgbRow(cur, pixels, y * width * 4, width);
                (prev, cur) = (cur, prev);
            }
        }
        return new RgbaImage { Width = width, Height = height, Pixels = pixels };
    }

    private static byte[] ConcatChunks(byte[] bytes, List<(int Offset, int Length)> chunks, int total) {
        var buf = new byte[total];
        var cp = 0;
        foreach (var (off, len) in chunks) {
            Buffer.BlockCopy(bytes, off, buf, cp, len);
            cp += len;
        }
        return buf;
    }

    /// <summary>按 filter 就地还原一行扫描线：switch 在逐字节循环外，循环体内不再判 filter 类型。</summary>
    /// <param name="filter">PNG 行 filter（0 None / 1 Sub / 2 Up / 3 Average / 4 Paeth）。</param>
    /// <param name="buf">当前行所在缓冲。</param>
    /// <param name="curOff">当前行数据起点（跳过 filter 字节）。</param>
    /// <param name="prevBuf">上一行所在缓冲；首行为 null。</param>
    /// <param name="prevOff">上一行数据起点。</param>
    /// <param name="stride">行字节数。</param>
    /// <param name="bpp">每像素字节数（RGBA=4 / RGB=3）。</param>
    private static void UnfilterRow(int filter, byte[] buf, int curOff, byte[]? prevBuf, int prevOff, int stride, int bpp) {
        switch (filter) {
            case 0:
                return;
            case 1:
                if (bpp == 4 && Sse2.IsSupported) {
                    SubSimd4(buf, curOff, stride);
                    return;
                }
                for (var i = bpp; i < stride; i++)
                    buf[curOff + i] = (byte)(buf[curOff + i] + buf[curOff + i - bpp]);
                return;
            case 2:
                if (prevBuf is null) return;
                AddUp(buf, curOff, prevBuf, prevOff, stride);
                return;
            case 3:
                if (prevBuf is null) {
                    for (var i = bpp; i < stride; i++)
                        buf[curOff + i] = (byte)(buf[curOff + i] + (buf[curOff + i - bpp] >> 1));
                    return;
                }
                for (var i = 0; i < bpp; i++)
                    buf[curOff + i] = (byte)(buf[curOff + i] + (prevBuf[prevOff + i] >> 1));
                for (var i = bpp; i < stride; i++)
                    buf[curOff + i] = (byte)(buf[curOff + i] + ((buf[curOff + i - bpp] + prevBuf[prevOff + i]) >> 1));
                return;
            case 4:
                if (prevBuf is null) {
                    // 首行 prev=0：Paeth(a, 0, 0) 恒等于 a，与 Sub 同式。
                    for (var i = bpp; i < stride; i++)
                        buf[curOff + i] = (byte)(buf[curOff + i] + buf[curOff + i - bpp]);
                    return;
                }
                for (var i = 0; i < bpp; i++)
                    buf[curOff + i] = (byte)(buf[curOff + i] + prevBuf[prevOff + i]);
                for (var i = bpp; i < stride; i++) {
                    var a = buf[curOff + i - bpp];
                    var b = prevBuf[prevOff + i];
                    var c = prevBuf[prevOff + i - bpp];
                    var p = a + b - c;
                    var pa = Math.Abs(p - a);
                    var pb = Math.Abs(p - b);
                    var pc = Math.Abs(p - c);
                    buf[curOff + i] = (byte)(buf[curOff + i] + (pa <= pb && pa <= pc ? a : pb <= pc ? b : c));
                }
                return;
            default:
                return;
        }
    }

    /// <summary>Sub 反滤波（bpp=4）：每像素加前一像素，等价于按 4 字节通道做前缀和；SSE2 每轮 4 像素。</summary>
    private static void SubSimd4(byte[] buf, int off, int stride) {
        // 首个 16 字节块标量求前缀和，得到后续 SIMD 块的前驱像素（carry）。
        var firstEnd = Math.Min(stride, 16);
        for (var i = 4; i < firstEnd; i++)
            buf[off + i] = (byte)(buf[off + i] + buf[off + i - 4]);
        if (stride <= 16) return;
        var carry = BroadcastLastPixel(buf, off + 12);
        var idx = firstEnd;
        for (; idx + 16 <= stride; idx += 16) {
            var v = Vector128.LoadUnsafe(ref buf[off + idx]);
            var t = Sse2.Add(v, Sse2.ShiftLeftLogical128BitLane(v, 4));
            t = Sse2.Add(t, Sse2.ShiftLeftLogical128BitLane(t, 8));
            t = Sse2.Add(t, carry);
            t.StoreUnsafe(ref buf[off + idx]);
            carry = Sse2.Shuffle(t.AsUInt32(), 0xFF).AsByte();
        }
        for (; idx < stride; idx++)
            buf[off + idx] = (byte)(buf[off + idx] + buf[off + idx - 4]);
    }

    private static Vector128<byte> BroadcastLastPixel(byte[] buf, int off) {
        var px = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(off, 4));
        return Sse2.Shuffle(Vector128.CreateScalar(px).AsUInt32(), 0x00).AsByte();
    }

    /// <summary>Up 反滤波：整行逐字节加上一行；AVX2 32 字节一轮，SSE2 16 字节兜底，尾部标量。</summary>
    private static void AddUp(byte[] buf, int curOff, byte[] prevBuf, int prevOff, int stride) {
        var i = 0;
        if (Avx2.IsSupported) {
            for (; i + 32 <= stride; i += 32) {
                var c = Vector256.LoadUnsafe(ref buf[curOff + i]);
                var p = Vector256.LoadUnsafe(ref prevBuf[prevOff + i]);
                Avx2.Add(c, p).StoreUnsafe(ref buf[curOff + i]);
            }
        }
        if (Sse2.IsSupported) {
            for (; i + 16 <= stride; i += 16) {
                var c = Vector128.LoadUnsafe(ref buf[curOff + i]);
                var p = Vector128.LoadUnsafe(ref prevBuf[prevOff + i]);
                Sse2.Add(c, p).StoreUnsafe(ref buf[curOff + i]);
            }
        }
        for (; i < stride; i++)
            buf[curOff + i] = (byte)(buf[curOff + i] + prevBuf[prevOff + i]);
    }

    private static void ExpandRgbRow(byte[] line, byte[] pixels, int dstOff, int width) {
        for (var x = 0; x < width; x++) {
            var s = x * 3;
            var d = dstOff + x * 4;
            pixels[d] = line[s];
            pixels[d + 1] = line[s + 1];
            pixels[d + 2] = line[s + 2];
            pixels[d + 3] = 255;
        }
    }

    /// <summary>把 RGBA 像素编码成 base64 PNG（filter=0，zlib 压缩）。</summary>
    public static string EncodeBase64(RgbaImage img) => Convert.ToBase64String(Encode(img));

    public static byte[] Encode(RgbaImage img) {
        var stride = img.Width * 4;
        var raw = new byte[(stride + 1) * img.Height];
        var rp = 0;
        for (var y = 0; y < img.Height; y++) {
            raw[rp++] = 0; // filter none
            Buffer.BlockCopy(img.Pixels, y * stride, raw, rp, stride);
            rp += stride;
        }
        byte[] compressed;
        using (var ms = new MemoryStream()) {
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true)) {
                z.Write(raw);
                z.Flush();
                // 取快照在 z 释放之前（与原实现一致）：释放时写入的 deflate 结束块不进 IDAT，输出逐字节不变。
                compressed = ms.ToArray();
            }
        }
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), img.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), img.Height);
        ihdr[8] = 8; ihdr[9] = 6; // bitDepth=8, colorType=RGBA
        // 按最终长度一次性分配输出：三个块长度确定，不再经过可扩容的 MemoryStream 中转。
        var result = new byte[Signature.Length + (12 + ihdr.Length) + (12 + compressed.Length) + 12];
        var o = 0;
        Signature.CopyTo(result, o); o += Signature.Length;
        o = WriteChunk(result, o, "IHDR"u8, ihdr);
        o = WriteChunk(result, o, "IDAT"u8, compressed);
        _ = WriteChunk(result, o, "IEND"u8, []);
        return result;
    }

    private static int WriteChunk(byte[] dst, int offset, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data) {
        BinaryPrimitives.WriteInt32BigEndian(dst.AsSpan(offset, 4), data.Length); offset += 4;
        type.CopyTo(dst.AsSpan(offset)); offset += 4;
        data.CopyTo(dst.AsSpan(offset)); offset += data.Length;
        BinaryPrimitives.WriteUInt32BigEndian(dst.AsSpan(offset, 4), Crc32(type, data)); offset += 4;
        return offset;
    }

    /// <summary>PNG 块校验：type 段 + data 段连续计算标准 CRC32（IEEE 802.3，反射多项式 0xEDB88320）。</summary>
    internal static uint Crc32(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) {
        var crc = UpdateCrc(0xFFFFFFFF, a);
        crc = UpdateCrc(crc, b);
        return crc ^ 0xFFFFFFFF;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data) {
        var t = CrcTables;
        var i = 0;
        while (data.Length - i >= 8) {
            var lo = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(i, 4)) ^ crc;
            var hi = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(i + 4, 4));
            crc = t[7 * 256 + (lo & 0xFF)] ^ t[6 * 256 + ((lo >> 8) & 0xFF)] ^ t[5 * 256 + ((lo >> 16) & 0xFF)] ^ t[4 * 256 + (lo >> 24)]
                ^ t[3 * 256 + (hi & 0xFF)] ^ t[2 * 256 + ((hi >> 8) & 0xFF)] ^ t[1 * 256 + ((hi >> 16) & 0xFF)] ^ t[hi >> 24];
            i += 8;
        }
        for (; i < data.Length; i++) crc = t[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] BuildCrcTables() {
        var tables = new uint[8 * 256];
        for (uint i = 0; i < 256; i++) {
            var c = i;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            tables[i] = c;
        }
        for (var n = 1; n < 8; n++) {
            for (var i = 0; i < 256; i++) {
                var c = tables[(n - 1) * 256 + i];
                tables[n * 256 + i] = tables[c & 0xFF] ^ (c >> 8);
            }
        }
        return tables;
    }
}
