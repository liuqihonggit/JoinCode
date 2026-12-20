namespace JoinCode.Abstractions.Configuration.Settings;

/// <summary>
/// 扩展点定义 —— 一个「扩展能力需求」对应唯一约定目录/文件 + 一段诱导文案（DSG069）。
/// <para><b>为什么单独有这张表</b>：以前的扩展能力一半靠目录约定（rules/commands/output-styles）、
/// 一半靠往 settings.yml 加键（mcpServers / outputStyle / 主题…），用户和模型都分不清
/// 「新增一条规则该改哪个配置键」。现在约定：<b>扩展点不新增配置键</b>，
/// 提示词与错误消息只说「去哪个目录新建什么文件」，目录文案由本表统一生成，禁止各处手写
/// <c>~/.jcc/...</c>（手写会跟着根目录解析 / 测试隔离 / 目录改名漂移）。</para>
/// <para>表内路径是相对用户配置根（<see cref="AppDataPaths.JccDirectory"/>，默认 <c>~/.jcc/</c>）的
/// 相对路径；<c>projectRelativePath</c> 非空表示项目级同名位置（相对项目根，<c>.jcc/</c> 下）也生效。</para>
/// </summary>
public sealed class ExtensionPoint {
    /// <summary>稳定标识（提示词/错误文案引用用）。</summary>
    public required string Id { get; init; }

    /// <summary>面向用户的能力名（中文）。</summary>
    public required string Title { get; init; }

    /// <summary>用户级相对路径（相对 <c>~/.jcc/</c>），文件名占位用 <c>&lt;name&gt;</c>。</summary>
    public required string RelativePath { get; init; }

    /// <summary>项目级相对路径（相对项目 <c>.jcc/</c>）；null 表示仅用户级。</summary>
    public string? ProjectRelativePath { get; init; }

    /// <summary>文件格式/命名规则（一句话）。</summary>
    public required string FileRule { get; init; }

    /// <summary>最小模板或字段清单（一句话）。</summary>
    public required string Template { get; init; }
}

/// <summary>
/// 扩展点唯一清单 —— 系统提示词、配置帮助与错误提示里的「去哪个目录哪个文件」都从这张表生成（DSG069）。
/// </summary>
public static class ExtensionPointRegistry {
    /// <summary>全部扩展点（顺序即提示词展示顺序）。</summary>
    public static IReadOnlyList<ExtensionPoint> All { get; } = [
        new() {
            Id = "rules",
            Title = "规则",
            RelativePath = "rules/<name>.md",
            ProjectRelativePath = "rules/<name>.md",
            FileRule = "任意 Markdown，文件名即规则名（项目根 AGENTS.md 仍兼容）",
            Template = "# <规则标题>\n<规则正文>",
        },
        new() {
            Id = "commands",
            Title = "自定义斜杠命令",
            RelativePath = "commands/<name>.md",
            ProjectRelativePath = "commands/<name>.md",
            FileRule = "Markdown，frontmatter 可写 description",
            Template = "---\ndescription: <一句话说明>\n---\n<命令提示词正文>",
        },
        new() {
            Id = "output-styles",
            Title = "输出风格",
            RelativePath = "output-styles/<name>.md",
            ProjectRelativePath = "output-styles/<name>.md",
            FileRule = "Markdown，frontmatter 可写 name/description",
            Template = "---\nname: <风格名>\ndescription: <适用场景>\n---\n<风格说明>",
        },
        new() {
            Id = "llm-provider",
            Title = "LLM 供应商",
            RelativePath = "providers_llm/<vendor>/config.yml",
            FileRule = "目录名即供应商名；config.yml 写连接字段，models.yml 写模型列表（可留空自动拉取）",
            Template = "provider: <供应商>\nprotocol: <openai-compatible|anthropic>\nendpoint: <URL>\napiKeyEnvVar: <环境变量名>\nmodel: <默认模型>",
        },
        new() {
            Id = "search-provider",
            Title = "搜索供应商",
            RelativePath = "providers_search/<name>/config.yml",
            FileRule = "目录名即搜索供应商名",
            Template = "apiKeyEnvVar: <环境变量名>\npriority: 100\nenabled: true",
        },
        new() {
            Id = "mcp-server",
            Title = "MCP 服务器",
            RelativePath = "mcp/connections.json",
            FileRule = "JSON：服务器名 → {type, command, args, url, env, headers}；认证放同目录 auth.json",
            Template = "{\"<server>\": {\"type\": \"stdio\", \"command\": \"<命令>\", \"args\": []}}",
        },
        new() {
            Id = "api-key",
            Title = "API Key",
            RelativePath = "auth.yml",
            FileRule = "provider: key（Windows 下自动 DPAPI 加密；也可用 /login 写入）",
            Template = "<provider>: \"sk-...\"",
        },
        new() {
            Id = "skills",
            Title = "技能",
            RelativePath = "skills/<name>/SKILL.md",
            FileRule = "每个技能一个目录，入口固定 SKILL.md（frontmatter name/description）",
            Template = "---\nname: <技能名>\ndescription: <何时使用>\n---\n<技能说明>",
        },
        new() {
            Id = "lsp-server",
            Title = "LSP 服务器",
            RelativePath = "lsp-servers.json",
            FileRule = "JSON 数组，每项含 serverId/command/fileExtensions/languageId",
            Template = "[{\"serverId\": \"<id>\", \"command\": \"<命令>\", \"fileExtensions\": [\".cs\"], \"languageId\": \"csharp\"}]",
        },
        new() {
            Id = "cron-tasks",
            Title = "定时任务",
            RelativePath = "cron-tasks/<name>.yml",
            FileRule = "每个任务一个 yml 文件（也可在对话里用定时任务工具创建）",
            Template = "name: <任务名>\nschedule: <cron>\nprompt: <执行内容>",
        },
    ];

