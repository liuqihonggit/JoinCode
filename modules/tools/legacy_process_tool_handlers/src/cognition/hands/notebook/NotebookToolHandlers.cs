namespace Services.Notebook.ToolHandlers;

/// <summary>
/// Jupyter Notebook (.ipynb) 文件级工具处理器 — 提供编辑（NotebookEdit）、创建（NotebookCreate）、
/// 读取（NotebookRead）三个 MCP 工具能力，并集成权限校验、Read-before-Edit 校验、
/// 并发修改检测、团队密钥检测与写前备份等防御链。
/// 单元格级操作（Add/Delete/Move/ChangeType/ClearOutputs/GetCell）见 <see cref="NotebookCellOperations"/>。
/// 诊断消息构建见 <see cref="NotebookDiagnostics"/>。
/// </summary>
[McpToolDispatch(ToolCategory.Notebook, Optional = true)]
public class NotebookToolHandlers {
    private readonly INotebookService _notebookService;
    private readonly IFileOperationService _fileOperationService;
    private readonly IFileStateCache _fileStateCache;
    private readonly IFileSystem _fs;
    private readonly IToolPermissionManager? _permissionManager;
    private readonly WriteDefenseService? _writeDefense;

    /// <summary>
    /// 构造 Notebook 工具处理器。
    /// </summary>
    /// <param name="notebookService">Notebook 服务（加载/保存/单元格操作）。</param>
    /// <param name="fileOperationService">文件操作服务（读取/写入/元数据）。</param>
    /// <param name="fileStateCache">文件状态缓存（Read-before-Edit 校验）。</param>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="permissionManager">权限管理器（可选，Plan 模式拦截）。</param>
    /// <param name="writeDefense">写入防御服务（可选，团队密钥检测与写前备份）。</param>
    public NotebookToolHandlers(INotebookService notebookService, IFileOperationService fileOperationService, IFileStateCache fileStateCache, IFileSystem fs, IToolPermissionManager? permissionManager = null, WriteDefenseService? writeDefense = null) {
        _notebookService = notebookService ?? throw new ArgumentNullException(nameof(notebookService));
        _fileOperationService = fileOperationService ?? throw new ArgumentNullException(nameof(fileOperationService));
        _fileStateCache = fileStateCache ?? throw new ArgumentNullException(nameof(fileStateCache));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _permissionManager = permissionManager;
        _writeDefense = writeDefense;
    }

    /// <summary>
    /// 替换、插入或删除 Jupyter notebook 中指定单元格的内容。
    /// </summary>
    /// <param name="notebook_path">Jupyter notebook 文件的绝对路径。</param>
    /// <param name="new_source">单元格的新源内容。</param>
    /// <param name="cell_id">目标单元格 ID（insert 模式可选，其余模式必填）。</param>
    /// <param name="cell_type">单元格类型 code 或 markdown（insert 模式必填）。</param>
    /// <param name="edit_mode">编辑模式：replace、insert 或 delete（默认 replace）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>工具执行结果。</returns>
    [McpTool(NotebookToolNameEnumConstants.NotebookEdit, "Replace the contents of a specific cell in a Jupyter notebook (.ipynb)", "notebook")]
    public async Task<ToolResult> NotebookEditAsync(
        [McpToolParameter("The absolute path to the Jupyter notebook file to edit")] string notebook_path,
        [McpToolParameter("The new source for the cell")] string new_source,
        [McpToolParameter("The ID of the cell to edit (optional for insert mode)", Required = false)] string? cell_id = null,
        [McpToolParameter("The type of the cell: code or markdown (required for insert)", Required = false)] string? cell_type = null,
        [McpToolParameter("The type of edit: replace, insert, or delete (default: replace)", Required = false)] string? edit_mode = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(notebook_path)) {
            return BuildDiagnosticFailure(NotebookDiagnostics.BuildNotebookPathEmptyDiagnostic());
        }

        notebook_path = NormalizeNotebookPath(notebook_path);
        if (ValidateNotebookPath(notebook_path) is { } validationError) {
            return validationError;
        }

        var (mode, modeError) = ResolveNotebookEditMode(edit_mode, cell_type, cell_id is { } rawMode ? CellId.From(rawMode) : null);
        if (modeError is not null) {
            return modeError;
        }

        if (await CheckNotebookPlanModeAsync(cancellationToken).ConfigureAwait(false) is { } permissionError) {
            return permissionError;
        }
        if (await EnsureNotebookReadableAsync(notebook_path, cancellationToken).ConfigureAwait(false) is { } readError) {
            return readError;
        }

