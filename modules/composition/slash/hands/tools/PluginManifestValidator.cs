namespace JoinCode.ChatCommands;

/// <summary>单条 plugin.yaml 校验结果 — IsError 区分级别（错误=加载必失败，警告=可能加载不完整）。</summary>
/// <param name="IsError">true = 错误；false = 警告。</param>
/// <param name="Text">校验信息文本。</param>
public sealed record PluginManifestIssue(bool IsError, string Text);

/// <summary>
/// plugin.yaml 清单校验 — 对齐 Claude Code 2.1.331~337 的 <c>plugin validate</c>：
/// 按 <c>PluginFileWatcher</c> 的加载口径（name / node-id 必填）报错误，其余字段缺失或悬空报警告；
/// 支持 <c>optional-dependencies</c> 的悬空检查（对齐 optionalDependencies）。
/// </summary>
public static class PluginManifestValidator {
    /// <summary>配置文件名（与 PluginFileWatcher 的监视文件名一致）。</summary>
    public const string ManifestFileName = "plugin.yaml";

    /// <summary>
    /// 校验一个插件目录下的 plugin.yaml。
    /// </summary>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="pluginHome">插件目录（该目录下应有 plugin.yaml）。</param>
    /// <param name="siblingNames">同级已安装插件名（用于 optional-dependencies 悬空检查；null 跳过）。</param>
    /// <param name="checkOptionalDependencies">是否检查 optional-dependencies（子开关关闭时跳过）。</param>
    /// <returns>校验结果列表（空列表 = 通过）。</returns>
    public static async Task<IReadOnlyList<PluginManifestIssue>> ValidateAsync(
        IFileSystem fs,
        string pluginHome,
        IReadOnlyList<string>? siblingNames = null,
        bool checkOptionalDependencies = true) {
        var issues = new List<PluginManifestIssue>();
        if (fs is null || string.IsNullOrWhiteSpace(pluginHome)) {
            issues.Add(new PluginManifestIssue(true, "插件目录无效"));
            return issues;
        }

        var manifest = System.IO.Path.Combine(pluginHome, ManifestFileName);
        if (!fs.FileExists(manifest)) {
            issues.Add(new PluginManifestIssue(true, $"未找到 {ManifestFileName}"));
            return issues;
        }

        YamlMappingNode? root;
        try {
            var content = await fs.ReadAllTextAsync(manifest, CancellationToken.None).ConfigureAwait(false);
            var stream = new YamlStream();
            stream.Load(new StringReader(content));
            root = stream.Documents.Count > 0 ? stream.Documents[0].RootNode as YamlMappingNode : null;
        } catch (Exception ex) {
            issues.Add(new PluginManifestIssue(true, $"{ManifestFileName} 不是合法 YAML: {ex.Message}"));
            return issues;
        }

        if (root is null) {
            issues.Add(new PluginManifestIssue(true, $"{ManifestFileName} 顶层必须是映射"));
            return issues;
        }

        CheckRequired(root, issues);
        CheckAssembly(root, fs, pluginHome, issues);
        CheckMethods(root, issues);
        if (checkOptionalDependencies)
            CheckOptionalDependencies(root, siblingNames, issues);
        return issues;
    }

    private static void CheckRequired(YamlMappingNode root, List<PluginManifestIssue> issues) {
        if (Scalar(root, "name").Length == 0)
            issues.Add(new PluginManifestIssue(true, "缺少必填字段 name"));
        if (Scalar(root, "node-id").Length == 0)
            issues.Add(new PluginManifestIssue(true, "缺少必填字段 node-id"));
    }

    private static void CheckAssembly(YamlMappingNode root, IFileSystem fs, string pluginHome, List<PluginManifestIssue> issues) {
        var assemblyPath = Scalar(root, "assembly-path");
        if (assemblyPath.Length == 0) {
            issues.Add(new PluginManifestIssue(false, "未声明 assembly-path"));
        } else {
            var full = System.IO.Path.Combine(pluginHome, assemblyPath);
            if (!fs.FileExists(full))
                issues.Add(new PluginManifestIssue(false, $"assembly-path 指向的程序集不存在: {assemblyPath}"));
        }
        if (Scalar(root, "entry-type").Length == 0)
            issues.Add(new PluginManifestIssue(false, "未声明 entry-type"));
    }

    private static void CheckMethods(YamlMappingNode root, List<PluginManifestIssue> issues) {
        if (!root.Children.TryGetValue(new YamlScalarNode("methods"), out var methodsNode) || methodsNode is not YamlSequenceNode methods || methods.Children.Count == 0) {
            issues.Add(new PluginManifestIssue(false, "未声明 methods"));
            return;
        }
        var index = 0;
        foreach (var method in methods.OfType<YamlMappingNode>()) {
            index++;
            if (Scalar(method, "name").Length == 0)
                issues.Add(new PluginManifestIssue(false, $"methods 第 {index} 项缺少 name"));
            if (Scalar(method, "entry-method").Length == 0)
                issues.Add(new PluginManifestIssue(false, $"methods 第 {index} 项缺少 entry-method"));
        }
    }

    private static void CheckOptionalDependencies(YamlMappingNode root, IReadOnlyList<string>? siblingNames, List<PluginManifestIssue> issues) {
        if (!root.Children.TryGetValue(new YamlScalarNode("optional-dependencies"), out var depsNode) || depsNode is not YamlSequenceNode deps)
            return;
        var self = Scalar(root, "name");
        foreach (var dep in deps.Select(static n => n.ToString().Trim()).Where(static n => n.Length > 0)) {
            if (self.Length > 0 && string.Equals(dep, self, StringComparison.OrdinalIgnoreCase)) {
                issues.Add(new PluginManifestIssue(false, $"optional-dependencies 不能指向自身: {dep}"));
                continue;
            }
            if (siblingNames is not null && !siblingNames.Contains(dep, StringComparer.OrdinalIgnoreCase))
                issues.Add(new PluginManifestIssue(false, $"optional-dependencies 声明的插件未安装: {dep}"));
        }
    }

    private static string Scalar(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out var node) ? node.ToString().Trim() : string.Empty;
}
