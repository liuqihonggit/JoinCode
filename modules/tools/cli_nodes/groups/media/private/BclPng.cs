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
        var idat = new List<byte>();
        while (pos + 12 <= bytes.Length) {
            var len = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos, 4));
            var type = bytes.AsSpan(pos + 4, 4);
            var data = bytes.AsSpan(pos + 8, len);
            if (type.SequenceEqual("IHDR"u8)) {
                width = BinaryPrimitives.ReadInt32BigEndian(data[0..4]);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..8]);
                bitDepth = data[8]; colorType = data[9]; interlace = data[12];
            } else if (type.SequenceEqual("IDAT"u8)) {
                idat.AddRange(data.ToArray());
            } else if (type.SequenceEqual("IEND"u8)) break;
            pos += 12 + len;
        }
        if (width <= 0 || height <= 0) throw new ArgumentException("无效 PNG：IHDR 宽高非法");
        if (bitDepth != 8 || (colorType != 2 && colorType != 6) || interlace != 0)
            throw new ArgumentException($"不支持的 PNG 格式：bitDepth={bitDepth} colorType={colorType} interlace={interlace}（需 8-bit RGB/RGBA 非隔行）");

        var channels = colorType == 6 ? 4 : 3;
        var stride = width * channels;
        byte[] raw;
        using (var ms = new MemoryStream(idat.ToArray()))
        using (var z = new ZLibStream(ms, CompressionMode.Decompress)) {
            raw = new byte[stride * height + height]; // 每行 1 字节 filter
            var read = 0;
            while (read < raw.Length) {
                var n = z.Read(raw, read, raw.Length - read);
                if (n == 0) break;
                read += n;
            }
        }

        var pixels = new byte[width * height * 4];
        var prev = new byte[stride];
        var rp = 0;
        for (var y = 0; y < height; y++) {
            var filter = raw[rp++];
            var line = new byte[stride];
            Array.Copy(raw, rp, line, 0, stride);
            rp += stride;
            Unfilter(filter, line, prev, channels);
            for (var x = 0; x < width; x++) {
                var s = x * channels;
                var d = (y * width + x) * 4;
                pixels[d] = line[s];
                pixels[d + 1] = line[s + 1];
                pixels[d + 2] = line[s + 2];
                pixels[d + 3] = channels == 4 ? line[s + 3] : (byte)255;
            }
            prev = line;
        }
        return new RgbaImage { Width = width, Height = height, Pixels = pixels };
    }

    private static void Unfilter(int filter, byte[] line, byte[] prev, int bpp) {
        for (var i = 0; i < line.Length; i++) {
            var a = i >= bpp ? line[i - bpp] : 0;
            var b = prev[i];
            var c = i >= bpp ? prev[i - bpp] : 0;
            line[i] = filter switch {
                0 => line[i],
                1 => (byte)(line[i] + a),
                2 => (byte)(line[i] + b),
                3 => (byte)(line[i] + (a + b) / 2),
                4 => (byte)(line[i] + Paeth(a, b, c)),
                _ => line[i]
            };
        }
    }

    private static byte Paeth(int a, int b, int c) {
        var p = a + b - c;
        var pa = Math.Abs(p - a); var pb = Math.Abs(p - b); var pc = Math.Abs(p - c);
        return (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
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
