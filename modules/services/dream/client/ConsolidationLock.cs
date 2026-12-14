namespace JoinCode.Dream.Services;

/// <summary>
/// 锁体状态位 — 「正在整合」与「整合完成」必须可区分（TASK159）。
/// <para>
/// 只有一个毫秒时间戳时，两种语义无法分开：占锁写的是「现在」，完成写的也是「现在」。
/// 进程在整合中途被掐断（<c>jcc -p</c> 回合返回即退出，.NET 没有 Node 那种被 pending IO 撑住的
/// event loop），留下的半成品锁就会被时间门读成「刚刚合并过」，白挡 <c>MinHours</c> 小时 ——
/// 用户看到的是「一次都没整合过」。加状态位后：时间门只认 <see cref="Done"/>。
/// </para>
/// </summary>
public enum ConsolidationLockState {
    /// <summary>整合已完成 — 体内时间戳即「上次合并完成时刻」。</summary>
    Done,

    /// <summary>正在整合 — 体内时间戳只是占锁时刻，不能驱动时间门。</summary>
    Pending,
}

/// <summary>锁体三段编码 <c>{pid}:{tsMs}:{state}</c> 的解析结果。</summary>
/// <param name="Pid">持有者进程号；0 表示无持有者（旧格式或回滚后的完成态）。</param>
/// <param name="TsMs">时间戳（毫秒，UTC）：<see cref="ConsolidationLockState.Done"/> 时是完成时刻。</param>
/// <param name="State">状态位。</param>
public readonly record struct LockBody(int Pid, long TsMs, ConsolidationLockState State);

/// <summary>
/// 梦境整合锁 — .consolidate-lock 文件（TASK071 服务域-②③，对齐 TS consolidationLock.ts:14-36 +
/// autoDream.ts:255-273 的语义）：
/// 成功合并后 WriteNowAsync（跨重启持久）；kill/失败时 RollbackAsync(priorMtime) 回写旧值使时间门
/// 重新放行（kill 可安全重试）；ReadLastConsolidatedAtAsync 驱动时间门（旧实现 UtcNow-MinHours 假值 —
/// 刚合并完仍满足"距上次≥24h"的重复合并风险）。
/// 与 TS 的设计偏差：TS 用文件 mtime 承载 lastConsolidatedAt；C# IFileSystem 无文件级 mtime setter
/// （仅目录级），改用文件内容显式存毫秒时间戳 — 更稳健（备份/同步工具 touch 不破坏语义），无外部工具消费此文件的 mtime。
/// <para>
/// TASK126（#40）追加**原子占锁**：文件内容改为 <c>{pid}:{tsMs}</c>，对齐 TS
/// <c>tryAcquireConsolidationLock</c> 的「pid 存活 + 超时回收 + 写后复核」三步。
/// 没有它时「时间门」防不住并发 —— 一次整合要跑几分钟，期间每个回合读到的
/// lastConsolidatedAt 都还是旧值，于是每个回合都会再发起一份 LLM 调用。
/// </para>
/// <para>
/// TASK159 追加**状态位** <c>{pid}:{tsMs}:{state}</c>：占锁写 <see cref="ConsolidationLockState.Pending"/>、
/// 完成写 <see cref="ConsolidationLockState.Done"/>，时间门只认后者。读取侧兼容 TASK071 的纯数字格式与
/// TASK126 的两段格式（都按「已完成」处理 —— 升级不能把真做过的合并当成没做过）。
/// </para>
/// </summary>
public sealed class ConsolidationLock {
    private readonly string _lockPath;
    private readonly IFileSystem _fs;
    private readonly ILogger<ConsolidationLock>? _logger;

    /// <summary>锁文件名（对齐 TS .consolidate-lock）。</summary>
    public const string LockFileName = ".consolidate-lock";

    /// <summary>持锁超过此时长即视为过期（即使 pid 还活着）— 对齐 TS HOLDER_STALE_MS，防 pid 复用。</summary>
    public static readonly long HolderStaleMs = FeatureFlagCatalog.GetLong("ConsolidationLock.HolderStaleMs"); // yaml默认 60 * 60 * 1000

