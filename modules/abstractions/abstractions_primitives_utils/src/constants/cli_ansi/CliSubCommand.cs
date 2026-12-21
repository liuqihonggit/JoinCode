namespace JoinCode.Abstractions.Utils;

/// <summary>
/// CLI 入口级子命令 — 源码生成器自动生成 CliSubCommandEnumConstants + CliSubCommandExtensions + SubCommandHelpText
/// 适用范围: jcc [mcp_call|mcp_list|mcp_schema|mcp_search|mcp_serve|slash_call|slash_list|slash_schema|doctor|schema|remote-control|rc|remote|rg|gh] [子参数]
///
/// 使用示例:
/// - FromValue("mcp_call")       → CliSubCommand.McpCall
/// - FromValue("slash_call")     → CliSubCommand.SlashCall
/// - FromValue("RC")             → CliSubCommand.RemoteControl (OrdinalIgnoreCase)
/// - FromValue("rg")             → CliSubCommand.Rg
/// - CliSubCommand.RemoteControl.ToValue() → "remote-control"
/// </summary>
public enum CliSubCommand {
    /// <summary>Schema 自省 — 输出 CLI 参数定义 JSON，供 Agent 动态查询</summary>
    [EnumValue("schema")]
    [SubCommandInfo("输出 CLI 参数定义 JSON, 供 Agent 动态查询", "自省", Example = "jcc schema")]
    Schema,

    /// <summary>配置打印 — 输出合并后的完整配置树（settings.json + providers_llm/ + providers_search/ + current/）</summary>
    [EnumValue("config-print")]
    [SubCommandInfo("打印合并后的完整配置树 — 验证配置加载", "自省", Example = "jcc config-print")]
    ConfigPrint,

    /// <summary>远程控制（主名称）</summary>
    [EnumValue("remote-control")]
    [SubCommandInfo("远程控制 — 启动 HTTP 服务接收外部指令", "远程控制", Example = "jcc remote-control --port 9903")]
    RemoteControl,

    /// <summary>远程控制别名</summary>
    [EnumValue("rc")]
    [SubCommandInfo("远程控制别名", "远程控制", IsAlias = true, AliasOf = "remote-control")]
    Rc,

    /// <summary>远程控制别名</summary>
    [EnumValue("remote")]
    [SubCommandInfo("远程控制别名", "远程控制", IsAlias = true, AliasOf = "remote-control")]
    Remote,

    /// <summary>MCP 工具直调 — jcc mcp_call &lt;tool&gt; &lt;argsJson&gt;</summary>
    [EnumValue("mcp_call")]
    [SubCommandInfo("MCP 工具直调 — 传工具名+JSON参数, 直返结果", "MCP 工具", Example = "jcc mcp_call gh_pr_view {\"pr_number\":\"123\"}")]
    McpCall,

    /// <summary>MCP 工具列表 — jcc mcp_list [--category &lt;cat&gt;]</summary>
    [EnumValue("mcp_list")]
    [SubCommandInfo("MCP 工具列表 — 按分类列出所有可用工具", "MCP 工具", Example = "jcc mcp_list --category github")]
    McpList,

    /// <summary>MCP 工具参数 schema — jcc mcp_schema &lt;tool&gt;</summary>
    [EnumValue("mcp_schema")]
    [SubCommandInfo("MCP 工具参数 schema — 查看工具的参数定义", "MCP 工具", Example = "jcc mcp_schema gh_pr_view")]
    McpSchema,

    /// <summary>MCP 工具搜索 — jcc mcp_search &lt;query&gt;</summary>
    [EnumValue("mcp_search")]
    [SubCommandInfo("MCP 工具搜索 — 关键词搜索或按分组下钻", "MCP 工具", Example = "jcc mcp_search \"pr check\"")]
    McpSearch,

    /// <summary>MCP 服务端 — jcc mcp_serve [--port 9903]</summary>
    [EnumValue("mcp_serve")]
    [SubCommandInfo("MCP 服务端 — 以 HTTP 服务暴露 jcc 工具", "MCP 工具", Example = "jcc mcp_serve --port 9903")]
    McpServe,

    /// <summary>斜杠命令直调 — jcc slash_call &lt;cmd&gt; &lt;argsJson&gt;</summary>
    [EnumValue("slash_call")]
    [SubCommandInfo("斜杠命令直调 — 传命令名+JSON参数", "斜杠命令", Example = "jcc slash_call /help {}")]
    SlashCall,

    /// <summary>斜杠命令列表 — jcc slash_list [--category &lt;cat&gt;]</summary>
    [EnumValue("slash_list")]
    [SubCommandInfo("斜杠命令列表 — 按分类列出所有斜杠命令", "斜杠命令", Example = "jcc slash_list")]
    SlashList,

    /// <summary>斜杠命令参数 schema — jcc slash_schema &lt;cmd&gt;</summary>
    [EnumValue("slash_schema")]
    [SubCommandInfo("斜杠命令参数 schema — 查看命令的参数定义", "斜杠命令", Example = "jcc slash_schema /compact")]
    SlashSchema,

