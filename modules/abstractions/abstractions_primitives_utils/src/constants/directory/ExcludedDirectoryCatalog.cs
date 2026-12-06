namespace JoinCode.Abstractions.Constants;

/// <summary>
/// 排除目录目录 — 强制跳过的目录名唯一数据源
/// 消除 SessionInitStep/ProjectStructureRule/FileFilter/HotFileDetector/MarkdownWalker/CodeIndexExcludedDirCatalog
/// 多处硬编码排除目录列表的重复定义。
///
/// 分层集合(核心 → 扩展),每层基于上层追加,避免重复定义:
/// - <see cref="CodeIndexExcluded"/>: 核心集(4 个) — bin/obj/.git/归档目录
/// - <see cref="SearchExcluded"/>: 搜索集(7 个) — CodeIndexExcluded + .vs/.idea/node_modules
/// - <see cref="HotFileExcluded"/>: 热文件集(17 个) — SearchExcluded + .vscode/.svn/__pycache__/.gradle/build/dist/target/artifacts/.codegraph/.jcc
/// - <see cref="MarkdownWalkExcluded"/>: Markdown 遍历集(13 个) — CodeIndexExcluded + .svn/.hg/node_modules/.vs/.vscode/.idea/dist/build/out
/// - <see cref="AuditExcluded"/>: 审计集(8 个) — CodeIndexExcluded + .vs/artifacts/node_modules/.nuget
///
/// 排除原因:
/// - bin/obj: .NET 编译产物,扫描无意义且体积大
/// - .git: Git 内部目录,扫描无意义
/// - 归档目录: 删除归档的落点(名字由用户配置,见 <see cref="TrashDirectoryCatalog"/>),全是 .del 死文件
/// - .vs/.vscode/.idea: IDE 配置目录
/// - node_modules: npm 依赖目录,体积大
/// - .svn/.hg/.bzr/.jj/.sl: 其他 VCS 目录
/// - __pycache__/.gradle: Python/Gradle 缓存
/// - build/dist/target/out: 通用构建输出
/// - artifacts: 通用制品目录
/// - .codegraph/.jcc: 工具内部目录
/// - .nuget: NuGet 缓存
///
/// 单数据源+委托消费模式:所有消费方通过此 catalog 获取,禁止在消费方重复硬编码。
/// 例外: Roslyn 分析器(gen/aot_safety.generator)因独立性约束无法引用 abstractions,
/// 需本地维护与 <see cref="SearchExcluded"/> 同步的集合(见 ProjectStructureRule.cs 注释)。
///
/// 归档目录名是用户可配的(settings: current.trashDir),因此集合不能是编译期常量 —
/// 配置变更时由 <see cref="TrashDirectoryCatalog.Configure"/> 回调 <see cref="RebuildForTrashDirectory"/> 重建。
/// </summary>
public static class ExcludedDirectoryCatalog {
    private static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    private static FrozenSet<string> _codeIndexExcluded = FrozenSet<string>.Empty;
    private static string[] _codeIndexExcludedArray = [];
    private static FrozenSet<string> _searchExcluded = FrozenSet<string>.Empty;
    private static string[] _searchExcludedArray = [];
    private static FrozenSet<string> _hotFileExcluded = FrozenSet<string>.Empty;
    private static string[] _hotFileExcludedArray = [];
    private static FrozenSet<string> _markdownWalkExcluded = FrozenSet<string>.Empty;
    private static string[] _markdownWalkExcludedArray = [];
    private static FrozenSet<string> _auditExcluded = FrozenSet<string>.Empty;
    private static string[] _auditExcludedArray = [];

    static ExcludedDirectoryCatalog() => RebuildForTrashDirectory();

    /// <summary>
    /// 核心排除集(4 个) — bin/obj/.git/归档目录(OrdinalIgnoreCase)
    /// 唯一数据源:CodeIndexExcludedDirCatalog 及其他核心消费方通过此属性获取
    /// </summary>
    public static FrozenSet<string> CodeIndexExcluded => Volatile.Read(ref _codeIndexExcluded);

    /// <summary>
    /// 核心排除集数组形式(用于数组初始化场景,如 CodeIndexer foreach)
    /// </summary>
    public static string[] CodeIndexExcludedArray => Volatile.Read(ref _codeIndexExcludedArray);

    /// <summary>
    /// 搜索排除集(7 个) — CodeIndexExcluded + .vs/.idea/node_modules
    /// 用于项目结构分析等搜索场景(对齐 ProjectStructureRule 原 7 个集合)
    /// </summary>
    public static FrozenSet<string> SearchExcluded => Volatile.Read(ref _searchExcluded);

