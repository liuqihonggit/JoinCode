namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// mmap 零拷贝文件读取器 — 封装 <see cref="MemoryMappedFile"/> + <see cref="MemoryMappedViewAccessor"/>，
/// 调用方用 <c>using var</c>（NET10 单行）释放，编译器自动展开为 try-finally 保证句柄回收。
/// <para>ADR: 0071 — P0 底层优化，供 PhysicalFileSystem / RgEngine / 文件编辑核心复用。</para>
/// <para>用法：</para>
/// <code>
/// using var reader = MappedFileReader.Open(path);
/// var content = reader.ReadToEnd();
/// </code>
/// </summary>
public sealed unsafe class MappedFileReader : IDisposable {
    private readonly MemoryMappedFile? _mmf;
    private readonly MemoryMappedViewAccessor? _accessor;
    private readonly long _fileSize;
    private readonly byte* _ptr;
    private bool _disposed;

    /// <summary>
    /// 打开文件并创建 mmap 映射。文件映射到虚拟内存，按需分页，不立即分配物理内存。
    /// <para>用 FileStream(FileShare.ReadWrite) 打开文件，允许多读并发（独占打开会导致并发读 IOException）。</para>
    /// <para>mmap 从 FileStream 创建（leaveOpen=false），MemoryMappedFile.Dispose 自动关闭 FileStream。</para>
    /// <para>空文件不创建 mmap（BCL 限制），_mmf/_accessor 为 null，Length=0，ReadToEnd 返回空字符串。</para>
    /// <para>调用方用 <c>using var</c> 释放，编译器展开为 try-finally 调用 Dispose。</para>
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <exception cref="FileNotFoundException">文件不存在。</exception>
    /// <exception cref="IOException">文件被独占锁定或 IO 错误。</exception>
    public static MappedFileReader Open(string path) {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var fileSize = fs.Length;
        if (fileSize == 0) {
            return new MappedFileReader(null, null, 0, null);
        }
        var mmf = MemoryMappedFile.CreateFromFile(fs, null, fileSize, MemoryMappedFileAccess.Read, HandleInheritability.None, true);
        MemoryMappedViewAccessor? accessor = null;
        try {
            accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            byte* ptr = null;
            accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            if (ptr == null) {
                accessor.Dispose();
                mmf.Dispose();
                throw new IOException($"Failed to acquire mapped pointer for '{path}'.");
            }
            return new MappedFileReader(mmf, accessor, fileSize, ptr);
        } catch {
            accessor?.Dispose();
            mmf.Dispose();
            throw;
        }
    }

    private MappedFileReader(MemoryMappedFile? mmf, MemoryMappedViewAccessor? accessor, long fileSize, byte* ptr) {
        _mmf = mmf;
        _accessor = accessor;
        _fileSize = fileSize;
        _ptr = ptr;
    }

    /// <summary>
    /// 文件长度（字节）。
    /// </summary>
    public long Length => _fileSize;

    /// <summary>
    /// 映射区域的只读零拷贝视图 — 有效至 <see cref="Dispose"/>；空文件返回空 span。
    /// </summary>
    public ReadOnlySpan<byte> AsSpan() {
        if (_ptr == null || _fileSize == 0)
            return ReadOnlySpan<byte>.Empty;
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new ReadOnlySpan<byte>(_ptr, (int)_fileSize);
    }

    /// <summary>
    /// 读取全部字节到新数组。
    /// </summary>
    public byte[] ToArray() {
        if (_fileSize == 0 || _accessor is null)
            return Array.Empty<byte>();
        return AsSpan().ToArray();
    }

    /// <summary>
    /// 判断文件是否为纯 ASCII（无 UTF-8 多字节序列）— 用于 ASCII 快速路径决策。
    /// <para>采样前 8KB 检测：所有字节 &lt; 0x80 则为 ASCII。全量检测对大文件太慢。</para>
    /// </summary>
    public bool IsAscii() {
        if (_fileSize == 0)
            return true;
        var data = AsSpan();
        var sampleLen = Math.Min(data.Length, 8192);
        for (var i = 0; i < sampleLen; i++) {
            if (data[i] >= 0x80)
                return false;
        }
        return true;
    }

    /// <summary>
    /// 读取全部内容为 UTF-8 字符串 — 跳过 UTF-8 BOM（对齐 <c>File.ReadAllText(string)</c> 行为）。
    /// <para>BOM（EF BB BF）是字节序标记而非文本内容，<see cref="Encoding.UTF8"/>.GetString 会将其解码为 U+FEFF，
    /// 导致下游 <c>JsonNode.Parse</c> / <c>JsonDocument.Parse</c> 报 "invalid start of value"。</para>
    /// <para>直接从映射 span 解码，不再先分配整份文件大小的字节数组（省一次全量拷贝与一次 LOH 分配）。</para>
    /// </summary>
    public string ReadToEnd() {
        var data = AsSpan();
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) {
            return Encoding.UTF8.GetString(data[3..]);
        }
        return Encoding.UTF8.GetString(data);
    }

    /// <summary>
    /// 释放 mmap 句柄和视图访问器。由 <c>using var</c> 编译器展开的 try-finally 调用。
    /// </summary>
    public void Dispose() {
        if (_disposed)
            return;
        _disposed = true;
        if (_accessor is not null) {
            if (_ptr != null)
                _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            _accessor.Dispose();
        }
        _mmf?.Dispose();
    }
}
