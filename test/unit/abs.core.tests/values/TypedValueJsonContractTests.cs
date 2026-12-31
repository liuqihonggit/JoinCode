namespace Abs.Tests.Values;

/// <summary>
/// 强类型值对象的构造边界与 JSON 线上契约 — FilePath / DirectoryPath / Duration / Sha256Hex。
/// <para>契约目标：线上格式保持裸字符串；null 归一化为空值/零值；非法格式在构造点失败。</para>
/// </summary>
public sealed partial class TypedValueJsonContractTests {
    internal sealed record FilePathRef {
        public FilePath Path { get; init; }
        public FilePath? OptionalPath { get; init; }
    }

    internal sealed record DirectoryPathRef {
        public DirectoryPath Path { get; init; }
        public DirectoryPath? OptionalPath { get; init; }
    }

    internal sealed record DurationRef {
        public Duration Timeout { get; init; }
        public Duration? OptionalTimeout { get; init; }
    }

    internal sealed record Sha256HexRef {
        public Sha256Hex Hash { get; init; }
        public Sha256Hex? OptionalHash { get; init; }
    }

    internal sealed record HttpUrlRef {
        public HttpUrl Url { get; init; }
        public HttpUrl? OptionalUrl { get; init; }
    }

    internal sealed record EndpointUrlRef {
        public EndpointUrl Url { get; init; }
        public EndpointUrl? OptionalUrl { get; init; }
    }

    internal sealed record CommandLineRef {
        public CommandLine Command { get; init; }
        public CommandLine? OptionalCommand { get; init; }
    }

    internal sealed record SemanticVersionRef {
        public SemanticVersion Version { get; init; }
        public SemanticVersion? OptionalVersion { get; init; }
    }

    internal sealed record ArgvHashRef {
        public ArgvHash Hash { get; init; }
        public ArgvHash? OptionalHash { get; init; }
    }

    internal sealed record ByteSizeRef {
        public ByteSize Size { get; init; }
        public ByteSize? OptionalSize { get; init; }
    }

    internal sealed record PortNumberRef {
        public PortNumber Port { get; init; }
        public PortNumber? OptionalPort { get; init; }
    }

    internal sealed record LineNumberRef {
        public LineNumber Number { get; init; }
        public LineNumber? OptionalNumber { get; init; }
    }

    internal sealed record LineOffsetRef {
        public LineOffset Offset { get; init; }
        public LineOffset? OptionalOffset { get; init; }
    }

    internal sealed record LineRangeRef {
        public LineRange Range { get; init; }
        public LineRange? OptionalRange { get; init; }
    }

    internal sealed record GitBranchNameRef {
        public GitBranchName Branch { get; init; }
        public GitBranchName? OptionalBranch { get; init; }
    }

    internal sealed record CommitShaRef {
        public CommitSha Sha { get; init; }
        public CommitSha? OptionalSha { get; init; }
    }

    internal sealed record MimeTypeRef {
        public MimeType Mime { get; init; }
        public MimeType? OptionalMime { get; init; }
    }

    internal sealed record FileExtensionRef {
        public FileExtension Extension { get; init; }
        public FileExtension? OptionalExtension { get; init; }
    }

    private const string AbcSha256 = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    // ---------- FilePath ----------

    [Fact]
    public void FilePath_From_NormalizesSeparatorsAndTrailingSeparator() {
        var path = FilePath.From("  src\\core/path/  ");
        path.IsEmpty.Should().BeFalse();
        path.Value.Should().Be(PathNormalizer.Normalize("  src\\core/path/  "));
        path.Value.Should().NotEndWith("\\").And.NotEndWith("/");
    }

    [Fact]
    public void FilePath_NullBlankAndSeparatorOnly_AreEmpty() {
        FilePath.From(null).Should().Be(FilePath.Empty);
        FilePath.From("   ").Should().Be(FilePath.Empty);
        FilePath.From("/").Should().Be(FilePath.Empty);
        default(FilePath).IsEmpty.Should().BeTrue();
        FilePath.From("a/b").IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void FilePath_Parse_RejectsBlank_AndTryParseReturnsFalse() {
        var throwing = () => FilePath.Parse("   ");
        throwing.Should().Throw<ArgumentException>();
        FilePath.Parse("a/b/").Value.Should().Be(PathNormalizer.Normalize("a/b/"));
        FilePath.TryParse(null, out var failed).Should().BeFalse();
        failed.Should().Be(FilePath.Empty);
        FilePath.TryParse("a/b", out var ok).Should().BeTrue();
        ok.Should().Be(FilePath.Parse("a/b"));
    }

    [Fact]
    public void FilePath_IsAbsolute_And_ResolveAgainst() {
        FilePath.From("relative/file.txt").IsAbsolute.Should().BeFalse();
        var root = DirectoryPath.From(Path.Combine(Path.GetTempPath(), "join-code-demo"));
        root.IsAbsolute.Should().BeTrue();
        var resolved = FilePath.From("relative/file.txt").ResolveAgainst(root);
        resolved.IsAbsolute.Should().BeTrue();
        resolved.Value.Should().Be(PathNormalizer.Normalize(Path.Combine(root.Value, "relative/file.txt")));
        var absolute = FilePath.From(Path.Combine(Path.GetTempPath(), "other.txt"));
        absolute.ResolveAgainst(root).Should().Be(absolute);
    }

    [Fact]
    public void FilePath_EqualityAndComparison_AreOrdinalOnNormalizedValue() {
        FilePath.From("a/b").Should().Be(FilePath.From("a\\b/"));
        FilePath.From("a").CompareTo(FilePath.From("b")).Should().Be(string.CompareOrdinal("a", "b"));
    }

    [Fact]
    public void FilePath_Serializes_AsBareString() {
        var json = JsonSerializer.Serialize(new FilePathRef { Path = FilePath.From("spec.md") }, ValueTestJsonContext.Default.FilePathRef);
        json.Should().Be("""{"path":"spec.md","optionalPath":null}""");
    }

    [Fact]
    public void FilePath_Deserializes_FromBareString_AndNormalizes() {
        var dto = JsonSerializer.Deserialize("""{"path":"docs/spec.md","optionalPath":"a/b/c/"}""", ValueTestJsonContext.Default.FilePathRef);
        dto.Should().NotBeNull();
        dto.Path.Should().Be(FilePath.From("docs/spec.md"));
        dto.OptionalPath.Should().Be(FilePath.From("a/b/c/"));
    }

    [Fact]
    public void FilePath_NullAndEmpty_RoundTripToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"path":null,"optionalPath":""}""", ValueTestJsonContext.Default.FilePathRef);
        dto.Should().NotBeNull();
        dto.Path.IsEmpty.Should().BeTrue();
        dto.OptionalPath.Should().Be(FilePath.Empty);
        var nullOptional = JsonSerializer.Deserialize("""{"path":"spec.md","optionalPath":null}""", ValueTestJsonContext.Default.FilePathRef);
        nullOptional.Should().NotBeNull();
        nullOptional!.OptionalPath.Should().BeNull();
    }

    [Fact]
    public void FilePath_NonStringToken_ThrowsJsonException() {
        var act = () => JsonSerializer.Deserialize("""{"path":123}""", ValueTestJsonContext.Default.FilePathRef);
        act.Should().Throw<JsonException>();
    }

    // ---------- DirectoryPath ----------

    [Fact]
    public void DirectoryPath_SharesTemplate_ButIsDistinctType() {
        DirectoryPath.From("src/core/").Should().Be(DirectoryPath.Parse("src/core"));
        DirectoryPath.From(null).Should().Be(DirectoryPath.Empty);
        DirectoryPath.TryParse("   ", out _).Should().BeFalse();
        DirectoryPath.From("relative").IsAbsolute.Should().BeFalse();
        typeof(DirectoryPath).Should().NotBe(typeof(FilePath));
    }

    [Fact]
    public void DirectoryPath_Serializes_AsBareString_AndDeserializes() {
        var value = DirectoryPath.From("core");
        var json = JsonSerializer.Serialize(new DirectoryPathRef { Path = value }, ValueTestJsonContext.Default.DirectoryPathRef);
        json.Should().Be("""{"path":"core","optionalPath":null}""");
        var dto = JsonSerializer.Deserialize("""{"path":"core","optionalPath":null}""", ValueTestJsonContext.Default.DirectoryPathRef);
        dto.Should().NotBeNull();
        dto!.Path.Should().Be(value);
        dto.OptionalPath.Should().BeNull();
    }

    // ---------- Duration ----------

    [Fact]
    public void Duration_ExplicitUnitFactories_ProduceSameSpan() {
        Duration.FromSeconds(90).Should().Be(Duration.FromMinutes(1.5));
        Duration.FromMilliseconds(1500).TotalMilliseconds.Should().Be(1500);
        Duration.FromSeconds(30).TotalSeconds.Should().Be(30);
        Duration.FromMinutes(2).Value.Should().Be(TimeSpan.FromMinutes(2));
        Duration.Zero.IsZero.Should().BeTrue();
        default(Duration).IsZero.Should().BeTrue();
    }

    [Fact]
    public void Duration_ComparisonAndFormatting() {
        Duration.FromSeconds(1).CompareTo(Duration.FromSeconds(2)).Should().BeNegative();
        Duration.FromMilliseconds(500).Should().BeLessThan(Duration.FromSeconds(1));
        Duration.FromSeconds(90).ToString().Should().Be("00:01:30");
    }

    [Fact]
    public void Duration_Serializes_AsIsoConstantString() {
        var json = JsonSerializer.Serialize(new DurationRef { Timeout = Duration.FromSeconds(90) }, ValueTestJsonContext.Default.DurationRef);
        json.Should().Be("""{"timeout":"00:01:30","optionalTimeout":null}""");
    }

    [Fact]
    public void Duration_Deserializes_RoundTrip() {
        var dto = JsonSerializer.Deserialize("""{"timeout":"00:00:01.5000000","optionalTimeout":"00:01:30"}""", ValueTestJsonContext.Default.DurationRef);
        dto.Should().NotBeNull();
        dto.Timeout.Should().Be(Duration.FromMilliseconds(1500));
        dto.OptionalTimeout.Should().Be(Duration.FromSeconds(90));
    }

    [Fact]
    public void Duration_NullOrInvalid_Token_Handling() {
        var zero = JsonSerializer.Deserialize("""{"timeout":null}""", ValueTestJsonContext.Default.DurationRef);
        zero.Should().NotBeNull();
        zero!.Timeout.Should().Be(Duration.Zero);
        var badFormat = () => JsonSerializer.Deserialize("""{"timeout":"not-a-duration"}""", ValueTestJsonContext.Default.DurationRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"timeout":123}""", ValueTestJsonContext.Default.DurationRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- Sha256Hex ----------