    /// <summary>
    /// 搜索排除集数组形式
    /// </summary>
    public static string[] SearchExcludedArray => Volatile.Read(ref _searchExcludedArray);

    /// <summary>
    /// 热文件排除集(17 个) — SearchExcluded + .vscode/.svn/__pycache__/.gradle/build/dist/target/artifacts/.codegraph/.jcc
    /// 用于 HotFileDetector
    /// </summary>
    public static FrozenSet<string> HotFileExcluded => Volatile.Read(ref _hotFileExcluded);

    /// <summary>
    /// 热文件排除集数组形式
    /// </summary>
    public static string[] HotFileExcludedArray => Volatile.Read(ref _hotFileExcludedArray);

    /// <summary>
    /// Markdown 遍历排除集(13 个) — CodeIndexExcluded + .svn/.hg/node_modules/.vs/.vscode/.idea/dist/build/out
    /// 用于 MarkdownWalker
    /// </summary>
    public static FrozenSet<string> MarkdownWalkExcluded => Volatile.Read(ref _markdownWalkExcluded);

    /// <summary>
    /// Markdown 遍历排除集数组形式
    /// </summary>
    public static string[] MarkdownWalkExcludedArray => Volatile.Read(ref _markdownWalkExcludedArray);

    /// <summary>
    /// 审计排除集(8 个) — CodeIndexExcluded + .vs/artifacts/node_modules/.nuget
    /// 用于 jcc_audit_ast_cli FileFilter
    /// </summary>
    public static FrozenSet<string> AuditExcluded => Volatile.Read(ref _auditExcluded);

    /// <summary>
    /// 审计排除集数组形式
    /// </summary>
    public static string[] AuditExcludedArray => Volatile.Read(ref _auditExcludedArray);

    /// <summary>
    /// 检查路径中是否包含被排除的目录段(基于 <see cref="CodeIndexExcluded"/>)
    /// 复用 CodeIndexExcludedDirCatalog.IsInExcludedDirectory 的实现逻辑(Span 切片,0-GC)
    /// </summary>
    /// <param name="filePath">文件路径</param>
    /// <returns>路径中包含排除目录段则返回 true</returns>
    public static bool IsInExcludedDirectory(string filePath) {
        var excluded = CodeIndexExcluded;
        var span = filePath.AsSpan();
        while (!span.IsEmpty) {
            var idx = span.IndexOfAny(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var segment = idx < 0 ? span : span[..idx];
            if (!segment.IsEmpty && excluded.Contains(segment.ToString())) {
                return true;
            }
            span = idx < 0 ? [] : span[(idx + 1)..];
        }
        return false;
    }

    /// <summary>
    /// 按当前归档目录名重建全部集合 — 由 <see cref="TrashDirectoryCatalog.Configure"/> 在配置变更后调用。
    /// </summary>
    internal static void RebuildForTrashDirectory() {
        string[] core = ["bin", "obj", ".git", TrashDirectoryCatalog.Name];
        var codeIndex = core.ToFrozenSet(Comparer);
        var search = BuildSet(core, ".vs", ".idea", "node_modules");
        var hotFile = BuildSet(search, ".vscode", ".svn", "__pycache__", ".gradle", "build", "dist", "target", "artifacts", ".codegraph", ".jcc");
        var markdownWalk = BuildSet(core, ".svn", ".hg", "node_modules", ".vs", ".vscode", ".idea", "dist", "build", "out");
        var audit = BuildSet(core, ".vs", "artifacts", "node_modules", ".nuget");

        Volatile.Write(ref _codeIndexExcluded, codeIndex);
        Volatile.Write(ref _codeIndexExcludedArray, core);
        Volatile.Write(ref _searchExcluded, search);
        Volatile.Write(ref _searchExcludedArray, search.ToArray());
        Volatile.Write(ref _hotFileExcluded, hotFile);
        Volatile.Write(ref _hotFileExcludedArray, hotFile.ToArray());
        Volatile.Write(ref _markdownWalkExcluded, markdownWalk);
        Volatile.Write(ref _markdownWalkExcludedArray, markdownWalk.ToArray());
        Volatile.Write(ref _auditExcluded, audit);
        Volatile.Write(ref _auditExcludedArray, audit.ToArray());
    }

    private static FrozenSet<string> BuildSet(IEnumerable<string> baseSet, params string[] extras) {
        var hash = new HashSet<string>(baseSet, Comparer);
        foreach (var e in extras) {
            hash.Add(e);
        }
        return hash.ToFrozenSet(Comparer);
    }
}
