namespace JccAuditCli;

/// <summary>
/// 快速项目加载器：用 ProjectCollection 并行加载 csproj + 预编译 DLL 引用 + 直接创建 CSharpCompilation
/// 跳过 MSBuildWorkspace 开销，预计加载时间从 87s 降到 5-10s
/// </summary>
public static class FastProjectLoader {
    private static readonly int MaxConcurrency = Math.Min(Environment.ProcessorCount, 16);

    /// <summary>全局 MetadataReference 缓存：相同 DLL 路径只创建一次</summary>
    private static readonly ConcurrentDictionary<string, MetadataReference> _refCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 并行加载所有 csproj 并创建 CSharpCompilation
    /// 返回 (项目名, Compilation) 列表
    /// </summary>
    public static async Task<List<LoadedProjectCompilation>> LoadCompilationsAsync(
        IReadOnlyList<string> projectPaths, CancellationToken ct = default, TextWriter? log = null) {
        var output = log ?? Console.Out;
        var loadSw = System.Diagnostics.Stopwatch.StartNew();

        // 阶段1：并行加载 MSBuild 项目（每个 Task 用独立 ProjectCollection，线程安全）
        var msbuildProjects = new ConcurrentBag<(string Path, Microsoft.Build.Evaluation.Project Project, Microsoft.Build.Evaluation.ProjectCollection Collection)>();
        var loadedCount = 0;

        projectPaths
            .AsCpuParallel()
            .WithDegreeOfParallelism(MaxConcurrency)
            .WithCancellation(ct)
            .ForAll(projectPath => {
                try {
                    var pc = new Microsoft.Build.Evaluation.ProjectCollection();
                    var project = pc.LoadProject(projectPath);
                    msbuildProjects.Add((projectPath, project, pc));
                    var count = Interlocked.Increment(ref loadedCount);
                    if (count % 10 == 0)
                        output.WriteLine($"  [加载 {count}/{projectPaths.Count}]...");
                } catch (Exception ex) {
                    Console.Error.WriteLine($"  加载项目失败: {Path.GetFileName(projectPath)} - {ex.Message}");
                }
            });
        loadSw.Stop();
        output.WriteLine($"  [统计] MSBuild 项目加载完成 ({msbuildProjects.Count}/{projectPaths.Count})，耗时: {loadSw.Elapsed.TotalSeconds:F1}s");

        // 阶段2：为每个项目创建 CSharpCompilation
        var compileSw = System.Diagnostics.Stopwatch.StartNew();
        var compilations = new ConcurrentBag<LoadedProjectCompilation>();
        var projectGraph = BuildProjectReferenceGraph(msbuildProjects);
        var compiledCount = 0;

        msbuildProjects
            .AsCpuParallel()
            .WithDegreeOfParallelism(MaxConcurrency)
            .WithCancellation(ct)
            .ForAll(item => {
                try {
                    var compilation = CreateCompilation(item.Project, item.Path, projectGraph);
                    if (compilation is not null) {
                        compilations.Add(CreateLoadedProjectCompilation(item.Project, item.Path, compilation));
                    }
                    var count = Interlocked.Increment(ref compiledCount);
                    if (count % 10 == 0)
                        output.WriteLine($"  [编译 {count}/{msbuildProjects.Count}]...");
                } catch (Exception ex) {
                    Console.Error.WriteLine($"  创建 Compilation 失败: {Path.GetFileName(item.Path)} - {ex.Message}");
                    Interlocked.Increment(ref compiledCount);
                }
            });
        compileSw.Stop();
        output.WriteLine($"  [统计] Compilation 创建完成 ({compilations.Count}/{msbuildProjects.Count})，耗时: {compileSw.Elapsed.TotalSeconds:F1}s");

        foreach (var item in msbuildProjects) item.Collection.Dispose();
        return compilations.ToList();
    }

