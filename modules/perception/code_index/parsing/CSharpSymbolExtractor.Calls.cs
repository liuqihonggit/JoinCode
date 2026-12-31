namespace JoinCode.CodeIndex.Ast;

public sealed partial class CSharpSymbolExtractor {
    /// <summary>联合主遍历 — 单次 AST 遍历同时收集调用边、依赖边、类型引用（合并 CollectCalls + CollectDependencies + CollectTypeReferences）</summary>
    private static void CollectCallsAndDeps(Node node, CSharpCollectContext context, string? currentTypeFqn) {
        var pending = new Stack<(Node Node, string? TypeFqn)>();
        pending.Push((node, currentTypeFqn));
        while (pending.Count > 0) {
            var (current, currentType) = pending.Pop();
            if (current.IsError) continue;

            var nodeType = current.Type;
            var symbolsCtx = context.Symbols;
            var indexes = context.Indexes;
            var outputs = context.Outputs;

            CSharpCallExtractor.ProcessCallNode(current, nodeType, symbolsCtx.FilePath, symbolsCtx.ClassNameSet, symbolsCtx.InterfaceNameSet, indexes.VariableTypeMap,
                indexes.MethodLookup, indexes.Symbols, indexes.ExtensionMethodMap, outputs.Calls);
            CSharpDependencyExtractor.ProcessDepNode(current, nodeType, symbolsCtx.FileFqn, symbolsCtx.FilePath, outputs.Deps, symbolsCtx.InterfaceNames, indexes.TypeFqnMap);

            if (currentType is not null) {
                if (!outputs.TypeUsageMap.TryGetValue(currentType, out var usedTypes)) {
                    usedTypes = new HashSet<string>(StringComparer.Ordinal);
                    outputs.TypeUsageMap[currentType] = usedTypes;
                }
                CSharpDependencyExtractor.ProcessTypeReferenceNode(current, nodeType, usedTypes);
            }

            var newTypeFqn = currentType;
            if (CSharpDependencyExtractor.TypeDeclNodeTypes.Contains(nodeType)) {
                newTypeFqn = CSharpDependencyExtractor.TryGetTypeDeclSourceFqn(current, indexes.TypeFqnMap);
            }

            var children = current.NamedChildren;
            for (var ci = children.Count - 1; ci >= 0; ci--) {
                pending.Push((children[ci], newTypeFqn));
            }
        }
    }

    /// <summary>
    /// 从符号列表生成代码块 — 建立父子层级关系，父文档定位信息直接写入 ChunkInfo。
    /// <para>类级别符号（Class/Struct/Interface/Record/Enum/Delegate）自身即父文档，无需额外定位。</para>
    /// <para>子符号（Method/Property/Field）的 ParentFilePath/StartLine/EndLine 指向所属类；顶级子符号指向文件级。</para>
    /// </summary>
    private static IReadOnlyList<ChunkInfo>
        CollectChunksWithParents(string sourceCode, string filePath, IReadOnlyList<SymbolInfo> symbols) {
        if (symbols.Count == 0) return [];

        // 行首偏移表替代 Split('\n'): 不再为整份源码分配行数组与逐行子串, 按行范围直接切片
        var lineStarts = BuildLineStarts(sourceCode);
        var chunks = new List<ChunkInfo>(symbols.Count);

        var classFqnToLocation = BuildClassLocationMap(symbols, sourceCode, lineStarts);

        var hasTopLevelChildren = HasTopLevelChildren(symbols, classFqnToLocation);

        var fileParentStartLine = 1;
        var fileParentEndLine = lineStarts.Length;

        foreach (var symbol in symbols) {
            var sourceText = ExtractLineRange(sourceCode, lineStarts, symbol.StartLine, symbol.EndLine);
            if (string.IsNullOrWhiteSpace(sourceText)) continue;

            var contentHash = HashUtility.ComputeContentHash(sourceText);
            var chunkId = ChunkId.From(HashUtility.ComputeContentHash($"{filePath}|{symbol.FullyQualifiedName}|{contentHash}"));
            var parent = ResolveParentLocation(symbol, classFqnToLocation, filePath, hasTopLevelChildren, fileParentStartLine, fileParentEndLine);

            chunks.Add(new ChunkInfo {
                ChunkId = chunkId,
                SymbolFqn = symbol.FullyQualifiedName,
                Kind = symbol.Kind,
                FilePath = filePath,
                StartLine = symbol.StartLine,
                EndLine = symbol.EndLine,
                LanguageId = "c-sharp",
                ContentHash = contentHash,
                SourceText = sourceText,
                ParentFilePath = parent.FilePath,
                ParentStartLine = parent.StartLine,
                ParentEndLine = parent.EndLine,
                ParentSymbolFqn = parent.SymbolFqn
            });
        }

        return chunks;
    }