    /// <summary>ripgrep 兼容搜索 — jcc rg &lt;pattern&gt; [path...] [--type cs] [-g "!**/tests/**"] [-i] [-n] [-A N] [-B N] [-C N] [--head-limit N] [-U] [-F] [--count] [--files-with-matches] [--content] [--timeout N] [--json]</summary>
    /// <para>ADR: 0070 — 内置 rg 实现，复用 ISearchService.GrepSearchAsync，宽容处理 PowerShell 转义、缺少路径禁止扫盘、超时硬终止。</para>
    [EnumValue("rg")]
    [SubCommandInfo("ripgrep 兼容搜索 — 内置 RgEngine(mmap+PLINQ+零GC)", "搜索", Example = "jcc rg \"pattern\" core/ --type cs", SelfHelp = true)]
    Rg,

    /// <summary>GitHub 操作 — jcc gh &lt;group&gt; &lt;action&gt; [位置参数...] [--选项 值] [--json]（如 jcc gh pr checks 123）</summary>
    /// <para>ADR: 0089 — 禁止系统 gh CLI；ADR: 0090 — 扁平元动词形态，工具名按 gh_{group}_{action} 约定拼接，位置参数按 schema required 顺序绑定。</para>
    [EnumValue("gh")]
    [SubCommandInfo("GitHub 操作 — 扁平元动词(pr/issue/repo/release/run/branch/api)", "GitHub", Example = "jcc gh pr checks 123", SelfHelp = true)]
    Gh,

    /// <summary>bridge 引擎服务端 — jcc bridge_serve [--vendor V] [--model M]，stdin/stdout NDJSON 协议，供 TUI 进程拉起</summary>
    [EnumValue("bridge_serve")]
    [SubCommandInfo("bridge 引擎服务端 — stdio NDJSON 协议, 供 TUI 拉起", "引擎服务", Example = "jcc bridge_serve --vendor test-provider")]
    BridgeServe,

    /// <summary>CLI 工具节点发现 — jcc tool tree/find/base/help（ADR 0157 v2）</summary>
    /// <para>目录树 + 关键词搜索下钻，取代 MCP 分组；结果不注入系统提示词。</para>
    [EnumValue("tool")]
    [SubCommandInfo("CLI 工具节点目录树与搜索下钻 — 按需阅读 -h", "CLI 节点", Example = "jcc tool find pr check", SelfHelp = true)]
    Tool,

    /// <summary>系统提示词自省 — jcc prompt [--section &lt;名字&gt;]，打印各段实际内容</summary>
    /// <para>存在理由：提示词是行为的第一因，却长期只能靠「跑一轮看模型回什么」间接判断。
    /// 改完 ToolsSection 这类段落必须能当场核对，否则「提示词里到底有没有这段」永远是个猜测。</para>
    [EnumValue("prompt")]
    [SubCommandInfo("打印系统提示词各段内容 — 改完提示词当场核对", "自省", Example = "jcc prompt --section tools")]
    Prompt,

    /// <summary>经验继承 — jcc experience reflect|propose|round（G6，Harness² H₀ 重置红线）</summary>
    /// <para>跨任务复用改进经验：append-only 经验库 + 按 cue 选择性 Propose + 每轮从 H₀ 重启。</para>
    [EnumValue("experience")]
    [SubCommandInfo("经验库 reflect/propose/round — 从 H₀ 重启、只选择性复用经验", "经验继承", Example = "jcc experience propose --cue rate-limit")]
    Experience,

    /// <summary>行为门禁 — jcc probe [--adopt &lt;cue&gt;]，用生产限流器发真实请求对比 H₀ 与候选行为</summary>
    /// <para>TASK098 融合：DSH 结构 delta 与 Harness² 经验 delta 共用 Probe 门禁，靠行为差异而非配置打印判定采纳。</para>
    [EnumValue("probe")]
    [SubCommandInfo("行为对比门禁 — 真实请求验证 delta 是否改变行为（TASK098）", "融合门禁", Example = "jcc probe --adopt rate-limit")]
    Probe,

    /// <summary>工具执行 trace 诊断 — jcc trace summary|tail [--limit N] [--errors-only]（DSG071）</summary>
    /// <para>读取工具执行 JSONL trace，默认输出 JSON；<c>--format text</c> 输出紧凑 XML 摘要，供外部 AI 快速定位慢/错工具。</para>
    [EnumValue("trace")]
    [SubCommandInfo("工具执行 trace 诊断 — 聚合摘要 / 最近记录（XML/JSON，DSG071）", "诊断", Example = "jcc trace summary --limit 50 --format text", SelfHelp = true)]
    Trace,

    /// <summary>环境事件惰性收件箱 — jcc inbox [--limit N] [--mark-read]（DSG071）</summary>
    /// <para>按需观测 git 分支/HEAD 变化并读取未读事件摘要，默认只读；<c>--mark-read</c> 才推进游标。</para>
    [EnumValue("inbox")]
    [SubCommandInfo("环境事件惰性收件箱 — 查看 git 分支/HEAD 变化摘要", "诊断", Example = "jcc inbox --limit 20 --format text", SelfHelp = true)]
    Inbox,

    /// <summary>感知 A/B 实验报表 — jcc perception report --experiment &lt;id&gt;（DSG077）</summary>
    /// <para>读取感知台账 JSONL，按实验变体聚合分组/曝光/决策/执行指标。</para>
    [EnumValue("perception")]
    [SubCommandInfo("感知 A/B 实验报表 — 聚合分组/曝光/决策/执行指标（DSG077）", "诊断", Example = "jcc perception report --experiment conflict_option_order --format text", SelfHelp = true)]
    Perception,
}