    /// <summary>
    /// 并行加载 + 创建 Compilation，通过 Channel 流式输出（流水线模式：消费者可提前开始分析）
    /// </summary>
    public static async Task LoadCompilationsToChannelAsync(
        IReadOnlyList<string> projectPaths,
        System.Threading.Channels.ChannelWriter<LoadedProjectCompilation> writer,
        CancellationToken ct = default,
        TextWriter? log = null) {
        var output = log ?? Console.Out;
        var loadSw = System.Diagnostics.Stopwatch.StartNew();

        // 阶段1：并行加载 MSBuild 项目
        var msbuildProjects = new ConcurrentBag<(string Path, Microsoft.Build.Evaluation.Project Project, Microsoft.Build.Evaluation.ProjectCollection Collection)>();
        var loadedCount = 0;

        projectPaths
            .AsCpuParallel()
            .WithDegreeOfParallelism(MaxConcurrency)
            .WithCancellation(ct)
            .ForAll(projectPath => {
                try {
                    var pc = new Microsoft.Build.Evaluation.ProjectCollection();
                    var project = pc.LoadProject(projectPath);
                    msbuildProjects.Add((projectPath, project, pc));
                    var count = Interlocked.Increment(ref loadedCount);
                    if (count % 10 == 0)
                        output.WriteLine($"  [加载 {count}/{projectPaths.Count}]...");
                } catch (Exception ex) {
                    Console.Error.WriteLine($"  加载项目失败: {Path.GetFileName(projectPath)} - {ex.Message}");
                }
            });
        loadSw.Stop();
        output.WriteLine($"  [统计] MSBuild 项目加载完成 ({msbuildProjects.Count}/{projectPaths.Count})，耗时: {loadSw.Elapsed.TotalSeconds:F1}s");

        // 阶段2：并行创建 Compilation，完成后立即写入 Channel（消费者可提前开始分析）
        var compileSw = System.Diagnostics.Stopwatch.StartNew();
        var projectGraph = BuildProjectReferenceGraph(msbuildProjects);
        var compiledCount = 0;

        await BoundedWorkQueue.RunAsync(
            msbuildProjects.ToList(),
            MaxConcurrency,
            async (item, token) => {
                try {
                    var compilation = CreateCompilation(item.Project, item.Path, projectGraph);
                    if (compilation is not null) {
                        await writer.WriteAsync(CreateLoadedProjectCompilation(item.Project, item.Path, compilation), token).ConfigureAwait(false);
                    }
                    var count = Interlocked.Increment(ref compiledCount);
                    if (count % 10 == 0)
                        output.WriteLine($"  [编译 {count}/{msbuildProjects.Count}]...");
                } catch (Exception ex) {
                    Console.Error.WriteLine($"  创建 Compilation 失败: {Path.GetFileName(item.Path)} - {ex.Message}");
                    Interlocked.Increment(ref compiledCount);
                }
            },
            ct).ConfigureAwait(false);
        foreach (var item in msbuildProjects) item.Collection.Dispose();
        writer.TryComplete();
        compileSw.Stop();
        output.WriteLine($"  [统计] Compilation 创建完成，耗时: {compileSw.Elapsed.TotalSeconds:F1}s");
    }

    /// <summary>从缓存获取或创建 MetadataReference（相同 DLL 路径只创建一次）</summary>
    private static LoadedProjectCompilation CreateLoadedProjectCompilation(
        Microsoft.Build.Evaluation.Project project, string projectPath, CSharpCompilation compilation) {
        var name = project.GetPropertyValue("AssemblyName");
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(projectPath);
        return new LoadedProjectCompilation(
            name,
            projectPath,
            compilation,
            project.GetPropertyValue("JccApiVisibility"),
            project.GetPropertyValue("ProjectType"));
    }

