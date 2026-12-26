namespace JoinCode.Vision.Serialization;

/// <summary>布局审计的输入元素盒 — x/y/width/height 为图片像素坐标（左上原点）。</summary>
public sealed class LayoutBox {
    /// <summary>元素名称（缺省用 box#序号）。</summary>
    [JsonPropertyName("name")] public string? Name { get; set; }
    /// <summary>左上角 X（像素）。</summary>
    [JsonPropertyName("x")] public int X { get; set; }
    /// <summary>左上角 Y（像素）。</summary>
    [JsonPropertyName("y")] public int Y { get; set; }
    /// <summary>宽度（像素）。</summary>
    [JsonPropertyName("width")] public int Width { get; set; }
    /// <summary>高度（像素）。</summary>
    [JsonPropertyName("height")] public int Height { get; set; }
}

/// <summary>截图差异中的一块连通变化区域。</summary>
public sealed class DiffRegion {
    /// <summary>区域左上角 X。</summary>
    [JsonPropertyName("x")] public int X { get; set; }
    /// <summary>区域左上角 Y。</summary>
    [JsonPropertyName("y")] public int Y { get; set; }
    /// <summary>区域宽度。</summary>
    [JsonPropertyName("width")] public int Width { get; set; }
    /// <summary>区域高度。</summary>
    [JsonPropertyName("height")] public int Height { get; set; }
    /// <summary>区域内差异像素数。</summary>
    [JsonPropertyName("diffPixels")] public int DiffPixels { get; set; }
    /// <summary>区域内差异占比（百分比，0-100）。</summary>
    [JsonPropertyName("mismatchPercent")] public double MismatchPercent { get; set; }
}

/// <summary>screenshot_diff 的返回结果。</summary>
public sealed class ScreenshotDiffResult {
    /// <summary>两张图尺寸是否一致。</summary>
    [JsonPropertyName("sameSize")] public bool SameSize { get; set; }
    /// <summary>参与比较的宽度（取两图较小值）。</summary>
    [JsonPropertyName("width")] public int Width { get; set; }
    /// <summary>参与比较的高度（取两图较小值）。</summary>
    [JsonPropertyName("height")] public int Height { get; set; }
    /// <summary>基线宽度。</summary>
    [JsonPropertyName("baselineWidth")] public int BaselineWidth { get; set; }
    /// <summary>基线高度。</summary>
    [JsonPropertyName("baselineHeight")] public int BaselineHeight { get; set; }
    /// <summary>当前宽度。</summary>
    [JsonPropertyName("currentWidth")] public int CurrentWidth { get; set; }
    /// <summary>当前高度。</summary>
    [JsonPropertyName("currentHeight")] public int CurrentHeight { get; set; }
    /// <summary>参与比较的总像素数。</summary>
    [JsonPropertyName("totalPixels")] public long TotalPixels { get; set; }
    /// <summary>差异像素数。</summary>
    [JsonPropertyName("diffPixels")] public long DiffPixels { get; set; }
    /// <summary>差异像素占比（百分比，0-100）。</summary>
    [JsonPropertyName("mismatchPercent")] public double MismatchPercent { get; set; }
    /// <summary>结论：identical / different / sizeMismatch。</summary>
    [JsonPropertyName("verdict")] public string Verdict { get; set; } = string.Empty;
    /// <summary>按差异像素降序的变化区域。</summary>
    [JsonPropertyName("regions")] public List<DiffRegion> Regions { get; set; } = [];
    /// <summary>红标差异图 base64（仅 includeDiffImage=true 时返回）。</summary>
    [JsonPropertyName("diffImageBase64")] public string? DiffImageBase64 { get; set; }
    /// <summary>补充说明（尺寸不一致时提示先对齐窗口）。</summary>
    [JsonPropertyName("note")] public string? Note { get; set; }
}

/// <summary>布局审计——单条 off-grid 偏差。</summary>
public sealed class LayoutGridIssue {
    /// <summary>元素名。</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    /// <summary>出问题的边：left/right/top/bottom。</summary>
    [JsonPropertyName("edge")] public string Edge { get; set; } = string.Empty;
    /// <summary>边的实际像素值。</summary>
    [JsonPropertyName("value")] public int Value { get; set; }
    /// <summary>最近的网格倍数。</summary>
    [JsonPropertyName("nearest")] public int Nearest { get; set; }
    /// <summary>与最近网格倍数的有符号偏差（像素）。</summary>
    [JsonPropertyName("delta")] public int Delta { get; set; }
}

/// <summary>布局审计——一组共享同一条对齐线的元素。</summary>
public sealed class LayoutAlignCluster {
    /// <summary>对齐轴：left/right/centerX/top/bottom/centerY。</summary>
    [JsonPropertyName("axis")] public string Axis { get; set; } = string.Empty;
    /// <summary>对齐线位置（像素，中线可为 .5）。</summary>
    [JsonPropertyName("value")] public double Value { get; set; }
    /// <summary>落在该对齐线上的元素名。</summary>
    [JsonPropertyName("members")] public List<string> Members { get; set; } = [];
}

