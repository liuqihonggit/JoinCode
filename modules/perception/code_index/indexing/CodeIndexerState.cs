namespace JoinCode.CodeIndex;

/// <summary>代码索引组件 — 符号索引/图分析/项目索引/持久化/可视化的单一持有者。</summary>
internal sealed class CodeIndexComponents {
    /// <summary>符号索引。</summary>
    public required SymbolIndex SymbolIndex { get; set; }

    /// <summary>增量更新器。</summary>
    public required IncrementalUpdater Updater { get; set; }

    /// <summary>符号搜索器。</summary>
    public required SymbolSearcher Searcher { get; set; }

    /// <summary>调用图。</summary>
    public required CallGraph CallGraph { get; set; }

    /// <summary>依赖图。</summary>
    public required DependencyGraph DependencyGraph { get; set; }

    /// <summary>项目依赖图。</summary>
    public required ProjectDependencyGraph ProjectDependencyGraph { get; set; }

    /// <summary>项目索引。</summary>
    public required ProjectIndex ProjectIndex { get; set; }

    /// <summary>图分析器。</summary>
    public required GraphAnalytics Analytics { get; set; }

    /// <summary>持久化存储。</summary>
    public required IIndexStore Persistence { get; set; }

    /// <summary>图可视化。</summary>
    public required GraphVisualization Visualization { get; set; }

    /// <summary>语言插件。</summary>
    public required ILanguagePlugin Plugin { get; set; }

    /// <summary>语言插件工厂。</summary>
    public required Func<ILanguagePlugin> PluginFactory { get; set; }
}

/// <summary>嵌入索引状态 — 懒加载索引、初始化状态与最近向量目录。</summary>
internal sealed class CodeIndexEmbeddingState {
    /// <summary>嵌入索引。</summary>
    public EmbeddingIndex? Index { get; set; }

    /// <summary>初始化状态（0=未开始 1=进行中 2=完成）— 字段以支持 Interlocked。</summary>
    public int InitState;

    /// <summary>最近向量索引目录。</summary>
    public string? LastVectorIndexDir { get; set; }
}

/// <summary>自动加载状态 — 自动加载完成源与自动发现的工作区根。</summary>
internal sealed class CodeIndexAutoLoadState {
    /// <summary>自动加载完成源 — 字段以支持 Interlocked。</summary>
    public TaskCompletionSource<bool>? Completion;

    /// <summary>自动发现的工作区根。</summary>
    public string? WorkspaceRoot { get; set; }
}