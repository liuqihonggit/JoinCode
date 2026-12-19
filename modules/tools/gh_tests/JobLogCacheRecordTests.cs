namespace Gh.Tests;

/// <summary>
/// JobLogCacheRecord 编解码器测试 — 头部布局单一真相、完整记录解码、runId 反查与边界。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class JobLogCacheRecordTests {
    [Fact]
    public void Encode_LegacyHeaderLayout_ThenTryDecode_Roundtrips() {
        var payload = Encoding.UTF8.GetBytes("line1\n##[error] boom");
        var expiry = new DateTime(2026, 12, 27, 8, 0, 0, DateTimeKind.Utc);
        var raw = JobLogCacheRecord.Encode(50506152240, expiry, payload);

        raw.Length.Should().Be(JobLogCacheRecord.HeaderSize + payload.Length);
        BitConverter.ToInt64(raw, 0).Should().Be(50506152240, "头 8 字节保持既有 runId 布局");
        BitConverter.ToInt64(raw, 8).Should().Be(expiry.Ticks, "第 9-16 字节保持既有 expiryTicks 布局");

        JobLogCacheRecord.TryDecode(raw, out var record).Should().BeTrue();
        record.RunId.Should().Be(50506152240);
        record.Expiry.Should().Be(expiry);
        record.LogContent.ToArray().Should().Equal(payload);
        JobLogCacheRecord.TryReadRunId(raw).Should().Be(50506152240);
        JobLogCacheRecord.TryReadExpiry(raw).Should().Be(expiry);
    }

    [Fact]
    public void Encode_NonUtcExpiry_NormalizesToUtcTicks() {
        var localExpiry = new DateTime(2026, 12, 27, 8, 0, 0, DateTimeKind.Local);
        var raw = JobLogCacheRecord.Encode(1, localExpiry, Encoding.UTF8.GetBytes("x"));

        JobLogCacheRecord.TryReadExpiry(raw).Should().Be(localExpiry.ToUniversalTime());
    }

    [Fact]
    public void TryDecode_NullShortOrHeaderOnly_ReturnsFalse() {
        JobLogCacheRecord.TryDecode(null, out _).Should().BeFalse();
        JobLogCacheRecord.TryDecode([], out _).Should().BeFalse();
        JobLogCacheRecord.TryDecode(new byte[JobLogCacheRecord.HeaderSize - 1], out _).Should().BeFalse();
        JobLogCacheRecord.TryDecode(new byte[JobLogCacheRecord.HeaderSize], out _).Should().BeFalse("仅头部无日志正文不可作为可用记录");
    }

    [Fact]
    public void TryReadHeader_HeaderOnlyWithSixteenBytes_StillReadable() {
        var raw = JobLogCacheRecord.Encode(42, DateTime.UnixEpoch, []);

        JobLogCacheRecord.TryReadRunId(raw).Should().Be(42);
        JobLogCacheRecord.TryReadExpiry(raw).Should().Be(DateTime.UnixEpoch);
    }
}
