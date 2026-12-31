namespace Abs.Tests.Values;

/// <summary>
/// 值对象 JSON 线上契约的参数化测试 — 统一覆盖所有类型的 null 归一化与非法载荷拒绝，
/// 各类型的专属语义测试仍在 <see cref="TypedValueJsonContractTests"/>。
/// </summary>
public sealed partial class TypedValueJsonContractTests {
    public enum ValueJsonKind {
        FilePath,
        DirectoryPath,
        Duration,
        Sha256Hex,
        HttpUrl,
        EndpointUrl,
        CommandLine,
        SemanticVersion,
        ArgvHash,
        ByteSize,
        PortNumber,
        LineNumber,
        LineOffset,
        LineRange,
        GitBranchName,
        CommitSha,
        MimeType,
        FileExtension,
        ToolName
    }

    private static readonly Dictionary<ValueJsonKind, Func<string, object?>> JsonReaders = new() {
        [ValueJsonKind.FilePath] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.FilePathRef),
        [ValueJsonKind.DirectoryPath] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.DirectoryPathRef),
        [ValueJsonKind.Duration] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.DurationRef),
        [ValueJsonKind.Sha256Hex] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.Sha256HexRef),
        [ValueJsonKind.HttpUrl] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.HttpUrlRef),
        [ValueJsonKind.EndpointUrl] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.EndpointUrlRef),
        [ValueJsonKind.CommandLine] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.CommandLineRef),
        [ValueJsonKind.SemanticVersion] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.SemanticVersionRef),
        [ValueJsonKind.ArgvHash] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.ArgvHashRef),
        [ValueJsonKind.ByteSize] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.ByteSizeRef),
        [ValueJsonKind.PortNumber] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.PortNumberRef),
        [ValueJsonKind.LineNumber] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.LineNumberRef),
        [ValueJsonKind.LineOffset] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.LineOffsetRef),
        [ValueJsonKind.LineRange] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.LineRangeRef),
        [ValueJsonKind.GitBranchName] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.GitBranchNameRef),
        [ValueJsonKind.CommitSha] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.CommitShaRef),
        [ValueJsonKind.MimeType] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.MimeTypeRef),
        [ValueJsonKind.FileExtension] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.FileExtensionRef),
        [ValueJsonKind.ToolName] = json => JsonSerializer.Deserialize(json, ValueTestJsonContext.Default.ToolNameRef)
    };

    private static readonly Dictionary<ValueJsonKind, (string Json, Action<object?> Assert)> NullCases = new() {
        [ValueJsonKind.FilePath] = ("""{"path":null,"optionalPath":null}""", dto => {
            var r = Assert.IsType<FilePathRef>(dto); r.Path.IsEmpty.Should().BeTrue(); r.OptionalPath.Should().BeNull(); }),
        [ValueJsonKind.DirectoryPath] = ("""{"path":null,"optionalPath":null}""", dto => {
            var r = Assert.IsType<DirectoryPathRef>(dto); r.Path.IsEmpty.Should().BeTrue(); r.OptionalPath.Should().BeNull(); }),
        [ValueJsonKind.Duration] = ("""{"timeout":null,"optionalTimeout":null}""", dto => {
            var r = Assert.IsType<DurationRef>(dto); r.Timeout.Should().Be(Duration.Zero); r.OptionalTimeout.Should().BeNull(); }),
        [ValueJsonKind.Sha256Hex] = ("""{"hash":null,"optionalHash":null}""", dto => {
            var r = Assert.IsType<Sha256HexRef>(dto); r.Hash.IsEmpty.Should().BeTrue(); r.OptionalHash.Should().BeNull(); }),
        [ValueJsonKind.HttpUrl] = ("""{"url":null,"optionalUrl":null}""", dto => {
            var r = Assert.IsType<HttpUrlRef>(dto); r.Url.IsEmpty.Should().BeTrue(); r.OptionalUrl.Should().BeNull(); }),
        [ValueJsonKind.EndpointUrl] = ("""{"url":null,"optionalUrl":null}""", dto => {
            var r = Assert.IsType<EndpointUrlRef>(dto); r.Url.IsEmpty.Should().BeTrue(); r.OptionalUrl.Should().BeNull(); }),
        [ValueJsonKind.CommandLine] = ("""{"command":null,"optionalCommand":null}""", dto => {
            var r = Assert.IsType<CommandLineRef>(dto); r.Command.IsEmpty.Should().BeTrue(); r.OptionalCommand.Should().BeNull(); }),
        [ValueJsonKind.SemanticVersion] = ("""{"version":null,"optionalVersion":null}""", dto => {
            var r = Assert.IsType<SemanticVersionRef>(dto); r.Version.IsEmpty.Should().BeTrue(); r.OptionalVersion.Should().BeNull(); }),
        [ValueJsonKind.ArgvHash] = ("""{"hash":null,"optionalHash":null}""", dto => {
            var r = Assert.IsType<ArgvHashRef>(dto); r.Hash.IsEmpty.Should().BeTrue(); r.OptionalHash.Should().BeNull(); }),
        [ValueJsonKind.ByteSize] = ("""{"size":null,"optionalSize":null}""", dto => {
            var r = Assert.IsType<ByteSizeRef>(dto); r.Size.IsZero.Should().BeTrue(); r.OptionalSize.Should().BeNull(); }),
        [ValueJsonKind.PortNumber] = ("""{"port":null,"optionalPort":null}""", dto => {
            var r = Assert.IsType<PortNumberRef>(dto); r.Port.IsEmpty.Should().BeTrue(); r.OptionalPort.Should().BeNull(); }),
        [ValueJsonKind.LineNumber] = ("""{"number":null,"optionalNumber":null}""", dto => {
            var r = Assert.IsType<LineNumberRef>(dto); r.Number.IsEmpty.Should().BeTrue(); r.OptionalNumber.Should().BeNull(); }),
        [ValueJsonKind.LineOffset] = ("""{"offset":null,"optionalOffset":null}""", dto => {
            var r = Assert.IsType<LineOffsetRef>(dto); r.Offset.IsEmpty.Should().BeTrue(); r.OptionalOffset.Should().BeNull(); }),
        [ValueJsonKind.LineRange] = ("""{"range":null,"optionalRange":null}""", dto => {
            var r = Assert.IsType<LineRangeRef>(dto); r.Range.IsEmpty.Should().BeTrue(); r.OptionalRange.Should().BeNull(); }),
        [ValueJsonKind.GitBranchName] = ("""{"branch":null,"optionalBranch":null}""", dto => {
            var r = Assert.IsType<GitBranchNameRef>(dto); r.Branch.IsEmpty.Should().BeTrue(); r.OptionalBranch.Should().BeNull(); }),
        [ValueJsonKind.CommitSha] = ("""{"sha":null,"optionalSha":null}""", dto => {
            var r = Assert.IsType<CommitShaRef>(dto); r.Sha.IsEmpty.Should().BeTrue(); r.OptionalSha.Should().BeNull(); }),
        [ValueJsonKind.MimeType] = ("""{"mime":null,"optionalMime":null}""", dto => {
            var r = Assert.IsType<MimeTypeRef>(dto); r.Mime.IsEmpty.Should().BeTrue(); r.OptionalMime.Should().BeNull(); }),
        [ValueJsonKind.FileExtension] = ("""{"extension":null,"optionalExtension":null}""", dto => {
            var r = Assert.IsType<FileExtensionRef>(dto); r.Extension.IsEmpty.Should().BeTrue(); r.OptionalExtension.Should().BeNull(); }),
        [ValueJsonKind.ToolName] = ("""{"name":null,"optionalName":null}""", dto => {
            var r = Assert.IsType<ToolNameRef>(dto); r.Name.IsEmpty.Should().BeTrue(); r.OptionalName.Should().BeNull(); })
    };

    [Theory]
    [InlineData(ValueJsonKind.FilePath)]
    [InlineData(ValueJsonKind.DirectoryPath)]
    [InlineData(ValueJsonKind.Duration)]
    [InlineData(ValueJsonKind.Sha256Hex)]
    [InlineData(ValueJsonKind.HttpUrl)]
    [InlineData(ValueJsonKind.EndpointUrl)]
    [InlineData(ValueJsonKind.CommandLine)]
    [InlineData(ValueJsonKind.SemanticVersion)]
    [InlineData(ValueJsonKind.ArgvHash)]
    [InlineData(ValueJsonKind.ByteSize)]
    [InlineData(ValueJsonKind.PortNumber)]
    [InlineData(ValueJsonKind.LineNumber)]
    [InlineData(ValueJsonKind.LineOffset)]
    [InlineData(ValueJsonKind.LineRange)]
    [InlineData(ValueJsonKind.GitBranchName)]
    [InlineData(ValueJsonKind.CommitSha)]
    [InlineData(ValueJsonKind.MimeType)]
    [InlineData(ValueJsonKind.FileExtension)]
    [InlineData(ValueJsonKind.ToolName)]
    public void JsonNull_NormalizesToDefault_AndOptionalNullStaysNull(ValueJsonKind kind) {
        var (json, assert) = NullCases[kind];
        assert(JsonReaders[kind](json));
    }

    [Theory]
    [InlineData(ValueJsonKind.FilePath, """{"path":123}""")]
    [InlineData(ValueJsonKind.DirectoryPath, """{"path":123}""")]
    [InlineData(ValueJsonKind.Duration, """{"timeout":"not-a-duration"}""")]
    [InlineData(ValueJsonKind.Duration, """{"timeout":123}""")]
    [InlineData(ValueJsonKind.Sha256Hex, """{"hash":"abc"}""")]
    [InlineData(ValueJsonKind.Sha256Hex, """{"hash":123}""")]
    [InlineData(ValueJsonKind.HttpUrl, """{"url":"ftp://example.com"}""")]
    [InlineData(ValueJsonKind.HttpUrl, """{"url":123}""")]
    [InlineData(ValueJsonKind.EndpointUrl, """{"url":"/relative"}""")]
    [InlineData(ValueJsonKind.EndpointUrl, """{"url":true}""")]
    [InlineData(ValueJsonKind.CommandLine, """{"command":"   "}""")]
    [InlineData(ValueJsonKind.CommandLine, """{"command":123}""")]
    [InlineData(ValueJsonKind.SemanticVersion, """{"version":"not-a-version"}""")]
    [InlineData(ValueJsonKind.SemanticVersion, """{"version":123}""")]
    [InlineData(ValueJsonKind.ArgvHash, """{"hash":"abc"}""")]
    [InlineData(ValueJsonKind.ArgvHash, """{"hash":123}""")]
    [InlineData(ValueJsonKind.ByteSize, """{"size":-1}""")]
    [InlineData(ValueJsonKind.ByteSize, """{"size":"1024"}""")]
    [InlineData(ValueJsonKind.PortNumber, """{"port":0}""")]
    [InlineData(ValueJsonKind.PortNumber, """{"port":65536}""")]
    [InlineData(ValueJsonKind.PortNumber, """{"port":-1}""")]
    [InlineData(ValueJsonKind.PortNumber, """{"port":"8080"}""")]
    [InlineData(ValueJsonKind.LineNumber, """{"number":0}""")]
    [InlineData(ValueJsonKind.LineNumber, """{"number":-1}""")]
    [InlineData(ValueJsonKind.LineNumber, """{"number":"7"}""")]
    [InlineData(ValueJsonKind.LineOffset, """{"offset":-1}""")]
    [InlineData(ValueJsonKind.LineOffset, """{"offset":"4"}""")]
    [InlineData(ValueJsonKind.LineRange, """{"range":[5,2]}""")]
    [InlineData(ValueJsonKind.LineRange, """{"range":[0,5]}""")]
    [InlineData(ValueJsonKind.LineRange, """{"range":[3]}""")]
    [InlineData(ValueJsonKind.LineRange, """{"range":"2-5"}""")]
    [InlineData(ValueJsonKind.GitBranchName, """{"branch":"a..b"}""")]
    [InlineData(ValueJsonKind.GitBranchName, """{"branch":123}""")]
    [InlineData(ValueJsonKind.CommitSha, """{"sha":"abc"}""")]
    [InlineData(ValueJsonKind.CommitSha, """{"sha":123}""")]
    [InlineData(ValueJsonKind.MimeType, """{"mime":"image"}""")]
    [InlineData(ValueJsonKind.MimeType, """{"mime":123}""")]
    [InlineData(ValueJsonKind.FileExtension, """{"extension":".tar.gz"}""")]
    [InlineData(ValueJsonKind.FileExtension, """{"extension":123}""")]
    [InlineData(ValueJsonKind.ToolName, """{"name":"a b"}""")]
    [InlineData(ValueJsonKind.ToolName, """{"name":123}""")]
    public void InvalidJsonPayload_ThrowsJsonException(ValueJsonKind kind, string json) {
        var act = () => JsonReaders[kind](json);
        act.Should().Throw<JsonException>();
    }
}
