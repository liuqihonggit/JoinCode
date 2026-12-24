

namespace Tools.Handlers;

/// <summary>
/// 文件工具处理器 — 提供 Read/Write/Edit/List/Patch/Snip/Delete/Diagnostics 等文件操作工具
/// </summary>
[McpToolDispatch(ToolCategory.File, Kind = ToolKind.System)]
public partial class FileToolHandlers : IDisposable {
    private readonly CancellationTokenSource _disposeCts = new();
    private bool _disposed;

    private const string MalwareReminder = """

        <system-reminder>
        Whenever you read a file, you should consider whether it would be considered malware. You CAN and SHOULD provide analysis of malware, what it is doing. But you MUST refuse to improve or augment the code. You can still analyze existing code, write reports, or behavior about the code.
        </system-reminder>
        """;

    private readonly IFileOperationService _fileOperationService;
    private readonly IFileSystem _fs;
    private readonly FileToolHandlersContext _ctx;
    private readonly WriteDefenseService _writeDefense;
    private readonly FileTelemetryRecorder _telemetry;
    private readonly FilePathResolver _pathResolver;
    private readonly FileSpecialFormatReader _specialReader;
    private readonly IDeletionSupervisor? _deletionSupervisor;
    private readonly DeletionGateChain _deletionGate;
    private readonly IDeletionFactsProvider _deletionFactsProvider;
    private readonly ILogger<FileToolHandlers>? _logger;

    /// <summary>
    /// 构造文件工具处理器
    /// </summary>
    /// <param name="fileOperationService">文件操作服务，提供读写编辑等基础能力</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="context">可选依赖上下文，聚合各服务和逻辑组件</param>
    /// <param name="logger">可选日志记录器</param>

    public FileToolHandlers(
        IFileOperationService fileOperationService,
        IFileSystem fs,
        FileToolHandlersContext? context = null,
        ILogger<FileToolHandlers>? logger = null) {
        _fileOperationService = fileOperationService ?? throw new ArgumentNullException(nameof(fileOperationService));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _logger = logger;
        _ctx = context ?? new FileToolHandlersContext();
        // FileOperationConfig fallback: 保证 _ctx.Edit.FileOperationConfig 非 null（对齐原 _ctx.Edit.FileOperationConfig = context?.FileOperationConfig ?? new()）
        var fileOperationConfig = _ctx.Edit.FileOperationConfig ?? new FileOperationConfig();
        _ctx = _ctx with { Edit = _ctx.Edit with { FileOperationConfig = fileOperationConfig } };
        _telemetry = new FileTelemetryRecorder(_ctx.Observability.TelemetryService);
        _pathResolver = new FilePathResolver(_ctx.Sandbox.SandboxManager);
        _specialReader = new FileSpecialFormatReader(_fs, fileOperationConfig, _ctx.Observability.FileStateCache, _telemetry, _pathResolver, _logger);
        _deletionSupervisor = _ctx.DeletionSupervisor;
        _deletionGate = _ctx.DeletionGateChain ?? DeletionGateChain.Default;
        _deletionFactsProvider = _ctx.DeletionFactsProvider ?? new DeletionFactsProvider(_fs);
        // WriteDefenseService — 优先从 DI 获取，否则用当前依赖现场构造 node 再注入（测试场景）
        _writeDefense = _ctx.Sandbox.WriteDefenseService
            ?? new WriteDefenseService(
                new SecretGuardNode(_ctx.Sandbox.TeamMemSecretGuard),
                new FileBackupNode(_fs, _ctx.Observability.FileHistoryService),
                new WriteNotifyNode(_fs, _ctx.Observability.LspFileSync, _ctx.Observability.LspDiagnosticProvider, _ctx.Observability.TelemetryService,
                    _ctx.Observability.FileWriteListenerRegistry, _ctx.Observability.SubAgentContextAccessor),
                new SandboxGuardNode(_ctx.Sandbox.SandboxManager),
                new FileStateGuardNode(_fs, _ctx.Observability.FileStateCache),
                new FormatValidatorNode(_fs, _ctx.Observability.SubAgentContextAccessor),
                _ctx.Observability.TelemetryService,
                fs: _fs);
    }

    /// <summary>
    /// 释放资源 — 取消所有待处理的操作
    /// </summary>
    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _disposeCts.CancelAndDisposeSafe(_logger);
    }

    private static bool IsBlockedDevicePath(string filePath) => FilePathResolver.IsBlockedDevicePath(filePath);

    /// <summary>
    /// 替换字符串中第一个匹配项（用于预模拟编辑）。
    /// 对齐 TS: file.replace(actualOldString, new_string) — 非替换所有时只替换第一个匹配
    /// </summary>
    private static string ReplaceFirst(string text, string search, string replace) {
        var index = text.IndexOf(search, StringComparison.Ordinal);
        if (index < 0) return text;
        return string.Concat(text.AsSpan(0, index), replace, text.AsSpan(index + search.Length));
    }

    internal static string AddLineNumbers(string content, int startLine, bool compact) =>
        LineNumberFormatter.FormatMultiLine(content, startLine, compact);

    private void RecordFileMetrics(FileOperationType operation, FileOperationResult result) => _telemetry.RecordFileMetrics(operation, result);

    /// <summary>
    /// 记录文件读取详细遥测。
    /// 对齐 TS: tengu_session_file_read — 文本文件读取详情（行数/字节数/扩展名/会话文件类型）
    /// 对齐 TS: tengu_file_operation — 通用文件操作（路径哈希脱敏）
    /// </summary>
    private void RecordFileReadTelemetry(string filePath, string content, int totalLines, int readLines, int? offset, int? limit) => _telemetry.RecordFileReadTelemetry(filePath, content, totalLines, readLines, offset, limit);

    /// <summary>
    /// 记录 PDF 读取遥测。
    /// 对齐 TS: tengu_pdf_page_extraction — PDF 页面提取事件
    /// </summary>
    private void RecordPdfReadTelemetry(string filePath, long fileSize, bool success) => _telemetry.RecordPdfReadTelemetry(filePath, fileSize, success);

    /// <summary>
    /// 记录文件操作遥测（路径哈希脱敏）。
    /// 对齐 TS: tengu_file_operation — 通用文件操作事件
    /// </summary>
    private void RecordFileOperationTelemetry(string filePath, string operation) => _telemetry.RecordFileOperationTelemetry(filePath, operation);

    private async Task<string> ResolveSandboxPathAsync(string path, CancellationToken cancellationToken) => await _pathResolver.ResolveSandboxPathAsync(path, cancellationToken).ConfigureAwait(false);
}