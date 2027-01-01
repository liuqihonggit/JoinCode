namespace JoinCode.Abstractions.Configuration.AppData;

/// <summary>顶层条目归类（DSG070 第二批：让用户一眼分清"配置"与"状态/缓存"）。</summary>
public enum ConfigSurfaceCategory {
    /// <summary>用户配置：可直接编辑，决定行为。</summary>
    Config,
    /// <summary>扩展内容：按约定目录放文件，不需要改配置键。</summary>
    Extension,
    /// <summary>运行状态：程序自动管理，不要手改。</summary>
    State,
    /// <summary>可再生缓存：可随时清理，程序自动重建（或重新生成）。</summary>
    Cache,
    /// <summary>迁移归档 / 已废弃旧源：只用于回滚，不再被读取。</summary>
    Archive,
}

/// <summary>单个 ~/.jcc 顶层条目的说明（README 表的一行，也是 /config check 的登记表）。</summary>
/// <param name="Name">顶层名称（目录带结尾 <c>/</c>）。</param>
/// <param name="Category">归类。</param>
/// <param name="DeletePolicy">能否删除/编辑。</param>
/// <param name="NamingGroup">名称族 / 前缀归纳。</param>
/// <param name="Summary">用途说明。</param>
public sealed record ConfigSurfaceEntry(
    string Name,
    ConfigSurfaceCategory Category,
    string DeletePolicy,
    string NamingGroup,
    string Summary);

