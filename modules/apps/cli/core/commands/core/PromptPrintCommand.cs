namespace JoinCode.CliCommands;

/// <summary>
/// prompt 自省命令 — 打印系统提示词各段的真实内容。
/// <para>存在理由：提示词是模型行为的第一因，但此前没有任何非交互手段能看到它。
/// 改 <c>ToolsSection</c> 这类段落后，只能靠「跑一轮看模型回什么」猜，或者依赖单测断言字符串 ——
/// 而单测验的是 <c>GetContent()</c>，不是「这段真的进了发出去的提示词」。</para>
/// <para>本命令走 <see cref="McpCliCommand.WithHostAsync"/> 构建完整宿主，因此拿到的是
/// 与聊天链路同一份 <see cref="ISystemPromptProvider"/>，包括段落清单与真实装配结果。</para>
/// </summary>
internal static class PromptPrintCommand {
    private const string SectionOption = "--section";
    private const string ListOption = "--list";
    private const string SlotOption = "--slot";

    /// <summary>
    /// 执行 prompt — 无参数时列出全部段落及字符数；<c>--section &lt;名字&gt;</c> 打印该段全文；
    /// <c>--section all</c> 打印全部（体积可达数十 KB，只建议重定向到文件后检索）；
    /// <c>--slot &lt;槽位&gt;</c> 打印槽位片段装配顺序与渲染结果（占位符用 <c>--&lt;参数&gt; &lt;值&gt;</c> 传入）。
    /// </summary>
    public static async Task<int> ExecuteAsync(string[] args, CancellationToken ct) {
        var requested = FlatSubCommandRouter.GetOptionValue(args, SectionOption);
        var listOnly = args.Any(arg => string.Equals(arg, ListOption, StringComparison.Ordinal));
        var requestedSlot = FlatSubCommandRouter.GetOptionValue(args, SlotOption);
        if (!string.IsNullOrWhiteSpace(requestedSlot)) {
            return PrintSlot(requestedSlot, args);
        }

        return await McpCliCommand.WithHostAsync(async services => {
            var provider = services.GetService<ISystemPromptProvider>();
            if (provider is null) {
                TerminalHelper.WriteError("ISystemPromptProvider 未注册（prompt 命令的宿主装配层拦截）：宿主没有加载提示词服务。");
                TerminalHelper.WriteError("修复方式：确认本命令经 jcc 完整宿主启动（不要用 SkipChatServices 的轻量宿主）。");
                return 1;
            }

            // 工具组清单随 profile 变（tool-groups 消费点），生产链路由 SystemPromptMiddleware 开作用域；
            // 本命令走 provider 路径，必须自己开，否则「打印出来的提示词」比真实发送的多列几组 ——
            // 自省命令一旦与生产不一致，就不再是自省。
            //
            // TASK100 S7 修：这里原本只用 IProfileManager，而轻量宿主里那个实例是用默认名 base 构造的
            // （拿不到命令行参数），结果 `jcc --profile ci prompt` 依旧列出 13 个组 —— 与 `tool tree`（8 组）
            // 当场互相打脸。取信顺序：命令行明确指定 → 以命令行意图为准；否则 → 以引擎当前 profile 为准
            // （后者才跟得上运行期 /profile 切换）。
            var profile = CliProfileGate.CurrentExplicit
                ?? services.GetService<Abstractions.Composition.IProfileManager>()?.Current;
            using var toolGroupScope = Core.Prompts.PromptToolGroupScope.Enter(
                profile is null
                    ? null
                    : Abstractions.Composition.Profile.ToolGroupDeclaration.EnabledIds(profile));

            var sections = provider.GetSections().ToList();
            if (sections.Count == 0) {
                TerminalHelper.WriteError("系统提示词没有任何段落（prompt 命令的装配结果校验层拦截）：[PromptSection] 未被生成器收集。");
                return 1;
            }

            return string.IsNullOrWhiteSpace(requested) || listOnly
                ? await ListSectionsAsync(sections).ConfigureAwait(false)
                : await PrintSectionAsync(sections, requested).ConfigureAwait(false);
        }, ct: ct).ConfigureAwait(false);
    }

    /// <summary>列出段落名与字符数 —— 想知道「一共有哪些段、哪段忽然变长了」时用这个。</summary>
    private static async Task<int> ListSectionsAsync(IReadOnlyList<SystemPromptSection> sections) {
        Console.Out.WriteLine($"系统提示词共 {sections.Count} 段：");
        var total = 0;
        foreach (var section in sections) {
            var content = await section.ComputeValueTaskAsync().ConfigureAwait(false);
            total += content?.Length ?? 0;
            var cacheTag = section.CacheBreak ? "动态" : "缓存";
            Console.Out.WriteLine($"  {section.Name,-28} {cacheTag}  {(content?.Length ?? 0),7} 字符");
        }

        Console.Out.WriteLine($"合计 {total} 字符（缓存段可被供应商前缀缓存复用）");
        Console.Out.WriteLine($"用法: jcc prompt --section <名字> 打印该段全文；--section all 打印全部；--slot <槽位> 打印槽位片段装配");
        return 0;
    }