        var loadError = await LoadNotebookForEditAsync(notebook_path, cancellationToken).ConfigureAwait(false);
        if (loadError.Error is { } loadFailure) {
            return loadFailure;
        }
        if (loadError.Notebook is null) {
            return BuildDiagnosticFailure(NotebookDiagnostics.BuildNotebookInvalidJsonDiagnostic());
        }
        var notebook = loadError.Notebook;

        var (cellIndex, cellError) = ResolveNotebookCellIndex(notebook, cell_id is { } rawCell ? CellId.From(rawCell) : null);
        if (cellError is not null) {
            return cellError;
        }
        if (mode == NotebookEditMode.Insert)
            cellIndex += 1;
        if (mode == NotebookEditMode.Replace && cellIndex == notebook.Cells.Count) {
            mode = NotebookEditMode.Insert;
            cell_type ??= NotebookCellTypeEnumConstants.Code;
        }

        if (ApplyNotebookCellOperation(notebook, mode, cellIndex, new_source, cell_type, out var updatedNotebook) is { } operationError) {
            return operationError;
        }
        notebook = updatedNotebook;

        if (await CheckNotebookWriteDefenseAsync(notebook_path, new_source, cancellationToken).ConfigureAwait(false) is { } defenseRejection) {
            return defenseRejection;
        }

        var saved = await _notebookService.SaveAsync(notebook_path, notebook, cancellationToken).ConfigureAwait(false);
        if (!saved) {
            return BuildDiagnosticFailure(NotebookDiagnostics.BuildSaveNotebookFailedDiagnostic());
        }