    private static Dictionary<string, (int StartLine, int EndLine)> BuildClassLocationMap(
        IReadOnlyList<SymbolInfo> symbols, string sourceCode, int[] lineStarts) {
        var map = new Dictionary<string, (int StartLine, int EndLine)>();
        foreach (var symbol in symbols) {
            if (!IsParentDocumentKind(symbol.Kind)) continue;
            if (IsLineRangeBlank(sourceCode, lineStarts, symbol.StartLine, symbol.EndLine)) continue;
            map[symbol.FullyQualifiedName] = (symbol.StartLine, symbol.EndLine);
        }
        return map;
    }

    private static bool HasTopLevelChildren(
        IReadOnlyList<SymbolInfo> symbols,
        Dictionary<string, (int StartLine, int EndLine)> classFqnToLocation) {
        foreach (var symbol in symbols) {
            if (IsParentDocumentKind(symbol.Kind)) continue;
            var parentFqn = GetParentFqn(symbol.FullyQualifiedName);
            if (parentFqn is null || !classFqnToLocation.ContainsKey(parentFqn)) {
                return true;
            }
        }
        return false;
    }

    private static (string? FilePath, int StartLine, int EndLine, string? SymbolFqn) ResolveParentLocation(
        SymbolInfo symbol,
        Dictionary<string, (int StartLine, int EndLine)> classFqnToLocation,
        string filePath,
        bool hasTopLevelChildren,
        int fileParentStartLine,
        int fileParentEndLine) {
        if (IsParentDocumentKind(symbol.Kind)) return (null, 0, 0, null);

        var parentFqn = GetParentFqn(symbol.FullyQualifiedName);
        if (parentFqn is not null && classFqnToLocation.TryGetValue(parentFqn, out var loc)) {
            return (filePath, loc.StartLine, loc.EndLine, parentFqn);
        }
        if (hasTopLevelChildren) {
            return (filePath, fileParentStartLine, fileParentEndLine, filePath);
        }
        return (null, 0, 0, null);
    }

    /// <summary>
    /// 判断符号类型是否可作为父文档（类级别容器类型）。
    /// </summary>
    private static bool IsParentDocumentKind(SymbolKind kind) =>
        kind is SymbolKind.Class or SymbolKind.Struct or SymbolKind.Interface
            or SymbolKind.Record or SymbolKind.RecordStruct
            or SymbolKind.Enum or SymbolKind.Delegate;

    /// <summary>
    /// 从完全限定名中提取父级 FQN — 去掉最后一段（如 N.C.M → N.C）。
    /// </summary>
    private static string? GetParentFqn(string fqn) {
        var lastDot = fqn.LastIndexOf('.');
        return lastDot <= 0 ? null : fqn[..lastDot];
    }

    /// <summary>构建每行起始偏移表(含末尾空行) — 替代 Split('\n') 的整份行数组分配</summary>
    private static int[] BuildLineStarts(string sourceCode) {
        var span = sourceCode.AsSpan();
        var starts = new int[span.Count('\n') + 1];
        var idx = 1;
        var pos = 0;
        while (true) {
            var nl = span[pos..].IndexOf('\n');
            if (nl < 0) break;
            pos += nl + 1;
            starts[idx++] = pos;
        }
        return starts;
    }

