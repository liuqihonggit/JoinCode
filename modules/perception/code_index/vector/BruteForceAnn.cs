namespace JoinCode.CodeIndex.Vector;

/// <summary>
/// 暴力搜索 ANN 实现 — 遍历全部向量计算余弦相似度，取 top-K。
/// <para>起步方案：零依赖、AOT 友好、简单可靠。</para>
/// <para>线程安全：无锁实现，volatile ImmutableHamT + Interlocked.CompareExchange CAS 循环。读无锁 O(1)，写 CAS 替换整个映射。</para>
/// <para>搜索热路径：写路径仍以 ImmutableHamT 为真相；首个搜索把全部向量连同 1/|v| 平铺进连续缓冲（FlatSnapshot，字典引用变化后自动重建），
/// 每个候选只做一次点积，top-K 用有界小顶堆（同分按入库序号升序，结果确定）；
/// 向量数达到并行阈值时按连续区间 PLINQ 各选局部 top-K 再归并，归并结果与分区调度无关。</para>
/// </summary>
public sealed class BruteForceAnn : IAnnSearch {

    private static readonly int ParallelMinVectors = 4096;
    private static readonly int ParallelMinPerPartition = 1024;

    private volatile ImmutableHamT<string, float[]> _vectors = ImmutableHamT<string, float[]>.Empty;
    private volatile FlatSnapshot? _flat;

    /// <summary>当前向量数量。</summary>
    public int Count => _vectors.Count;

    /// <summary>添加单个向量。若 id 已存在则覆盖。</summary>
    public void Add(string id, ReadOnlySpan<float> vector) {
        ArgumentNullException.ThrowIfNull(id);
        var arr = vector.ToArray();
        while (true) {
            var snapshot = _vectors;
            if (Interlocked.CompareExchange(ref _vectors, snapshot.SetItem(id, arr), snapshot) == snapshot) return;
        }
    }

    /// <summary>批量添加向量。已存在的 id 覆盖。</summary>
    public void AddRange(IReadOnlyList<JoinCode.Abstractions.CodeIndex.AnnVectorInput> items) {
        ArgumentNullException.ThrowIfNull(items);
        while (true) {
            var snapshot = _vectors;
            var updated = snapshot;
            foreach (var (id, vector) in items) {
                updated = updated.SetItem(id, vector);
            }
            if (Interlocked.CompareExchange(ref _vectors, updated, snapshot) == snapshot) return;
        }
    }

    /// <summary>删除指定 id 的向量。</summary>
    public void Remove(string id) {
        ArgumentNullException.ThrowIfNull(id);
        while (true) {
            var snapshot = _vectors;
            if (Interlocked.CompareExchange(ref _vectors, snapshot.Remove(id), snapshot) == snapshot) return;
        }
    }

    /// <summary>
    /// 搜索 top-K 最相似向量（余弦相似度）。
    /// <para>平铺缓存保存原始向量与各自的 1/|v|（零向量为 0），得分 = dot(query, v) * (1/|v|) * (1/|query|)；零查询或零向量得 0。</para>
    /// <para>同分按入库序号升序；topK ≥ 向量数时返回全部（降序）。查询维度与入库不一致时抛 ArgumentException（与原逐条计算一致）。</para>
    /// </summary>
    public IReadOnlyList<JoinCode.Abstractions.CodeIndex.AnnSearchHit> Search(float[] query, int topK, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(query);
        if (topK <= 0) return [];

        var snapshot = _vectors;
        if (snapshot.Count == 0) return [];
        ct.ThrowIfCancellationRequested();

        var flat = _flat;
        if (flat is null || !ReferenceEquals(flat.Source, snapshot)) {
            flat = FlatSnapshot.Build(snapshot, query.Length);
            _flat = flat;
        }
        if (flat.Dim != query.Length) {
            throw new ArgumentException($"向量维度不匹配: a.Length={query.Length}, b.Length={flat.Dim}");
        }

        var count = flat.Count;
        if (count == 0) return [];
        var qNorm = MathF.Sqrt(VectorMath.Dot(query, query));
        var invQ = qNorm > 0f ? 1f / qNorm : 0f;

        return topK >= count
            ? SearchAll(query, flat, invQ, topK, ct)
            : SearchTopK(query, flat, invQ, topK, ct);
    }

