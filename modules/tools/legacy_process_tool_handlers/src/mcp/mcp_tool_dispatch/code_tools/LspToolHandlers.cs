
namespace Services.Lsp.ToolHandlers;

/// <summary>
/// LSP工具处理器 - 提供语言服务器协议功能
/// </summary>
[McpToolDispatch(ToolCategory.Lsp, Optional = true)]
public class LspToolHandlers {
    private readonly ILspService _lspService;
    private readonly IFileOperationService _fileOperationService;
    private readonly IGitCommandRunner _gitRunner;
    private readonly ILogger<LspToolHandlers>? _logger;

    /// <summary>
    /// 初始化 <see cref="LspToolHandlers"/> 实例
    /// </summary>
    /// <param name="lspService">LSP 服务</param>
    /// <param name="fileOperationService">文件操作服务</param>
    /// <param name="gitRunner">Git 命令执行器</param>
    /// <param name="logger">日志记录器（可选）</param>
    public LspToolHandlers(ILspService lspService, IFileOperationService fileOperationService, IGitCommandRunner gitRunner, ILogger<LspToolHandlers>? logger = null) {
        _lspService = lspService ?? throw new ArgumentNullException(nameof(lspService));
        _fileOperationService = fileOperationService ?? throw new ArgumentNullException(nameof(fileOperationService));
        _gitRunner = gitRunner ?? throw new ArgumentNullException(nameof(gitRunner));
        _logger = logger;
    }