    /// <summary>计算行范围在原字符串中的切片范围(1-indexed, 闭区间, 不含行尾换行符)。</summary>
    private static (int Start, int Length) GetLineRangeSpan(int[] lineStarts, int sourceLength, int startLine, int endLine) {
        if (startLine < 1 || endLine < startLine || startLine > lineStarts.Length) return (0, 0);
        var end = Math.Min(endLine, lineStarts.Length);
        var start = lineStarts[startLine - 1];
        var length = end < lineStarts.Length ? lineStarts[end] - 1 - start : sourceLength - start;
        return (start, length);
    }

    /// <summary>判断行范围是否空白 — 不分配子串, 与 IsNullOrWhiteSpace(ExtractLineRange) 等价。</summary>
    private static bool IsLineRangeBlank(string sourceCode, int[] lineStarts, int startLine, int endLine) {
        if (startLine < 1 || endLine < startLine || startLine > lineStarts.Length) return true;
        var (start, length) = GetLineRangeSpan(lineStarts, sourceCode.Length, startLine, endLine);
        return sourceCode.AsSpan(start, length).IsWhiteSpace();
    }

    /// <summary>
    /// 从源码提取指定行范围（1-indexed, 闭区间）— 直接切片原串, 结果与 Split('\n')+Join('\n') 一致。
    /// </summary>
    private static string ExtractLineRange(string sourceCode, int[] lineStarts, int startLine, int endLine) {
        if (startLine < 1 || endLine < startLine || startLine > lineStarts.Length) {
            return string.Empty;
        }
        var (start, length) = GetLineRangeSpan(lineStarts, sourceCode.Length, startLine, endLine);
        return sourceCode.Substring(start, length);
    }

    /// <summary>
    /// 同步提取符号列表 — 仅符号,不含调用与依赖
    /// </summary>
    /// <param name="sourceCode">源代码文本</param>
    /// <param name="filePath">文件路径,用于增量解析缓存键</param>
    /// <returns>符号信息列表</returns>
    public IReadOnlyList<SymbolInfo> ExtractSymbols(string sourceCode, string filePath) {
        ArgumentNullException.ThrowIfNull(sourceCode);
        ArgumentNullException.ThrowIfNull(filePath);

        using var parseScope = AcquireParseScope();
        return ExtractSymbolsCore(sourceCode, filePath);
    }

    /// <summary>
    /// 异步提取符号列表 — 仅符号,不含调用与依赖
    /// </summary>
    /// <param name="sourceCode">源代码文本</param>
    /// <param name="filePath">文件路径,用于增量解析缓存键</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>符号信息列表</returns>
    public async Task<IReadOnlyList<SymbolInfo>> ExtractSymbolsAsync(string sourceCode, string filePath, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(sourceCode);
        ArgumentNullException.ThrowIfNull(filePath);

        using var parseScope = await AcquireParseScopeAsync(ct).ConfigureAwait(false);
        return ExtractSymbolsCore(sourceCode, filePath);
    }

    private IReadOnlyList<SymbolInfo> ExtractSymbolsCore(string sourceCode, string filePath) {
        var tree = ParseIncremental(sourceCode, filePath);
        TreeSitterFieldIds.Initialize(tree.Language);

        try {
            var symbols = new List<SymbolInfo>();
            CollectSymbols(tree.RootNode, filePath, symbols, parentSymbol: null, parentFqn: null, ns: null,
                new Dictionary<string, string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
            return symbols;
        } finally {
            _treeCache.Add(filePath, tree, sourceCode);
        }
    }

    private Tree ParseIncremental(string sourceCode, string filePath) {
        // Dedicated parser → bypass global pool lock for true parallelism.
        // Shared parser → acquire global lock because TreeSitter Parser is NOT thread-safe.
        using var sharedLock = _dedicatedParser is null ? TreeSitterParserPool.AcquireShared() : null;
        var parser = _dedicatedParser ?? TreeSitterParserPool.Shared;

        if (_treeCache.TryGet(filePath, out var cachedTree) && cachedTree is not null) {
            var oldSource = _treeCache.GetSource(filePath);
            if (oldSource is not null) {
                var edit = SourceDiff.ComputeEdit(oldSource, sourceCode);
                cachedTree.Edit(edit);
                return parser.Parse(sourceCode, cachedTree);
            }
        }

        return parser.Parse(sourceCode);
    }

    /// <summary>
    /// 释放内部资源 — 树缓存与专用解析器(如有)
    /// </summary>
    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        _treeCache.Dispose();
        _dedicatedParser?.Dispose();
    }

