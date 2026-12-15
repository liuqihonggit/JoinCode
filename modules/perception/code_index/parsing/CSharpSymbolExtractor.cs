namespace JoinCode.CodeIndex.Ast;

/// <summary>
/// C# 符号提取器 — 基于 Tree-sitter 解析 C# 源码,提取符号、调用、依赖信息
/// 实现 ILanguagePlugin 接口,支持增量解析与并行提取
/// </summary>
public sealed partial class CSharpSymbolExtractor : ILanguagePlugin, IDisposable {
    private static readonly FrozenDictionary<string, SymbolKind> NodeTypeToKind = new Dictionary<string, SymbolKind>() {
        ["class_declaration"] = SymbolKind.Class,
        ["struct_declaration"] = SymbolKind.Struct,
        ["interface_declaration"] = SymbolKind.Interface,
        ["enum_declaration"] = SymbolKind.Enum,
        ["method_declaration"] = SymbolKind.Method,
        ["property_declaration"] = SymbolKind.Property,
        ["event_declaration"] = SymbolKind.Event,
        ["delegate_declaration"] = SymbolKind.Delegate,
        ["namespace_declaration"] = SymbolKind.Namespace,
        ["file_scoped_namespace_declaration"] = SymbolKind.Namespace,
        ["constructor_declaration"] = SymbolKind.Constructor,
        ["record_declaration"] = SymbolKind.Record,
        ["operator_declaration"] = SymbolKind.Operator,
        ["indexer_declaration"] = SymbolKind.Indexer,
        ["destructor_declaration"] = SymbolKind.Destructor,
        ["local_function_statement"] = SymbolKind.LocalFunction
    }.ToFrozenDictionary();

    private static readonly FrozenSet<string> AccessibilityModifiers = FrozenSet.Create(
        StringComparer.Ordinal,
        "public", "private", "protected", "internal",
        "private_protected", "protected_internal");

    /// <summary>语言标识符 — 用于匹配文件扩展名对应的语言插件</summary>
    public string LanguageId => "c-sharp";

    /// <summary>支持的文件扩展名列表 — 仅 .cs 文件</summary>
    public IReadOnlyList<string> FileExtensions => [".cs"];

    private readonly CSharpCallExtractor _callExtractor = new();
    private readonly CSharpDependencyExtractor _dependencyExtractor = new();
    private readonly TreeCache _treeCache;
    private readonly AsyncGate _parseGate = new();
    private readonly TreeSitterParser? _dedicatedParser;
    private readonly ILogger? _logger;
    private int _disposed;

    private static readonly TimeSpan ParseTimeout = FeatureFlagCatalog.GetTimeSpan("CSharpSymbolExtractor.ParseTimeoutMs");

    private void Log(string message) {
        _logger?.LogDebug(message);
    }

    private IDisposable AcquireParseScope() {
        try {
            return _parseGate.Acquire(ParseTimeout);
        } catch (TimeoutException ex) {
            Log($"[CSharpExtractor.Parse] TIMEOUT: {ex.Message}");
            throw;
        }
    }