    [Fact]
    public void Sha256Hex_FromBytes_MatchesKnownVector() {
        Sha256Hex.FromBytes(Encoding.UTF8.GetBytes("abc")).Value.Should().Be(AbcSha256);
        Sha256Hex.FromBytes(Encoding.UTF8.GetBytes("abc")).Should().Be(Sha256Hex.Parse(AbcSha256));
    }

    [Fact]
    public void Sha256Hex_Parse_NormalizesToLowercase_AndRejectsInvalid() {
        Sha256Hex.Parse(AbcSha256.ToUpperInvariant()).Value.Should().Be(AbcSha256);
        Sha256Hex.Parse(AbcSha256).ToString().Should().Be(AbcSha256);
        var tooShort = () => Sha256Hex.Parse("abc");
        tooShort.Should().Throw<ArgumentException>();
        var badChar = () => Sha256Hex.Parse(new string('g', Sha256Hex.Length));
        badChar.Should().Throw<ArgumentException>();
        var nullArg = () => Sha256Hex.Parse(null!);
        nullArg.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Sha256Hex_TryParse_And_EmptySemantics() {
        Sha256Hex.TryParse(null, out var empty).Should().BeFalse();
        empty.Should().Be(Sha256Hex.Empty);
        empty.IsEmpty.Should().BeTrue();
        default(Sha256Hex).IsEmpty.Should().BeTrue();
        Sha256Hex.TryParse(AbcSha256, out var ok).Should().BeTrue();
        ok.IsEmpty.Should().BeFalse();
        ok.Should().Be(Sha256Hex.Parse(AbcSha256));
    }

    [Fact]
    public void Sha256Hex_Comparison_IsOrdinal() {
        var a = Sha256Hex.Parse(AbcSha256);
        var b = Sha256Hex.FromBytes(Encoding.UTF8.GetBytes("abd"));
        a.CompareTo(b).Should().Be(string.CompareOrdinal(a.Value, b.Value));
    }

    [Fact]
    public void Sha256Hex_Serializes_AsBareString() {
        var hash = Sha256Hex.Parse(AbcSha256);
        var json = JsonSerializer.Serialize(new Sha256HexRef { Hash = hash }, ValueTestJsonContext.Default.Sha256HexRef);
        json.Should().Be("""{"hash":"ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad","optionalHash":null}""");
    }

    [Fact]
    public void Sha256Hex_Deserializes_AndNormalizesCase() {
        var dto = JsonSerializer.Deserialize("""{"hash":"BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD","optionalHash":null}""", ValueTestJsonContext.Default.Sha256HexRef);
        dto.Should().NotBeNull();
        dto.Hash.Value.Should().Be(AbcSha256);
        dto.OptionalHash.Should().BeNull();
    }

    [Fact]
    public void Sha256Hex_InvalidJson_ThrowsJsonException() {
        var badFormat = () => JsonSerializer.Deserialize("""{"hash":"abc"}""", ValueTestJsonContext.Default.Sha256HexRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"hash":123}""", ValueTestJsonContext.Default.Sha256HexRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- HttpUrl ----------

    [Fact]
    public void HttpUrl_Parse_AcceptsHttpAndHttps_PreservingOriginalText() {
        HttpUrl.Parse("https://api.example.com/v1/chat").ToString().Should().Be("https://api.example.com/v1/chat");
        HttpUrl.Parse("  http://localhost:3457  ").ToString().Should().Be("http://localhost:3457");
        HttpUrl.Parse("http://localhost:3457").Scheme.Should().Be("http");
        HttpUrl.Parse("https://api.example.com").Value.Host.Should().Be("api.example.com");
    }

    [Fact]
    public void HttpUrl_Parse_RejectsNonHttpOrRelative() {
        foreach (var bad in new[] { "", "   ", "not-a-url", "/relative/path", "ftp://example.com/x", "ws://example.com/socket", "file:///etc/passwd", "http://" }) {
            var act = () => HttpUrl.Parse(bad);
            act.Should().Throw<ArgumentException>();
        }
    }

    [Fact]
    public void HttpUrl_TryParse_And_EmptySemantics() {
        HttpUrl.TryParse(null, out var empty).Should().BeFalse();
        empty.Should().Be(HttpUrl.Empty);
        empty.IsEmpty.Should().BeTrue();
        default(HttpUrl).IsEmpty.Should().BeTrue();
        empty.ToString().Should().BeEmpty();
        empty.Scheme.Should().BeEmpty();
        var valueAccess = () => empty.Value;
        valueAccess.Should().Throw<InvalidOperationException>();
        HttpUrl.TryParse("https://example.com/a", out var ok).Should().BeTrue();
        ok.Should().Be(HttpUrl.Parse("https://example.com/a"));
        ok.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void HttpUrl_FromUri_ValidatesScheme() {
        HttpUrl.From(new Uri("https://example.com/x")).Value.Host.Should().Be("example.com");
        var act = () => HttpUrl.From(new Uri("ws://example.com/x"));
        act.Should().Throw<ArgumentException>();
        var nullAct = () => HttpUrl.From(null!);
        nullAct.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void HttpUrl_SerializesAsBareString_AndRoundTrips() {
        var json = JsonSerializer.Serialize(new HttpUrlRef { Url = HttpUrl.Parse("https://example.com/a?x=1") }, ValueTestJsonContext.Default.HttpUrlRef);
        json.Should().Be("""{"url":"https://example.com/a?x=1","optionalUrl":null}""");
        var dto = JsonSerializer.Deserialize("""{"url":"https://example.com/a?x=1","optionalUrl":"http://localhost:3457"}""", ValueTestJsonContext.Default.HttpUrlRef);
        dto.Should().NotBeNull();
        dto!.Url.Should().Be(HttpUrl.Parse("https://example.com/a?x=1"));
        dto.OptionalUrl.Should().Be(HttpUrl.Parse("http://localhost:3457"));
        var nulled = JsonSerializer.Deserialize("""{"url":null,"optionalUrl":null}""", ValueTestJsonContext.Default.HttpUrlRef);
        nulled.Should().NotBeNull();
        nulled!.Url.IsEmpty.Should().BeTrue();
        nulled.OptionalUrl.Should().BeNull();
    }

    [Fact]
    public void HttpUrl_InvalidJson_ThrowsJsonException() {
        var badFormat = () => JsonSerializer.Deserialize("""{"url":"ftp://example.com"}""", ValueTestJsonContext.Default.HttpUrlRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"url":123}""", ValueTestJsonContext.Default.HttpUrlRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- EndpointUrl ----------

    [Fact]
    public void EndpointUrl_AcceptsWebSocket_ButHttpUrlDoesNot() {
        EndpointUrl.Parse("wss://gateway.example.com/events").Scheme.Should().Be("wss");
        EndpointUrl.Parse("ws://127.0.0.1:8080/mcp").Scheme.Should().Be("ws");
        EndpointUrl.Parse("https://gateway.example.com").Scheme.Should().Be("https");
        EndpointUrl.TryParse("ftp://example.com", out var failed).Should().BeFalse();
        failed.Should().Be(EndpointUrl.Empty);
        HttpUrl.TryParse("wss://gateway.example.com/events", out _).Should().BeFalse();
        typeof(EndpointUrl).Should().NotBe(typeof(HttpUrl));
    }

    [Fact]
    public void EndpointUrl_SerializesAsBareString_AndRejectsInvalid() {
        var url = EndpointUrl.Parse("ws://127.0.0.1:8080/mcp");
        var json = JsonSerializer.Serialize(new EndpointUrlRef { Url = url }, ValueTestJsonContext.Default.EndpointUrlRef);
        json.Should().Be("""{"url":"ws://127.0.0.1:8080/mcp","optionalUrl":null}""");
        var dto = JsonSerializer.Deserialize("""{"url":"wss://gateway.example.com/events","optionalUrl":null}""", ValueTestJsonContext.Default.EndpointUrlRef);
        dto.Should().NotBeNull();
        dto!.Url.Should().Be(EndpointUrl.Parse("wss://gateway.example.com/events"));
        dto.OptionalUrl.Should().BeNull();
        var nulled = JsonSerializer.Deserialize("""{"url":null}""", ValueTestJsonContext.Default.EndpointUrlRef);
        nulled.Should().NotBeNull();
        nulled!.Url.IsEmpty.Should().BeTrue();
        var badFormat = () => JsonSerializer.Deserialize("""{"url":"/relative"}""", ValueTestJsonContext.Default.EndpointUrlRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"url":true}""", ValueTestJsonContext.Default.EndpointUrlRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- CommandLine ----------

    [Fact]
    public void CommandLine_From_NullBlankIsEmpty_And_PreservesRawText() {
        CommandLine.From(null).Should().Be(CommandLine.Empty);
        CommandLine.From("   ").Should().Be(CommandLine.Empty);
        CommandLine.From(null).IsEmpty.Should().BeTrue();
        default(CommandLine).IsEmpty.Should().BeTrue();
        default(CommandLine).ToString().Should().BeEmpty();
        CommandLine.From("  rm -rf ./build  ").Value.Should().Be("  rm -rf ./build  ");
        CommandLine.From("echo a && echo b").Value.Should().Be("echo a && echo b");
    }

    [Fact]
    public void CommandLine_Parse_RejectsBlankAndOverLength() {
        var blank = () => CommandLine.Parse("   ");
        blank.Should().Throw<ArgumentException>();
        var nullArg = () => CommandLine.Parse(null!);
        nullArg.Should().Throw<ArgumentNullException>();
        CommandLine.Parse("  echo hi  ").Value.Should().Be("  echo hi  ");
        var max = new string('x', CommandLine.MaxChars);
        CommandLine.Parse(max).Value.Should().HaveLength(CommandLine.MaxChars);
        var tooLong = () => CommandLine.Parse(new string('x', CommandLine.MaxChars + 1));
        tooLong.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void CommandLine_TryParse_And_EmptySemantics() {
        CommandLine.TryParse(null, out var empty).Should().BeFalse();
        empty.Should().Be(CommandLine.Empty);
        CommandLine.TryParse("  ", out _).Should().BeFalse();
        CommandLine.TryParse(new string('x', CommandLine.MaxChars + 1), out var over).Should().BeFalse();
        over.Should().Be(CommandLine.Empty);
        CommandLine.TryParse("ls -la", out var ok).Should().BeTrue();
        ok.Should().Be(CommandLine.Parse("ls -la"));
        ok.IsEmpty.Should().BeFalse();
        CommandLine.From("ls").CompareTo(CommandLine.From("pwd")).Should().Be(string.CompareOrdinal("ls", "pwd"));
    }

    [Fact]
    public void CommandLine_Serializes_AsBareString_And_RoundTrips() {
        var json = JsonSerializer.Serialize(new CommandLineRef { Command = CommandLine.From("dotnet build") }, ValueTestJsonContext.Default.CommandLineRef);
        json.Should().Be("""{"command":"dotnet build","optionalCommand":null}""");
        var dto = JsonSerializer.Deserialize("""{"command":"echo hi","optionalCommand":"pwd"}""", ValueTestJsonContext.Default.CommandLineRef);
        dto.Should().NotBeNull();
        dto.Command.Should().Be(CommandLine.From("echo hi"));
        dto.OptionalCommand.Should().Be(CommandLine.From("pwd"));
        var nulled = JsonSerializer.Deserialize("""{"command":null,"optionalCommand":null}""", ValueTestJsonContext.Default.CommandLineRef);
        nulled.Should().NotBeNull();
        nulled!.Command.IsEmpty.Should().BeTrue();
        nulled.OptionalCommand.Should().BeNull();
    }

    [Fact]
    public void CommandLine_InvalidJson_ThrowsJsonException() {
        var blank = () => JsonSerializer.Deserialize("""{"command":"   "}""", ValueTestJsonContext.Default.CommandLineRef);
        blank.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"command":123}""", ValueTestJsonContext.Default.CommandLineRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- SemanticVersion ----------

    [Fact]
    public void SemanticVersion_Parse_NormalizesShortForms() {
        SemanticVersion.Parse("1").Value.Should().Be("1.0.0");
        SemanticVersion.Parse("1.2").Value.Should().Be("1.2.0");
        SemanticVersion.Parse("1.2.3").Value.Should().Be("1.2.3");
        var preRelease = SemanticVersion.Parse("1.2.3-beta.1");
        preRelease.PreRelease.Should().Be("beta.1");
        preRelease.Value.Should().Be("1.2.3-beta.1");
        var metadata = SemanticVersion.Parse("1.2.3+build.5");
        metadata.BuildMetadata.Should().Be("build.5");
        metadata.Value.Should().Be("1.2.3+build.5");
        SemanticVersion.Parse("1.2").Should().Be(SemanticVersion.Parse("1.2.0"));
    }

    [Fact]
    public void SemanticVersion_Parse_RejectsInvalid_AndTryParseFalse() {
        var blank = () => SemanticVersion.Parse("   ");
        blank.Should().Throw<ArgumentException>();
        var nullArg = () => SemanticVersion.Parse(null!);
        nullArg.Should().Throw<ArgumentNullException>();
        foreach (var bad in new[] { "abc", "1.2.3.4", "1.", "1.2.3-", "1.2.3+", "1.2.3-rc.1+build..5" }) {
            var act = () => SemanticVersion.Parse(bad);
            act.Should().Throw<ArgumentException>();
        }
        SemanticVersion.TryParse(null, out var empty).Should().BeFalse();
        empty.Should().Be(SemanticVersion.Empty);
        empty.IsEmpty.Should().BeTrue();
        default(SemanticVersion).IsEmpty.Should().BeTrue();
        SemanticVersion.TryParse("not-a-version", out var failed).Should().BeFalse();
        failed.Should().Be(SemanticVersion.Empty);
        SemanticVersion.TryParse("1.2.3", out var ok).Should().BeTrue();
        ok.Should().Be(SemanticVersion.Parse("1.2.3"));
        ok.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void SemanticVersion_Comparison_FollowsSemVerRules() {
        SemanticVersion.Parse("1.10").CompareTo(SemanticVersion.Parse("1.9")).Should().BePositive();
        SemanticVersion.Parse("1.0.0-beta.1").CompareTo(SemanticVersion.Parse("1.0.0")).Should().BeNegative();
        SemanticVersion.Parse("1.0.0-beta.1").CompareTo(SemanticVersion.Parse("1.0.0-beta.2")).Should().BeNegative();
        SemanticVersion.Parse("1.0.0-beta.2").CompareTo(SemanticVersion.Parse("1.0.0-rc.1")).Should().BeNegative();
        SemanticVersion.Parse("1.0.0-1").CompareTo(SemanticVersion.Parse("1.0.0-2")).Should().BeNegative();
        SemanticVersion.Parse("1.0.0").CompareTo(SemanticVersion.Parse("1.0.0-rc.1")).Should().BePositive();
        // 构建元数据不参与比较。
        SemanticVersion.Parse("1.0.0+build.5").Should().Be(SemanticVersion.Parse("1.0.0"));
        SemanticVersion.Parse("1.0.0+build.5").CompareTo(SemanticVersion.Parse("1.0.0")).Should().Be(0);
    }

    [Fact]
    public void SemanticVersion_Serializes_AsBareString_And_RoundTrips() {
        var version = SemanticVersion.Parse("1.2.3-beta.1");
        var json = JsonSerializer.Serialize(new SemanticVersionRef { Version = version }, ValueTestJsonContext.Default.SemanticVersionRef);
        json.Should().Be("""{"version":"1.2.3-beta.1","optionalVersion":null}""");
        var dto = JsonSerializer.Deserialize("""{"version":"1.2","optionalVersion":"2.0.0"}""", ValueTestJsonContext.Default.SemanticVersionRef);
        dto.Should().NotBeNull();
        dto!.Version.Should().Be(SemanticVersion.Parse("1.2.0"));
        dto.OptionalVersion.Should().Be(SemanticVersion.Parse("2.0.0"));
        var nulled = JsonSerializer.Deserialize("""{"version":null,"optionalVersion":null}""", ValueTestJsonContext.Default.SemanticVersionRef);
        nulled.Should().NotBeNull();
        nulled!.Version.IsEmpty.Should().BeTrue();
        nulled.OptionalVersion.Should().BeNull();
    }

    [Fact]
    public void SemanticVersion_InvalidJson_ThrowsJsonException() {
        var badFormat = () => JsonSerializer.Deserialize("""{"version":"not-a-version"}""", ValueTestJsonContext.Default.SemanticVersionRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"version":123}""", ValueTestJsonContext.Default.SemanticVersionRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- ArgvHash ----------

    [Fact]
    public void ArgvHash_FromBytes_MatchesSha256Prefix() {
        ArgvHash.FromBytes(Encoding.UTF8.GetBytes("abc")).Value.Should().Be("ba7816");
        ArgvHash.FromBytes(Encoding.UTF8.GetBytes("abc")).Should().Be(ArgvHash.Parse("ba7816"));
    }

    [Fact]
    public void ArgvHash_Parse_NormalizesLowercase_AndStripsHashPrefix() {
        ArgvHash.Parse("A1B2C3").Value.Should().Be("a1b2c3");
        ArgvHash.Parse("#a1B2c3").Value.Should().Be("a1b2c3");
        ArgvHash.Parse("##a1b2c3").Value.Should().Be("a1b2c3");
        ArgvHash.Parse("  a1b2c3  ").Value.Should().Be("a1b2c3");
        ArgvHash.Parse("a1b2c3").ToString().Should().Be("a1b2c3");
    }

    [Fact]
    public void ArgvHash_Parse_RejectsInvalidLengthAndNonHex() {
        foreach (var bad in new[] { "abc", "a1b2c3d", new string('g', ArgvHash.HashChars), "#####" }) {
            var act = () => ArgvHash.Parse(bad);
            act.Should().Throw<ArgumentException>();
        }
        var nullArg = () => ArgvHash.Parse(null!);
        nullArg.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ArgvHash_TryParse_And_EmptySemantics() {
        ArgvHash.TryParse(null, out var empty).Should().BeFalse();
        empty.Should().Be(ArgvHash.Empty);
        empty.IsEmpty.Should().BeTrue();
        default(ArgvHash).IsEmpty.Should().BeTrue();
        empty.Value.Should().BeEmpty();
        ArgvHash.TryParse("abcdef", out var ok).Should().BeTrue();
        ok.IsEmpty.Should().BeFalse();
        ok.Should().Be(ArgvHash.Parse("ABCDEF"));
        ArgvHash.TryParse("#abcdef", out var prefixed).Should().BeTrue();
        prefixed.Should().Be(ok);
    }

    [Fact]
    public void ArgvHash_Comparison_IsOrdinal() {
        var a = ArgvHash.Parse("aaaaaa");
        var b = ArgvHash.Parse("ffffff");
        a.CompareTo(b).Should().Be(string.CompareOrdinal(a.Value, b.Value));
    }

    [Fact]
    public void ArgvHash_Serializes_AsBareString_And_RoundTrips() {
        var json = JsonSerializer.Serialize(new ArgvHashRef { Hash = ArgvHash.Parse("a1b2c3") }, ValueTestJsonContext.Default.ArgvHashRef);
        json.Should().Be("""{"hash":"a1b2c3","optionalHash":null}""");
        var dto = JsonSerializer.Deserialize("""{"hash":"A1B2C3","optionalHash":null}""", ValueTestJsonContext.Default.ArgvHashRef);
        dto.Should().NotBeNull();
        dto.Hash.Value.Should().Be("a1b2c3");
        dto.OptionalHash.Should().BeNull();
    }

    [Fact]
    public void ArgvHash_NullNormalizesToEmpty_InvalidJsonThrows() {
        var nulled = JsonSerializer.Deserialize("""{"hash":null,"optionalHash":null}""", ValueTestJsonContext.Default.ArgvHashRef);
        nulled.Should().NotBeNull();
        nulled!.Hash.IsEmpty.Should().BeTrue();
        nulled.OptionalHash.Should().BeNull();
        var badFormat = () => JsonSerializer.Deserialize("""{"hash":"abc"}""", ValueTestJsonContext.Default.ArgvHashRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"hash":123}""", ValueTestJsonContext.Default.ArgvHashRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- ByteSize ----------

    [Fact]
    public void ByteSize_ExplicitUnitFactories_ProduceSameBytes() {
        ByteSize.FromMegabytes(1).Should().Be(ByteSize.FromKilobytes(1024));
        ByteSize.FromKilobytes(1024).Should().Be(ByteSize.FromBytes(1024 * 1024));
        ByteSize.FromBytes(1536).TotalKilobytes.Should().Be(1);
        ByteSize.FromMegabytes(2).TotalMegabytes.Should().Be(2);
        ByteSize.Zero.IsZero.Should().BeTrue();
        default(ByteSize).IsZero.Should().BeTrue();
        ByteSize.FromBytes(0).Value.Should().Be(0);
    }

    [Fact]
    public void ByteSize_Negative_ThrowsArgumentOutOfRange() {
        var negative = () => ByteSize.FromBytes(-1);
        negative.Should().Throw<ArgumentOutOfRangeException>();
        var negativeKb = () => ByteSize.FromKilobytes(-2);
        negativeKb.Should().Throw<ArgumentOutOfRangeException>();
        var negativeMb = () => ByteSize.FromMegabytes(-1);
        negativeMb.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ByteSize_Comparison_And_Formatting() {
        ByteSize.FromKilobytes(2).CompareTo(ByteSize.FromBytes(1024)).Should().BePositive();
        ByteSize.FromBytes(1024).Should().BeLessThan(ByteSize.FromKilobytes(2));
        ByteSize.FromBytes(0).ToString().Should().Be("0 B");
        ByteSize.FromBytes(1024).ToString().Should().Be("1 KiB");
        ByteSize.FromBytes(1536).ToString().Should().Be("1.5 KiB");
        ByteSize.FromMegabytes(1).ToString().Should().Be("1 MiB");
    }

    [Fact]
    public void ByteSize_Serializes_AsBareNumber_And_RoundTrips() {
        var json = JsonSerializer.Serialize(new ByteSizeRef { Size = ByteSize.FromKilobytes(4) }, ValueTestJsonContext.Default.ByteSizeRef);
        json.Should().Be("""{"size":4096,"optionalSize":null}""");
        var dto = JsonSerializer.Deserialize("""{"size":1024,"optionalSize":2048}""", ValueTestJsonContext.Default.ByteSizeRef);
        dto.Should().NotBeNull();
        dto.Size.Should().Be(ByteSize.FromBytes(1024));
        dto.OptionalSize.Should().Be(ByteSize.FromBytes(2048));
        var nulled = JsonSerializer.Deserialize("""{"size":null,"optionalSize":null}""", ValueTestJsonContext.Default.ByteSizeRef);
        nulled.Should().NotBeNull();
        nulled!.Size.IsZero.Should().BeTrue();
        nulled.OptionalSize.Should().BeNull();
    }

    [Fact]
    public void ByteSize_NegativeOrNonNumber_ThrowsJsonException() {
        var negative = () => JsonSerializer.Deserialize("""{"size":-1}""", ValueTestJsonContext.Default.ByteSizeRef);
        negative.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"size":"1024"}""", ValueTestJsonContext.Default.ByteSizeRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- PortNumber ----------

    [Fact]
    public void PortNumber_FromAndParse_AcceptValidPort() {
        PortNumber.From(8080).Value.Should().Be(8080);
        PortNumber.Parse("1080").Should().Be(PortNumber.From(1080));
        PortNumber.Parse(65535).Value.Should().Be(65535);
        PortNumber.From(8080).IsValid.Should().BeTrue();
        PortNumber.From(8080).IsEmpty.Should().BeFalse();
        PortNumber.TryParse("443", out var ok).Should().BeTrue();
        ok.Should().Be(PortNumber.From(443));
        PortNumber.TryParse(22, out var okInt).Should().BeTrue();
        okInt.Should().Be(PortNumber.From(22));
    }

    [Fact]
    public void PortNumber_EmptyAndDefault_AreInvalid() {
        PortNumber.Empty.IsEmpty.Should().BeTrue();
        PortNumber.Empty.IsValid.Should().BeFalse();
        default(PortNumber).IsEmpty.Should().BeTrue();
        default(PortNumber).Value.Should().Be(0);
    }

    [Fact]
    public void PortNumber_RejectsZero_OutOfRange_AndNegative() {
        var zero = () => PortNumber.From(0);
        zero.Should().Throw<ArgumentOutOfRangeException>();
        var tooHigh = () => PortNumber.From(65536);
        tooHigh.Should().Throw<ArgumentOutOfRangeException>();
        var negative = () => PortNumber.From(-1);
        negative.Should().Throw<ArgumentOutOfRangeException>();
        PortNumber.TryParse(0, out _).Should().BeFalse();
        PortNumber.TryParse(65536, out _).Should().BeFalse();
        PortNumber.TryParse("-1", out _).Should().BeFalse();
        PortNumber.TryParse("not-a-port", out _).Should().BeFalse();
    }

    [Fact]
    public void PortNumber_Comparison_IsOnValue() {
        PortNumber.From(80).CompareTo(PortNumber.From(443)).Should().BeNegative();
        PortNumber.From(443).Should().BeGreaterThan(PortNumber.From(80));
        PortNumber.From(22).ToString().Should().Be("22");
    }

    [Fact]
    public void PortNumber_Serializes_AsBareNumber_And_RoundTrips() {
        var json = JsonSerializer.Serialize(new PortNumberRef { Port = PortNumber.From(3457) }, ValueTestJsonContext.Default.PortNumberRef);
        json.Should().Be("""{"port":3457,"optionalPort":null}""");
        var dto = JsonSerializer.Deserialize("""{"port":8080,"optionalPort":1080}""", ValueTestJsonContext.Default.PortNumberRef);
        dto.Should().NotBeNull();
        dto.Port.Should().Be(PortNumber.From(8080));
        dto.OptionalPort.Should().Be(PortNumber.From(1080));
        var nulled = JsonSerializer.Deserialize("""{"port":null,"optionalPort":null}""", ValueTestJsonContext.Default.PortNumberRef);
        nulled.Should().NotBeNull();
        nulled!.Port.IsEmpty.Should().BeTrue();
        nulled.OptionalPort.Should().BeNull();
    }

    [Fact]
    public void PortNumber_Zero_OutOfRangeOrNonNumber_ThrowsJsonException() {
        var zero = () => JsonSerializer.Deserialize("""{"port":0}""", ValueTestJsonContext.Default.PortNumberRef);
        zero.Should().Throw<JsonException>();
        var tooHigh = () => JsonSerializer.Deserialize("""{"port":65536}""", ValueTestJsonContext.Default.PortNumberRef);
        tooHigh.Should().Throw<JsonException>();
        var negative = () => JsonSerializer.Deserialize("""{"port":-1}""", ValueTestJsonContext.Default.PortNumberRef);
        negative.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"port":"8080"}""", ValueTestJsonContext.Default.PortNumberRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- LineNumber ----------

    [Fact]
    public void LineNumber_FromAndParse_AcceptValidLine() {
        LineNumber.From(1).Value.Should().Be(1);
        LineNumber.From(100).IsValid.Should().BeTrue();
        LineNumber.From(100).IsEmpty.Should().BeFalse();
        LineNumber.Parse("7").Should().Be(LineNumber.From(7));
        LineNumber.TryParse("42", out var ok).Should().BeTrue();
        ok.Should().Be(LineNumber.From(42));
        LineNumber.TryParse(3, out var okInt).Should().BeTrue();
        okInt.Should().Be(LineNumber.From(3));
    }

    [Fact]
    public void LineNumber_EmptyAndDefault_AreInvalid() {
        LineNumber.Empty.IsEmpty.Should().BeTrue();
        LineNumber.Empty.IsValid.Should().BeFalse();
        default(LineNumber).IsEmpty.Should().BeTrue();
        default(LineNumber).Value.Should().Be(0);
    }

    [Fact]
    public void LineNumber_RejectsZero_AndNegative() {
        var zero = () => LineNumber.From(0);
        zero.Should().Throw<ArgumentOutOfRangeException>();
        var negative = () => LineNumber.From(-1);
        negative.Should().Throw<ArgumentOutOfRangeException>();
        LineNumber.TryParse(0, out _).Should().BeFalse();
        LineNumber.TryParse(-5, out _).Should().BeFalse();
        LineNumber.TryParse("-1", out _).Should().BeFalse();
        LineNumber.TryParse("not-a-line", out _).Should().BeFalse();
    }

    [Fact]
    public void LineNumber_Comparison_IsOnValue() {
        LineNumber.From(1).CompareTo(LineNumber.From(10)).Should().BeNegative();
        LineNumber.From(10).Should().BeGreaterThan(LineNumber.From(1));
        LineNumber.From(22).ToString().Should().Be("22");
    }

    [Fact]
    public void LineNumber_ToOffset_Converts1BasedTo0Based() {
        LineNumber.From(1).ToOffset().Value.Should().Be(0);
        LineNumber.From(7).ToOffset().Value.Should().Be(6);
        LineNumber.Empty.ToOffset().IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void LineNumber_Serializes_AsBareNumber_And_RoundTrips() {
        var json = JsonSerializer.Serialize(new LineNumberRef { Number = LineNumber.From(5) }, ValueTestJsonContext.Default.LineNumberRef);
        json.Should().Be("""{"number":5,"optionalNumber":null}""");
        var dto = JsonSerializer.Deserialize("""{"number":12,"optionalNumber":3}""", ValueTestJsonContext.Default.LineNumberRef);
        dto.Should().NotBeNull();
        dto!.Number.Should().Be(LineNumber.From(12));
        dto.OptionalNumber.Should().Be(LineNumber.From(3));
        var nulled = JsonSerializer.Deserialize("""{"number":null,"optionalNumber":null}""", ValueTestJsonContext.Default.LineNumberRef);
        nulled.Should().NotBeNull();
        nulled!.Number.IsEmpty.Should().BeTrue();
        nulled.OptionalNumber.Should().BeNull();
    }

    [Fact]
    public void LineNumber_Zero_NegativeOrNonNumber_ThrowsJsonException() {
        var zero = () => JsonSerializer.Deserialize("""{"number":0}""", ValueTestJsonContext.Default.LineNumberRef);
        zero.Should().Throw<JsonException>();
        var negative = () => JsonSerializer.Deserialize("""{"number":-1}""", ValueTestJsonContext.Default.LineNumberRef);
        negative.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"number":"7"}""", ValueTestJsonContext.Default.LineNumberRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- LineOffset ----------

    [Fact]
    public void LineOffset_FromAndParse_AcceptValidOffset() {
        LineOffset.From(0).Value.Should().Be(0);
        LineOffset.From(100).IsValid.Should().BeTrue();
        LineOffset.Parse("8").Should().Be(LineOffset.From(8));
        LineOffset.TryParse("4", out var ok).Should().BeTrue();
        ok.Should().Be(LineOffset.From(4));
    }

    [Fact]
    public void LineOffset_EmptyAndDefault_AreInvalid() {
        LineOffset.Empty.IsEmpty.Should().BeTrue();
        LineOffset.Empty.IsValid.Should().BeFalse();
        default(LineOffset).IsEmpty.Should().BeTrue();
        default(LineOffset).Value.Should().Be(0);
    }

    [Fact]
    public void LineOffset_RejectsNegative() {
        var negative = () => LineOffset.From(-1);
        negative.Should().Throw<ArgumentOutOfRangeException>();
        LineOffset.TryParse(-2, out _).Should().BeFalse();
        LineOffset.TryParse("-1", out _).Should().BeFalse();
        LineOffset.TryParse("not-an-offset", out _).Should().BeFalse();
    }

    [Fact]
    public void LineOffset_Comparison_IsOnValue() {
        LineOffset.From(0).CompareTo(LineOffset.From(9)).Should().BeNegative();
        LineOffset.From(9).Should().BeGreaterThan(LineOffset.From(0));
        LineOffset.From(20).ToString().Should().Be("20");
    }

    [Fact]
    public void LineOffset_ToLineNumber_Converts0BasedTo1Based() {
        LineOffset.From(0).ToLineNumber().Value.Should().Be(1);
        LineOffset.From(6).ToLineNumber().Value.Should().Be(7);
        LineOffset.Empty.ToLineNumber().IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void LineOffset_Serializes_AsBareNumber_And_RoundTrips() {
        var json = JsonSerializer.Serialize(new LineOffsetRef { Offset = LineOffset.From(4) }, ValueTestJsonContext.Default.LineOffsetRef);
        json.Should().Be("""{"offset":4,"optionalOffset":null}""");
        var dto = JsonSerializer.Deserialize("""{"offset":11,"optionalOffset":2}""", ValueTestJsonContext.Default.LineOffsetRef);
        dto.Should().NotBeNull();
        dto!.Offset.Should().Be(LineOffset.From(11));
        dto.OptionalOffset.Should().Be(LineOffset.From(2));
        var nulled = JsonSerializer.Deserialize("""{"offset":null,"optionalOffset":null}""", ValueTestJsonContext.Default.LineOffsetRef);
        nulled.Should().NotBeNull();
        nulled!.Offset.IsEmpty.Should().BeTrue();
        nulled.OptionalOffset.Should().BeNull();
    }

    [Fact]
    public void LineOffset_NegativeOrNonNumber_ThrowsJsonException() {
        var negative = () => JsonSerializer.Deserialize("""{"offset":-1}""", ValueTestJsonContext.Default.LineOffsetRef);
        negative.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"offset":"4"}""", ValueTestJsonContext.Default.LineOffsetRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- LineRange ----------

    [Fact]
    public void LineRange_FromNumbers_BuildsValidInclusiveRange() {
        var range = LineRange.FromNumbers(LineNumber.From(2), LineNumber.From(5));
        range.Start.Should().Be(LineNumber.From(2));
        range.End.Should().Be(LineNumber.From(5));
        range.Count.Should().Be(4);
        range.IsValid.Should().BeTrue();
        range.IsEmpty.Should().BeFalse();
        range.Value.Should().Be("2-5");
        range.Should().Be(LineRange.FromNumbers(LineNumber.From(2), LineNumber.From(5)));
    }

    [Fact]
    public void LineRange_FromOffsets_ConvertsInclusiveOffsetsToNumbers() {
        var range = LineRange.FromOffsets(LineOffset.From(1), LineOffset.From(4));
        range.Start.Should().Be(LineNumber.From(2));
        range.End.Should().Be(LineNumber.From(5));
        range.Count.Should().Be(4);
        var single = LineRange.FromOffsets(LineOffset.From(2), LineOffset.From(2));
        single.Start.Should().Be(LineNumber.From(3));
        single.End.Should().Be(LineNumber.From(3));
        single.Count.Should().Be(1);
    }

    [Fact]
    public void LineRange_StartGreaterThanEnd_Throws() {
        var reversed = () => LineRange.FromNumbers(LineNumber.From(5), LineNumber.From(2));
        reversed.Should().Throw<ArgumentOutOfRangeException>();
        var reversedOffsets = () => LineRange.FromOffsets(LineOffset.From(5), LineOffset.From(2));
        reversedOffsets.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void LineRange_EmptyParts_Throw_AndDefaultIsEmpty() {
        var emptyStart = () => LineRange.FromNumbers(LineNumber.Empty, LineNumber.From(2));
        emptyStart.Should().Throw<ArgumentException>();
        var emptyEnd = () => LineRange.FromOffsets(LineOffset.From(1), LineOffset.Empty);
        emptyEnd.Should().Throw<ArgumentException>();
        LineRange.Empty.IsEmpty.Should().BeTrue();
        LineRange.Empty.IsValid.Should().BeFalse();
        LineRange.Empty.Count.Should().Be(0);
        default(LineRange).IsEmpty.Should().BeTrue();
        default(LineRange).Value.Should().BeEmpty();
    }

    [Fact]
    public void LineRange_Serializes_AsBareNumberArray_And_RoundTrips() {
        var json = JsonSerializer.Serialize(new LineRangeRef { Range = LineRange.FromNumbers(LineNumber.From(2), LineNumber.From(5)) }, ValueTestJsonContext.Default.LineRangeRef);
        json.Should().Be("""{"range":[2,5],"optionalRange":null}""");
        var dto = JsonSerializer.Deserialize("""{"range":[3,7],"optionalRange":[1,1]}""", ValueTestJsonContext.Default.LineRangeRef);
        dto.Should().NotBeNull();
        dto!.Range.Start.Should().Be(LineNumber.From(3));
        dto.Range.End.Should().Be(LineNumber.From(7));
        dto.OptionalRange.Should().Be(LineRange.FromNumbers(LineNumber.From(1), LineNumber.From(1)));
        var nulled = JsonSerializer.Deserialize("""{"range":null,"optionalRange":null}""", ValueTestJsonContext.Default.LineRangeRef);
        nulled.Should().NotBeNull();
        nulled!.Range.IsEmpty.Should().BeTrue();
        nulled.OptionalRange.Should().BeNull();
    }

    [Fact]
    public void LineRange_InvalidArray_ThrowsJsonException() {
        var reversed = () => JsonSerializer.Deserialize("""{"range":[5,2]}""", ValueTestJsonContext.Default.LineRangeRef);
        reversed.Should().Throw<JsonException>();
        var zero = () => JsonSerializer.Deserialize("""{"range":[0,5]}""", ValueTestJsonContext.Default.LineRangeRef);
        zero.Should().Throw<JsonException>();
        var shortArray = () => JsonSerializer.Deserialize("""{"range":[3]}""", ValueTestJsonContext.Default.LineRangeRef);
        shortArray.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"range":"2-5"}""", ValueTestJsonContext.Default.LineRangeRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- GitBranchName ----------

    [Fact]
    public void GitBranchName_Parse_AcceptsValidRefNames_PreservingText() {
        foreach (var ok in new[] { "main", "feature/foo", "worktree-agent-123", "a.b", "bugfix_2026-12", "release/1.2" }) {
            GitBranchName.Parse(ok).Value.Should().Be(ok);
        }
        GitBranchName.Parse("Main").Value.Should().Be("Main");
        GitBranchName.Parse("Main").Should().NotBe(GitBranchName.Parse("main"));
        GitBranchName.TryParse("main", out var parsed).Should().BeTrue();
        parsed.Should().Be(GitBranchName.Parse("main"));
    }

    [Fact]
    public void GitBranchName_Parse_RejectsInvalidRefFormats() {
        foreach (var bad in new[] {
            "", "  ", "a b", "~x", "x^", "x:y", "x?y", "x*y", "x[y", "x\\y",
            "a..b", "a//b", "a@{b", "@", ".lock", ".hidden", "/leading", "trailing/", "trailing."
        }) {
            var act = () => GitBranchName.Parse(bad);
            act.Should().Throw<ArgumentException>();
        }
        var nullArg = () => GitBranchName.Parse(null!);
        nullArg.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void GitBranchName_TryParse_And_EmptySemantics() {
        GitBranchName.TryParse(null, out var empty).Should().BeFalse();
        empty.Should().Be(GitBranchName.Empty);
        empty.IsEmpty.Should().BeTrue();
        empty.IsValid.Should().BeFalse();
        default(GitBranchName).IsEmpty.Should().BeTrue();
        GitBranchName.From(null).Should().Be(GitBranchName.Empty);
        GitBranchName.From("   ").Should().Be(GitBranchName.Empty);
        GitBranchName.TryParse("worktree/x", out var ok).Should().BeTrue();
        ok.IsEmpty.Should().BeFalse();
        ok.IsValid.Should().BeTrue();
        typeof(GitBranchName).Should().NotBe(typeof(CommitSha));
    }

    [Fact]
    public void GitBranchName_Comparison_IsOrdinal() {
        GitBranchName.Parse("a").CompareTo(GitBranchName.Parse("b")).Should().Be(string.CompareOrdinal("a", "b"));
        GitBranchName.Parse("feature/a").Should().Be(GitBranchName.Parse("feature/a"));
    }

    [Fact]
    public void GitBranchName_Serializes_AsBareString_And_RoundTrips() {
        var branch = GitBranchName.Parse("feature/foo");
        var json = JsonSerializer.Serialize(new GitBranchNameRef { Branch = branch }, ValueTestJsonContext.Default.GitBranchNameRef);
        json.Should().Be("""{"branch":"feature/foo","optionalBranch":null}""");
        var dto = JsonSerializer.Deserialize("""{"branch":"main","optionalBranch":"worktree/x"}""", ValueTestJsonContext.Default.GitBranchNameRef);
        dto.Should().NotBeNull();
        dto!.Branch.Should().Be(GitBranchName.Parse("main"));
        dto.OptionalBranch.Should().Be(GitBranchName.Parse("worktree/x"));
        var nulled = JsonSerializer.Deserialize("""{"branch":null,"optionalBranch":null}""", ValueTestJsonContext.Default.GitBranchNameRef);
        nulled.Should().NotBeNull();
        nulled!.Branch.IsEmpty.Should().BeTrue();
        nulled.OptionalBranch.Should().BeNull();
    }

    [Fact]
    public void GitBranchName_InvalidJson_ThrowsJsonException() {
        var badFormat = () => JsonSerializer.Deserialize("""{"branch":"a..b"}""", ValueTestJsonContext.Default.GitBranchNameRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"branch":123}""", ValueTestJsonContext.Default.GitBranchNameRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- CommitSha ----------

    [Fact]
    public void CommitSha_Parse_NormalizesToLowercase() {
        CommitSha.Parse("A1B2C3D4E5").Value.Should().Be("a1b2c3d4e5");
        CommitSha.Parse("a1b2c3d4e5").ToString().Should().Be("a1b2c3d4e5");
        CommitSha.Parse(AbcSha256).Value.Should().Be(AbcSha256);
    }

    [Fact]
    public void CommitSha_ShortAndFull_AreDistinguishedByIsShort() {
        var shortSha = CommitSha.Parse("a1b2c3d");
        shortSha.IsShort.Should().BeTrue();
        shortSha.Length.Should().Be(7);
        var full = CommitSha.Parse(AbcSha256);
        full.IsShort.Should().BeFalse();
        full.Length.Should().Be(64);
        CommitSha.TryParse("a1b2c3d", out var ok).Should().BeTrue();
        ok.Should().Be(shortSha);
    }

    [Fact]
    public void CommitSha_Parse_RejectsInvalidLengthAndNonHex() {
        foreach (var bad in new[] { "", "   ", "abc", "g1234567", new string('g', CommitSha.MaxLength) }) {
            var act = () => CommitSha.Parse(bad);
            act.Should().Throw<ArgumentException>();
        }
        var nullArg = () => CommitSha.Parse(null!);
        nullArg.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void CommitSha_TryParse_And_EmptySemantics() {
        CommitSha.TryParse(null, out var empty).Should().BeFalse();
        empty.Should().Be(CommitSha.Empty);
        empty.IsEmpty.Should().BeTrue();
        empty.IsValid.Should().BeFalse();
        empty.IsShort.Should().BeFalse();
        default(CommitSha).IsEmpty.Should().BeTrue();
        CommitSha.From(null).Should().Be(CommitSha.Empty);
        CommitSha.From("not-a-sha").Should().Be(CommitSha.Empty);
        CommitSha.TryParse("a1b2c3d", out var ok).Should().BeTrue();
        ok.IsEmpty.Should().BeFalse();
        typeof(CommitSha).Should().NotBe(typeof(GitBranchName));
    }

    [Fact]
    public void CommitSha_Comparison_IsOrdinal() {
        var a = CommitSha.Parse("aaaaaaa");
        var b = CommitSha.Parse("bbbbbbb");
        a.CompareTo(b).Should().Be(string.CompareOrdinal(a.Value, b.Value));
    }

    [Fact]
    public void CommitSha_Serializes_AsBareString_And_RoundTrips() {
        var sha = CommitSha.Parse("a1b2c3d");
        var json = JsonSerializer.Serialize(new CommitShaRef { Sha = sha }, ValueTestJsonContext.Default.CommitShaRef);
        json.Should().Be("""{"sha":"a1b2c3d","optionalSha":null}""");
        var dto = JsonSerializer.Deserialize("""{"sha":"A1B2C3D","optionalSha":null}""", ValueTestJsonContext.Default.CommitShaRef);
        dto.Should().NotBeNull();
        dto!.Sha.Value.Should().Be("a1b2c3d");
        dto.OptionalSha.Should().BeNull();
        var nulled = JsonSerializer.Deserialize("""{"sha":null,"optionalSha":null}""", ValueTestJsonContext.Default.CommitShaRef);
        nulled.Should().NotBeNull();
        nulled!.Sha.IsEmpty.Should().BeTrue();
        nulled.OptionalSha.Should().BeNull();
    }

    [Fact]
    public void CommitSha_InvalidJson_ThrowsJsonException() {
        var badFormat = () => JsonSerializer.Deserialize("""{"sha":"abc"}""", ValueTestJsonContext.Default.CommitShaRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"sha":123}""", ValueTestJsonContext.Default.CommitShaRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- MimeType ----------

    [Fact]
    public void MimeType_From_NormalizesLowercase_StripsCharsetParametersAndTrims() {
        MimeType.From("  IMAGE/PNG;charset=UTF-8  ").Value.Should().Be("image/png");
        MimeType.From("Text/HTML; charset=utf-8").Value.Should().Be("text/html");
        MimeType.From("image/svg+xml").Value.Should().Be("image/svg+xml");
        MimeType.From("image/png").Should().Be(MimeType.Parse("image/png"));
        MimeType.From(null).Should().Be(MimeType.Empty);
        MimeType.From("   ").Should().Be(MimeType.Empty);
        default(MimeType).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void MimeType_Parse_RejectsInvalid_AndTryParseFalse() {
        foreach (var bad in new[] { "", "   ", "image", "image/", "/png", "image/png/jpeg", "image png", "*/*" }) {
            var act = () => MimeType.Parse(bad);
            act.Should().Throw<ArgumentException>();
        }
        var nullArg = () => MimeType.Parse(null!);
        nullArg.Should().Throw<ArgumentNullException>();
        MimeType.TryParse(null, out var empty).Should().BeFalse();
        empty.Should().Be(MimeType.Empty);
        empty.IsEmpty.Should().BeTrue();
        MimeType.TryParse("not-a-mime", out var failed).Should().BeFalse();
        failed.Should().Be(MimeType.Empty);
        MimeType.TryParse("IMAGE/JPEG", out var ok).Should().BeTrue();
        ok.Should().Be(MimeType.Parse("image/jpeg"));
    }

    [Fact]
    public void MimeType_TopLevelTypeAndSubtype_AreSplit() {
        var mime = MimeType.Parse("image/svg+xml");
        mime.TopLevel.Should().Be("image");
        mime.Subtype.Should().Be("svg+xml");
        MimeType.Empty.TopLevel.Should().BeEmpty();
        MimeType.Empty.Subtype.Should().BeEmpty();
    }

    [Fact]
    public void MimeType_MappingHelpers_KnownAndUnknown() {
        MimeType.FromExtension(FileExtension.From("png")).Should().Be(MimeType.Parse("image/png"));
        MimeType.FromExtension(FileExtension.From("JPG")).Should().Be(MimeType.Parse("image/jpeg"));
        MimeType.FromExtension(FileExtension.From("unknown")).IsEmpty.Should().BeTrue();
        MimeType.Parse("image/jpeg").TryGetExtension(out var ext).Should().BeTrue();
        ext.Should().Be(FileExtension.From("jpg"));
        MimeType.Parse("application/x-custom").TryGetExtension(out var unknownExt).Should().BeFalse();
        unknownExt.Should().Be(FileExtension.Empty);
        MimeType.Empty.TryGetExtension(out _).Should().BeFalse();
    }

    [Fact]
    public void MimeType_EqualityAndComparison_AreOrdinalOnNormalizedValue() {
        MimeType.From("IMAGE/PNG").Should().Be(MimeType.Parse("image/png"));
        MimeType.Parse("image/gif").CompareTo(MimeType.Parse("image/png")).Should().Be(string.CompareOrdinal("image/gif", "image/png"));
    }

    [Fact]
    public void MimeType_Serializes_AsBareString_And_RoundTrips() {
        var json = JsonSerializer.Serialize(new MimeTypeRef { Mime = MimeType.Parse("image/png") }, ValueTestJsonContext.Default.MimeTypeRef);
        json.Should().Be("""{"mime":"image/png","optionalMime":null}""");
        var dto = JsonSerializer.Deserialize("""{"mime":"IMAGE/JPEG","optionalMime":"text/plain"}""", ValueTestJsonContext.Default.MimeTypeRef);
        dto.Should().NotBeNull();
        dto.Mime.Should().Be(MimeType.Parse("image/jpeg"));
        dto.OptionalMime.Should().Be(MimeType.Parse("text/plain"));
        var nulled = JsonSerializer.Deserialize("""{"mime":null,"optionalMime":null}""", ValueTestJsonContext.Default.MimeTypeRef);
        nulled.Should().NotBeNull();
        nulled!.Mime.IsEmpty.Should().BeTrue();
        nulled.OptionalMime.Should().BeNull();
    }

    [Fact]
    public void MimeType_InvalidJson_ThrowsJsonException() {
        var badFormat = () => JsonSerializer.Deserialize("""{"mime":"image"}""", ValueTestJsonContext.Default.MimeTypeRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"mime":123}""", ValueTestJsonContext.Default.MimeTypeRef);
        badToken.Should().Throw<JsonException>();
    }

    // ---------- FileExtension ----------

    [Fact]
    public void FileExtension_From_StripsLeadingDot_AndLowercases() {
        FileExtension.From(".PNG").Value.Should().Be("png");
        FileExtension.From("png").Value.Should().Be("png");
        FileExtension.From(" .py ").Value.Should().Be("py");
        FileExtension.From(".tar.gz").IsEmpty.Should().BeTrue();
        FileExtension.From(null).Should().Be(FileExtension.Empty);
        FileExtension.From("   ").Should().Be(FileExtension.Empty);
        default(FileExtension).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void FileExtension_Parse_RejectsInvalid_AndTryParseFalse() {
        foreach (var bad in new[] { "", "   ", ".", ".tar.gz", "a.b", "png~", "" }) {
            var act = () => FileExtension.Parse(bad);
            act.Should().Throw<ArgumentException>();
        }
        var nullArg = () => FileExtension.Parse(null!);
        nullArg.Should().Throw<ArgumentNullException>();
        FileExtension.TryParse(null, out var empty).Should().BeFalse();
        empty.Should().Be(FileExtension.Empty);
        empty.IsEmpty.Should().BeTrue();
        FileExtension.TryParse(".PNG", out var ok).Should().BeTrue();
        ok.Should().Be(FileExtension.Parse("png"));
    }

    [Fact]
    public void FileExtension_DotPrefixed_And_MappingHelper() {
        FileExtension.From("png").ToDotPrefixed().Should().Be(".png");
        FileExtension.Empty.ToDotPrefixed().Should().BeEmpty();
        FileExtension.From("jpg").TryGetMimeType(out var mime).Should().BeTrue();
        mime.Should().Be(MimeType.Parse("image/jpeg"));
        FileExtension.From("unknown").TryGetMimeType(out var unknownMime).Should().BeFalse();
        unknownMime.Should().Be(MimeType.Empty);
    }

    [Fact]
    public void FileExtension_Serializes_AsBareString_And_RoundTrips() {
        var json = JsonSerializer.Serialize(new FileExtensionRef { Extension = FileExtension.From(".PNG") }, ValueTestJsonContext.Default.FileExtensionRef);
        json.Should().Be("""{"extension":"png","optionalExtension":null}""");
        var dto = JsonSerializer.Deserialize("""{"extension":"JPG","optionalExtension":"md"}""", ValueTestJsonContext.Default.FileExtensionRef);
        dto.Should().NotBeNull();
        dto.Extension.Should().Be(FileExtension.Parse("jpg"));
        dto.OptionalExtension.Should().Be(FileExtension.Parse("md"));
        var nulled = JsonSerializer.Deserialize("""{"extension":null,"optionalExtension":null}""", ValueTestJsonContext.Default.FileExtensionRef);
        nulled.Should().NotBeNull();
        nulled!.Extension.IsEmpty.Should().BeTrue();
        nulled.OptionalExtension.Should().BeNull();
    }

    [Fact]
    public void FileExtension_InvalidJson_ThrowsJsonException() {
        var badFormat = () => JsonSerializer.Deserialize("""{"extension":".tar.gz"}""", ValueTestJsonContext.Default.FileExtensionRef);
        badFormat.Should().Throw<JsonException>();
        var badToken = () => JsonSerializer.Deserialize("""{"extension":123}""", ValueTestJsonContext.Default.FileExtensionRef);
        badToken.Should().Throw<JsonException>();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TypedValueJsonContractTests.FilePathRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.DirectoryPathRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.DurationRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.Sha256HexRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.HttpUrlRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.EndpointUrlRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.CommandLineRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.SemanticVersionRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.ArgvHashRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.ByteSizeRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.PortNumberRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.LineNumberRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.LineOffsetRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.LineRangeRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.GitBranchNameRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.CommitShaRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.MimeTypeRef))]
[JsonSerializable(typeof(TypedValueJsonContractTests.FileExtensionRef))]
internal partial class ValueTestJsonContext : JsonSerializerContext;