    private static MetadataReference? GetOrCreateReference(string dllPath) {
        if (_refCache.TryGetValue(dllPath, out var cached)) return cached;
        try {
            if (AssemblyName.GetAssemblyName(dllPath).Name is null) return null;
            var reference = MetadataReference.CreateFromFile(dllPath);
            _refCache.TryAdd(dllPath, reference);
            return reference;
        } catch {
            return null;
        }
    }

    /// <summary>按程序集简单名去重，保留先加入的引用（项目/包引用优先于运行时框架 DLL）。</summary>
    internal static List<MetadataReference> DeduplicateReferencesByAssemblyName(List<MetadataReference> references) {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<MetadataReference>(references.Count);
        foreach (var reference in references) {
            var path = (reference as PortableExecutableReference)?.FilePath;
            var key = string.IsNullOrEmpty(path)
                ? reference.Display ?? string.Empty
                : Path.GetFileNameWithoutExtension(path) ?? string.Empty;
            if (seen.Add(key)) result.Add(reference);
        }
        return result;
    }

    private const string ImplicitUsingsSource = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    /// <summary>
    /// MSBuild 求值不会展开 SDK 生成的 GlobalUsings 文件，这里按 ImplicitUsings 属性补一份等价语法树。
    /// </summary>
    private static SyntaxTree? CreateImplicitUsingsTree(Microsoft.Build.Evaluation.Project msbuildProject, string projectDir) {
        var lines = new List<string>();
        var implicitUsings = msbuildProject.GetPropertyValue("ImplicitUsings");
        if (implicitUsings.Equals("enable", StringComparison.OrdinalIgnoreCase)
            || implicitUsings.Equals("true", StringComparison.OrdinalIgnoreCase)) {
            lines.AddRange(ImplicitUsingsSource.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        var seen = new HashSet<string>(lines, StringComparer.Ordinal);
        foreach (var item in msbuildProject.GetItems("Using")) AddUsingLine(item, lines, seen);
        if (lines.Count == 0) return null;
        var virtualPath = Path.Combine(projectDir, "obj", "__ImplicitUsings.g.cs");
        return CSharpSyntaxTree.ParseText(string.Join('\n', lines), path: virtualPath);
    }

    private static void AddUsingLine(
        Microsoft.Build.Evaluation.ProjectItem item, List<string> lines, HashSet<string> seen) {
        var include = item.EvaluatedInclude.Trim();
        if (include.Length == 0) return;
        var alias = item.GetMetadataValue("Alias");
        var statement = alias.Length > 0
            ? $"global using {alias} = {include};"
            : item.GetMetadataValue("Static").Equals("true", StringComparison.OrdinalIgnoreCase)
                ? $"global using static {include};"
                : $"global using {include};";
        if (seen.Add(statement)) lines.Add(statement);
    }

    private static List<SyntaxTree> ParseSyntaxTrees(Microsoft.Build.Evaluation.Project msbuildProject, string projectDir) {
        var sourceFiles = msbuildProject.GetItems("Compile")
            .Where(i => !i.EvaluatedInclude.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase))
            .Select(i => Path.GetFullPath(Path.Combine(projectDir, i.EvaluatedInclude)))
            .Where(File.Exists)
            .ToList();
        sourceFiles.AddRange(FindGeneratedSourceFiles(msbuildProject, projectDir));
        if (sourceFiles.Count == 0) return [];

        // 解析源文件为 SyntaxTree（用 AsCpuParallel 链式，AOT 兼容）
        var syntaxTrees = sourceFiles
            .AsCpuParallel()
            .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), path: path))
            .ToList();
        var implicitUsingsTree = CreateImplicitUsingsTree(msbuildProject, projectDir);
        if (implicitUsingsTree is not null) syntaxTrees.Add(implicitUsingsTree);
        var internalsVisibleToTree = CreateInternalsVisibleToTree(msbuildProject, projectDir);
        if (internalsVisibleToTree is not null) syntaxTrees.Add(internalsVisibleToTree);
        return syntaxTrees;
    }

    /// <summary>
    /// 补齐 source generator 输出：生成代码中的调用边（如插件目录工厂）决定产品方法可达性。
    /// </summary>
    private static List<string> FindGeneratedSourceFiles(
        Microsoft.Build.Evaluation.Project msbuildProject, string projectDir) {
        var projectName = msbuildProject.GetPropertyValue("MSBuildProjectName");
        if (string.IsNullOrWhiteSpace(projectName)) projectName = Path.GetFileNameWithoutExtension(projectDir);
        var config = msbuildProject.GetPropertyValue("Configuration");
        if (string.IsNullOrWhiteSpace(config)) config = "Debug";
        var tfm = msbuildProject.GetPropertyValue("TargetFramework");
        if (string.IsNullOrWhiteSpace(tfm)) tfm = "net10.0";
        var roots = new[] {
            Path.Combine(FindRepoRoot(), "artifacts", "obj", projectName, config, tfm, "generated"),
            Path.Combine(projectDir, "obj", config, tfm, "generated"),
        };
        var files = new List<string>();
        foreach (var root in roots) {
            if (!Directory.Exists(root)) continue;
            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)) {
                if (IsSkippedFrameworkGenerator(root, file)) continue;
                files.Add(file);
            }
        }
        return files;
    }

    private static readonly HashSet<string> SkippedFrameworkGenerators = new(StringComparer.OrdinalIgnoreCase) {
        "System.Text.Json.SourceGeneration",
        "System.Text.RegularExpressions.Generator",
        "Microsoft.Extensions.Configuration.Binder.SourceGeneration",
        "Microsoft.Interop.LibraryImportGenerator",
    };

    private static bool IsSkippedFrameworkGenerator(string root, string file) {
        var relative = Path.GetRelativePath(root, file);
        var separator = relative.IndexOfAny(['\\', '/']);
        if (separator <= 0) return false;
        return SkippedFrameworkGenerators.Contains(relative[..separator]);
    }

    /// <summary>
    /// MSBuild 的 InternalsVisibleTo 项由 SDK 生成 AssemblyInfo 特性，这里补一份等价语法树，
    /// 否则测试程序集无法绑定产品程序集的 internal 成员。
    /// </summary>
    private static SyntaxTree? CreateInternalsVisibleToTree(
        Microsoft.Build.Evaluation.Project msbuildProject, string projectDir) {
        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in msbuildProject.GetItems("InternalsVisibleTo")) {
            var include = item.EvaluatedInclude.Trim();
            if (include.Length == 0) continue;
            var key = item.GetMetadataValue("Key").Trim();
            var argument = key.Length > 0 ? $"{include}, PublicKey={key}" : include;
            var statement = $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{argument}\")]";
            if (seen.Add(statement)) lines.Add(statement);
        }
        if (lines.Count == 0) return null;
        var virtualPath = Path.Combine(projectDir, "obj", "__JccInternalsVisibleTo.g.cs");
        return CSharpSyntaxTree.ParseText(string.Join('\n', lines), path: virtualPath);
    }

    /// <summary>
    /// 从 MSBuild 项目创建 CSharpCompilation
    /// </summary>
    private static CSharpCompilation? CreateCompilation(
        Microsoft.Build.Evaluation.Project msbuildProject,
        string projectPath,
        IReadOnlyDictionary<string, List<string>> projectGraph) {
        var projectDir = Path.GetDirectoryName(projectPath)
            ?? throw new ArgumentException("项目路径没有父目录: " + projectPath, nameof(projectPath));

        var syntaxTrees = ParseSyntaxTrees(msbuildProject, projectDir);
        if (syntaxTrees.Count == 0) return null;

        // 提取引用：优先用 .deps.json（完整 transitive 依赖），回退到手动解析
        var metadataReferences = new List<MetadataReference>();
        var nugetRoot = FindNugetRoot(projectDir);
        var projectReferences = CollectTransitiveProjectReferencePaths(projectPath, projectGraph);

        // 尝试从 .deps.json 加载完整引用
        var depsReferences = LoadReferencesFromDepsJson(msbuildProject, projectDir, nugetRoot, projectReferences);
        if (depsReferences.Count > 0) {
            metadataReferences.AddRange(depsReferences);
        } else {
            AddManualReferences(msbuildProject, projectDir, nugetRoot, projectReferences, metadataReferences);
        }

        // 添加基础引用：所有 .NET 运行时框架 DLL（缓存后只创建一次）
        var runtimeDir = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
        foreach (var frameworkDll in Directory.GetFiles(runtimeDir, "*.dll")) {
            var reference = GetOrCreateReference(frameworkDll);
            if (reference is not null) metadataReferences.Add(reference);
        }
        metadataReferences = DeduplicateReferencesByAssemblyName(metadataReferences);

        // 编译选项
        var nullable = msbuildProject.GetPropertyValue("Nullable");
        var langVersion = msbuildProject.GetPropertyValue("LangVersion");

        var parseOptions = new CSharpParseOptions(
            languageVersion: langVersion == "latest" ? LanguageVersion.Latest : LanguageVersion.Default,
            documentationMode: DocumentationMode.None);

        var compilationOptions = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: nullable == "enable" ? NullableContextOptions.Enable : NullableContextOptions.Disable,
            assemblyIdentityComparer: DesktopAssemblyIdentityComparer.Default);

        var assemblyName = msbuildProject.GetPropertyValue("AssemblyName") ?? Path.GetFileNameWithoutExtension(projectPath);

        return CSharpCompilation.Create(
            assemblyName,
            syntaxTrees,
            metadataReferences,
            compilationOptions);
    }

    /// <summary>手动解析 PackageReference + ProjectReference 添加引用</summary>
    private static void AddManualReferences(
        Microsoft.Build.Evaluation.Project msbuildProject,
        string projectDir,
        string? nugetRoot,
        IReadOnlyList<string> projectReferences,
        List<MetadataReference> metadataReferences) {
        foreach (var pkg in msbuildProject.GetItems("PackageReference")) {
            var pkgName = pkg.EvaluatedInclude;
            var pkgVersion = pkg.GetMetadataValue("Version");
            var dllPath = FindPackageDll(nugetRoot, pkgName, pkgVersion);
            if (dllPath is null) continue;
            var reference = GetOrCreateReference(dllPath);
            if (reference is not null) metadataReferences.Add(reference);
            else Console.Error.WriteLine($"  加载包引用失败: {pkgName}");
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var referencePath in projectReferences) {
            AddResolvedProjectReference(referencePath, projectDir, msbuildProject, metadataReferences, seen);
        }
    }

    private static void AddResolvedProjectReference(
        string referencePath,
        string projectDir,
        Microsoft.Build.Evaluation.Project msbuildProject,
        List<MetadataReference> metadataReferences,
        HashSet<string> seen) {
        var dllPath = FindProjectOutputDll(referencePath, projectDir, msbuildProject);
        if (dllPath is null || !seen.Add(dllPath)) return;
        var reference = GetOrCreateReference(dllPath);
        if (reference is not null) metadataReferences.Add(reference);
        else Console.Error.WriteLine($"  加载项目引用失败: {referencePath}");
    }

    /// <summary>
    /// 从 .deps.json 加载完整 transitive 依赖引用
    /// </summary>
    private static List<MetadataReference> LoadReferencesFromDepsJson(
        Microsoft.Build.Evaluation.Project msbuildProject,
        string projectDir,
        string? nugetRoot,
        IReadOnlyList<string> projectReferences) {
        var references = new List<MetadataReference>();
        var assemblyName = msbuildProject.GetPropertyValue("AssemblyName") ?? Path.GetFileNameWithoutExtension(projectDir);
        var repoRoot = FindRepoRoot();

        var depsPath = FindDepsJson(assemblyName, repoRoot);
        if (depsPath is null || !File.Exists(depsPath)) return references;

        ParseDepsJson(depsPath, nugetRoot, assemblyName, references);

        // 添加 ProjectReference（含传递闭包）的预编译 DLL
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var referencePath in projectReferences) {
            AddResolvedProjectReference(referencePath, projectDir, msbuildProject, references, seen);
        }

        return references;
    }

    private static Dictionary<string, List<string>> BuildProjectReferenceGraph(
        IEnumerable<(string Path, Microsoft.Build.Evaluation.Project Project, Microsoft.Build.Evaluation.ProjectCollection Collection)> projects) {
        var graph = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>();
        foreach (var item in projects) {
            var fullPath = Path.GetFullPath(item.Path);
            graph[fullPath] = ReadProjectReferences(item.Project, fullPath);
            pending.Enqueue(fullPath);
        }
        // 作用域过滤时被引用项目可能不在已加载列表内，需递归求值其 csproj 才能拿到完整传递闭包。
        while (pending.Count > 0) {
            var projectPath = pending.Dequeue();
            if (!graph.TryGetValue(projectPath, out var references)) continue;
            foreach (var reference in references) {
                if (graph.ContainsKey(reference)) continue;
                graph[reference] = LoadProjectReferencesFromDisk(reference);
                pending.Enqueue(reference);
            }
        }
        return graph;
    }

    private static List<string> ReadProjectReferences(
        Microsoft.Build.Evaluation.Project project, string projectPath) {
        var projectDir = Path.GetDirectoryName(projectPath) ?? string.Empty;
        var references = new List<string>();
        foreach (var reference in project.GetItems("ProjectReference")) {
            if (reference.GetMetadataValue("ReferenceOutputAssembly").Equals("false", StringComparison.OrdinalIgnoreCase)) continue;
            references.Add(ResolveProjectReferencePath(reference.EvaluatedInclude, projectDir));
        }
        return references;
    }

    private static List<string> LoadProjectReferencesFromDisk(string projectPath) {
        if (!File.Exists(projectPath)) return new List<string>();
        try {
            using var collection = new Microsoft.Build.Evaluation.ProjectCollection();
            var project = collection.LoadProject(projectPath);
            return ReadProjectReferences(project, projectPath);
        } catch {
            return new List<string>();
        }
    }

    private static string ResolveProjectReferencePath(string include, string projectDir) {
        var combined = Path.IsPathRooted(include) ? include : Path.Combine(projectDir, include);
        return Path.GetFullPath(combined);
    }

    private static List<string> CollectTransitiveProjectReferencePaths(
        string projectPath, IReadOnlyDictionary<string, List<string>> graph) {
        var start = Path.GetFullPath(projectPath);
        var result = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start };
        var stack = new Stack<string>();
        if (graph.TryGetValue(start, out var direct)) {
            foreach (var reference in direct) stack.Push(reference);
        }
        while (stack.Count > 0) {
            var current = stack.Pop();
            if (!visited.Add(current)) continue;
            result.Add(current);
            if (graph.TryGetValue(current, out var next)) {
                foreach (var reference in next) stack.Push(reference);
            }
        }
        return result;
    }

    /// <summary>
    /// 解析 .deps.json 的 targets 节点，提取包引用
    /// </summary>
    private static void ParseDepsJson(string depsPath, string? nugetRoot, string assemblyName, List<MetadataReference> references) {
        if (nugetRoot is null) return;
        try {
            var json = File.ReadAllText(depsPath);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("targets", out var targets)) return;

            foreach (var target in targets.EnumerateObject()) {
                if (!HasAnyEntries(target.Value)) continue;
                ExtractPackageReferences(target.Value, nugetRoot, assemblyName, references);
                break; // 取第一个非空 target（RID 专用 target 可能排在前面）
            }
        } catch (Exception ex) {
            Console.Error.WriteLine($"  解析 .deps.json 失败: {depsPath} - {ex.Message}");
        }
    }

    private static bool HasAnyEntries(JsonElement element) {
        foreach (var _ in element.EnumerateObject()) return true;
        return false;
    }

    /// <summary>
    /// 从 target 节点提取包引用
    /// </summary>
    private static void ExtractPackageReferences(JsonElement targetValue, string nugetRoot, string assemblyName, List<MetadataReference> references) {
        foreach (var pkg in targetValue.EnumerateObject()) {
            var parts = pkg.Name.Split('/');
            var pkgName = parts[0];
            var version = parts.Length > 1 ? parts[1] : "";
            if (pkgName == assemblyName) continue;

            AddRuntimeReferences(pkg.Value, nugetRoot, pkgName, version, "runtime", references);
            AddRuntimeReferences(pkg.Value, nugetRoot, pkgName, version, "compile", references);
        }
    }

    /// <summary>
    /// 添加 runtime/compile 节点中的 DLL 引用
    /// </summary>
    private static void AddRuntimeReferences(JsonElement pkgValue, string nugetRoot, string pkgName, string version, string property, List<MetadataReference> references) {
        if (!pkgValue.TryGetProperty(property, out var runtime)) return;
        foreach (var rt in runtime.EnumerateObject()) {
            var fullPath = Path.Combine(nugetRoot, pkgName.ToLowerInvariant(), version, rt.Name);
            if (!File.Exists(fullPath)) continue;
            var reference = GetOrCreateReference(fullPath);
            if (reference is not null) references.Add(reference);
        }
    }

    /// <summary>
    /// 查找 .deps.json 文件
    /// </summary>
    private static string? FindDepsJson(string assemblyName, string repoRoot) {
        var artifactsBin = Path.Combine(repoRoot, "artifacts", "bin");
        if (!Directory.Exists(artifactsBin)) return null;
        var depsFiles = Directory.GetFiles(artifactsBin, $"{assemblyName}.deps.json", SearchOption.AllDirectories);
        return depsFiles.FirstOrDefault(d => d.Contains("Debug", StringComparison.OrdinalIgnoreCase) &&
                                               d.Contains("net10.0", StringComparison.OrdinalIgnoreCase))
               ?? depsFiles.FirstOrDefault();
    }

    /// <summary>
    /// 查找 nuget 包根目录
    /// </summary>
    private static string? FindNugetRoot(string projectDir) {
        var dir = projectDir;
        while (dir is not null) {
            var nuget = Path.Combine(dir, ".nuget", "packages");
            if (Directory.Exists(nuget)) return nuget;
            dir = Path.GetDirectoryName(dir);
        }
        var globalCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        return Directory.Exists(globalCache) ? globalCache : null;
    }

    /// <summary>
    /// 在 nuget 缓存中查找包 DLL
    /// </summary>
    private static string? FindPackageDll(string? nugetRoot, string pkgName, string pkgVersion) {
        if (nugetRoot is null) return null;
        var pkgDir = Path.Combine(nugetRoot, pkgName.ToLowerInvariant());
        if (!Directory.Exists(pkgDir)) return null;

        var versionDir = !string.IsNullOrEmpty(pkgVersion)
            ? Path.Combine(pkgDir, pkgVersion)
            : Directory.GetDirectories(pkgDir).OrderByDescending(d => d).FirstOrDefault();

        if (versionDir is null || !Directory.Exists(versionDir)) return null;

        var libDirs = Directory.GetDirectories(versionDir, "lib", SearchOption.AllDirectories);
        foreach (var libDir in libDirs) {
            var tfms = new[] { "net10.0", "net9.0", "net8.0", "netstandard2.0", "netstandard2.1", "net6.0", "net7.0" };
            foreach (var tfm in tfms) {
                var dllPath = Path.Combine(libDir, tfm, $"{pkgName}.dll");
                if (File.Exists(dllPath)) return dllPath;
            }
            var dll = Directory.GetFiles(libDir, "*.dll", SearchOption.AllDirectories)
                .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f) == pkgName);
            if (dll is not null) return dll;
        }

        return null;
    }

    private static readonly ConcurrentDictionary<string, string> _assemblyNameCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 解析 ProjectReference 输出 DLL：按被引用项目 AssemblyName 精确匹配，避免把依赖 DLL 当主输出。
    /// </summary>
    private static string? FindProjectOutputDll(
        string referenceInclude, string projectDir, Microsoft.Build.Evaluation.Project msbuildProject) {
        var refFullPath = ResolveProjectReferencePath(referenceInclude, projectDir);
        var refDir = Path.GetDirectoryName(refFullPath) ?? projectDir;
        var projectName = Path.GetFileNameWithoutExtension(refFullPath);
        var assemblyName = ReadProjectAssemblyName(refFullPath) ?? projectName;
        var config = msbuildProject.GetPropertyValue("Configuration");
        if (string.IsNullOrWhiteSpace(config)) config = "Debug";
        var tfm = msbuildProject.GetPropertyValue("TargetFramework");
        if (string.IsNullOrWhiteSpace(tfm)) tfm = "net10.0";
        var repoRoot = FindRepoRoot();
        var candidates = new[] {
            Path.Combine(refDir, "bin", config, tfm, assemblyName + ".dll"),
            Path.Combine(refDir, "bin", "Debug", "net10.0", assemblyName + ".dll"),
            Path.Combine(refDir, "bin", "Release", "net10.0", assemblyName + ".dll"),
            Path.Combine(repoRoot, "artifacts", "bin", projectName, config, tfm, assemblyName + ".dll"),
            Path.Combine(repoRoot, "artifacts", "bin", projectName, "Debug", "net10.0", assemblyName + ".dll"),
            Path.Combine(repoRoot, "artifacts", "bin", projectName, "Release", "net10.0", assemblyName + ".dll"),
        };
        foreach (var candidate in candidates) {
            if (File.Exists(candidate)) return candidate;
        }
        return FindArtifactsProjectOutputDll(projectName, assemblyName);
    }

    private static string? FindArtifactsProjectOutputDll(string projectName, string assemblyName) {
        var artifactsBin = Path.Combine(FindRepoRoot(), "artifacts", "bin");
        var projectBinDir = Path.Combine(artifactsBin, projectName);
        if (!Directory.Exists(projectBinDir)) return null;
        var candidates = Directory.GetFiles(projectBinDir, assemblyName + ".dll", SearchOption.AllDirectories);
        return candidates.FirstOrDefault(d => d.Contains("Debug", StringComparison.OrdinalIgnoreCase)
                                              && d.Contains("net10.0", StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault();
    }

    private static string? ReadProjectAssemblyName(string projectPath) {
        var cached = _assemblyNameCache.GetOrAdd(projectPath, path => {
            try {
                var document = System.Xml.Linq.XDocument.Load(path);
                var name = document.Descendants()
                    .Where(e => e.Name.LocalName == "AssemblyName")
                    .Select(e => e.Value.Trim())
                    .FirstOrDefault(v => v.Length > 0 && !v.Contains("$(", StringComparison.Ordinal));
                return name ?? string.Empty;
            } catch {
                return string.Empty;
            }
        });
        return cached.Length > 0 ? cached : null;
    }

    /// <summary>
    /// 查找仓库根目录
    /// </summary>
    private static string FindRepoRoot() {
        var dir = AppContext.BaseDirectory;
        while (dir is not null) {
            if (File.Exists(Path.Combine(dir, "Directory.Build.props")))
                return dir;
            dir = Path.GetDirectoryName(dir);
        }
        return Directory.GetCurrentDirectory();
    }
}