    private async Task<IDisposable> AcquireParseScopeAsync(CancellationToken ct) {
        try {
            return await _parseGate.AcquireAsync(ct, ParseTimeout).ConfigureAwait(false);
        } catch (TimeoutException ex) {
            Log($"[CSharpExtractor.Parse] TIMEOUT: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// 构造 C# 符号提取器 — 使用内部树缓存与解析门闩
    /// </summary>
    /// <param name="logger">日志记录器(可选)</param>
    public CSharpSymbolExtractor(ILogger? logger = null) {
        _logger = logger;
        _treeCache = new TreeCache(maxEntries: 500, logger);
    }

    /// <summary>
    /// 内部构造 — 注入自定义树缓存,用于测试场景
    /// </summary>
    /// <param name="treeCache">树缓存实例</param>
    /// <param name="logger">日志记录器(可选)</param>
    internal CSharpSymbolExtractor(TreeCache treeCache, ILogger? logger = null) {
        _logger = logger;
        _treeCache = treeCache;
    }

    /// <summary>
    /// Creates an extractor bound to a dedicated parser, bypassing the global TreeSitterParserPool gate.
    /// Use only in parallel/async contexts where all files processed by this instance are accessed
    /// from a single thread, so no cross-thread contention on TreeSitter's non-thread-safe Parser.
    /// </summary>
    internal CSharpSymbolExtractor(TreeSitterParser dedicatedParser, ILogger? logger = null) {
        ArgumentNullException.ThrowIfNull(dedicatedParser);

        _logger = logger;
        _treeCache = new TreeCache(maxEntries: 500, logger);
        _dedicatedParser = dedicatedParser;
    }

    /// <summary>
    /// 同步提取全部信息 — 符号、调用、依赖,在解析锁内执行
    /// </summary>
    /// <param name="sourceCode">源代码文本</param>
    /// <param name="filePath">文件路径,用于增量解析缓存键</param>
    /// <returns>提取结果,含符号、调用边、依赖边</returns>
    public ExtractionResult ExtractAll(string sourceCode, string filePath) {
        ArgumentNullException.ThrowIfNull(sourceCode);
        ArgumentNullException.ThrowIfNull(filePath);

        using var parseScope = AcquireParseScope();
        return ExtractAllCore(sourceCode, filePath);
    }

    /// <summary>
    /// 异步提取全部信息 — 符号、调用、依赖,在解析锁内执行
    /// </summary>
    /// <param name="sourceCode">源代码文本</param>
    /// <param name="filePath">文件路径,用于增量解析缓存键</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>提取结果,含符号、调用边、依赖边</returns>
    public async Task<ExtractionResult> ExtractAllAsync(string sourceCode, string filePath, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(sourceCode);
        ArgumentNullException.ThrowIfNull(filePath);

        using var parseScope = await AcquireParseScopeAsync(ct).ConfigureAwait(false);
        return ExtractAllCore(sourceCode, filePath);
    }

    private ExtractionResult ExtractAllCore(string sourceCode, string filePath) {
        var tree = ParseIncremental(sourceCode, filePath);
        TreeSitterFieldIds.Initialize(tree.Language);

        try {
            var symbols = new List<SymbolInfo>();
            var rawVariableTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            var interfaceNames = new HashSet<string>(StringComparer.Ordinal);
            CollectSymbols(tree.RootNode, filePath, symbols, parentSymbol: null, parentFqn: null, ns: null,
                rawVariableTypes, interfaceNames);

            // 单遍历构建全部符号结构（6→1 pass）
            var structures = BuildSymbolStructures(symbols);

            // 过滤 variableTypeMap：保留类型名首字母大写或在 classNameSet 中的条目
            var variableTypeMap = new Dictionary<string, string>(rawVariableTypes.Count, StringComparer.Ordinal);
            foreach (var (name, typeName) in rawVariableTypes) {
                if (typeName.Length > 0 && (char.IsUpper(typeName[0]) || structures.ClassNameSet.Contains(typeName))) {
                    variableTypeMap[name] = typeName;
                }
            }

            var calls = new List<CallEdge>();
            var fileFqn = CSharpDependencyExtractor.BuildFileFqn(filePath, symbols);
            var deps = new List<DependencyEdge>();
            var typeUsageMap = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            // 联合主遍历：同时收集 calls、deps、类型引用
            var collectContext = new CSharpCollectContext(
                new CSharpCollectSymbols(filePath, fileFqn, structures.ClassNameSet, structures.InterfaceNameSet, interfaceNames),
                new CSharpCollectIndexes(variableTypeMap, structures.MethodLookup, structures.SymbolIndex, structures.ExtensionMethodMap, structures.TypeFqnMap),
                new CSharpCollectOutputs(calls, deps, typeUsageMap));

            CollectCallsAndDeps(tree.RootNode, collectContext, null);

            // 从累积的类型引用创建 DependencyEdge
            foreach (var (sourceFqn, usedTypes) in typeUsageMap) {
                CSharpDependencyExtractor.BuildTypeUsageEdges(sourceFqn, filePath, usedTypes, deps, structures.TypeFqnMap);
            }

            var chunks = CollectChunksWithParents(sourceCode, filePath, symbols);

            return new ExtractionResult {
                Symbols = symbols,
                Calls = calls,
                Dependencies = deps,
                Chunks = chunks
            };
        } finally {
            _treeCache.Add(filePath, tree, sourceCode);
        }
    }

    /// <summary>单遍历构建全部符号结构 — 替代 6 次 BuildXxx 独立遍历</summary>
    internal static SymbolStructures BuildSymbolStructures(IReadOnlyList<SymbolInfo> symbols) {
        var classNameSet = new HashSet<string>(StringComparer.Ordinal);
        var interfaceNameSet = new HashSet<string>(StringComparer.Ordinal);
        var methodLookup = new List<MethodLookupEntry>(symbols.Count);
        var extensionMethodMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var typeFqnMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var byFqn = new Dictionary<string, SymbolInfo>(symbols.Count, StringComparer.Ordinal);
        var byName = new Dictionary<string, List<SymbolInfo>>(symbols.Count, StringComparer.Ordinal);

        foreach (var s in symbols) {
            if (!byFqn.ContainsKey(s.FullyQualifiedName)) {
                byFqn[s.FullyQualifiedName] = s;
            }
            if (!byName.TryGetValue(s.Name, out var nameList)) {
                nameList = new List<SymbolInfo>(1);
                byName[s.Name] = nameList;
            }
            nameList.Add(s);

            switch (s.Kind) {
                case SymbolKind.Class or SymbolKind.Struct:
                    classNameSet.Add(s.Name);
                    if (!typeFqnMap.ContainsKey(s.Name)) {
                        typeFqnMap[s.Name] = s.FullyQualifiedName;
                    }
                    break;
                case SymbolKind.Interface:
                    interfaceNameSet.Add(s.Name);
                    if (!typeFqnMap.ContainsKey(s.Name)) {
                        typeFqnMap[s.Name] = s.FullyQualifiedName;
                    }
                    break;
                case SymbolKind.Enum or SymbolKind.Delegate or SymbolKind.Record or SymbolKind.RecordStruct:
                    if (!typeFqnMap.ContainsKey(s.Name)) {
                        typeFqnMap[s.Name] = s.FullyQualifiedName;
                    }
                    break;
                case SymbolKind.Method:
                    methodLookup.Add(new MethodLookupEntry(s.FullyQualifiedName, s.StartLine, s.EndLine));
                    if (s.ParentSymbol is not null) {
                        extensionMethodMap[s.Name] = s.ParentSymbol;
                    }
                    break;
                case SymbolKind.Constructor or SymbolKind.Property or SymbolKind.LocalFunction:
                    methodLookup.Add(new MethodLookupEntry(s.FullyQualifiedName, s.StartLine, s.EndLine));
                    break;
            }
        }

        methodLookup.Sort(static (a, b) => a.StartLine.CompareTo(b.StartLine));
        return new SymbolStructures(classNameSet, interfaceNameSet, methodLookup, extensionMethodMap, new SymbolIndex(byFqn, byName), typeFqnMap);
    }
}