    private static List<JoinCode.Abstractions.CodeIndex.AnnSearchHit> SearchTopK(float[] query, FlatSnapshot flat, float invQ, int topK, CancellationToken ct) {
        var count = flat.Count;
        var parts = 1;
        if (count >= ParallelMinVectors) {
            parts = Math.Min(Environment.ProcessorCount, count / ParallelMinPerPartition);
            if (parts < 2) parts = 1;
        }
        if (parts == 1) {
            var heap = new TopKHeap(topK);
            ScanRange(query, flat, invQ, 0, count, heap, ct);
            return heap.ToSortedHits(flat.Ids);
        }

        var chunk = (count + parts - 1) / parts;
        var partHeaps = Enumerable.Range(0, parts)
            .AsParallel()
            .WithCancellation(ct)
            .Select(part => {
                var start = part * chunk;
                var end = Math.Min(count, start + chunk);
                var local = new TopKHeap(topK);
                if (start < end) {
                    ScanRange(query, flat, invQ, start, end, local, ct);
                }
                return local;
            })
            .ToArray();

        var merged = new TopKHeap(topK);
        foreach (var partHeap in partHeaps) {
            for (var i = 0; i < partHeap.Count; i++) {
                var c = partHeap.At(i);
                merged.Offer(c.Similarity, c.Index);
            }
        }
        return merged.ToSortedHits(flat.Ids);
    }

    private static void ScanRange(float[] query, FlatSnapshot flat, float invQ, int start, int end, TopKHeap heap, CancellationToken ct) {
        var vectors = flat.Vectors;
        var invNorms = flat.InvNorms;
        var dim = flat.Dim;
        var ticks = 0;
        for (var i = start; i < end; i++) {
            if ((++ticks & 1023) == 0) ct.ThrowIfCancellationRequested();
            var score = VectorMath.Dot(query, vectors.AsSpan(i * dim, dim)) * invNorms[i] * invQ;
            heap.Offer(score, i);
        }
    }

    private static List<JoinCode.Abstractions.CodeIndex.AnnSearchHit> SearchAll(float[] query, FlatSnapshot flat, float invQ, int topK, CancellationToken ct) {
        var count = flat.Count;
        var vectors = flat.Vectors;
        var invNorms = flat.InvNorms;
        var dim = flat.Dim;
        var candidates = new Candidate[count];
        for (var i = 0; i < count; i++) {
            if ((i & 1023) == 0) ct.ThrowIfCancellationRequested();
            var score = VectorMath.Dot(query, vectors.AsSpan(i * dim, dim)) * invNorms[i] * invQ;
            candidates[i] = new Candidate(score, i);
        }
        Array.Sort(candidates, CandidateComparer.Instance);
        var take = Math.Min(topK, count);
        var results = new List<JoinCode.Abstractions.CodeIndex.AnnSearchHit>(take);
        for (var i = 0; i < take; i++) {
            results.Add(new JoinCode.Abstractions.CodeIndex.AnnSearchHit(flat.Ids[candidates[i].Index], candidates[i].Similarity));
        }
        return results;
    }

    /// <summary>候选 — 相似度 + 平铺缓存里的入库序号（同分排序与定位 id 用）。</summary>
    private readonly struct Candidate {
        public readonly float Similarity;
        public readonly int Index;

        /// <summary>构造候选。</summary>
        public Candidate(float similarity, int index) {
            Similarity = similarity;
            Index = index;
        }
    }

    /// <summary>候选比较 — 相似度高者在前；同分入库序号小者在前（结果稳定，与分区/调度无关）。</summary>
    private sealed class CandidateComparer : IComparer<Candidate> {
        public static readonly CandidateComparer Instance = new();

        /// <summary>比较两个候选的展示顺序。</summary>
        public int Compare(Candidate x, Candidate y) {
            var bySimilarity = y.Similarity.CompareTo(x.Similarity);
            return bySimilarity != 0 ? bySimilarity : x.Index.CompareTo(y.Index);
        }
    }

    /// <summary>有界小顶堆 — 堆顶是当前保留集合里最差（相似度最低，同分序号最大）的候选；容量满后只有更好的候选才能顶替堆顶。</summary>
    private sealed class TopKHeap {
        private readonly Candidate[] _heap;
        private int _count;

        /// <summary>构造最多保留 maxCount 个候选的空堆。</summary>
        public TopKHeap(int maxCount) {
            _heap = new Candidate[maxCount];
        }

        /// <summary>当前保留的候选数。</summary>
        public int Count => _count;

        /// <summary>取堆内第 i 个候选（顺序未排序）。</summary>
        public Candidate At(int i) => _heap[i];