    /// <summary>打印槽位片段清单与自动装配结果 —— 验证「哪个槽位会收到哪些片段」的当场入口（ADR 0269）。</summary>
    private static int PrintSlot(string rawSlot, string[] args) {
        var slot = PromptSlotExtensions.FromValue(rawSlot);
        if (slot is null) {
            TerminalHelper.WriteError($"未知槽位 '{rawSlot}'（prompt --slot 槽位查找层拦截）。合法槽位: {string.Join(", ", Enum.GetValues<PromptSlot>().Select(s => s.ToValue()))}");
            return 1;
        }

        var catalog = PromptResourceLoader.Default;
        var fragments = catalog.GetSlotFragments(slot.Value);
        if (fragments.Count == 0) {
            TerminalHelper.WriteError($"槽位 '{slot.Value.ToValue()}' 没有任何片段（prompt --slot 槽位装配层拦截）。");
            return 1;
        }

        var declared = fragments.SelectMany(f => f.Parameters).Distinct(StringComparer.Ordinal).ToList();
        var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var parameter in declared) {
            var value = FlatSubCommandRouter.GetOptionValue(args, "--" + parameter);
            if (value is null) {
                missing.Add(parameter);
            } else {
                arguments[parameter] = value;
            }
        }
        if (missing.Count > 0) {
            TerminalHelper.WriteError($"槽位 '{slot.Value.ToValue()}' 的片段声明了参数: {string.Join(", ", declared)}；缺少: {string.Join(", ", missing)}。传入方式: --<参数> <值>");
            return 1;
        }

        try {
            var text = catalog.RenderSlot(slot.Value, arguments);
            Console.Out.WriteLine($"槽位 {slot.Value.ToValue()}（{fragments.Count} 个片段，priority 降序 / name 升序）：");
            foreach (var fragment in fragments) {
                var paramText = fragment.Parameters.Count == 0 ? "-" : string.Join(",", fragment.Parameters);
                Console.Out.WriteLine($"  {fragment.Name,-28} priority={fragment.Priority} params={paramText}");
            }
            Console.Out.WriteLine();
            Console.Out.WriteLine(text);
            return 0;
        } catch (InvalidOperationException ex) {
            TerminalHelper.WriteError(ex.Message);
            return 1;
        }
    }

    /// <summary>打印指定段（或 all）的全文 —— 提示词改动后的当场核对入口。</summary>
    private static async Task<int> PrintSectionAsync(IReadOnlyList<SystemPromptSection> sections, string requested) {
        if (string.Equals(requested, "all", StringComparison.OrdinalIgnoreCase)) {
            foreach (var section in sections) {
                var text = await section.ComputeValueTaskAsync().ConfigureAwait(false);
                Console.Out.WriteLine($"===== {section.Name} =====");
                Console.Out.WriteLine(text ?? "(空)");
                Console.Out.WriteLine();
            }
            return 0;
        }

        var target = sections.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, requested, StringComparison.OrdinalIgnoreCase));
        if (target is null) {
            // 关键词触发的段落（coding_config/state_machine_design 等）不进 provider 常驻列表，
            // 由 KeywordInjectionMiddleware 按输入关键词注入；这里直接查生成的映射器，保证自省命令
            // 能打印「真实会被注入的那份正文」。
            var keywordContent = Core.Prompts.Utils.KeywordSectionMapper.GetSectionContentForName(requested);
            if (keywordContent is not null) {
                Console.Out.WriteLine(keywordContent);
                return 0;
            }
            TerminalHelper.WriteError($"未找到提示词段落 '{requested}'（prompt 命令的段落查找层拦截）。");
            // 段落名多为英文单词，拼错一位很常见；先给近邻再列全量，避免用户在一长串名字里找。
            var suggestions = LlmJsonHelper.SuggestToolNames(requested, sections.Select(section => section.Name));
            if (suggestions.Count > 0)
                TerminalHelper.WriteError($"是否想用: {string.Join(", ", suggestions)}?");
            TerminalHelper.WriteError($"现有段落: {string.Join(", ", sections.Select(section => section.Name))}");
            TerminalHelper.WriteError("正确写法: jcc prompt --section tools");
            return 1;
        }

        var content = await target.ComputeValueTaskAsync().ConfigureAwait(false);
        Console.Out.WriteLine(content ?? "(空)");
        return 0;
    }
}