    /// <summary>
    /// 提取调用边 — 委托给 CSharpCallExtractor
    /// </summary>
    /// <param name="sourceCode">源代码文本</param>
    /// <param name="filePath">文件路径</param>
    /// <param name="symbols">已提取的符号列表,用于解析调用方与被调用方</param>
    /// <returns>调用边列表</returns>
    public IReadOnlyList<CallEdge> ExtractCalls(string sourceCode, string filePath, IReadOnlyList<SymbolInfo> symbols) {
        return _callExtractor.ExtractCalls(sourceCode, filePath, symbols);
    }

    /// <summary>
    /// 提取依赖边 — 委托给 CSharpDependencyExtractor
    /// </summary>
    /// <param name="sourceCode">源代码文本</param>
    /// <param name="filePath">文件路径</param>
    /// <param name="symbols">已提取的符号列表,用于解析依赖源与目标</param>
    /// <returns>依赖边列表</returns>
    public IReadOnlyList<DependencyEdge> ExtractDependencies(string sourceCode, string filePath, IReadOnlyList<SymbolInfo> symbols) {
        return _dependencyExtractor.ExtractDependencies(sourceCode, filePath, symbols);
    }

    private static void CollectSymbols(Node node, string filePath, List<SymbolInfo> symbols,
        string? parentSymbol, string? parentFqn, string? ns,
        Dictionary<string, string> rawVariableTypes, HashSet<string> interfaceNames) {
        var pending = new Stack<(Node Node, string? ParentSymbol, string? ParentFqn, string? Namespace)>();
        pending.Push((node, parentSymbol, parentFqn, ns));
        while (pending.Count > 0) {
            var (current, curParentSymbol, curParentFqn, curNs) = pending.Pop();
            if (current.IsError) continue;

            var nodeType = current.Type;
            CSharpCallExtractor.ProcessVariableTypeNodeUnfiltered(current, nodeType, rawVariableTypes);
            CSharpDependencyExtractor.ProcessInterfaceNameNode(current, nodeType, interfaceNames);

            if (nodeType == "compilation_unit") {
                CollectCompilationUnitChildren(current, filePath, symbols, rawVariableTypes, interfaceNames);
                continue;
            }

            if (TryExtractSymbol(current, nodeType, filePath, curParentSymbol, curParentFqn, curNs, out var symbol, out var currentNs)) {
                symbols.Add(symbol);
                _ = TryExtractPrimaryConstructor(current, filePath, symbol.Name, symbol.FullyQualifiedName, currentNs, symbols);
                PushSymbolChildren(pending, current, symbol.Name, symbol.FullyQualifiedName, currentNs);
                continue;
            }

            if (TryExtractFieldSymbols(current, filePath, curParentSymbol, curParentFqn, curNs, symbols)) {
                continue;
            }

            PushSymbolChildren(pending, current, curParentSymbol, curParentFqn, curNs);
        }
    }

    private static void PushSymbolChildren(
        Stack<(Node Node, string? ParentSymbol, string? ParentFqn, string? Namespace)> pending,
        Node node, string? parentSymbol, string? parentFqn, string? ns) {
        var children = node.NamedChildren;
        for (var i = children.Count - 1; i >= 0; i--) {
            pending.Push((children[i], parentSymbol, parentFqn, ns));
        }
    }

