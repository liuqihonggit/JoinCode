namespace NativeTui.Core.Repl;

/// <summary>@ 文件补全建议项 — 工作区相对路径（/ 分隔跨平台统一形态）。</summary>
/// <param name="RelativePath">相对工作区根的路径（/ 分隔 — 展示与 @ 引用共用）。</param>
public sealed record AtFileSuggestion(string RelativePath);

/// <summary>
/// @ 文件补全数据层 — 对齐基准 useTypeahead.tsx fileSuggestions 分支（纯数据层，无 UI）：
/// 触发键位/替换接线属 ReplShell/InputBuffer 域（未决问题）。工作区文件枚举
///（遍历层剪枝跳过 .git/node_modules 等忽略目录）+ 大仓库截断守卫 + 大小写不敏感包含过滤
/// + 路径短优先排序 + 上限 20。首次建议时建立内存索引；索引 TTL 30s 惰性重建
///（S11 遗留#4 轻量形态 — 无 FileSystemWatcher 接线成本，会话期目录变更最迟 30s 后自动可见；
/// 显式 Invalidate 立即重建通道保留供接线方主动消费）。
/// TASK413（对齐 Kimi Code 2.6 / 2.10）：
/// ① gitignore 命中文件不再直接排除，而是进入建议并降权排在未忽略文件之后（AtFileSuggester.IncludeIgnored=0 回退旧排除语义）；
/// ② 匹配质量分层 — 文件名/路径完全相等（精确）> 前缀（路径或文件名）> 包含，同质量未忽略优先再按路径短、字典序
///（AtFileSuggester.PreferExactMatch=0 回退仅按路径长度排序）。
/// </summary>
public sealed class AtFileSuggester
{
    /// <summary>建议条数上限（基准 typeahead file suggestions 上限 20）。</summary>
    public static readonly int MaxSuggestions = TuiParams.GetInt("AtFileSuggester.MaxSuggestions"); // yaml默认 20

    /// <summary>枚举文件数截断守卫（大仓库防卡死 — 基准 git ls-files 5s 超时的同步等价）。</summary>
    public static readonly int MaxIndexedFiles = TuiParams.GetInt("AtFileSuggester.MaxIndexedFiles"); // yaml默认 50000

    /// <summary>索引存活时长 ms（超时下次建议惰性重建 — 目录变更最迟此时长后可见）。</summary>
    public static readonly int IndexTimeToLiveMs = TuiParams.GetInt("AtFileSuggester.IndexTimeToLiveMs"); // yaml默认 30000

    /// <summary>是否包含被 gitignore 忽略的文件（TASK413 — 包含但降权排后；默认开）。</summary>
    public static readonly bool IncludeIgnoredFiles = TuiParams.GetInt("AtFileSuggester.IncludeIgnored") == 1;

    /// <summary>是否精确匹配优先（TASK413 — 精确 &gt; 前缀 &gt; 包含；默认开）。</summary>
    public static readonly bool PreferExactMatch = TuiParams.GetInt("AtFileSuggester.PreferExactMatch") == 1;

    /// <summary>忽略目录名（不踏入索引 — 版本库/依赖产物/构建产物/临时归置目录）。</summary>
    private static readonly string[] IgnoredDirectoryNames =
        [".git", "node_modules", "bin", "obj", "artifacts", ".xxx", ".vs", ".idea", "dist"];

    private readonly string _rootPath;
    private readonly StringComparison _pathComparison;
    private readonly Func<long> _clock;
    private readonly Func<string, bool>? _isIgnored;
    private readonly bool _includeIgnored;
    private readonly bool _preferExactMatch;
    private List<string>? _indexedFiles;
    private HashSet<string>? _ignoredPaths;
    private long _indexedAt;

    /// <summary>创建补全器 — rootPath 为工作区根目录；路径匹配大小写策略按平台（Windows 不敏感）；
    /// clock 为毫秒时钟注入（默认 Environment.TickCount64 — 测试确定性推进 TTL）；
    /// isIgnored 为 gitignore 判定委托（respectGitignore=true 时由 Host 注入 — 相对路径判定；
    /// null = 仅硬编码忽略目录生效）；includeIgnored / preferExactMatch 为 TuiParam 开关的实例覆盖
    /// （null = 读静态默认值，测试可显式传 false 验证关闭开关回退旧行为）。</summary>
    public AtFileSuggester(string rootPath, Func<long>? clock = null, Func<string, bool>? isIgnored = null,
        bool? includeIgnored = null, bool? preferExactMatch = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        _rootPath = rootPath;
        _pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _clock = clock ?? DefaultClock;
        _isIgnored = isIgnored;
        _includeIgnored = includeIgnored ?? IncludeIgnoredFiles;
        _preferExactMatch = preferExactMatch ?? PreferExactMatch;
    }

    /// <summary>默认毫秒时钟（Environment.TickCount64 — 非负单调回绕安全，仅用于 TTL 差值判定）。</summary>
    private static long DefaultClock() => Environment.TickCount64;

