namespace NativeTui.Tests.Repl.Suggestions;

/// <summary>
/// SlashSuggester 单元测试 — 对齐基准 commandSuggestions.ts 过滤排序：
/// 触发（/ 开头、无空格、非抑制）；空查询全量可见字母序；
/// 二级排序（精确名 &gt; 精确切名 &gt; 前缀名短优先 &gt; 前缀切名 &gt; 子序列）；
/// 隐藏命令全名前插；Esc 抑制同输入；选中循环导航。
/// </summary>
public sealed class SlashSuggesterTests
{
    /// <summary>标准命令集（含别名/隐藏命令，覆盖各排序层级）。</summary>
    private static List<CommandSuggestion> Catalog() =>
    [
        new("help", "显示帮助", [], IsHidden: false),
        new("hello", "问候", [], IsHidden: false),
        new("help-me", "求助", ["hm"], IsHidden: false),
        new("compact", "压缩上下文", [], IsHidden: false),
        new("secret", "隐藏命令", [], IsHidden: true),
        new("theme", "切换主题", [], IsHidden: false, Arguments: ["dark", "light", "auto"]),
        new("model", "切换模型", [], IsHidden: false, ArgumentHint: "model-id"),
    ];

    /// <summary>构造 suggester 并指定输入。</summary>
    private static SlashSuggester Suggester(string input)
    {
        var suggester = new SlashSuggester(Catalog());
        suggester.Update(input);
        return suggester;
    }