    private static void CollectCompilationUnitChildren(Node node, string filePath, List<SymbolInfo> symbols,
        Dictionary<string, string> rawVariableTypes, HashSet<string> interfaceNames) {
        string? fileScopedNs = null;

        var children = node.NamedChildren;
        var childCount = children.Count;
        for (var ci = 0; ci < childCount; ci++) {
            var child = children[ci];
            var childType = child.Type;
            if (childType == "file_scoped_namespace_declaration") {
                var nameNode = child.GetChildForField(TreeSitterFieldIds.Name);
                var nsName = nameNode?.Text ?? "<anonymous>";

                symbols.Add(new SymbolInfo {
                    Name = nsName,
                    FullyQualifiedName = nsName,
                    Kind = SymbolKind.Namespace,
                    FilePath = filePath,
                    StartLine = child.StartPosition.Row + 1,
                    EndLine = child.EndPosition.Row + 1,
                    StartColumn = child.StartPosition.Column,
                    EndColumn = child.EndPosition.Column,
                    ParentSymbol = null,
                    Namespace = null,
                    Accessibility = null
                });

                fileScopedNs = nsName;

                var nsChildren = child.NamedChildren;
                var nsCount = nsChildren.Count;
                for (var ni = 0; ni < nsCount; ni++) {
                    var nsChild = nsChildren[ni];
                    if (nsChild.Type != "identifier") {
                        CollectSymbols(nsChild, filePath, symbols, null, null, fileScopedNs, rawVariableTypes, interfaceNames);
                    }
                }

                continue;
            }

            CollectSymbols(child, filePath, symbols, null, null, fileScopedNs, rawVariableTypes, interfaceNames);
        }
    }

    private static bool TryExtractSymbol(Node node, string nodeType, string filePath, string? parentSymbol, string? parentFqn, string? ns,
        [NotNullWhen(true)] out SymbolInfo? symbol, out string? currentNs) {
        symbol = null;
        currentNs = ns;

        if (!NodeTypeToKind.TryGetValue(nodeType, out var kind)) {
            return false;
        }

        if (kind == SymbolKind.Record && HasModifier(node, "struct")) {
            kind = SymbolKind.RecordStruct;
        }

        var name = ExtractSymbolName(node, kind);

        currentNs = kind == SymbolKind.Namespace ? name : ns;

        var fqn = ComputeFqn(name, parentFqn, ns, kind);
        var accessibility = GetAccessibility(node);

        symbol = new SymbolInfo {
            Name = name,
            FullyQualifiedName = fqn,
            Kind = kind,
            FilePath = filePath,
            StartLine = node.StartPosition.Row + 1,
            EndLine = node.EndPosition.Row + 1,
            StartColumn = node.StartPosition.Column,
            EndColumn = node.EndPosition.Column,
            ParentSymbol = parentSymbol,
            Namespace = ns,
            Accessibility = accessibility
        };

        return true;
    }

    internal static string ExtractSymbolName(Node node, SymbolKind kind) {
        switch (kind) {
            case SymbolKind.Operator:
            return ExtractOperatorName(node);
            case SymbolKind.Indexer:
            return "this";
            case SymbolKind.Destructor:
            return ExtractDestructorName(node);
            case SymbolKind.Constructor:
            return "ctor";
            default:
            var nameNode = node.GetChildForField(TreeSitterFieldIds.Name);
            return nameNode?.Text ?? "<anonymous>";
        }
    }

    internal static string ExtractOperatorName(Node node) {
        var nameNode = node.GetChildForField(TreeSitterFieldIds.Name);
        if (nameNode is not null) {
            return $"op_{nameNode.Text}";
        }

        var foundOperator = false;
        foreach (var child in node.Children) {
            if (child.Type == "operator") {
                foundOperator = true;
                continue;
            }

            if (foundOperator && child.IsNamed) {
                return $"op_{child.Text}";
            }

            if (foundOperator && !child.IsNamed) {
                return $"op_{child.Text}";
            }
        }

        return "<operator>";
    }

    private static string ExtractDestructorName(Node node) {
        var nameNode = node.GetChildForField(TreeSitterFieldIds.Name);
        if (nameNode is not null) {
            return $"Finalize";
        }

        return "Finalize";
    }