/// <summary>
/// ~/.jcc 顶层条目唯一登记表（DSG070）——
/// 1) 生成 <c>~/.jcc/README.md</c> 表格与启动摘要；
/// 2) <c>/config check</c> 用它发现"目录里多出来但代码未登记的条目"；
/// 3) 单测用反射核对 <see cref="AppDataPaths"/> 派生出的顶层名称都在表里（代码 ↔ 配置对得上）。
/// <para>新增顶层目录/文件时必须在这里登记；否则检查会提示未登记。</para>
/// </summary>
public static class ConfigSurfaceCatalog {
    private static readonly ConfigSurfaceEntry[] EntryArray = [
        // ── 用户配置 ──
        new("settings.yml", ConfigSurfaceCategory.Config, "可编辑（主配置）", "核心配置（无前缀）",
            "唯一主配置：current.* 偏好 + vendor 供应商字典；用 /config list|get|set|where|check 管理"),
        new("auth.yml", ConfigSurfaceCategory.Config, "可编辑（敏感）", "核心配置（无前缀）",
            "供应商 API Key / OAuth 凭据（DPAPI 加密）；用 /login 写入"),
        new("config-migrations.yml", ConfigSurfaceCategory.Config, "不要手改", "核心配置（无前缀）",
            "配置迁移版本标记（记录已应用到第几版，删掉会重跑迁移）"),
        new("README.md", ConfigSurfaceCategory.Config, "自动生成（只读即可）", "核心配置（无前缀）",
            "本配置地图（jcc 自动生成表格；/config check 或启动时刷新）"),
        new("gui-preferences.yml", ConfigSurfaceCategory.Config, "可编辑", "界面偏好族（*-preferences）",
            "原生 GUI 界面偏好（主题/窗口/快捷键）；与 settings.yml 的 theme 会互相迁移"),
        new("dsh-settings.yml", ConfigSurfaceCategory.Config, "可编辑", "DSH 族（dsh-*）",
            "DSH 前端界面设置（命名空间 KV）"),
        new("lsp-servers.yml", ConfigSurfaceCategory.Config, "可编辑", "工具配置族（*-servers）",
            "LSP 服务器定义（serverId/command/fileExtensions/languageId）"),
        new("keyword-sections.yml", ConfigSurfaceCategory.Config, "可编辑（自动维护）", "工具配置族（*-sections）",
            "动态关键词分段配置（由 agent 维护）"),
        // ── 扩展目录（约定优先，不新增配置键）──
        new("providers_llm/", ConfigSurfaceCategory.Extension, "可编辑", "providers_*（供应商族）",
            "LLM 供应商扩展：<vendor>/config.yml + models.yml"),
        new("providers_search/", ConfigSurfaceCategory.Extension, "可编辑", "providers_*（供应商族）",
            "搜索供应商扩展：<name>/config.yml"),
        new("rules/", ConfigSurfaceCategory.Extension, "可编辑", "扩展目录（无前缀）",
            "规则扩展：<name>.md，文件名即规则名"),
        new("commands/", ConfigSurfaceCategory.Extension, "可编辑", "扩展目录（无前缀）",
            "自定义斜杠命令：<name>.md（文件名即命令名）"),
        new("output-styles/", ConfigSurfaceCategory.Extension, "可编辑", "扩展目录（无前缀）",
            "输出风格：<name>.md（frontmatter name/description）"),
        new("skills/", ConfigSurfaceCategory.Extension, "可编辑", "扩展目录（无前缀）",
            "技能扩展：<name>/SKILL.md"),
        new("tool-templates/", ConfigSurfaceCategory.Extension, "可编辑", "扩展目录（无前缀）",
            "工具模板文件"),
        new("mcp/", ConfigSurfaceCategory.Extension, "可编辑", "扩展目录（无前缀）",
            "MCP 服务器：connections.yml + auth.yml"),
        new("cron-tasks/", ConfigSurfaceCategory.Extension, "可编辑", "扩展目录（无前缀）",
            "定时任务定义：<name>.yml（也可在对话里用定时任务工具创建）"),
        // ── 运行状态（程序管理）──
        new("sessions/", ConfigSurfaceCategory.State, "不要手改（保留记录）", "状态族（无前缀）", "会话记录与历史"),
        new("file-history/", ConfigSurfaceCategory.State, "不要手改", "历史族（*-history）", "文件检查点/回退历史"),
        new("tasks/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "任务状态"),
        new("teams/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "团队协作状态/配置"),
        new("mailbox/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "团队信箱消息"),
        new("plans/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "计划模式产物"),
        new("memdir/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "自动记忆存储"),
        new("agents/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "代理状态"),
        new("tokens/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "OAuth token 存储"),
        new("notebook/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "笔记本状态"),
        new("shares/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "分享记录"),
        new("source/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "源码快照/源目录"),
        new("media_state/", ConfigSurfaceCategory.State, "不要手改", "状态族（*_state）", "媒体状态"),
        new("costs/", ConfigSurfaceCategory.State, "不要手改", "成本族（cost*）", "成本明细记录"),
        new("cost-tracking.json", ConfigSurfaceCategory.State, "不要手改", "成本族（cost*）", "成本汇总追踪"),
        new("trusted_folders.json", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "受信任目录列表"),
        new("onboarding_complete.json", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "首次引导完成标记"),
        new("command-history.json", ConfigSurfaceCategory.State, "可删（仅历史）", "历史族（*-history）", "斜杠命令历史"),
        new("tool-health.json", ConfigSurfaceCategory.State, "可删（会自动重建）", "状态族（无前缀）", "工具健康统计"),
        new("dsh-workspaces.json", ConfigSurfaceCategory.State, "不要手改", "DSH 族（dsh-*）", "DSH 前端工作区注册表"),
        new("dsh_goals.json", ConfigSurfaceCategory.State, "不要手改", "DSH 族（dsh_*）", "DSH 目标状态"),
        new("dsh-message-feedback.json", ConfigSurfaceCategory.State, "不要手改", "DSH 族（dsh-*）", "DSH 消息反馈"),
        new("dsh_journal/", ConfigSurfaceCategory.State, "不要手改", "DSH 族（dsh_*）", "DSH 日志/流水"),
        new("dsh_attachments/", ConfigSurfaceCategory.State, "不要手改", "DSH 族（dsh_*）", "DSH 附件存储"),
        new("environment/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "环境事件收件箱（git 分支/HEAD 变化摘要等）"),
        new("perception/", ConfigSurfaceCategory.State, "不要手改", "状态族（无前缀）", "感知台账与 A/B 实验报表状态"),
        new("update-check.json", ConfigSurfaceCategory.State, "可删（会自动重建）", "状态族（无前缀）", "启动更新检查状态"),
        // ── 可再生缓存（可清）──
        new("runtime/", ConfigSurfaceCategory.Cache, "可删（自动重建）", "缓存族（无前缀）", "运行日志/崩溃转储/工具结果/剪贴板/诊断"),
        new("traces/", ConfigSurfaceCategory.Cache, "可删（自动重建）", "追踪族（traces/）", "工具调用追踪 jsonl（tool-trace-*.jsonl，追加式诊断产物）"),
        new("analytics/", ConfigSurfaceCategory.Cache, "可删（自动重建）", "缓存族（无前缀）", "遥测事件 jsonl 文件"),
        new("gh_cache/", ConfigSurfaceCategory.Cache, "可删（会重新拉取）", "缓存族（*_cache）", "GitHub API 缓存（kvstore 子库）"),
        new("paste-cache/", ConfigSurfaceCategory.Cache, "可删（旧会话超长粘贴可能不可回放）", "缓存族（*-cache）", "大文本粘贴缓存（内容寻址）"),
        new("shell-snapshots/", ConfigSurfaceCategory.Cache, "可删（自动重建）", "缓存族（无前缀）", "shell 快照缓存"),
        new("kvstore/", ConfigSurfaceCategory.Cache, "可删（会重建，重建可能较慢）", "缓存族（无前缀）", "LSM KV 索引/缓存库（PithosDB）"),
        new("scenarios/", ConfigSurfaceCategory.Cache, "可删（自动重建）", "缓存族（无前缀）", "桌面场景截图/缩放产物（E2E 产物）"),
        new("dsh_web/", ConfigSurfaceCategory.Cache, "可删（启动时自动重新解包）", "DSH 族（dsh_*）", "DSH 前端静态资源（从嵌入 zip 解包）"),
        new("webview2/", ConfigSurfaceCategory.Cache, "可删（自动重建）", "缓存族（无前缀）", "Edge WebView 浏览器缓存"),
        // ── 迁移归档 / 已废弃 ──
        new(".legacy/", ConfigSurfaceCategory.Archive, "可留作回滚；确认不再需要可删", "归档族（.legacy）", "配置迁移归档（旧 config/global/current 按时间戳存放，可回滚）"),
        new("current/", ConfigSurfaceCategory.Archive, "可删（应为空）", "归档族（旧结构）", "已废弃的旧配置子目录（迁移后应为空，不再读取）"),
        new("global.yml", ConfigSurfaceCategory.Archive, "可删（旧源，自动归档）", "归档族（旧结构）", "已废弃的全局配置旧源（DSG070 起并入 settings.yml）"),
        new("settings.json", ConfigSurfaceCategory.Archive, "可删（旧源，自动归档）", "归档族（旧结构）", "已废弃的旧版 JSON 配置（迁移到 settings.yml）"),
        new("auth.json", ConfigSurfaceCategory.Archive, "可删（旧源，自动归档）", "归档族（旧结构）", "已废弃的旧版 JSON 凭据（迁移到 auth.yml）"),
        new("config-migrations.json", ConfigSurfaceCategory.Archive, "可删（旧源，自动归档）", "归档族（旧结构）", "已废弃的旧版迁移标记（迁移到 config-migrations.yml）"),
    ];

    private static readonly Dictionary<string, ConfigSurfaceEntry> ByName =
        EntryArray.ToDictionary(e => Normalize(e.Name), StringComparer.OrdinalIgnoreCase);

    /// <summary>全部已登记顶层条目（README 表顺序）。</summary>
    public static IReadOnlyList<ConfigSurfaceEntry> All => EntryArray;

    /// <summary>按实际磁盘名称查找登记项（目录可带或不带结尾 '/'）。</summary>
    /// <param name="name">条目名。</param>
    public static ConfigSurfaceEntry? Find(string name) =>
        ByName.TryGetValue(Normalize(name), out var entry) ? entry : null;

    /// <summary>是否已登记（容忍结尾斜杠差异）。</summary>
    /// <param name="name">条目名。</param>
    public static bool IsKnown(string name) => ByName.ContainsKey(Normalize(name));

    private static string Normalize(string name) => name.Trim().TrimEnd('/', '\\');

    /// <summary>
    /// 根据登记表 + 公开配置键生成 <c>~/.jcc/README.md</c> 文本（唯一真相来自代码）。
    /// </summary>
    public static string BuildReadmeMarkdown() {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<!-- jcc-config-map:v1 (auto-generated by ConfigSurfaceCatalog; run /config check to refresh) -->");
        sb.AppendLine("# ~/.jcc 目录与配置速查（jcc 自动生成）");
        sb.AppendLine();
        sb.AppendLine("> 本表由代码里的 `ConfigSurfaceCatalog` / `ConfigKeyRegistry` 生成，改动代码后运行 `/config check` 会刷新。");
        sb.AppendLine("> **怎么读**：只有「配置」「扩展」两类需要你编辑；「状态」「缓存」「归档」由程序管理，不要手改（缓存可删，会自动重建）。");
        sb.AppendLine();
        sb.AppendLine("## 1. 顶层条目表（文件与文件夹一眼分清）");
        sb.AppendLine();
        sb.AppendLine("| 条目 | 类别 | 可删 / 可改 | 名称族 / 前缀 | 说明 |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var e in EntryArray.OrderBy(e => CategoryOrder(e.Category)).ThenBy(e => e.Name, StringComparer.Ordinal))
            sb.Append("| `").Append(e.Name).Append("` | ").Append(CategoryLabel(e.Category))
              .Append(" | ").Append(e.DeletePolicy).Append(" | ").Append(e.NamingGroup)
              .Append(" | ").Append(e.Summary.Replace("|", "\\|", StringComparison.Ordinal)).AppendLine(" |");
        sb.AppendLine();
        sb.AppendLine("## 2. 名称归纳（为什么看起来杂）");
        sb.AppendLine();
        sb.AppendLine("- **核心配置无前缀**：`settings.yml`、`auth.yml`、`config-migrations.yml` 是唯一直接放根目录的配置三件套。");
        sb.AppendLine("- **扩展目录**：`rules/ commands/ output-styles/ skills/ tool-templates/ mcp/` 按约定放文件；供应商用 `providers_*` 前缀（`providers_llm/`、`providers_search/`）。");
        sb.AppendLine("- **DSH 族**：`dsh-*` 与 `dsh_*` 历史混用（`dsh-settings.yml` / `dsh_goals.json` / `dsh_web/`），统一视为「DSH 前端状态/缓存」。");
        sb.AppendLine("- **缓存族**：`gh_cache/`（下划线）与 `paste-cache/`（连字符）历史不统一，统一视为「可再生缓存」。");
        sb.AppendLine("- **状态族**：其余无前缀目录/文件（`sessions/`、`tasks/`、`tokens/`…）均为运行状态，不需要手动维护。");
        sb.AppendLine("- **旧结构**：`current/`、`global.yml`、`*.json` 旧配置只会在 `.legacy/` 或迁移完成前出现，DSG070 起自动归档。");
        sb.AppendLine();
        sb.AppendLine("## 3. 可配置键（公开档，全部在 settings.yml）");
        sb.AppendLine();
        sb.AppendLine("| 键 | 类型 | 可选项 | 说明 |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var (key, setting) in ConfigKeyRegistry.PublicKeys.OrderBy(kv => kv.Key, StringComparer.Ordinal)) {
            var options = setting.GetOptions is not null ? setting.GetOptions() : setting.Options;
            var optText = options is { Length: > 0 } ? string.Join(" / ", options) : "—";
            sb.Append("| `").Append(key).Append("` | ").Append(setting.Type).Append(" | ").Append(optText)
              .Append(" | ").Append(setting.Description.Replace("|", "\\|", StringComparison.Ordinal)).AppendLine(" |");
        }
        sb.AppendLine();
        sb.AppendLine("### 常用命令");
        sb.AppendLine();
        sb.AppendLine("- `/config list` 查看当前生效值与公开配置项");
        sb.AppendLine("- `/config where <键>` 查看某个键在哪个文件的哪个字段");
        sb.AppendLine("- `/config check` 配置健康自检（语法/类型/选项/旧源冲突/凭据），并刷新本 README");
        sb.AppendLine("- 高级键（不进默认清单）仍可用 `/config get <键>` 查看");
        return sb.ToString();
    }

    /// <summary>
    /// TASK414 — 默认首屏的常驻页脚提示（单行短文案，投影到 footer 右下 dim 槽，不再压到 LOGO 上方）。
    /// 完整配置路径 / 扩展目录 / 状态缓存 / README 地图仍由 <see cref="BuildStartupSummary"/> 提供，
    /// 经 <c>JCC_TUI_VERBOSE_STARTUP=1</c> 在字标下方展开。
    /// </summary>
    public static string BuildStartupFooterHint() => "配置 /config · 配置地图 /config guide";

    /// <summary>生成启动摘要（4 行：配置入口 / 扩展目录 / 状态缓存 / README 地图）。</summary>
    /// <param name="paths">路径根；默认当前 <see cref="AppDataConstants.Paths"/>。</param>
    public static IReadOnlyList<string> BuildStartupSummary(AppDataPaths? paths = null) {
        var p = paths ?? AppDataConstants.Paths;
        var prefix = Path.IsPathRooted(p.AppDataFolder)
            ? p.JccDirectory.Replace('\\', '/')
            : $"~/{p.AppDataFolder}";
        var settings = Path.GetFileName(p.SettingsFilePath);
        var auth = Path.GetFileName(p.AuthFilePath);
        return [
            $"配置: {prefix}/{settings} · {auth} — /config list 看生效值，/config check 自检",
            $"扩展: rules commands output-styles providers_llm providers_search mcp skills tool-templates（按目录约定，不改配置键）",
            $"状态/缓存: sessions tasks runtime analytics 等由程序管理；缓存可删会自动重建",
            $"完整配置地图: {prefix}/README.md（/config check 或启动时自动刷新）",
        ];
    }

    private static int CategoryOrder(ConfigSurfaceCategory c) => c switch {
        ConfigSurfaceCategory.Config => 0,
        ConfigSurfaceCategory.Extension => 1,
        ConfigSurfaceCategory.State => 2,
        ConfigSurfaceCategory.Cache => 3,
        _ => 4,
    };

    private static string CategoryLabel(ConfigSurfaceCategory c) => c switch {
        ConfigSurfaceCategory.Config => "配置",
        ConfigSurfaceCategory.Extension => "扩展",
        ConfigSurfaceCategory.State => "状态",
        ConfigSurfaceCategory.Cache => "缓存",
        _ => "归档",
    };
}
