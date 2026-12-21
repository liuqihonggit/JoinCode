namespace JoinCode.Transport.Impl.Tests;

/// <summary>
/// BoundedUUIDSet 属性测试（ADR 0235）：用参考模型对比替代逐路径单点断言。
/// <para>种子显式列在 MemberData 中，反例可复现；不引入 FsCheck（NativeAOT 约束）。</para>
/// <para>参考模型走 LINQ Distinct/TakeLast，与被测实现的环形缓冲 CAS 是不同算法路径，
/// 避免 oracle 与实现同错。</para>
/// </summary>
public class BoundedUUIDSetPropertyTests {
    /// <summary>边界种子：空集、单容量、重复、超容量、空串/null、淘汰后重加。</summary>
    public static IEnumerable<object[]> ReferenceModelCases() {
        yield return [1, new[] { "a" }];
        yield return [1, new[] { "a", "b", "c" }];
        yield return [2, new[] { "a", "b", "a", "c" }];
        yield return [3, new[] { "a", "b", "c", "d", "e" }];
        yield return [3, new[] { "a", "a", "a", "a" }];
        yield return [4, new string?[] { "", "a", null, "b", "", "c", "d", "e" }];
        yield return [5, Array.Empty<string>()];
        yield return [2, new[] { "a", "b", "c", "a", "d", "b", "e" }];
    }

    /// <summary>
    /// 有界性 + 去重 + FIFO：集合恒等于「非空输入去重后最近 capacity 个」。
    /// 一条属性同时覆盖 count、顺序、淘汰语义与 Contains 一致性。
    /// </summary>
    [Theory]
    [MemberData(nameof(ReferenceModelCases))]
    public async Task MatchesReferenceModel(int capacity, string?[] inputs) {
        await using var set = new BoundedUUIDSet(capacity);
        foreach (var input in inputs) {
            set.Add(input);
        }

        // FIFO 非 LRU：元素仍在集合中时重复 Add 不刷新位置；被淘汰后重新加入才算新元素。
        // 参考模型用 List 队列 + RemoveAt，与被测实现的环形缓冲 CAS/head 索引是不同路径。
        // 注意：Distinct()（首次出现）和 GroupBy.Last()（最后出现）都曾制造错误 oracle，
        // 两次反例均被本属性测试抓到（TASK329 §5）。
        var queue = new Queue<string>(capacity);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var uuid in inputs.OfType<string>().Where(static s => s.Length > 0)) {
            if (seen.Contains(uuid)) {
                continue;
            }
            if (queue.Count == capacity) {
                seen.Remove(queue.Dequeue()); // O(1)，避免 JCC6002 拦循环内 List.RemoveAt
            }
            queue.Enqueue(uuid);
            seen.Add(uuid);
        }
        var expected = queue.ToArray();
        var distinct = inputs
            .OfType<string>()
            .Where(static s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var actual = await set.ToListAsync();

        actual.Should().Equal(expected);
        (await set.GetCountAsync()).Should().Be(expected.Length);
        foreach (var uuid in expected) {
            set.Contains(uuid).Should().BeTrue();
        }
        foreach (var evicted in distinct.Except(expected, StringComparer.Ordinal)) {
            set.Contains(evicted).Should().BeFalse();
        }
    }

    /// <summary>代数律：对同一 uuid 重复 Add 不改变集合状态（幂等）。</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task AddIsIdempotent(int capacity) {
        await using var set = new BoundedUUIDSet(capacity);
        set.Add("x");
        var before = await set.ToListAsync();

        set.Add("x");
        set.Add("x");

        (await set.ToListAsync()).Should().Equal(before);
        (await set.GetCountAsync()).Should().Be(before.Count);
    }

    /// <summary>蜕变关系：ClearAsync 后集合为空，且可继续添加。</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ClearResetsState(int capacity) {
        await using var set = new BoundedUUIDSet(capacity);
        for (var i = 0; i < capacity + 2; i++) {
            set.Add($"u{i}");
        }

        await set.ClearAsync();

        (await set.ToListAsync()).Should().BeEmpty();
        (await set.GetCountAsync()).Should().Be(0);

        set.Add("fresh");
        (await set.ToListAsync()).Should().Equal("fresh");
    }
}
