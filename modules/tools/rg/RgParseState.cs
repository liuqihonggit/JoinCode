namespace JoinCode.Rg;

/// <summary>rg 参数解析的可变状态 — 把 26 个平铺 ref 参数收敛为单一对象（提取为顶层类）。</summary>
internal sealed class RgParseState {
    public bool CaseInsensitive;
    public bool SmartCase;
    public bool WordRegexp;
    public bool OnlyMatching;
    public bool LineNumbers;
    public bool Multiline;
    public bool FixedStrings;
    public bool Hidden;
    public bool NoIgnore;
    public bool Json;
    public bool InvertMatch;
    public bool LineRegexp;
    public string? FileType;
    public string? TypeNot;
    public string? Replace;
    public string? Sort;
    public int? Before;
    public int? After;
    public int? Context;
    public int? HeadLimit;
    public int? Offset;
    public int? MaxCount;
    public int? Threads;
    public int TimeoutSeconds = 30; // 原 RgSubCommand.DefaultTimeoutSeconds
    public SearchOutputMode OutputMode = SearchOutputMode.Content;
    public List<string> Globs = [];
    public List<string> RegexpPatterns = [];
}