    /// <summary>建议清单 — prefix 大小写不敏感包含匹配（空前缀 = 全部）；TASK413 质量分层：
    /// 精确（文件名/路径全等）→ 前缀（文件名/路径前缀）→ 包含，同质量未忽略优先，再路径短优先 + 字典序，上限 MaxSuggestions。</summary>
    public IReadOnlyList<AtFileSuggestion> Suggest(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var files = EnsureIndexed();
        if (prefix.Length == 0)
        {
            return files
                .OrderBy(IgnoredRank)
                .ThenBy(path => path.Length)
                .ThenBy(path => path, StringComparer.Ordinal)
                .Take(MaxSuggestions)
                .Select(path => new AtFileSuggestion(path))
                .ToList();
        }

        return files
            .Where(path => path.Contains(prefix, _pathComparison))
            .OrderBy(path => QualityRank(path, prefix))
            .ThenBy(IgnoredRank)
            .ThenBy(path => path.Length)
            .ThenBy(path => path, StringComparer.Ordinal)
            .Take(MaxSuggestions)
            .Select(path => new AtFileSuggestion(path))
            .ToList();
    }

    /// <summary>匹配质量分层（TASK413）：0 = 文件名或完整路径与查询完全相等（精确）；1 = 文件名或路径以查询为前缀；2 = 包含命中。
    /// PreferExactMatch 关闭时恒 0（回退旧行为 — 仅靠后续路径长度排序）。</summary>
    private int QualityRank(string path, string prefix)
    {
        if (!_preferExactMatch)
        {
            return 0;
        }

        var fileStart = path.LastIndexOf('/') + 1;
        var fileName = fileStart == 0 ? path : path[fileStart..];
        if (string.Equals(path, prefix, _pathComparison) || string.Equals(fileName, prefix, _pathComparison))
        {
            return 0;
        }

        return path.StartsWith(prefix, _pathComparison) || fileName.StartsWith(prefix, _pathComparison) ? 1 : 2;
    }

    /// <summary>gitignore 忽略降权标记 — 被忽略文件排在同质量未忽略文件之后（IncludeIgnored 关闭时索引里本就没有被忽略文件）。</summary>
    private int IgnoredRank(string path) => _ignoredPaths is not null && _ignoredPaths.Contains(path) ? 1 : 0;

    /// <summary>全清单（S12 四域接线 — QuickOpen 对话框数据源）：索引就绪后的完整相对路径清单
    ///（EnsureIndexed 懒加载 + MaxIndexedFiles 截断守卫 + TTL 复用同一语义 — 大仓库防御由
    /// 索引层 Take 截断保证）；副本投影（[..] 展开 — 内部索引不别名暴露，消费方排序/过滤不回写）。</summary>
    public IReadOnlyList<string> AllFiles() => [.. EnsureIndexed()];

    /// <summary>清空索引（下次建议重建 — 显式立即失效通道，供接线方目录变更后主动消费）。</summary>
    public void Invalidate()
    {
        _indexedFiles = null;
        _ignoredPaths = null;
    }

    /// <summary>确保索引就绪（懒加载 — 首次建议触发枚举；TTL 内存活复用，超时置空重建）。
    /// IncludeIgnored 开启时不再按 isIgnored 剔除文件，改为记录忽略集合供排序降权。</summary>
    private List<string> EnsureIndexed()
    {
        if (_indexedFiles is not null && _clock() - _indexedAt < IndexTimeToLiveMs)
        {
            return _indexedFiles;
        }

        var ignored = IgnoredDirectoryNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var relativePaths = EnumerateFilesSkippingIgnored(ignored)
            .Take(MaxIndexedFiles)
            .Select(ToRelativePath)
            .ToList();
        var ignoredPaths = new HashSet<string>(StringComparer.Ordinal);
        if (_isIgnored is not null)
        {
            if (_includeIgnored)
            {
                foreach (var rel in relativePaths.Where(_isIgnored))
                {
                    ignoredPaths.Add(rel);
                }
            }
            else
            {
                relativePaths = relativePaths.Where(rel => !_isIgnored(rel)).ToList();
            }
        }

        relativePaths.Sort(StringComparer.Ordinal);
        _ignoredPaths = ignoredPaths;
        _indexedFiles = relativePaths;
        _indexedAt = _clock();
        return _indexedFiles;
    }

    /// <summary>广度优先枚举 — 忽略目录整棵跳过（剪枝在遍历层非过滤层 — .git/node_modules 不踏入）；
    /// 目录消失/拒绝访问静默跳过（枚举竞态容忍）。</summary>
    private IEnumerable<string> EnumerateFilesSkippingIgnored(HashSet<string> ignored)
    {
        var pending = new Queue<string>();
        pending.Enqueue(_rootPath);
        while (pending.Count > 0)
        {
            var directory = pending.Dequeue();
            IEnumerable<string> files;
            IEnumerable<string> directories;
            try
            {
                files = Directory.EnumerateFiles(directory);
                directories = Directory.EnumerateDirectories(directory);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                yield return file;
            }

            foreach (var subdirectory in directories.Where(name => !ignored.Contains(Path.GetFileName(name))))
            {
                pending.Enqueue(subdirectory);
            }
        }
    }

    /// <summary>绝对路径 → 相对路径（/ 分隔统一展示形态）。</summary>
    private string ToRelativePath(string absolutePath) =>
        Path.GetRelativePath(_rootPath, absolutePath).Replace('\\', '/');
}