    /// <summary>
    /// 构造整合锁 — 锁文件位于 ProjectDir（缺省 SessionsDirectory 根）下的 .consolidate-lock。
    /// </summary>
    /// <param name="config">自动做梦配置（ProjectDir 定位锁文件）。</param>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="logger">可选日志。</param>
    public ConsolidationLock(AutoDreamConfig config, IFileSystem fs, ILogger<ConsolidationLock>? logger = null) {
        var baseDir = config?.ProjectDir;
        _lockPath = Path.Combine(
            string.IsNullOrWhiteSpace(baseDir) ? AppDataConstants.Paths.SessionsDirectory : baseDir,
            LockFileName);
        _fs = fs;
        _logger = logger;
    }

    /// <summary>锁文件绝对路径（测试与诊断用）。</summary>
    public string LockPath => _lockPath;

    /// <summary>
    /// 读取上次合并完成时刻（锁文件内容的毫秒时间戳 UTC）— 从未合并/不可读/**仍在进行中**返回 0
    /// （时间门天然放行，由占锁那一步负责互斥）。
    /// </summary>
    public async Task<long> ReadLastConsolidatedAtAsync(CancellationToken ct = default) {
        var body = await ReadBodyAsync(ct).ConfigureAwait(false);
        return body.State == ConsolidationLockState.Done ? body.TsMs : 0L;
    }

    /// <summary>
    /// 原子占锁 — 成功返回**占锁前的**上次合并时刻（失败时用它回滚），失败返回 null（别人在跑/抢输了）。
    /// <para>三步对齐 TS <c>tryAcquireConsolidationLock</c>：①持锁未过期且 pid 活着 → 让出；
    /// ②否则写入自己的 pid + 当前时刻（<see cref="ConsolidationLockState.Pending"/>）；③写后复读，pid 不是自己说明并发对手后写赢了 → 让出。</para>
    /// <para>TASK159：回收一把「上次被掐断」的 pending 锁时返回的 prior 是 <c>0</c> 而不是它的占锁时刻 ——
    /// 否则整合再失败一次，回滚反而把占锁时刻落成「完成时刻」，把假值变成真值。</para>
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    /// <param name="isProcessAlive">pid 存活判定（缺省用系统进程表；测试注入桩）。</param>
    public async Task<long?> TryAcquireAsync(CancellationToken ct = default, Func<int, bool>? isProcessAlive = null) {
        isProcessAlive ??= DefaultIsProcessAlive;

        var holder = await ReadBodyAsync(ct).ConfigureAwait(false);
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        if (holder.TsMs > 0) {
            var heldMs = nowMs - holder.TsMs;
            if (heldMs < HolderStaleMs && holder.Pid > 0 && isProcessAlive(holder.Pid)) {
                _logger?.LogDebug("[ConsolidationLock] 锁被活进程 {Pid} 持有（{HeldSeconds}s 前），本次让出", holder.Pid, heldMs / 1000);
                return null;
            }

            // 旧格式（pid≤0）不当作持有者：那是 TASK071 的「完成时刻」语义，没有持有者。
            // 抢写后由下面的复核步定胜负，不需要在这里让出。
            _logger?.LogDebug("[ConsolidationLock] 回收过期/无主锁（pid={Pid}，{HeldSeconds}s）", holder.Pid, heldMs / 1000);
        }

        // 只有「完成态」的 ts 才是可回滚的历史值；pending 的 ts 是别人占锁的时刻。
        var prior = holder.State == ConsolidationLockState.Done ? holder.TsMs : 0L;

        await WriteBodyAsync(Environment.ProcessId, nowMs, ConsolidationLockState.Pending, ct).ConfigureAwait(false);

        // 两个抢占者都写 → 后写者赢 pid；输的那个复读发现不是自己，让出。
        var (verifyPid, _, _) = await ReadBodyAsync(ct).ConfigureAwait(false);
        if (verifyPid != Environment.ProcessId) {
            _logger?.LogDebug("[ConsolidationLock] 占锁复核失败（当前 pid={Pid}），本次让出", verifyPid);
            return null;
        }

        return prior;
    }

    /// <summary>
    /// 记录合并完成（当前时刻写入锁文件，状态置 <see cref="ConsolidationLockState.Done"/>）—
    /// 合并成功收尾调用，跨重启持久；此后时间门才算闭。
    /// </summary>
    public Task WriteNowAsync(CancellationToken ct = default) =>
        WriteBodyAsync(Environment.ProcessId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ConsolidationLockState.Done, ct);

