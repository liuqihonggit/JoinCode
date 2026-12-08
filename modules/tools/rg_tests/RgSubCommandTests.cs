// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018

// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Rg.Tests;
public sealed class RgSubCommandTests {
    [Theory]
    [InlineData(@"finally\s*\{", @"finally\s*\{")]
    [InlineData(@"finally\\s*\\{", @"finally\s*\{")]
    [InlineData(@"\d+\w+", @"\d+\w+")]
    [InlineData(@"\\d+\\w+", @"\d+\w+")]
    [InlineData(@"class\s+\w+Service", @"class\s+\w+Service")]
    [InlineData(@"class\\s+\\w+Service", @"class\s+\w+Service")]
    [InlineData(@"^\s*finally", @"^\s*finally")]
    [InlineData(@"^\\s*finally", @"^\s*finally")]
    [InlineData(@"foo", "foo")]
    [InlineData("", "")]
    [InlineData("no backslash", "no backslash")]
    public void FixPowerShellEscaping_ShouldNormalizeDoubleBackslash(string input, string expected) {
        RgSubCommand.FixPowerShellEscaping(input).Should().Be(expected);
    }

    [Fact]
    public void FixPowerShellEscaping_ShouldHandleMixedEscaping() {
        var input = @"finally\\s*\{\\d";
        var result = RgSubCommand.FixPowerShellEscaping(input);
        result.Should().Be(@"finally\s*\{\d");
    }

    [Fact]
    public void FixPowerShellEscaping_ShouldNotTouchSingleBackslashBeforeNonMeta() {
        var input = @"foo\bar";
        RgSubCommand.FixPowerShellEscaping(input).Should().Be(@"foo\bar");
    }

    [Fact]
    public void FixPowerShellEscaping_ShouldNotTouchTrailingDoubleBackslash() {
        var input = @"foo\\";
        RgSubCommand.FixPowerShellEscaping(input).Should().Be(@"foo\\");
    }

    [Theory]
    [InlineData("C:\\", true)]
    [InlineData("C:/", true)]
    [InlineData("D:\\", true)]
    [InlineData("/", true)]
    [InlineData("C:\\project", false)]
    [InlineData("C:\\project\\w3", false)]
    [InlineData("/home/user", false)]
    [InlineData(".", false)]
    [InlineData("", false)]
    [InlineData("src", false)]
    public void IsRootPath_ShouldDetectRootPaths(string path, bool expected) {
        RgSubCommand.IsRootPath(path).Should().Be(expected);
    }