    /// <summary>空查询（仅 /）：全量可见命令，字母序（hello &lt; help）。</summary>
    [Fact]
    public void Update_SlashOnly_AllVisibleAlphabetical()
    {
        var suggester = Suggester("/");
        Assert.Equal(["compact", "hello", "help", "help-me", "model", "theme"], suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>隐藏命令默认不参与建议。</summary>
    [Fact]
    public void Update_Hidden_Excluded()
    {
        var suggester = Suggester("/");
        Assert.DoesNotContain(suggester.Items, i => i.Name == "secret");
    }

    /// <summary>前缀匹配：/he 命中 help/hello/help-me（按层级排序）。</summary>
    [Fact]
    public void Update_PrefixQuery_MatchesPrefixCommands()
    {
        var suggester = Suggester("/he");
        Assert.Equal(["help", "hello", "help-me", "theme"], suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>精确名优先：/help 排在 help-me 与 hello 之前。</summary>
    [Fact]
    public void Update_ExactName_RanksFirst()
    {
        var suggester = Suggester("/help");
        Assert.Equal("help", suggester.Items[0].Name);
    }

    /// <summary>精确切名优先于前缀名：/hm 是 help-me 的别名 → 排第一。</summary>
    [Fact]
    public void Update_ExactAlias_RanksBeforePrefixNames()
    {
        var suggester = Suggester("/hm");
        Assert.Equal("help-me", suggester.Items[0].Name);
    }

    /// <summary>同为前缀名：短命令优先（/he → help(4) 在 hello(5) 前）。</summary>
    [Fact]
    public void Update_PrefixTie_ShorterFirst()
    {
        var suggester = Suggester("/he");
        Assert.Equal("help", suggester.Items[0].Name);
        Assert.Equal("hello", suggester.Items[1].Name);
    }

    /// <summary>子序列匹配（Fuse 简化）：/cmp 命中 compact。</summary>
    [Fact]
    public void Update_Subsequence_Matches()
    {
        var suggester = Suggester("/cmp");
        Assert.Equal(["compact"], suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>子序列名（tier4）优先于子序列切名（tier5）。</summary>
    [Fact]
    public void Update_SubsequenceName_BeforeSubsequenceAlias()
    {
        var commands = new List<CommandSuggestion>
        {
            new("gamma", "描述", ["xalp"], IsHidden: false),
            new("alphabet", "描述", [], IsHidden: false),
        };
        var suggester = new SlashSuggester(commands);
        suggester.Update("/alp");
        Assert.Equal(["alphabet", "gamma"], suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>
    /// TASK214：短查询（&lt;3 字符）不做**别名**子序列模糊 —— 真机 `/he` 曾把 /tasks（bashes）、
    /// /rewind（checkpoint）混进列表；命令名子序列保留（/theme 仍是有效近邻），3 字符起别名模糊恢复。
    /// </summary>
    [Fact]
    public void Update_ShortQuery_NoAliasSubsequenceNoise()
    {
        var commands = new List<CommandSuggestion>
        {
            new("help", "帮助", [], IsHidden: false),
            new("tasks", "任务", ["bashes"], IsHidden: false),
            new("rewind", "撤回", ["checkpoint"], IsHidden: false),
            new("theme", "主题", [], IsHidden: false),
        };
        var suggester = new SlashSuggester(commands);

        suggester.Update("/he");
        Assert.Equal(["help", "theme"], suggester.Items.Select(i => i.Name).ToArray());

        // 3 字符起别名子序列恢复（/che 命中 checkpoint → rewind）
        suggester.Update("/che");
        Assert.Contains("rewind", suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>无匹配：Items 空且不激活。</summary>
    [Fact]
    public void Update_NoMatch_Inactive()
    {
        var suggester = Suggester("/zzz");
        Assert.Empty(suggester.Items);
        Assert.False(suggester.IsActive);
    }

    /// <summary>非 / 开头：不触发。</summary>
    [Fact]
    public void Update_NotSlash_Prefix_Inactive()
    {
        var suggester = Suggester("plain text");
        Assert.False(suggester.IsActive);
    }

    /// <summary>命令后带空格（参数态）：不触发。</summary>
    [Fact]
    public void Update_SlashWithSpace_Inactive()
    {
        var suggester = Suggester("/help me");
        Assert.False(suggester.IsActive);
    }

    /// <summary>空输入：不触发。</summary>
    [Fact]
    public void Update_Empty_Inactive()
    {
        var suggester = Suggester(string.Empty);
        Assert.False(suggester.IsActive);
    }

    /// <summary>激活态：有匹配项即激活，选中默认首项（基准 commandItems 首项预选）。</summary>
    [Fact]
    public void Update_Match_ActiveWithDefaultSelection()
    {
        var suggester = Suggester("/he");
        Assert.True(suggester.IsActive);
        Assert.Equal(0, suggester.SelectedIndex);
        Assert.Equal("help", suggester.Selected?.Name);
    }

    /// <summary>隐藏命令全名：前插首位（精确名永远赢过隐藏过滤）。</summary>
    [Fact]
    public void Update_HiddenFullName_Prepended()
    {
        var suggester = Suggester("/secret");
        Assert.Equal("secret", suggester.Items[0].Name);
    }

    /// <summary>Esc 抑制：Dismiss 后同一输入不再触发。</summary>
    [Fact]
    public void Dismiss_SuppressesSameInput()
    {
        var suggester = Suggester("/he");
        Assert.True(suggester.IsActive);
        suggester.Dismiss();
        Assert.False(suggester.IsActive);

        suggester.Update("/he");
        Assert.False(suggester.IsActive);
    }

    /// <summary>Esc 抑制解除：输入变化后重新触发。</summary>
    [Fact]
    public void Dismiss_InputChanges_Retriggers()
    {
        var suggester = Suggester("/he");
        suggester.Dismiss();
        suggester.Update("/hel");
        Assert.True(suggester.IsActive);
    }

    /// <summary>导航循环：末项 +1 回绕到 0（基准 autocomplete 循环语义）。</summary>
    [Fact]
    public void Move_WrapsAround()
    {
        var suggester = Suggester("/he");
        suggester.Move(1);
        Assert.Equal(1, suggester.SelectedIndex);
        suggester.Move(1);
        Assert.Equal(2, suggester.SelectedIndex);
        suggester.Move(1);
        Assert.Equal(3, suggester.SelectedIndex);
        suggester.Move(1);
        Assert.Equal(0, suggester.SelectedIndex);
    }

    /// <summary>导航循环：首项 -1 回绕到末项。</summary>
    [Fact]
    public void Move_Backward_WrapsToLast()
    {
        var suggester = Suggester("/he");
        suggester.Move(-1);
        Assert.Equal(3, suggester.SelectedIndex);
    }

    /// <summary>列表更新后选中回零（简单回退，基准按 id 找回的简化）。</summary>
    [Fact]
    public void Update_NewQuery_ResetsSelection()
    {
        var suggester = Suggester("/he");
        suggester.Move(1);
        suggester.Update("/hel");
        Assert.Equal(0, suggester.SelectedIndex);
    }

    /// <summary>大小写不敏感：/HE 命中 help。</summary>
    [Fact]
    public void Update_CaseInsensitive()
    {
        var suggester = Suggester("/HE");
        Assert.Equal(["help", "hello", "help-me", "theme"], suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>参数模式（TASK057-2）：命令后空格触发 — /theme 弹全部参数值。</summary>
    [Fact]
    public void Update_CommandWithSpace_EntersArgumentMode()
    {
        var suggester = Suggester("/theme ");
        Assert.True(suggester.IsArgumentMode);
        Assert.Equal(["dark", "light", "auto"], suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>参数模式前缀过滤：/theme d → dark。</summary>
    [Fact]
    public void Update_ArgumentPrefix_FiltersArguments()
    {
        var suggester = Suggester("/theme d");
        Assert.True(suggester.IsArgumentMode);
        Assert.Equal(["dark"], suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>参数模式大小写不敏感过滤。</summary>
    [Fact]
    public void Update_ArgumentPrefix_CaseInsensitive()
    {
        var suggester = Suggester("/theme L");
        Assert.Equal(["light"], suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>Hint-only 命令（无静态参数清单）：/model 显示 ArgumentHint 单条提示。</summary>
    [Fact]
    public void Update_HintOnlyCommand_ShowsArgumentHint()
    {
        var suggester = Suggester("/model ");
        Assert.True(suggester.IsArgumentMode);
        var item = Assert.Single(suggester.Items);
        Assert.Equal("model-id", item.Name);
    }

    /// <summary>无参数元数据的命令：命令后空格不触发建议。</summary>
    [Fact]
    public void Update_CommandWithoutArguments_Inactive()
    {
        var suggester = Suggester("/help ");
        Assert.False(suggester.IsActive);
    }

    /// <summary>参数已含空格（第二参数态）：不触发。</summary>
    [Fact]
    public void Update_ArgumentWithSpace_Inactive()
    {
        var suggester = Suggester("/theme dark ");
        Assert.False(suggester.IsActive);
    }

    /// <summary>未知命令后空格：不触发。</summary>
    [Fact]
    public void Update_UnknownCommandWithSpace_Inactive()
    {
        var suggester = Suggester("/zzz ");
        Assert.False(suggester.IsActive);
    }

    /// <summary>幽灵文本（TASK057-3）：中途 " /com" token → 前缀匹配第一个命令，GhostSuffix 为剩余部分。</summary>
    [Fact]
    public void Update_MidInputSlashToken_ComputesGhostSuffix()
    {
        var suggester = Suggester("hello /comp");
        Assert.Equal("act", suggester.GhostSuffix);
        Assert.False(suggester.IsActive);
    }

    /// <summary>输入以 / 开头：走下拉建议，无 ghost。</summary>
    [Fact]
    public void Update_LeadingSlash_NoGhost()
    {
        var suggester = Suggester("/comp");
        Assert.Equal(string.Empty, suggester.GhostSuffix);
        Assert.True(suggester.IsActive);
    }

    /// <summary>token 无匹配命令：无 ghost。</summary>
    [Fact]
    public void Update_MidInputNoMatch_NoGhost()
    {
        var suggester = Suggester("hello /zzz");
        Assert.Equal(string.Empty, suggester.GhostSuffix);
    }

    /// <summary>仅 " /"（空前缀）：无 ghost（查询非空才触发）。</summary>
    [Fact]
    public void Update_EmptyMidInputPrefix_NoGhost()
    {
        var suggester = Suggester("hello /");
        Assert.Equal(string.Empty, suggester.GhostSuffix);
    }

    /// <summary>非斜杠输入：无 ghost。</summary>
    [Fact]
    public void Update_PlainText_NoGhost()
    {
        var suggester = Suggester("plain text");
        Assert.Equal(string.Empty, suggester.GhostSuffix);
    }

    /// <summary>多词中途 token：取最后一个空白后的 / 查询。</summary>
    [Fact]
    public void Update_LastTokenAfterWhitespace_Wins()
    {
        var suggester = Suggester("run /he then /theme");
        Assert.Equal(string.Empty, suggester.GhostSuffix);
        var exact = Suggester("run /he then /the");
        Assert.Equal("me", exact.GhostSuffix);
    }

    /// <summary>ghost 激活时 Esc dismiss 后同输入不再触发（含 ghost 与下拉共用的抑制）。</summary>
    [Fact]
    public void Dismiss_SuppressesGhostForSameInput()
    {
        var suggester = Suggester("hello /comp");
        Assert.Equal("act", suggester.GhostSuffix);
        suggester.Dismiss();
        Assert.Equal(string.Empty, suggester.GhostSuffix);
        suggester.Update("hello /comp");
        Assert.Equal(string.Empty, suggester.GhostSuffix);
    }

    /// <summary>F8 大小写统一（TASK065）— 精确名 tier0 匹配 OrdinalIgnoreCase（基准命令补全大小写不敏感）：
    /// /EXIT 对 exit 命令 tier0 精确（IC），压过别名精确（tier1）的竞争命令 quit。</summary>
    [Fact]
    public void Update_ExactNameCaseInsensitive_RanksTier0OverExactAlias()
    {
        var commands = new List<CommandSuggestion>
        {
            new("exit", "退出", [], IsHidden: false),
            new("quit", "退出程序", ["EXIT"], IsHidden: false),
        };
        var suggester = new SlashSuggester(commands);
        suggester.Update("/EXIT");
        Assert.Equal("exit", suggester.Items[0].Name);
        Assert.Equal("quit", suggester.Items[1].Name);
    }

    /// <summary>F8 — 隐藏命令全名前插（MatchesExactly 名匹配 IC）：大写名命令 /exit 小写查询仍前插。</summary>
    [Fact]
    public void Update_HiddenCommandNameCaseInsensitive_FullNamePrepended()
    {
        var commands = new List<CommandSuggestion> { new("Exit", "隐藏大写名", [], IsHidden: true) };
        var suggester = new SlashSuggester(commands);
        suggester.Update("/exit");
        Assert.Equal("Exit", Assert.Single(suggester.Items).Name);
    }

    /// <summary>F8 — 参数模式命令名匹配 IC：/Theme （大写）进参数模式弹 theme 值域。</summary>
    [Fact]
    public void Update_ArgumentMode_CommandNameCaseInsensitive()
    {
        var suggester = Suggester("/Theme ");
        Assert.True(suggester.IsArgumentMode);
        Assert.Equal(["dark", "light", "auto"], suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>F8 — HasRealArgumentValues 命令名匹配 IC：/THEME d 参数为真实值清单（可 Tab 补全）。</summary>
    [Fact]
    public void Update_HasRealArgumentValues_CommandNameCaseInsensitive()
    {
        var suggester = Suggester("/THEME d");
        Assert.True(suggester.IsArgumentMode);
        Assert.True(suggester.HasRealArgumentValues);
    }
}