    /// <summary>
    /// 跳转到定义
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspGotoDefinition, "Go to symbol definition location", "lsp")]
    public async Task<ToolResult> LspGotoDefinitionAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Line number (1-based, consistent with editor)")] int line,
        [McpToolParameter("Character position (1-based, consistent with editor)")] int character,
        CancellationToken cancellationToken = default) {
        return await ValidateFileAndExecuteAsync(file_path, async () => {
            var locations = await _lspService.GotoDefinitionAsync(file_path, line - 1, character - 1, cancellationToken).ConfigureAwait(false);

            locations = await FilterLocationsGitIgnoredAsync(locations).ConfigureAwait(false);

            if (locations.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoDefinitionFound)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.FoundDefinitionsCount, locations.Count));
            response.AppendLine();

            for (var i = 0; i < locations.Count; i++) {
                var loc = locations[i];
                var fileUri = loc.Uri;
                var filePath = UriToFilePath(fileUri);

                response.AppendLine($"{i + 1}. {filePath}");
                response.AppendLine($"   {L.T(StringKey.LabelRowCol, loc.Range.Start.Line + 1, loc.Range.Start.Character + 1)}");
                response.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 查找引用
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspFindReferences, "Find all references to a symbol", "lsp")]
    public async Task<ToolResult> LspFindReferencesAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Line number (1-based, consistent with editor)")] int line,
        [McpToolParameter("Character position (1-based, consistent with editor)")] int character,
        CancellationToken cancellationToken = default) {
        return await ValidateFileAndExecuteAsync(file_path, async () => {
            var locations = await _lspService.FindReferencesAsync(file_path, line - 1, character - 1, cancellationToken).ConfigureAwait(false);

            locations = await FilterLocationsGitIgnoredAsync(locations).ConfigureAwait(false);

            if (locations.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoReferencesFound)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.FoundReferencesCountLsp, locations.Count));
            response.AppendLine();

            var grouped = locations.GroupBy(l => l.Uri);

            foreach (var group in grouped) {
                var fileUri = group.Key;
                var path = UriToFilePath(fileUri);

                response.AppendLine($"{ObjectSymbol.File.ToValue()} {path}");

                foreach (var loc in group.OrderBy(l => l.Range.Start.Line)) {
                    response.AppendLine($"   {L.T(StringKey.LabelRowColShort, loc.Range.Start.Line + 1, loc.Range.Start.Character + 1)}");
                }

                response.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 悬停提示
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspHover, "Get hover information", "lsp")]
    public async Task<ToolResult> LspHoverAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Line number (1-based, consistent with editor)")] int line,
        [McpToolParameter("Character position (1-based, consistent with editor)")] int character,
        CancellationToken cancellationToken = default) {
        return await ValidateFileAndExecuteAsync(file_path, async () => {
            var hover = await _lspService.HoverAsync(file_path, line - 1, character - 1, cancellationToken).ConfigureAwait(false);

            if (hover?.Contents == null) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoHoverInfo)).Build();
            }

            var content = FormatHoverContents(hover.Contents);

            var response = new System.Text.StringBuilder();
            response.AppendLine($"{ObjectSymbol.DiamondFilled.ToValue()} {L.T(StringKey.HoverInfo)}");
            response.AppendLine();
            response.AppendLine(content);

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 代码补全
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspCompletion, "Get code completion suggestions", "lsp")]
    public async Task<ToolResult> LspCompletionAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Line number (1-based, consistent with editor)")] int line,
        [McpToolParameter("Character position (1-based, consistent with editor)")] int character,
        CancellationToken cancellationToken = default) {
        return await ValidateFileAndExecuteAsync(file_path, async () => {
            var completions = await _lspService.GetCompletionsAsync(file_path, line - 1, character - 1, cancellationToken).ConfigureAwait(false);

            if (completions.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoCompletionSuggestions)).Build();
            }

            var maxCompletions = FeatureFlagCatalog.GetInt("LspToolHandlers.MaxCompletionSuggestions");
            var maxDocumentationChars = FeatureFlagCatalog.GetInt("LspToolHandlers.MaxDocumentationChars");
            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.FoundCompletionCount, completions.Count));
            response.AppendLine();

            for (var i = 0; i < Math.Min(completions.Count, maxCompletions); i++) {
                var item = completions[i];
                var kindIcon = GetCompletionKindIcon(item.Kind);

                response.AppendLine($"{i + 1}. {kindIcon} {item.Label}");

                if (!string.IsNullOrEmpty(item.Detail)) {
                    response.AppendLine($"   {L.T(StringKey.LabelDetail, item.Detail)}");
                }

                if (item.Documentation != null) {
                    var doc = FormatDocumentation(item.Documentation);
                    if (!string.IsNullOrEmpty(doc)) {
                        response.AppendLine($"   {L.T(StringKey.LabelDocumentation, doc[..Math.Min(maxDocumentationChars, doc.Length)])}");
                    }
                }

                response.AppendLine();
            }

            if (completions.Count > maxCompletions) {
                response.AppendLine(L.T(StringKey.MoreSuggestions, completions.Count - maxCompletions));
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 文档符号
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspDocumentSymbols, "Get document symbol list", "lsp")]
    public async Task<ToolResult> LspDocumentSymbolsAsync(
        [McpToolParameter("File path")] string file_path,
        CancellationToken cancellationToken = default) {
        return await ValidateFileAndExecuteAsync(file_path, async () => {
            var symbols = await _lspService.GetDocumentSymbolsAsync(file_path, cancellationToken).ConfigureAwait(false);

            if (symbols.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoDocumentSymbols)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine($"{ObjectSymbol.List.ToValue()} {L.T(StringKey.DocumentSymbolsList, symbols.Count)}");
            response.AppendLine();

            foreach (var symbol in symbols) {
                FormatSymbol(response, symbol, 0);
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 工作区符号搜索
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspWorkspaceSymbol, "Search symbols in workspace", "lsp")]
    public async Task<ToolResult> LspWorkspaceSymbolAsync(
        [McpToolParameter("Search query")] string query,
        [McpToolParameter("Workspace path (file or directory) to search in. If omitted, uses current working directory.")] string? workspacePath = null,
        [McpToolParameter("Explicit LSP server name (e.g. 'csharp-ls'). If omitted, auto-detects from workspacePath or uses first running server.")] string? serverName = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(query)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.QueryCannotBeEmpty)).Build();
        }

        try {
            var symbols = await _lspService.SearchWorkspaceSymbolsAsync(query, workspacePath, serverName, cancellationToken).ConfigureAwait(false);

            symbols = await FilterSymbolsGitIgnoredAsync(symbols).ConfigureAwait(false);

            if (symbols.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoMatchingSymbolsLsp, query)).Build();
            }

            var maxWorkspaceSymbols = FeatureFlagCatalog.GetInt("LspToolHandlers.MaxWorkspaceSymbols");
            var response = new System.Text.StringBuilder();
            response.AppendLine($"{ObjectSymbol.Search.ToValue()} {L.T(StringKey.WorkspaceSymbolResults, symbols.Count)}");
            response.AppendLine();

            for (var i = 0; i < Math.Min(symbols.Count, maxWorkspaceSymbols); i++) {
                var symbol = symbols[i];
                var kindIcon = GetSymbolKindIcon(symbol.Kind);
                var filePath = UriToFilePath(symbol.Location.Uri);

                response.AppendLine($"{i + 1}. {kindIcon} {symbol.Name}");

                if (!string.IsNullOrEmpty(symbol.ContainerName)) {
                    response.AppendLine($"   {L.T(StringKey.LabelContainer, symbol.ContainerName)}");
                }

                response.AppendLine($"   {L.T(StringKey.LabelLocation, filePath, symbol.Location.Range.Start.Line + 1)}");
                response.AppendLine();
            }

            if (symbols.Count > maxWorkspaceSymbols) {
                response.AppendLine(L.T(StringKey.MoreResultsLsp, symbols.Count - maxWorkspaceSymbols));
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.LspError, ex.Message)).Build();
        }
    }

    /// <summary>
    /// 跳转到实现
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspGotoImplementation, "Go to symbol implementation location", "lsp")]
    public async Task<ToolResult> LspGotoImplementationAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Line number (1-based, consistent with editor)")] int line,
        [McpToolParameter("Character position (1-based, consistent with editor)")] int character,
        CancellationToken cancellationToken = default) {
        return await ValidateFileAndExecuteAsync(file_path, async () => {
            var locations = await _lspService.GotoImplementationAsync(file_path, line - 1, character - 1, cancellationToken).ConfigureAwait(false);

            locations = await FilterLocationsGitIgnoredAsync(locations).ConfigureAwait(false);

            if (locations.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoImplementationFound)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.FoundImplementationsCount, locations.Count));
            response.AppendLine();

            for (var i = 0; i < locations.Count; i++) {
                var loc = locations[i];
                var fileUri = loc.Uri;
                var displayPath = UriToFilePath(fileUri);

                response.AppendLine($"{i + 1}. {displayPath}");
                response.AppendLine($"   {L.T(StringKey.LabelRowCol, loc.Range.Start.Line + 1, loc.Range.Start.Character + 1)}");
                response.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 准备调用层次
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspPrepareCallHierarchy, "Prepare call hierarchy information", "lsp")]
    public async Task<ToolResult> LspPrepareCallHierarchyAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Line number (1-based, consistent with editor)")] int line,
        [McpToolParameter("Character position (1-based, consistent with editor)")] int character,
        CancellationToken cancellationToken = default) {
        return await ValidateFileAndExecuteAsync(file_path, async () => {
            var items = await _lspService.PrepareCallHierarchyAsync(file_path, line - 1, character - 1, cancellationToken).ConfigureAwait(false);

            if (items.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoCallHierarchyInfo)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.FoundCallHierarchyItems, items.Count));
            response.AppendLine();

            for (var i = 0; i < items.Count; i++) {
                var item = items[i];
                var fileUri = item.Uri;
                var displayPath = UriToFilePath(fileUri);
                var kindIcon = GetSymbolKindIcon(item.Kind);

                response.AppendLine($"{i + 1}. {kindIcon} {item.Name}");
                if (!string.IsNullOrEmpty(item.Detail)) {
                    response.AppendLine($"   {item.Detail}");
                }
                response.AppendLine($"   {L.T(StringKey.LabelLocation, displayPath, item.SelectionRange.Start.Line + 1)}");
                response.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 传入调用（谁调用了这个符号）
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspIncomingCalls, "Find incoming calls (who calls this symbol)", "lsp")]
    public async Task<ToolResult> LspIncomingCallsAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Line number (1-based, consistent with editor)")] int line,
        [McpToolParameter("Character position (1-based, consistent with editor)")] int character,
        CancellationToken cancellationToken = default) {
        return await ValidateFileAndExecuteAsync(file_path, async () => {
            var items = await _lspService.PrepareCallHierarchyAsync(file_path, line - 1, character - 1, cancellationToken).ConfigureAwait(false);

            if (items.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoCallHierarchyInfo)).Build();
            }

            var calls = await _lspService.CallHierarchyIncomingCallsAsync(items[0], cancellationToken).ConfigureAwait(false);

            if (calls.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoIncomingCalls, items[0].Name)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.IncomingCallsOf, items[0].Name, calls.Count));
            response.AppendLine();

            for (var i = 0; i < calls.Count; i++) {
                var call = calls[i];
                var from = call.From;
                var fileUri = from.Uri;
                var displayPath = UriToFilePath(fileUri);
                var kindIcon = GetSymbolKindIcon(from.Kind);

                response.AppendLine($"{i + 1}. {kindIcon} {from.Name}");
                if (!string.IsNullOrEmpty(from.Detail)) {
                    response.AppendLine($"   {from.Detail}");
                }
                response.AppendLine($"   {L.T(StringKey.LabelFile, displayPath)}");

                if (call.FromRanges.Count > 0) {
                    foreach (var range in call.FromRanges) {
                        response.AppendLine($"   {L.T(StringKey.LabelCallSite)} {L.T(StringKey.LabelRowColShort, range.Start.Line + 1, range.Start.Character + 1)}");
                    }
                }

                response.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 传出调用（此符号调用了谁）
    /// </summary>
    [McpTool(CodeToolNameEnumConstants.LspOutgoingCalls, "Find outgoing calls (symbols called by this symbol)", "lsp")]
    public async Task<ToolResult> LspOutgoingCallsAsync(
        [McpToolParameter("File path")] string file_path,
        [McpToolParameter("Line number (1-based, consistent with editor)")] int line,
        [McpToolParameter("Character position (1-based, consistent with editor)")] int character,
        CancellationToken cancellationToken = default) {
        return await ValidateFileAndExecuteAsync(file_path, async () => {
            var items = await _lspService.PrepareCallHierarchyAsync(file_path, line - 1, character - 1, cancellationToken).ConfigureAwait(false);

            if (items.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoCallHierarchyInfo)).Build();
            }

            var calls = await _lspService.CallHierarchyOutgoingCallsAsync(items[0], cancellationToken).ConfigureAwait(false);

            if (calls.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoOutgoingCalls, items[0].Name)).Build();
            }

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.OutgoingCallsOf, items[0].Name, calls.Count));
            response.AppendLine();

            for (var i = 0; i < calls.Count; i++) {
                var call = calls[i];
                var to = call.To;
                var fileUri = to.Uri;
                var displayPath = UriToFilePath(fileUri);
                var kindIcon = GetSymbolKindIcon(to.Kind);

                response.AppendLine($"{i + 1}. {kindIcon} {to.Name}");
                if (!string.IsNullOrEmpty(to.Detail)) {
                    response.AppendLine($"   {to.Detail}");
                }
                response.AppendLine($"   {L.T(StringKey.LabelFile, displayPath)}");

                if (call.FromRanges.Count > 0) {
                    foreach (var range in call.FromRanges) {
                        response.AppendLine($"   {L.T(StringKey.LabelCallSite)} {L.T(StringKey.LabelRowColShort, range.Start.Line + 1, range.Start.Character + 1)}");
                    }
                }

                response.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }, cancellationToken).ConfigureAwait(false);
    }

    #region Private Methods

    private static string UriToFilePath(string uri, ILogger? logger = null) {
        var filePath = uri.StartsWith("file://") ? uri[7..] : uri;

        if (filePath.Length > 2 && filePath[0] == '/' && char.IsLetter(filePath[1]) && filePath[2] == ':') {
            filePath = filePath[1..];
        }

        try {
            filePath = Uri.UnescapeDataString(filePath);
        } catch (Exception ex) {
            logger?.LogWarning(ex, "Uri 解码失败");
        }

        return filePath;
    }

    private async Task<HashSet<string>> GetGitIgnoredPathsAsync(List<string> paths, string cwd) {
        var ignored = new HashSet<string>();
        if (paths.Count == 0) return ignored;

        var batchSize = FeatureFlagCatalog.GetInt("LspToolHandlers.BatchSize"); // yaml默认 50
        for (var i = 0; i < paths.Count; i += batchSize) {
            var batch = paths.Skip(i).Take(batchSize).ToList();
            var args = string.Join(" ", new[] { "check-ignore" }.Concat(batch.Select(p => $"\"{p}\"")));

            try {
                var result = await _gitRunner.ExecuteAsync(args, DirectoryPath.From(cwd)).ConfigureAwait(false);

                if (result.Success && !string.IsNullOrWhiteSpace(result.Output)) {
                    foreach (var line in result.Output.Split('\n')) {
                        var trimmed = line.Trim();
                        if (!string.IsNullOrEmpty(trimmed)) {
                            ignored.Add(trimmed);
                        }
                    }
                }
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "Git check-ignore 失败");
            }
        }

        return ignored;
    }

    private static List<LspLocation> FilterGitIgnoredLocations(List<LspLocation> locations, HashSet<string> ignoredPaths) {
        if (ignoredPaths.Count == 0) return locations;

        return locations.Where(loc => {
            var filePath = UriToFilePath(loc.Uri);
            return !ignoredPaths.Contains(filePath);
        }).ToList();
    }

    private static List<LspSymbolInformation> FilterGitIgnoredSymbols(List<LspSymbolInformation> symbols, HashSet<string> ignoredPaths) {
        if (ignoredPaths.Count == 0) return symbols;

        return symbols.Where(sym => {
            var filePath = UriToFilePath(sym.Location.Uri);
            return !ignoredPaths.Contains(filePath);
        }).ToList();
    }

    private async Task<List<LspLocation>> FilterLocationsGitIgnoredAsync(List<LspLocation> locations) {
        if (locations.Count == 0) return locations;

        var cwd = _fileOperationService.GetCurrentDirectory();
        var uniquePaths = locations
            .Select(l => UriToFilePath(l.Uri))
            .Where(p => !string.IsNullOrEmpty(p))
            .Distinct()
            .ToList();

        if (uniquePaths.Count == 0) return locations;

        var ignored = await GetGitIgnoredPathsAsync(uniquePaths, cwd).ConfigureAwait(false);
        return FilterGitIgnoredLocations(locations, ignored);
    }

    private async Task<List<LspSymbolInformation>> FilterSymbolsGitIgnoredAsync(List<LspSymbolInformation> symbols) {
        if (symbols.Count == 0) return symbols;

        var cwd = _fileOperationService.GetCurrentDirectory();
        var uniquePaths = symbols
            .Select(s => UriToFilePath(s.Location.Uri))
            .Where(p => !string.IsNullOrEmpty(p))
            .Distinct()
            .ToList();

        if (uniquePaths.Count == 0) return symbols;

        var ignored = await GetGitIgnoredPathsAsync(uniquePaths, cwd).ConfigureAwait(false);
        return FilterGitIgnoredSymbols(symbols, ignored);
    }

    private static string FormatHoverContents(JsonElement? contents) {
        if (contents is null) return "";
        return FormatHoverContents(contents.Value);
    }

    private static string FormatHoverContents(JsonElement json) {
        var results = new Stack<string>();
        var pending = new Stack<(JsonElement Element, bool Expanded, int Count)>();
        pending.Push((json, false, 0));

        while (pending.Count > 0) {
            var (element, expanded, count) = pending.Pop();
            if (expanded) {
                var parts = new string[count];
                for (var i = count - 1; i >= 0; i--) parts[i] = results.Pop();
                results.Push(string.Join("\n", parts));
                continue;
            }

            switch (element.ValueKind) {
                case JsonValueKind.String:
                    results.Push(element.GetString() ?? "");
                    break;
                case JsonValueKind.Array:
                    var length = element.GetArrayLength();
                    pending.Push((element, true, length));
                    for (var i = length - 1; i >= 0; i--) pending.Push((element[i], false, 0));
                    break;
                case JsonValueKind.Object:
                    results.Push(element.TryGetProperty("value", out var value) ? value.GetString() ?? "" : element.GetRawText());
                    break;
                default:
                    results.Push(element.GetRawText());
                    break;
            }
        }

        return results.Pop();
    }

    private static string FormatDocumentation(JsonElement? documentation) {
        if (documentation is null) return "";
        var json = documentation.Value;
        return json.TryGetProperty("value", out var value) ? value.GetString() ?? "" : json.GetString() ?? "";
    }

    private static void FormatSymbol(System.Text.StringBuilder sb, LspDocumentSymbol symbol, int indent) {
        var pending = new Stack<(LspDocumentSymbol Symbol, int Indent)>();
        pending.Push((symbol, indent));

        while (pending.Count > 0) {
            var (current, depth) = pending.Pop();
            var prefix = new string(' ', depth * 2);

            sb.AppendLine($"{prefix}{GetSymbolKindIcon(current.Kind)} {current.Name}");

            if (!string.IsNullOrEmpty(current.Detail)) {
                sb.AppendLine($"{prefix}   {current.Detail}");
            }

            if (current.Children is null) continue;
            for (var i = current.Children.Count - 1; i >= 0; i--) {
                pending.Push((current.Children[i], depth + 1));
            }
        }
    }

    private static string GetCompletionKindIcon(int? kind) {
        return kind switch {
            1 => ObjectSymbol.File.ToValue(),  // Text
            2 => ObjectSymbol.Directory.ToValue(),  // Method
            3 => ObjectSymbol.Directory.ToValue(),  // Function
            4 => ObjectSymbol.Directory.ToValue(),  // Constructor
            5 => ObjectSymbol.DiamondFilled.ToValue(),  // Field
            6 => ObjectSymbol.DiamondFilled.ToValue(),  // Variable
            7 => ObjectSymbol.DiamondOpen.ToValue(),  // Class
            8 => ObjectSymbol.ArrowRight.ToValue(),  // Interface
            9 => ObjectSymbol.DiamondFilled.ToValue(),  // Module
            10 => StatusSymbol.Stop.ToValue(), // Property
            11 => ObjectSymbol.File.ToValue(), // Unit
            12 => ObjectSymbol.DiamondOpen.ToValue(), // Value
            13 => ObjectSymbol.List.ToValue(), // Enum
            14 => ObjectSymbol.DiamondFilled.ToValue(), // Keyword
            15 => ObjectSymbol.Pencil.ToValue(), // Snippet
            16 => ObjectSymbol.Color.ToValue(), // Color
            17 => ObjectSymbol.Directory.ToValue(), // File
            18 => ObjectSymbol.Directory.ToValue(), // Reference
            19 => ObjectSymbol.Directory.ToValue(), // Folder
            20 => ObjectSymbol.DiamondOpen.ToValue(), // EnumMember
            21 => ObjectSymbol.DiamondFilled.ToValue(), // Constant
            22 => ObjectSymbol.Struct.ToValue(), // Struct
            23 => ObjectSymbol.Lightning.ToValue(),  // Event
            24 => ObjectSymbol.Directory.ToValue(), // Operator
            25 => ObjectSymbol.DiamondOpen.ToValue(), // TypeParameter
            _ => ObjectSymbol.File.ToValue()
        };
    }

    private static string GetSymbolKindIcon(int kind) {
        return kind switch {
            1 => ObjectSymbol.Directory.ToValue(),  // File
            2 => ObjectSymbol.DiamondFilled.ToValue(),  // Module
            3 => ObjectSymbol.DiamondFilled.ToValue(),  // Namespace
            4 => ObjectSymbol.DiamondFilled.ToValue(),  // Package
            5 => ObjectSymbol.Struct.ToValue(),  // Class
            6 => ObjectSymbol.Directory.ToValue(),  // Method
            7 => ObjectSymbol.DiamondFilled.ToValue(),  // Property
            8 => ObjectSymbol.DiamondFilled.ToValue(),  // Field
            9 => ObjectSymbol.Directory.ToValue(),  // Constructor
            10 => ObjectSymbol.List.ToValue(), // Enum
            11 => ObjectSymbol.ArrowRight.ToValue(), // Interface
            12 => ObjectSymbol.Directory.ToValue(), // Function
            13 => ObjectSymbol.DiamondFilled.ToValue(), // Variable
            14 => ObjectSymbol.DiamondOpen.ToValue(), // Constant
            15 => ObjectSymbol.Pencil.ToValue(), // String
            16 => ObjectSymbol.DiamondOpen.ToValue(), // Number
            17 => ObjectSymbol.DiamondFilled.ToValue(), // Boolean
            18 => ObjectSymbol.File.ToValue(), // Array
            19 => ObjectSymbol.File.ToValue(), // Object
            20 => ObjectSymbol.DiamondFilled.ToValue(), // Key
            21 => ObjectSymbol.DiamondOpen.ToValue(), // Null
            22 => ObjectSymbol.DiamondOpen.ToValue(), // EnumMember
            23 => ObjectSymbol.Struct.ToValue(), // Struct
            24 => ObjectSymbol.Lightning.ToValue(),  // Event
            25 => ObjectSymbol.Directory.ToValue(), // Operator
            26 => ObjectSymbol.DiamondOpen.ToValue(), // TypeParameter
            _ => ObjectSymbol.File.ToValue()
        };
    }

    #endregion

    private async Task<ToolResult> ValidateFileAndExecuteAsync(
        string? file_path, Func<Task<ToolResult>> action, CancellationToken cancellationToken) {
        if (string.IsNullOrWhiteSpace(file_path))
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FilePathCannotBeEmpty)).Build();

        var fileResult = await _fileOperationService.ReadFileAsync(file_path, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!fileResult.Success)
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FileNotExist, file_path)).Build();

        // 检查 LSP 服务器是否可用，不可用时返回带安装提示的错误信息
        try {
            var available = await _lspService.IsServerAvailableAsync(file_path, cancellationToken).ConfigureAwait(false);
            if (!available) {
                var hint = GetLspInstallHint(file_path);
                return ToolResultBuilder.Error().WithText(hint).Build();
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "LSP 服务器可用性检查失败: {FilePath}", file_path);
        }

        try {
            return await action().ConfigureAwait(false);
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.LspError, ex.Message)).Build();
        }
    }

    /// <summary>
    /// 根据文件扩展名生成 LSP 服务器安装提示
    /// </summary>
    private static string GetLspInstallHint(string filePath) {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var (serverName, installCmd) = ext switch {
            ".cs" or ".csx" => ("csharp-ls (C#)", "dotnet tool install -g csharp-ls"),
            ".ts" or ".tsx" or ".js" or ".jsx" or ".mjs" => ("typescript-language-server", "npm install -g typescript-language-server typescript"),
            ".py" or ".pyw" => ("pylsp (Python)", "pip install pylsp"),
            ".rs" => ("rust-analyzer", "rustup component add rust-analyzer"),
            ".go" => ("gopls (Go)", "go install golang.org/x/tools/gopls@latest"),
            ".java" => ("jdtls (Java Eclipse JDT Language Server)", "参见 https://github.com/eclipse/eclipse.jdt.ls"),
            ".cpp" or ".cc" or ".cxx" or ".c" or ".h" or ".hpp" => ("clangd (C/C++)", "参见 https://clangd.llvm.org/installation.html"),
            _ => ("语言服务器", "请安装对应语言的 LSP 服务器")
        };
        return $"LSP 服务器 {serverName} 未安装或启动失败。\n安装方式: {installCmd}\n安装后重启 jcc 即可使用 LSP 功能。";
    }
}