/// <summary>布局审计——单条间距未贴格问题。</summary>
public sealed class LayoutGapIssue {
    /// <summary>元素 A 名。</summary>
    [JsonPropertyName("a")] public string A { get; set; } = string.Empty;
    /// <summary>元素 B 名。</summary>
    [JsonPropertyName("b")] public string B { get; set; } = string.Empty;
    /// <summary>间距方向：x=水平间距 / y=垂直间距。</summary>
    [JsonPropertyName("axis")] public string Axis { get; set; } = string.Empty;
    /// <summary>实际间距（像素）。</summary>
    [JsonPropertyName("gap")] public int Gap { get; set; }
    /// <summary>最近的网格倍数。</summary>
    [JsonPropertyName("nearest")] public int Nearest { get; set; }
    /// <summary>与最近网格倍数的有符号偏差（像素）。</summary>
    [JsonPropertyName("delta")] public int Delta { get; set; }
}

/// <summary>layout_audit 的返回结果。</summary>
public sealed class LayoutAuditResult {
    /// <summary>使用的网格基数（像素）。</summary>
    [JsonPropertyName("gridUnit")] public int GridUnit { get; set; }
    /// <summary>对齐/网格判定容差（像素）。</summary>
    [JsonPropertyName("tolerance")] public int Tolerance { get; set; }
    /// <summary>参与审计的元素数量。</summary>
    [JsonPropertyName("boxCount")] public int BoxCount { get; set; }
    /// <summary>off-grid 偏差数量。</summary>
    [JsonPropertyName("offGridCount")] public int OffGridCount { get; set; }
    /// <summary>off-grid 偏差明细。</summary>
    [JsonPropertyName("gridIssues")] public List<LayoutGridIssue> GridIssues { get; set; } = [];
    /// <summary>对齐簇（≥2 个元素共享同一条边的位置）。</summary>
    [JsonPropertyName("alignmentClusters")] public List<LayoutAlignCluster> AlignmentClusters { get; set; } = [];
    /// <summary>参与检查的相邻间距对数。</summary>
    [JsonPropertyName("gapCount")] public int GapCount { get; set; }
    /// <summary>未贴格的间距数量。</summary>
    [JsonPropertyName("gapIssueCount")] public int GapIssueCount { get; set; }
    /// <summary>未贴格的间距明细（按偏差绝对值降序）。</summary>
    [JsonPropertyName("gapIssues")] public List<LayoutGapIssue> GapIssues { get; set; } = [];
    /// <summary>是否通过（无 off-grid 偏差且无未贴格间距）。</summary>
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    /// <summary>一句话摘要。</summary>
    [JsonPropertyName("summary")] public string Summary { get; set; } = string.Empty;
}

/// <summary>measure_radius 的返回结果。</summary>
public sealed class RadiusMeasureResult {
    /// <summary>形状判定：square / rounded / pill / unknown。</summary>
    [JsonPropertyName("shape")] public string Shape { get; set; } = "unknown";
    /// <summary>估算圆角半径（像素，近似值 ±1~2px）；unknown 时为 null。</summary>
    [JsonPropertyName("radiusPx")] public int? RadiusPx { get; set; }
    /// <summary>角部背景连通区在水平方向的最大延伸像素数（≈圆角半径）；-1=未检测。</summary>
    [JsonPropertyName("horizontalInset")] public int HorizontalInset { get; set; } = -1;
    /// <summary>角部背景连通区在垂直方向的最大延伸像素数（≈圆角半径）；-1=未检测。</summary>
    [JsonPropertyName("verticalInset")] public int VerticalInset { get; set; } = -1;
    /// <summary>置信度：high / medium / low。</summary>
    [JsonPropertyName("confidence")] public string Confidence { get; set; } = "low";
    /// <summary>测量的角：tl/tr/bl/br。</summary>
    [JsonPropertyName("corner")] public string Corner { get; set; } = "tl";
    /// <summary>测量盒左上角 X。</summary>
    [JsonPropertyName("x")] public int X { get; set; }
    /// <summary>测量盒左上角 Y。</summary>
    [JsonPropertyName("y")] public int Y { get; set; }
    /// <summary>测量盒宽度。</summary>
    [JsonPropertyName("width")] public int Width { get; set; }
    /// <summary>测量盒高度。</summary>
    [JsonPropertyName("height")] public int Height { get; set; }
    /// <summary>背景参考色（R,G,B 十六进制）。</summary>
    [JsonPropertyName("backgroundColor")] public string? BackgroundColor { get; set; }
    /// <summary>前景参考色（R,G,B 十六进制）。</summary>
    [JsonPropertyName("foregroundColor")] public string? ForegroundColor { get; set; }
    /// <summary>说明（近似量测口径或 unknown 原因）。</summary>
    [JsonPropertyName("note")] public string? Note { get; set; }
}