    [Theory]
    [InlineData('s', true)]
    [InlineData('d', true)]
    [InlineData('w', true)]
    [InlineData('{', true)]
    [InlineData('}', true)]
    [InlineData('.', true)]
    [InlineData('+', true)]
    [InlineData('*', true)]
    [InlineData('?', true)]
    [InlineData('|', true)]
    [InlineData('^', true)]
    [InlineData('$', true)]
    [InlineData('n', true)]
    [InlineData('r', true)]
    [InlineData('t', true)]
    [InlineData('a', false)]
    [InlineData('z', true)]
    [InlineData('x', true)]
    [InlineData('p', true)]
    [InlineData('P', true)]
    [InlineData('b', true)]
    [InlineData('B', true)]
    [InlineData('A', true)]
    [InlineData('Z', true)]
    [InlineData('G', true)]
    [InlineData('k', true)]
    [InlineData('u', true)]
    [InlineData('c', true)]
    [InlineData('f', true)]
    [InlineData('v', true)]
    [InlineData('0', true)]
    [InlineData('[', true)]
    [InlineData(']', true)]
    [InlineData('(', true)]
    [InlineData(')', true)]
    [InlineData('m', false)]
    [InlineData('q', false)]
    [InlineData('y', false)]
    public void IsRegexMetaChar_ShouldClassifyCorrectly(char c, bool expected) {
        RgSubCommand.IsRegexMetaChar(c).Should().Be(expected);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_SmartCase_ShouldSetSmartCaseFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-S"]);
        opts.Should().NotBeNull();
        opts!.Search.SmartCase.Should().BeTrue();
        opts.Search.CaseInsensitive.Should().BeFalse();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_SmartCaseLongForm_ShouldSetSmartCaseFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--smart-case"]);
        opts.Should().NotBeNull();
        opts!.Search.SmartCase.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_WordRegexp_ShouldSetWordRegexpFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-w"]);
        opts.Should().NotBeNull();
        opts!.Search.WordRegexp.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_WordRegexpLongForm_ShouldSetWordRegexpFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--word-regexp"]);
        opts.Should().NotBeNull();
        opts!.Search.WordRegexp.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_OnlyMatching_ShouldSetOnlyMatchingFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-o"]);
        opts.Should().NotBeNull();
        opts!.Search.OnlyMatching.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_OnlyMatchingLongForm_ShouldSetOnlyMatchingFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--only-matching"]);
        opts.Should().NotBeNull();
        opts!.Search.OnlyMatching.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_Replace_ShouldSetReplaceValue() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-r", "REPLACEMENT"]);
        opts.Should().NotBeNull();
        opts!.Search.Replace.Should().Be("REPLACEMENT");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_ReplaceLongForm_ShouldSetReplaceValue() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--replace", "XYZ"]);
        opts.Should().NotBeNull();
        opts!.Search.Replace.Should().Be("XYZ");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_Sort_ShouldSetSortMode() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--sort", "path"]);
        opts.Should().NotBeNull();
        opts!.Output.Sort.Should().Be("path");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_SortModified_ShouldSetSortMode() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--sort", "modified"]);
        opts.Should().NotBeNull();
        opts!.Output.Sort.Should().Be("modified");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_Hidden_ShouldSetHiddenFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--hidden"]);
        opts.Should().NotBeNull();
        opts!.Search.Hidden.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_NoIgnore_ShouldSetNoIgnoreFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--no-ignore"]);
        opts.Should().NotBeNull();
        opts!.Search.NoIgnore.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MultiplePaths_ShouldCollectAllPaths() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "app/", "core/"]);
        opts.Should().NotBeNull();
        opts!.Search.Paths.Should().HaveCount(3);
        opts.Search.Paths.Should().ContainInOrder("src/", "app/", "core/");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_CombinedShortOptions_ShouldParseAllFlags() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-inSwo"]);
        opts.Should().NotBeNull();
        opts!.Search.CaseInsensitive.Should().BeTrue();
        opts.Output.LineNumbers.Should().BeTrue();
        opts.Search.SmartCase.Should().BeTrue();
        opts.Search.WordRegexp.Should().BeTrue();
        opts.Search.OnlyMatching.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_Timeout_ShouldClampToMax() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--timeout", "999"]);
        opts.Should().NotBeNull();
        opts!.Output.TimeoutSeconds.Should().Be(300);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_TimeoutZero_ShouldUseDefault() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--timeout", "0"]);
        opts.Should().NotBeNull();
        opts!.Output.TimeoutSeconds.Should().Be(30);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_HeadLimitZero_ShouldAllowUnlimited() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--head-limit", "0"]);
        opts.Should().NotBeNull();
        opts!.Output.HeadLimit.Should().Be(0);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_Offset_ShouldSetOffsetValue() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--offset", "10"]);
        opts.Should().NotBeNull();
        opts!.Output.Offset.Should().Be(10);
    }

    [Fact]
    public void ParseArgs_MissingPath_ShouldReturnNull() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern"]);
        // stdin 重定向时（测试环境），缺少 path 从 stdin 读取，返回非 null
        opts.Should().NotBeNull();
    }

    [Fact]
    public void ParseArgs_MissingPattern_ShouldReturnNull() {
        var opts = RgSubCommand.ParseArgs(["src/"]);
        opts.Should().BeNull();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_DefaultTimeout_ShouldBe30Seconds() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/"]);
        opts.Should().NotBeNull();
        opts!.Output.TimeoutSeconds.Should().Be(30);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MultipleGlobs_ShouldCollectAllGlobs() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--glob", "*.cs", "--glob", "!**/tests/**"]);
        opts.Should().NotBeNull();
        opts!.Search.Globs.Should().HaveCount(2);
        opts.Search.Globs.Should().ContainInOrder("*.cs", "!**/tests/**");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MultipleShortGlobs_ShouldCollectAllGlobs() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-g", "*.cs", "-g", "!**/obj/**"]);
        opts.Should().NotBeNull();
        opts!.Search.Globs.Should().HaveCount(2);
        opts.Search.Globs.Should().ContainInOrder("*.cs", "!**/obj/**");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_NoGlob_ShouldReturnEmptyGlobsList() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/"]);
        opts.Should().NotBeNull();
        opts!.Search.Globs.Should().BeEmpty();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MultilineDotall_ShouldSetMultilineFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--multiline-dotall"]);
        opts.Should().NotBeNull();
        opts!.Search.Multiline.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_DefaultOutputMode_ShouldBeContent() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/"]);
        opts.Should().NotBeNull();
        opts!.Output.OutputMode.Should().Be(SearchOutputMode.Content);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_InvertMatchShort_ShouldSetFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-v"]);
        opts.Should().NotBeNull();
        opts!.Search.InvertMatch.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_InvertMatchLong_ShouldSetFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--invert-match"]);
        opts.Should().NotBeNull();
        opts!.Search.InvertMatch.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_LineRegexp_ShouldWrapPatternWithAnchors() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-x"]);
        opts.Should().NotBeNull();
        opts!.Search.Pattern.Should().Be("^(?:pattern)$");
        opts.Search.LineRegexp.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MaxCountShort_ShouldSetValue() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-m", "5"]);
        opts.Should().NotBeNull();
        opts!.Output.MaxCount.Should().Be(5);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MaxCountLong_ShouldSetValue() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--max-count", "10"]);
        opts.Should().NotBeNull();
        opts!.Output.MaxCount.Should().Be(10);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_ThreadsShort_ShouldSetValue() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-j", "4"]);
        opts.Should().NotBeNull();
        opts!.Output.Threads.Should().Be(4);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_ThreadsLong_ShouldSetValue() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--threads", "8"]);
        opts.Should().NotBeNull();
        opts!.Output.Threads.Should().Be(8);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MaxFilesizePlain_ShouldSetValue() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--max-filesize", "1000"]);
        opts.Should().NotBeNull();
        opts!.Output.MaxFilesize.Should().Be(1000L);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MaxFilesizeKSuffix_ShouldMultiplyBy1024() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--max-filesize", "1K"]);
        opts.Should().NotBeNull();
        opts!.Output.MaxFilesize.Should().Be(1024L);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MaxFilesizeMSuffix_ShouldMultiplyBy1M() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--max-filesize", "1M"]);
        opts.Should().NotBeNull();
        opts!.Output.MaxFilesize.Should().Be(1024L * 1024);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MaxFilesizeGSuffix_ShouldMultiplyBy1G() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "--max-filesize", "1G"]);
        opts.Should().NotBeNull();
        opts!.Output.MaxFilesize.Should().Be(1024L * 1024 * 1024);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_BareContent_ShouldSetContentMode() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "content"]);
        opts.Should().NotBeNull();
        opts!.Output.OutputMode.Should().Be(SearchOutputMode.Content);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_BareCount_ShouldSetCountMode() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "count"]);
        opts.Should().NotBeNull();
        opts!.Output.OutputMode.Should().Be(SearchOutputMode.Count);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_BareFilesWithMatches_ShouldSetFilesMode() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "files-with-matches"]);
        opts.Should().NotBeNull();
        opts!.Output.OutputMode.Should().Be(SearchOutputMode.Files);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_BareJson_ShouldSetJsonFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "json"]);
        opts.Should().NotBeNull();
        opts!.Output.Json.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_BareHidden_ShouldSetHiddenFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "hidden"]);
        opts.Should().NotBeNull();
        opts!.Search.Hidden.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_BareNoIgnore_ShouldSetNoIgnoreFlag() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "no-ignore"]);
        opts.Should().NotBeNull();
        opts!.Search.NoIgnore.Should().BeTrue();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_MultipleRegexp_ShouldMergeAsOrPattern() {
        var opts = RgSubCommand.ParseArgs(["rg", "-e", "foo", "-e", "bar", "src/"]);
        opts.Should().NotBeNull();
        opts!.Search.Pattern.Should().Be("foo|bar");
        opts.Search.Paths.Should().ContainSingle().Which.Should().Be("src/");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_RegexpWithPositionalPattern_ShouldTreatPositionalAsPaths() {
        var opts = RgSubCommand.ParseArgs(["rg", "-e", "foo", "bar", "src/"]);
        opts.Should().NotBeNull();
        opts!.Search.Pattern.Should().Be("foo");
        opts.Search.Paths.Should().HaveCount(2);
        opts.Search.Paths.Should().ContainInOrder("bar", "src/");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_FilesWithMatchesExplicit_ShouldSetFilesMode() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-l"]);
        opts.Should().NotBeNull();
        opts!.Output.OutputMode.Should().Be(SearchOutputMode.Files);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_CountExplicit_ShouldSetCountMode() {
        var opts = RgSubCommand.ParseArgs(["rg", "pattern", "src/", "-c"]);
        opts.Should().NotBeNull();
        opts!.Output.OutputMode.Should().Be(SearchOutputMode.Count);
    }

    // ===== stdin `-` 识别（改动 1：jcc rg stdin 支持）=====

    /// <summary>
    /// 单独的 `-` 作为第一个位置参数时，应被识别为 pattern（从 stdin 读取搜索词）。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_连字符作为pattern_应识别为stdinPattern() {
        var opts = RgSubCommand.ParseArgs(["rg", "-", "src/"]);
        opts.Should().NotBeNull();
        opts!.Search.Pattern.Should().Be("-");
        opts.Search.Paths.Should().ContainSingle().Which.Should().Be("src/");
    }

    /// <summary>
    /// `-` 作为第二个位置参数（pattern 已有）时，应被识别为 path（从 stdin 读取搜索内容）。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_连字符作为path_应识别为stdinPath() {
        var opts = RgSubCommand.ParseArgs(["rg", "foo", "-"]);
        opts.Should().NotBeNull();
        opts!.Search.Pattern.Should().Be("foo");
        opts.Search.Paths.Should().ContainSingle().Which.Should().Be("-");
    }

    /// <summary>
    /// pattern 和 path 同时为 `-` 时，ParseArgs 不报错（返回 Pattern="-", Paths=["-"]），
    /// 由 ExecuteAsync 检测两者同时为 `-` 并报错退出码 1（stdin 只能读一次）。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_pattern和path同时为连字符_解析层不拦截() {
        var opts = RgSubCommand.ParseArgs(["rg", "-", "-"]);
        opts.Should().NotBeNull();
        opts!.Search.Pattern.Should().Be("-");
        opts.Search.Paths.Should().ContainSingle().Which.Should().Be("-");
    }

    /// <summary>
    /// 没给 path 且 stdin 被重定向时，解析层补一个 `-`，并把它标记为「猜出来的」。
    /// <para>这个标记决定读 stdin 要不要设上限。少了它，stdin 是「打开但永不 EOF」的管道
    /// （agent / CI / 包装脚本都长这样）时会静默挂死 —— 实测直跑 <c>jcc-rg id:</c> 挂 15 秒以上。</para>
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_未给path且stdin重定向_猜出的连字符应带推断标记() {
        var opts = RgSubCommand.ParseArgs(["rg", "foo"]);
        opts.Should().NotBeNull();
        opts!.Search.Paths.Should().ContainSingle().Which.Should().Be("-");
        opts.StdinPathInferred.Should().BeTrue();
    }

    /// <summary>
    /// 用户显式写 `-` 时不能被当成「猜出来的」：否则慢管道（<c>git diff | jcc rg x -</c>）会被上限误杀。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_显式连字符作为path_不应带推断标记() {
        var opts = RgSubCommand.ParseArgs(["rg", "foo", "-"]);
        opts.Should().NotBeNull();
        opts!.StdinPathInferred.Should().BeFalse();
    }

    /// <summary>
    /// 多个 path 中混合 `-` 和普通路径时，`-` 应被加入 paths 列表。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_混合连字符和普通路径_连字符加入paths() {
        var opts = RgSubCommand.ParseArgs(["rg", "foo", "-", "src/"]);
        opts.Should().NotBeNull();
        opts!.Search.Pattern.Should().Be("foo");
        opts.Search.Paths.Should().HaveCount(2);
        opts.Search.Paths.Should().ContainInOrder("-", "src/");
    }

    /// <summary>
    /// `-` 作为 pattern 且带选项时，选项应正确解析，pattern 保持为 `-`。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_连字符pattern带选项_选项正确解析() {
        var opts = RgSubCommand.ParseArgs(["rg", "-", "modules/abstractions", "--type", "cs", "-l"]);
        opts.Should().NotBeNull();
        opts!.Search.Pattern.Should().Be("-");
        opts.Search.Paths.Should().ContainSingle().Which.Should().Be("modules/abstractions");
        opts.Search.FileType.Should().Be("cs");
        opts.Output.OutputMode.Should().Be(SearchOutputMode.Files);
    }

    /// <summary>
    /// `-` 作为 path 且带行号选项时，选项应正确解析，path 保持为 `-`。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_连字符path带行号选项_选项正确解析() {
        var opts = RgSubCommand.ParseArgs(["rg", "foo", "-", "-n"]);
        opts.Should().NotBeNull();
        opts!.Search.Pattern.Should().Be("foo");
        opts.Search.Paths.Should().ContainSingle().Which.Should().Be("-");
        opts.Output.LineNumbers.Should().BeTrue();
    }

    // ===== --files 列文件模式（对齐 rg --files：无需 pattern，列出匹配过滤规则的文件）=====

    /// <summary>
    /// --files 时无需 pattern，ListFiles 置位，输出模式为 Files（文件名列表）。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_Files_应设置ListFiles并跳过Pattern校验() {
        var opts = RgSubCommand.ParseArgs(["rg", "--files", "src/"]);
        opts.Should().NotBeNull();
        opts!.Output.ListFiles.Should().BeTrue();
        opts.Output.OutputMode.Should().Be(SearchOutputMode.Files);
        opts.Search.Paths.Should().ContainSingle().Which.Should().Be("src/");
        opts.Search.Pattern.Should().BeNullOrEmpty();
    }

    /// <summary>
    /// --files 配合 glob/type 过滤时，过滤参数应正常携带。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_Files配合Glob_应携带过滤参数() {
        var opts = RgSubCommand.ParseArgs(["rg", "--files", "src/", "-g", "*.cs"]);
        opts.Should().NotBeNull();
        opts!.Output.ListFiles.Should().BeTrue();
        opts.Search.Globs.Should().ContainSingle().Which.Should().Be("*.cs");
    }

    /// <summary>
    /// --files 仍然必须指定路径（禁止无路径扫盘的安全约束不因列文件模式放松）。
    /// </summary>
    [Fact]
    public void ParseArgs_Files无路径_应报错() {
        var opts = RgSubCommand.ParseArgs(["rg", "--files"]);
        opts.Should().BeNull();
    }

    /// <summary>
    /// --files 时所有位置参数都应归入 paths（列文件模式无 pattern 概念）。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_Files位置参数应全部进路径() {
        var opts = RgSubCommand.ParseArgs(["rg", "--files", "src/", "core/"]);
        opts.Should().NotBeNull();
        opts!.Search.Paths.Should().HaveCount(2);
        opts.Search.Paths.Should().ContainInOrder("src/", "core/");
        opts.Search.Pattern.Should().BeNullOrEmpty();
    }

    /// <summary>
    /// --files 出现在位置参数之后时（如 jcc rg src/ --files），位置参数仍应归入 paths 而非 pattern。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ParseArgs_Files出现在位置参数之后_位置参数应归入路径() {
        var opts = RgSubCommand.ParseArgs(["rg", "src/", "--files"]);
        opts.Should().NotBeNull();
        opts!.Output.ListFiles.Should().BeTrue();
        opts.Search.Paths.Should().ContainSingle().Which.Should().Be("src/");
        opts.Search.Pattern.Should().BeNullOrEmpty();
    }
}