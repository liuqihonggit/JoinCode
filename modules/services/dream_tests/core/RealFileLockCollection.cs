namespace Dream.Tests;

/// <summary>
/// 真文件锁测试的独占集合 — <c>AsyncFileLock.InProcessLeaseRegistry</c> 与跨进程租约都是
/// **进程级共享状态**，与其它测试并行跑时会互相等待，表现为「单独跑绿、全量跑超时」（TASK159 踩过）。
/// <para><c>DisableParallelization = true</c> 让该集合独占非并行阶段，与其它集合不重叠。</para>
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RealFileLockCollection {
    /// <summary>集合名。</summary>
    public const string Name = "DreamRealFileLock";
}
