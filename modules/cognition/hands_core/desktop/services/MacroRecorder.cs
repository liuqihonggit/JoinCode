namespace JoinCode.Hands.Desktop;

/// <summary>
/// 宏录制 JSON 序列化上下文 — AOT 兼容的源码生成器
/// </summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(Macro))]
[JsonSerializable(typeof(List<DesktopOperation>))]
internal sealed partial class MacroJsonContext : JsonSerializerContext;

/// <summary>
/// 宏录制器 — 录制/回放/保存/加载桌面操作序列（PRD S-02/S-03）
/// API 级录制：在 IDesktopInputService 执行操作时自动记录，无需全局钩子
/// </summary>
public sealed partial class MacroRecorder : ServiceEntity, IMacroRecorder {
    private readonly IDesktopInputService _input;
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<MacroRecorder>? _logger;

    private record RecordingState(bool IsRecording, string MacroName, ImmutableList<DesktopOperation> Operations);
    private RecordingState _state = new(false, string.Empty, ImmutableList<DesktopOperation>.Empty);

    /// <summary>构造宏录制器实例。</summary>
    /// <param name="input">桌面输入服务，回放时用于执行实际鼠标键盘操作。</param>
    /// <param name="fileSystem">文件系统抽象，用于保存与加载宏文件。</param>
    /// <param name="logger">可选的日志记录器，传入 null 时静默运行。</param>
    public MacroRecorder(IDesktopInputService input, IFileSystem fileSystem, ILogger<MacroRecorder>? logger = null) {
        _input = input;
        _fileSystem = fileSystem;
        _logger = logger;
    }

    /// <summary>是否正在录制</summary>
    public bool IsRecording => Volatile.Read(ref _state).IsRecording;

    /// <summary>开始录制（清空之前的录制内容）</summary>
    public void StartRecording(string macroName) {
        ArgumentException.ThrowIfNullOrWhiteSpace(macroName);
        Interlocked.Exchange(ref _state, new RecordingState(true, macroName, ImmutableList<DesktopOperation>.Empty));
        _logger?.LogInformation("开始录制宏: {Name}", macroName);
    }

    /// <summary>停止录制并返回宏</summary>
    public Macro StopRecording() {
        var current = Interlocked.Exchange(ref _state, new RecordingState(false, string.Empty, ImmutableList<DesktopOperation>.Empty));
        var macro = new Macro(current.MacroName, current.Operations.ToArray(), DateTimeOffset.UtcNow);
        _logger?.LogInformation("停止录制宏: {Name}, 共 {Count} 步", macro.Name, macro.Operations.Count);
        return macro;
    }

    /// <summary>记录一个操作（仅在录制状态下有效）</summary>
    public void RecordOperation(DesktopOperation operation) {
        ArgumentNullException.ThrowIfNull(operation);
        ImmutableInterlocked.Update(ref _state, s => s.IsRecording ? s with { Operations = s.Operations.Add(operation) } : s);
    }

    /// <summary>回放宏 — 按顺序执行操作序列</summary>
    public async Task<MacroPlaybackResult> PlayAsync(Macro macro, int speedMultiplier = 1, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(macro);
        cancellationToken.ThrowIfCancellationRequested();

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var delayMs = speedMultiplier <= 0 ? 0 : 500 / speedMultiplier;
        var succeeded = 0;
        var failed = 0;

        _logger?.LogInformation("开始回放宏: {Name}, 共 {Count} 步, 加速 {Speed}x", macro.Name, macro.Operations.Count, speedMultiplier);

        foreach (var op in macro.Operations) {
            cancellationToken.ThrowIfCancellationRequested();

            var result = await ExecuteOperationAsync(op, cancellationToken).ConfigureAwait(false);
            if (result) succeeded++; else failed++;

            if (delayMs > 0)
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
        }

        stopwatch.Stop();
        _logger?.LogInformation("回放完成: {Succeeded} 成功, {Failed} 失败, 耗时 {Elapsed}ms", succeeded, failed, stopwatch.ElapsedMilliseconds);

        return new MacroPlaybackResult(macro.Operations.Count, succeeded, failed, stopwatch.Elapsed);
    }

    /// <summary>异步保存宏到文件（JSON）</summary>
    public async Task SaveMacroAsync(Macro macro, string filePath) {
        ArgumentNullException.ThrowIfNull(macro);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var json = RelaxedJsonSerializer.Serialize(macro, MacroJsonContext.Default);
        await _fileSystem.WriteAllText(filePath, json).ConfigureAwait(false);
        _logger?.LogInformation("保存宏到: {Path}", filePath);
    }

    /// <summary>从文件加载宏</summary>
    public async Task<Macro> LoadMacroAsync(string filePath) {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var json = await _fileSystem.ReadAllText(filePath).ConfigureAwait(false);
        var macro = RelaxedJsonSerializer.Deserialize(json, MacroJsonContext.Default.Macro)
            ?? throw new InvalidOperationException("宏文件解析失败");
        _logger?.LogInformation("加载宏: {Name}, 共 {Count} 步", macro.Name, macro.Operations.Count);
        return macro;
    }

    internal async Task<bool> ExecuteOperationAsync(DesktopOperation op, CancellationToken ct) {
        try {
            DesktopOperation result;
            switch (op.Kind) {
                case DesktopOperationKind.Click:
                result = await _input.ClickAsync(op.X, op.Y, op.MouseAction ?? MouseAction.Click, KeyModifier.None, ct).ConfigureAwait(false);
                return result.Succeeded;

                case DesktopOperationKind.KeyPress:
                result = await _input.KeyPressAsync(op.X, op.Modifiers ?? KeyModifier.None, repeat: 1, ct).ConfigureAwait(false);
                return result.Succeeded;

                case DesktopOperationKind.KeyHold:
                result = await _input.KeyHoldAsync(op.X, ParseHoldMs(op.Text), op.Modifiers ?? KeyModifier.None, ct).ConfigureAwait(false);
                return result.Succeeded;

                case DesktopOperationKind.TypeText:
                result = await _input.TypeTextAsync(op.Text ?? string.Empty, ct).ConfigureAwait(false);
                return result.Succeeded;

                case DesktopOperationKind.Move:
                result = await _input.MoveToAsync(op.X, op.Y, ct).ConfigureAwait(false);
                return result.Succeeded;

                default:
                _logger?.LogDebug("跳过不支持回放的操作类型: {Kind}", op.Kind);
                return true;
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "回放操作失败: {Kind}", op.Kind);
            return false;
        }
    }

    /// <summary>从 KeyHold 操作的 Text（格式 VK_XX/NNNms）解析时长，失败回退默认 100ms。</summary>
    private static int ParseHoldMs(string? text) {
        if (string.IsNullOrEmpty(text)) return 100;
        var slash = text.LastIndexOf('/');
        if (slash < 0 || slash >= text.Length - 1) return 100;
        var suffix = text.AsSpan(slash + 1);
        if (suffix.EndsWith("ms", StringComparison.Ordinal)) suffix = suffix[..^2];
        return int.TryParse(suffix, out var ms) && ms >= 1 ? ms : 100;
    }

    /// <inheritdoc />
    public override void Dispose() {
        base.Dispose();
    }
}