    /// <summary>
    /// 回滚锁到先前值 — kill/失败时调用（对齐 TS rollbackConsolidationLock），
    /// 时间门重新放行使 dream 可安全重试；priorMtime≤0 时删除锁文件（从未合并语义）。
    /// <para>回滚后体内**不留自己的 pid**（pid=0）并标记为 <see cref="ConsolidationLockState.Done"/>：
    /// 那是「历史完成时刻」，不是「某人正在跑」。</para>
    /// </summary>
    public async Task RollbackAsync(long priorMtime, CancellationToken ct = default) {
        try {
            if (priorMtime <= 0) {
                if (_fs.FileExists(_lockPath)) {
                    _fs.DeleteFile(_lockPath);
                }

                return;
            }

            await WriteBodyAsync(0, priorMtime, ConsolidationLockState.Done, ct).ConfigureAwait(false);
            _logger?.LogDebug("[ConsolidationLock] 锁已回滚至 {PriorMs}ms", priorMtime);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[ConsolidationLock] 锁回滚失败（时间门可能提前放行）");
        }
    }

    private async Task<LockBody> ReadBodyAsync(CancellationToken ct) {
        try {
            if (!_fs.FileExists(_lockPath)) return new LockBody(0, 0L, ConsolidationLockState.Done);
            var content = await _fs.ReadAllTextAsync(_lockPath, ct).ConfigureAwait(false);
            return ParseBody(content);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[ConsolidationLock] 读取锁文件失败（按从未合并处理）");
            return new LockBody(0, 0L, ConsolidationLockState.Done);
        }
    }

    private async Task WriteBodyAsync(int pid, long tsMs, ConsolidationLockState state, CancellationToken ct) {
        var dir = Path.GetDirectoryName(_lockPath);
        if (!string.IsNullOrEmpty(dir)) {
            Infrastructure.Utils.IO.DirectoryHelper.EnsureDirectoryExists(_fs, dir);
        }

        var body = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "{0}:{1}:{2}",
            pid,
            tsMs,
            state == ConsolidationLockState.Done ? "done" : "pending");
        await _fs.WriteAllTextAsync(_lockPath, body, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 解析锁文件内容 — 三段 <c>{pid}:{tsMs}:{state}</c>；两段（TASK126）与纯数字（TASK071）
    /// 都按 <see cref="ConsolidationLockState.Done"/> 处理；未知状态位保守按
    /// <see cref="ConsolidationLockState.Pending"/>（宁可多整合一次，也不要把没跑完的当成品）。
    /// </summary>
    internal static LockBody ParseBody(string? content) {
        var text = content?.Trim();
        if (string.IsNullOrEmpty(text)) return new LockBody(0, 0L, ConsolidationLockState.Done);

        var separator = text.IndexOf(':');
        if (separator <= 0) {
            return new LockBody(0, long.TryParse(text, out var legacy) && legacy > 0 ? legacy : 0L, ConsolidationLockState.Done);
        }

        var pid = int.TryParse(text.AsSpan(0, separator), out var parsedPid) ? parsedPid : 0;
        var rest = text.AsSpan(separator + 1);
        var stateSeparator = rest.IndexOf(':');

        long ts;
        ConsolidationLockState state;
        if (stateSeparator <= 0) {
            // 两段（TASK126 格式）：只有 pid 与时刻，没有状态位 → 升级前写的都是完成时刻。
            ts = long.TryParse(rest, out var plainTs) && plainTs > 0 ? plainTs : 0L;
            state = ConsolidationLockState.Done;
        } else {
            ts = long.TryParse(rest[..stateSeparator], out var parsedTs) && parsedTs > 0 ? parsedTs : 0L;
            state = rest[(stateSeparator + 1)..].Equals("done", StringComparison.OrdinalIgnoreCase)
                ? ConsolidationLockState.Done
                : ConsolidationLockState.Pending;
        }

        return new LockBody(pid, ts, state);
    }

    private static bool DefaultIsProcessAlive(int pid) {
        if (pid <= 0) return false;
        try {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        } catch (ArgumentException) {
            return false; // 进程不存在
        } catch (InvalidOperationException) {
            return false;
        }
    }
}