        /// <summary>投递一个候选：未满则入堆，已满则仅当优于堆顶时顶替。</summary>
        public void Offer(float similarity, int index) {
            var c = new Candidate(similarity, index);
            if (_count < _heap.Length) {
                _heap[_count] = c;
                SiftUp(_count);
                _count++;
                return;
            }
            if (IsWorse(_heap[0], c)) {
                _heap[0] = c;
                SiftDown(0);
            }
        }

        /// <summary>按相似度降序、同分序号升序输出命中列表。</summary>
        public List<JoinCode.Abstractions.CodeIndex.AnnSearchHit> ToSortedHits(string[] ids) {
            Array.Sort(_heap, 0, _count, CandidateComparer.Instance);
            var results = new List<JoinCode.Abstractions.CodeIndex.AnnSearchHit>(_count);
            for (var i = 0; i < _count; i++) {
                results.Add(new JoinCode.Abstractions.CodeIndex.AnnSearchHit(ids[_heap[i].Index], _heap[i].Similarity));
            }
            return results;
        }

        private static bool IsWorse(Candidate a, Candidate b) =>
            a.Similarity < b.Similarity || (a.Similarity == b.Similarity && a.Index > b.Index);

        private void SiftUp(int i) {
            while (i > 0) {
                var parent = (i - 1) >> 1;
                if (!IsWorse(_heap[i], _heap[parent])) break;
                Swap(i, parent);
                i = parent;
            }
        }

        private void SiftDown(int i) {
            while (true) {
                var left = (i << 1) + 1;
                if (left >= _count) break;
                var worst = left;
                var right = left + 1;
                if (right < _count && IsWorse(_heap[right], _heap[left])) worst = right;
                if (!IsWorse(_heap[worst], _heap[i])) break;
                Swap(i, worst);
                i = worst;
            }
        }

        private void Swap(int a, int b) {
            (_heap[a], _heap[b]) = (_heap[b], _heap[a]);
        }
    }

    /// <summary>
    /// 平铺搜索缓存 — 与某个 ImmutableHamT 版本一一对应（Source 引用比对失效）；字典变更后首个搜索重建。
    /// <para>Vectors 为按入库序号拼接的原始向量（count × Dim，只做连续拷贝不做缩放），InvNorms 为 1/|v|（零向量为 0）。</para>
    /// </summary>
    private sealed class FlatSnapshot {
        public readonly object Source;
        public readonly string[] Ids;
        public readonly float[] Vectors;
        public readonly float[] InvNorms;
        public readonly int Dim;
        public readonly int Count;

        /// <summary>按构建结果初始化平铺快照。</summary>
        public FlatSnapshot(object source, string[] ids, float[] vectors, float[] invNorms, int dim, int count) {
            Source = source;
            Ids = ids;
            Vectors = vectors;
            InvNorms = invNorms;
            Dim = dim;
            Count = count;
        }

        /// <summary>按当前字典版本构建平铺缓存；维度不一致抛 ArgumentException。</summary>
        public static FlatSnapshot Build(ImmutableHamT<string, float[]> source, int dim) {
            var count = source.Count;
            var ids = new string[count];
            var refs = new float[count][];
            var i = 0;
            foreach (var kvp in source) {
                var vec = kvp.Value;
                if (vec.Length != dim) {
                    throw new ArgumentException($"向量维度不匹配: a.Length={dim}, b.Length={vec.Length}");
                }
                ids[i] = kvp.Key;
                refs[i] = vec;
                i++;
            }
            var vectors = new float[checked(count * dim)];
            var invNorms = new float[count];
            var parts = count >= ParallelMinVectors && Environment.ProcessorCount > 1
                ? Math.Min(Environment.ProcessorCount, count / ParallelMinPerPartition)
                : 1;
            if (parts < 2) {
                FillRange(refs, vectors, invNorms, dim, 0, count);
            } else {
                var chunk = (count + parts - 1) / parts;
                Enumerable.Range(0, parts)
                    .AsParallel()
                    .Select(part => {
                        var start = part * chunk;
                        var end = Math.Min(count, start + chunk);
                        if (start < end) {
                            FillRange(refs, vectors, invNorms, dim, start, end);
                        }
                        return 0;
                    })
                    .Sum();
            }
            return new FlatSnapshot(source, ids, vectors, invNorms, dim, count);
        }

        private static void FillRange(float[][] refs, float[] vectors, float[] invNorms, int dim, int start, int end) {
            for (var i = start; i < end; i++) {
                var vec = refs[i];
                vec.AsSpan().CopyTo(vectors.AsSpan(i * dim, dim));
                var norm = MathF.Sqrt(VectorMath.Dot(vec, vec));
                invNorms[i] = norm > 0f ? 1f / norm : 0f;
            }
        }
    }
}