    private static readonly Dictionary<string, ExtensionPoint> ById =
        All.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

    /// <summary>按 id 取扩展点；不存在返回 null。</summary>
    /// <param name="id">扩展点 id。</param>
    public static ExtensionPoint? Get(string id) =>
        id is not null && ById.TryGetValue(id, out var point) ? point : null;

    /// <summary>
    /// 解析扩展点的用户级显示路径（<c>~/.jcc/...</c> 形态，禁止把它当真实文件路径使用）。
    /// </summary>
    /// <param name="point">扩展点。</param>
    /// <param name="paths">可选的路径实例（测试隔离用）；默认取当前 <see cref="AppDataConstants.Paths"/>。</param>
    public static string DisplayPath(ExtensionPoint point, AppDataPaths? paths = null) {
        var root = (paths ?? AppDataConstants.Paths).AppDataFolder;
        var prefix = Path.IsPathRooted(root) ? root : $"~/{root}";
        return $"{prefix.Replace('\\', '/')}/{point.RelativePath}";
    }

    /// <summary>
    /// 生成提示词里的「扩展放哪」段落 —— 系统提示词/工具描述直接拼接，避免各处手写目录。
    /// </summary>
    /// <param name="paths">可选的路径实例。</param>
    public static string BuildPromptSection(AppDataPaths? paths = null) {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("## 扩展点（靠目录约定，不新增配置键）");
        sb.AppendLine("用户想新增规则/命令/风格/供应商/MCP 等能力时，不要发明配置键，告诉用户去对应目录新建文件：");
        foreach (var point in All) {
            sb.Append("- ").Append(point.Title).Append("：`").Append(DisplayPath(point, paths)).Append("` — ")
              .Append(point.FileRule);
            if (point.ProjectRelativePath is not null) {
                var proj = point.ProjectRelativePath;
                sb.Append("（项目级：`.").Append((paths ?? AppDataConstants.Paths).ProjectConfigFolderName)
                  .Append('/').Append(proj.Replace('\\', '/')).Append("`）");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>
    /// 生成错误/帮助文案用的一句话提示（未知配置键、未知命令等统一附在末尾）。
    /// </summary>
    /// <param name="paths">可选的路径实例。</param>
    public static string BuildShortHint(AppDataPaths? paths = null) {
        var p = paths ?? AppDataConstants.Paths;
        var root = p.AppDataFolder;
        var prefix = Path.IsPathRooted(root) ? root : $"~/{root}";
        return $"新增规则/命令/输出风格/供应商/MCP 属于扩展，不需要改配置键：放到 {prefix}/rules|commands|output-styles|providers_llm|mcp/ 下的约定文件即可（用 /config where <键> 可看某个键的真实文件位置）";
    }
}