        UpdateNotebookReadCache(notebook_path);
        _writeDefense?.NotifyWriteComplete(notebook_path, null, "notebook-edit", FileOperationType.Edit);
        return ToolResultBuilder.Success().WithText(BuildNotebookEditOutput(mode, cell_id is { } rawOut ? CellId.From(rawOut) : null, cellIndex, new_source)).Build();
    }

    private static ToolResult BuildDiagnosticFailure(ToolDiagnostic diag) {
        return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
    }

    private static string NormalizeNotebookPath(string notebookPath) {
        return Path.IsPathRooted(notebookPath) ? notebookPath : Path.GetFullPath(notebookPath);
    }

    private static ToolResult? ValidateNotebookPath(string notebookPath) {
        // 对齐 TS validateInput: UNC 路径安全检查，防止 NTLM 凭据泄露
        if (notebookPath.StartsWith(@"\\", StringComparison.Ordinal) ||
            (notebookPath.Length >= 2 && notebookPath[0] == '/' && notebookPath[1] == '/')) {
            return BuildDiagnosticFailure(NotebookDiagnostics.BuildUncPathNotAllowedDiagnostic());
        }
        if (!notebookPath.EndsWith(".ipynb", StringComparison.OrdinalIgnoreCase)) {
            return BuildDiagnosticFailure(NotebookDiagnostics.BuildNotIpynbFileDiagnostic());
        }
        return null;
    }

    private static (NotebookEditMode Mode, ToolResult? Error) ResolveNotebookEditMode(string? editMode, string? cellType, CellId? cellId) {
        var modeStr = editMode ?? NotebookEditModeEnumConstants.Replace;
        var mode = NotebookEditModeExtensions.FromValue(modeStr) ?? NotebookEditMode.Replace;
        if (!NotebookEditModeExtensions.IsDefined(mode)) {
            return (mode, BuildDiagnosticFailure(NotebookDiagnostics.BuildEditModeInvalidDiagnostic()));
        }
        if (mode == NotebookEditMode.Insert && string.IsNullOrWhiteSpace(cellType)) {
            return (mode, BuildDiagnosticFailure(NotebookDiagnostics.BuildCellTypeRequiredForInsertDiagnostic()));
        }
        if (mode != NotebookEditMode.Insert && string.IsNullOrWhiteSpace(cellId?.Value)) {
            return (mode, BuildDiagnosticFailure(NotebookDiagnostics.BuildCellIdRequiredDiagnostic()));
        }
        return (mode, null);
    }

    private async Task<ToolResult?> CheckNotebookPlanModeAsync(CancellationToken cancellationToken) {
        // 对齐 TS checkPermissions: Plan 模式下写入操作需要确认
        if (_permissionManager == null) {
            return null;
        }
        var currentMode = await _permissionManager.GetCurrentModeAsync(cancellationToken).ConfigureAwait(false);
        return currentMode == PermissionMode.Plan
            ? BuildDiagnosticFailure(NotebookDiagnostics.BuildPlanModeForbiddenDiagnostic())
            : null;
    }

    private async Task<ToolResult?> EnsureNotebookReadableAsync(string notebookPath, CancellationToken cancellationToken) {
        // Read-before-Edit 校验：跨进程时 FileStateCache 不共享，自动读取文件并记录
        if (!_fileStateCache.HasBeenRead(notebookPath) && _fs.FileExists(notebookPath)) {
            var autoReadResult = await _fileOperationService.ReadFileAsync(notebookPath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (autoReadResult.Success) {
                var autoReadMs = new DateTimeOffset(_fs.GetLastWriteTimeUtc(notebookPath)).ToUnixTimeMilliseconds();
                _fileStateCache.RecordRead(notebookPath, autoReadResult.Content, autoReadMs);
            }
        }

        // 并发修改检测：检查文件是否在读取后被外部修改
        var readTimestamp = _fileStateCache.GetReadTimestampMs(notebookPath);
        if (!readTimestamp.HasValue || !_fs.FileExists(notebookPath)) {
            return null;
        }
        var lastWriteMs = new DateTimeOffset(_fs.GetLastWriteTimeUtc(notebookPath)).ToUnixTimeMilliseconds();
        if (lastWriteMs <= readTimestamp.Value + 1000) {
            return null;
        }
        var diag = NotebookDiagnostics.BuildFileModifiedSinceReadDiagnostic(notebookPath, lastWriteMs, readTimestamp.Value);
        return BuildDiagnosticFailure(diag);
    }

    private async Task<(NotebookDocument? Notebook, ToolResult? Error)> LoadNotebookForEditAsync(string notebookPath, CancellationToken cancellationToken) {
        var fileResult = await _fileOperationService.ReadFileAsync(notebookPath, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!fileResult.Success) {
            return (null, ToolResultBuilder.Error().WithText($"Notebook file does not exist: {notebookPath}")
                .WithDiagnostic(ToolDiagnostic.Create("FileNotFound", $"Notebook file does not exist: {notebookPath}",
                    [new DiagnosticDetail("filePath", notebookPath)],
                    [$"检查路径拼写、大小写，或使用 {FileToolNameEnumConstants.FileRead} 工具确认文件是否存在。"])).Build());
        }
        var notebook = await _notebookService.LoadAsync(notebookPath, cancellationToken).ConfigureAwait(false);
        if (notebook == null) {
            return (null, BuildDiagnosticFailure(NotebookDiagnostics.BuildNotebookInvalidJsonDiagnostic()));
        }
        return (notebook, null);
    }

    private static (int Index, ToolResult? Error) ResolveNotebookCellIndex(NotebookDocument notebook, CellId? cellId) {
        if (cellId is null || string.IsNullOrWhiteSpace(cellId.Value.Value)) {
            return (0, null);
        }
        var cellIndex = ResolveCellIndex(notebook, cellId ?? CellId.Empty);
        if (cellIndex >= 0) {
            return (cellIndex, null);
        }
        var cellMsg = NotebookDiagnostics.BuildCellNotFoundMessage(notebook, cellId ?? CellId.Empty);
        var error = ToolResultBuilder.Error().WithText(cellMsg)
            .WithDiagnostic(ToolDiagnostic.Create("CellNotFound", cellMsg,
                [new DiagnosticDetail("cellId", cellId.GetValueOrDefault().Value), new DiagnosticDetail("cellCount", notebook.Cells.Count.ToString())],
                ["cell_id 支持三种格式 — 自定义 ID、\"cell-N\" 格式、数字索引。"])).Build();
        return (-1, error);
    }

    private ToolResult? ApplyNotebookCellOperation(NotebookDocument notebook, NotebookEditMode mode, int cellIndex, string newSource, string? cellType, out NotebookDocument updatedNotebook) {
        updatedNotebook = notebook;
        if (mode == NotebookEditMode.Delete) {
            var deleteResult = _notebookService.DeleteCell(notebook, cellIndex);
            if (!deleteResult.Success) {
                return BuildDiagnosticFailure(NotebookDiagnostics.BuildCellOperationFailedDiagnostic("DeleteCell", deleteResult.ErrorMessage, "Failed to delete cell"));
            }
            updatedNotebook = deleteResult.GetNotebook();
            return null;
        }
        if (mode == NotebookEditMode.Insert) {
            var ct = NotebookCellTypeExtensions.FromValue(cellType) ?? NotebookCellType.Code;
            var addResult = _notebookService.AddCell(notebook, ct, newSource, cellIndex);
            if (!addResult.Success) {
                return BuildDiagnosticFailure(NotebookDiagnostics.BuildCellOperationFailedDiagnostic("InsertCell", addResult.ErrorMessage, "Failed to insert cell"));
            }
            updatedNotebook = addResult.GetNotebook();
            return null;
        }
        // 对齐 TS: replace 模式下支持修改 cell_type
        var editResult = _notebookService.EditCell(notebook, cellIndex, newSource, cellType);
        if (!editResult.Success) {
            return BuildDiagnosticFailure(NotebookDiagnostics.BuildCellOperationFailedDiagnostic("EditCell", editResult.ErrorMessage, "Failed to edit cell"));
        }
        updatedNotebook = editResult.GetNotebook();
        return null;
    }

    private async Task<ToolResult?> CheckNotebookWriteDefenseAsync(string notebookPath, string newSource, CancellationToken cancellationToken) {
        // 团队密钥检测 + 写前备份 — 对齐 FileWriteTool/FileEditTool 防御链
        if (_writeDefense is null) {
            return null;
        }
        var safety = await _writeDefense
            .Begin(notebookPath, newSource, FileOperationType.Edit, "notebook-editing")
            .Then(_writeDefense.CheckTeamMemSecrets)
            .Then(_writeDefense.BackupBeforeWriteAsync)
            .ExecuteAsync(cancellationToken).ConfigureAwait(false);
        return safety.Rejection;
    }

    private void UpdateNotebookReadCache(string notebookPath) {
        if (!_fs.FileExists(notebookPath)) {
            return;
        }
        var postWriteMs = new DateTimeOffset(_fs.GetLastWriteTimeUtc(notebookPath)).ToUnixTimeMilliseconds();
        _fileStateCache.RecordRead(notebookPath, "", postWriteMs);
    }

    private static string BuildNotebookEditOutput(NotebookEditMode mode, CellId? cellId, int cellIndex, string newSource) {
        return mode switch {
            NotebookEditMode.Replace => $"Updated cell {cellId?.Value ?? cellIndex.ToString()} with {newSource}",
            NotebookEditMode.Insert => $"Inserted cell {cellId?.Value ?? cellIndex.ToString()} with {newSource}",
            NotebookEditMode.Delete => $"Deleted cell {cellId?.Value ?? cellIndex.ToString()}",
            _ => "Unknown edit mode"
        };
    }

    private static int ResolveCellIndex(NotebookDocument notebook, CellId cellId) {
        for (var i = 0; i < notebook.Cells.Count; i++) {
            if (notebook.Cells[i].Id == cellId.Value)
                return i;
        }

        if (cellId.Value.StartsWith("cell-", StringComparison.OrdinalIgnoreCase) && int.TryParse(cellId.Value.AsSpan(5), out var idx)) {
            if (idx >= 0 && idx < notebook.Cells.Count)
                return idx;
        }

        if (int.TryParse(cellId.Value, out var numericIdx)) {
            if (numericIdx >= 0 && numericIdx < notebook.Cells.Count)
                return numericIdx;
        }

        return -1;
    }

    /// <summary>
    /// 创建新的 Jupyter Notebook 文件。
    /// </summary>
    /// <param name="file_path">文件路径（若不以 .ipynb 结尾则自动追加）。</param>
    /// <param name="kernel_name">内核名称（如 python3，可选）。</param>
    /// <param name="language">编程语言（如 python，可选）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>工具执行结果。</returns>
    [McpTool(NotebookToolNameEnumConstants.NotebookCreate, "Create a new Jupyter Notebook file", "notebook")]
    public async Task<ToolResult> NotebookCreateAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Kernel name (e.g. python3)", Required = false)] string? kernel_name = null,
        [McpToolParameter("Programming language (e.g. python)", Required = false)] string? language = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(file_path)) {
            var diag = NotebookDiagnostics.BuildFilePathEmptyDiagnostic();
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        if (!file_path.EndsWith(".ipynb", StringComparison.OrdinalIgnoreCase)) {
            file_path += ".ipynb";
        }

        var fileResult = await _fileOperationService.ReadFileAsync(file_path, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (fileResult.Success) {
            var diag = NotebookDiagnostics.BuildFileAlreadyExistsDiagnostic(file_path);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var notebook = _notebookService.Create(kernel_name, language);
        var saved = await _notebookService.SaveAsync(file_path, notebook, cancellationToken).ConfigureAwait(false);

        if (!saved) {
            var diag = NotebookDiagnostics.BuildNotebookSaveFailedDiagnostic();
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = new System.Text.StringBuilder();
        response.AppendLine($"{StatusSymbol.Tick.ToValue()} {L.T(StringKey.NotebookCreatedSuccess)}");
        response.AppendLine(L.T(StringKey.NotebookPathLabel, file_path));
        response.AppendLine(L.T(StringKey.NotebookFormatVersion, notebook.NbFormat, notebook.NbFormatMinor));

        if (notebook.Metadata.KernelSpec != null) {
            response.AppendLine(L.T(StringKey.NotebookKernelLabel, notebook.Metadata.KernelSpec.DisplayName));
        }

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 加载并查看Notebook
    /// </summary>
    /// <param name="file_path">Notebook 文件路径。</param>
    /// <param name="show_content">是否显示各单元格的完整内容（默认 false）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>工具执行结果。</returns>
    [McpTool(NotebookToolNameEnumConstants.NotebookRead, "Read a Jupyter Notebook file", "notebook", ConcurrencySafe = true)]
    public async Task<ToolResult> NotebookReadAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Whether to show cell contents", Required = false, DefaultValue = "false")] bool? show_content = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(file_path)) {
            var diag = NotebookDiagnostics.BuildFilePathEmptyDiagnostic();
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var fileResult = await _fileOperationService.ReadFileAsync(file_path, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!fileResult.Success) {
            var diag = NotebookDiagnostics.BuildFileNotExistDiagnostic(file_path);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        // 对齐 TS: 读取后记录到 FileStateCache，确保后续 Edit 的 Read-before-Edit 检查能通过
        if (_fs.FileExists(file_path)) {
            var readMs = new DateTimeOffset(_fs.GetLastWriteTimeUtc(file_path)).ToUnixTimeMilliseconds();
            _fileStateCache.RecordRead(file_path, fileResult.Content, readMs);
        }

        var notebook = await _notebookService.LoadAsync(file_path, cancellationToken).ConfigureAwait(false);

        if (notebook == null) {
            var diag = NotebookDiagnostics.BuildNotebookParseFailedDiagnostic();
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = BuildNotebookReadResponse(notebook, file_path, show_content == true);
        return ToolResultBuilder.Success().WithText(response).Build();
    }

    private string BuildNotebookReadResponse(NotebookDocument notebook, string filePath, bool showContent) {
        var response = new System.Text.StringBuilder();
        response.AppendLine(L.T(StringKey.NotebookInfoHeader));
        response.AppendLine(L.T(StringKey.NotebookPathLabel, filePath));
        response.AppendLine(L.T(StringKey.NotebookFormatVersion, notebook.NbFormat, notebook.NbFormatMinor));
        response.AppendLine(L.T(StringKey.NotebookTotalCells, notebook.CellCount));
        response.AppendLine(L.T(StringKey.NotebookCodeCells, notebook.GetCodeCellCount()));
        response.AppendLine(L.T(StringKey.NotebookMarkdownCells, notebook.GetMarkdownCellCount()));

        if (notebook.Metadata.KernelSpec != null) {
            response.AppendLine(L.T(StringKey.NotebookKernelLabel, $"{notebook.Metadata.KernelSpec.DisplayName} ({notebook.Metadata.KernelSpec.Language})"));
        }

        response.AppendLine();
        response.AppendLine($"{ObjectSymbol.List.ToValue()} {L.T(StringKey.NotebookCellListHeader)}");

        var cells = _notebookService.ListCells(notebook);
        response.Append(string.Join(Environment.NewLine,
            cells.Select(c =>
                $"{c.Type switch { NotebookCellType.Code => ObjectSymbol.DiamondFilled.ToValue(), NotebookCellType.Markdown => ObjectSymbol.Pencil.ToValue(), _ => ObjectSymbol.File.ToValue() }} [{c.Index}] {c.Type,-10} {c.Preview}")));
        response.AppendLine();

        if (!showContent || cells.Count == 0) return response.ToString();

        response.AppendLine();
        response.AppendLine($"{ObjectSymbol.File.ToValue()} {L.T(StringKey.NotebookCellContentHeader)}");
        response.AppendLine();

        for (var i = 0; i < notebook.Cells.Count; i++) {
            var cell = notebook.Cells[i];
            response.AppendLine(L.T(StringKey.NotebookCellSeparator, i, cell.Type));
            response.AppendLine(cell.SourceText);
            response.AppendLine();
        }

        return response.ToString();
    }
}