    private static bool TryExtractPrimaryConstructor(Node typeDeclNode, string filePath, string typeName, string typeFqn,
        string? ns, List<SymbolInfo> symbols) {
        if (typeDeclNode.Type is not ("class_declaration" or "struct_declaration" or "record_declaration" or "record_struct_declaration")) {
            return false;
        }

        Node? parameterList = null;
        foreach (var child in typeDeclNode.Children) {
            if (child.Type == "parameter_list") {
                parameterList = child;
                break;
            }
        }

        if (parameterList is null) {
            return false;
        }

        var hasParameters = false;
        foreach (var child in parameterList.NamedChildren) {
            if (child.Type == "parameter") {
                hasParameters = true;
                break;
            }
        }

        if (!hasParameters) {
            return false;
        }

        var name = "ctor";
        var fqn = $"{typeFqn}.{name}";
        var accessibility = GetAccessibility(typeDeclNode);

        symbols.Add(new SymbolInfo {
            Name = name,
            FullyQualifiedName = fqn,
            Kind = SymbolKind.Constructor,
            FilePath = filePath,
            StartLine = parameterList.StartPosition.Row + 1,
            EndLine = parameterList.EndPosition.Row + 1,
            StartColumn = parameterList.StartPosition.Column,
            EndColumn = parameterList.EndPosition.Column,
            ParentSymbol = typeName,
            Namespace = ns,
            Accessibility = accessibility
        });

        return true;
    }

    internal static string ComputeFqn(string name, string? parentFqn, string? ns, SymbolKind kind) {
        if (kind == SymbolKind.Namespace) {
            return name;
        }

        if (!string.IsNullOrEmpty(parentFqn)) {
            return $"{parentFqn}.{name}";
        }

        return name;
    }

    private static bool TryExtractFieldSymbols(Node node, string filePath, string? parentSymbol, string? parentFqn, string? ns,
        List<SymbolInfo> symbols) {
        if (node.Type is not ("field_declaration" or "event_field_declaration")) {
            return false;
        }

        var isConst = HasModifier(node, "const");
        var kind = isConst ? SymbolKind.Constant : SymbolKind.Field;
        var accessibility = GetAccessibility(node);

        foreach (var child in node.NamedChildren) {
            if (child.Type == "variable_declaration") {
                ExtractVariableDeclarators(child, filePath, parentSymbol, parentFqn, ns, kind, accessibility, symbols);
            }
        }

        return true;
    }

    private static void ExtractVariableDeclarators(Node variableDecl, string filePath, string? parentSymbol,
        string? parentFqn, string? ns, SymbolKind kind, string? accessibility, List<SymbolInfo> symbols) {
        foreach (var child in variableDecl.NamedChildren) {
            if (child.Type == "variable_declarator") {
                var nameNode = child.GetChildForField(TreeSitterFieldIds.Name);
                if (nameNode is null) {
                    continue;
                }

                var name = nameNode.Text;
                var fqn = ComputeFqn(name, parentFqn, ns, kind);

                symbols.Add(new SymbolInfo {
                    Name = name,
                    FullyQualifiedName = fqn,
                    Kind = kind,
                    FilePath = filePath,
                    StartLine = child.StartPosition.Row + 1,
                    EndLine = child.EndPosition.Row + 1,
                    StartColumn = child.StartPosition.Column,
                    EndColumn = child.EndPosition.Column,
                    ParentSymbol = parentSymbol,
                    Namespace = ns,
                    Accessibility = accessibility
                });
            }
        }
    }

    private static bool HasModifier(Node node, string modifierText) {
        return node.Children.Any(c =>
            (c.Type == "modifier" && c.Text == modifierText) || c.Type == modifierText);
    }

    private static string? GetAccessibility(Node node) {
        return node.Children
            .Where(c => (c.Type == "modifier" && AccessibilityModifiers.Contains(c.Text))
                     || AccessibilityModifiers.Contains(c.Type))
            .Select(c => c.Type == "modifier" ? c.Text : c.Type)
            .FirstOrDefault();
    }
}
