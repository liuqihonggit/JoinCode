// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.



namespace Structura.Collections
{

    internal static partial class SwissTableHelper
    {
        /// <summary>
        /// 当前平台 SIMD 分组宽度（AVX2 为 32，SSE2 为 16，回退实现为 8）。
        /// </summary>
        public static readonly int GROUP_WIDTH = InitialGroupWidth();

        /// <summary>
        /// 根据当前平台 SIMD 支持情况返回初始分组宽度。
        /// </summary>
        /// <returns>AVX2 支持时返回 32；否则 SSE2 支持时返回 16；否则返回回退实现的宽度 8。</returns>
        public static int InitialGroupWidth()
        {
            if (Avx2.IsSupported)
            {
                return Avx2Group.WIDTH;
            }
            else
            if (Sse2.IsSupported)
            {
                return Sse2Group.WIDTH;
            }
            else
            {
                return FallbackGroup.WIDTH;
            }
        }

        /// Control byte value for an empty bucket.
        public const byte EMPTY = 0b1111_1111;

        /// Control byte value for a deleted bucket.
        public const byte DELETED = 0b1000_0000;

        /// <summary>
        /// 创建指定宽度的空控制字节数组，所有元素初始化为 <see cref="EMPTY"/>。
        /// 各 SIMD 探测组（Avx2Group/Sse2Group/FallbackGroup）共享此工厂方法初始化 StaticEmpty。
        /// </summary>
        /// <param name="width">探测组字节宽度。</param>
        /// <returns>填充 EMPTY 的控制字节数组。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte[] CreateStaticEmpty(int width)
        {
            var res = new byte[width];
            Array.Fill(res, EMPTY);
            return res;
        }

        /// Checks whether a control byte represents a full bucket (top bit is clear).
        public static bool is_full(byte ctrl) => (ctrl & 0x80) == 0;

        /// Checks whether a control byte represents a special value (top bit is set).
        public static bool is_special(byte ctrl) => (ctrl & 0x80) != 0;

        /// Checks whether a special control value is EMPTY (just check 1 bit).
        public static bool special_is_empty(byte ctrl)
        {
            Debug.Assert(is_special(ctrl));
            return (ctrl & 0x01) != 0;
        }

        /// Checks whether a special control value is EMPTY.
        // optimise: return 1 as true, 0 as false
        public static int special_is_empty_with_int_return(byte ctrl)
        {
            Debug.Assert(is_special(ctrl));
            return ctrl & 0x01;
        }

        /// Primary hash function, used to select the initial bucket to probe from.
        public static int h1(int hash)
        {
            return hash;
        }

        /// Secondary hash function, saved in the low 7 bits of the control byte.
        public static byte h2(int hash)
        {
            // Grab the top 7 bits of the hash.
            // cast to uint to use `shr` rahther than `sar`, which makes sure the top bit of returned byte is 0.
            var top7 = (uint)hash >> 25;
            return (byte)top7;
        }

        // DISPATHCH METHODS

        // Generally we do not want to duplicate code, but for performance(use struct and inline), we have to do so.
        // The difference between mirror implmentations should only be `_dummyGroup` except `MoveNext`, in which we use C++ union trick

        // For enumerator, which need record the current state
        [StructLayout(LayoutKind.Explicit)]
        internal struct BitMaskUnion
        {
            [FieldOffset(0)]
            internal Avx2BitMask avx2BitMask;
            [FieldOffset(0)]
            internal Sse2BitMask sse2BitMask;
            [FieldOffset(0)]
            internal FallbackBitMask fallbackBitMask;
        }

        // maybe we should just pass bucket_mask in as parater rather than calculate
        private static int GetBucketMaskFromControlsLength(int controlsLength)
        {
            Debug.Assert(controlsLength >= GROUP_WIDTH);
            if (controlsLength == GROUP_WIDTH)
                return 0;
            else
                return controlsLength - GROUP_WIDTH - 1;
        }

        /// <summary>
        /// 根据当前平台 SIMD 支持情况返回空控制字节数组。
        /// </summary>
        /// <returns>填充 <see cref="EMPTY"/> 的控制字节数组。</returns>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte[] DispatchGetEmptyControls()
        {
            if (Avx2.IsSupported)
            {
                return Avx2Group.StaticEmpty;
            }
            else
            if (Sse2.IsSupported)
            {
                return Sse2Group.StaticEmpty;
            }
            else
            {
                return FallbackGroup.StaticEmpty;
            }
        }









        // If we are inside a continuous block of Group::WIDTH full or deleted
        // cells then a probe window may have seen a full block when trying to
        // insert. We therefore need to keep that block non-empty so that
        // lookups will continue searching to the next probe window.
        //
        // Note that in this context `leading_zeros` refers to the bytes at the
        // end of a group, while `trailing_zeros` refers to the bytes at the
        // begining of a group.








        /// <summary>
        /// 查找核心泛型实现:在字典中查找指定键的桶位,不跟踪插入槽位。
        /// 通过 <see cref="IGroup{BitMaskImpl, GroupImpl}"/> 的 static abstract 成员实现 SIMD 去虚化,
        /// JIT 为每个 <typeparamref name="TGroup"/> 特化生成专门代码,零虚调用开销。
        /// </summary>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe ref SwissTable<TKey, TValue>.Entry ProbeCoreFindBucketOfDictionary<TGroup, TBitMask, TKey, TValue>(
            SwissTable<TKey, TValue> dictionary, TKey key, int hash)
            where TGroup : unmanaged, IGroup<TBitMask, TGroup>
            where TBitMask : unmanaged, IBitMask<TBitMask>
            where TKey : notnull
        {
            var controls = dictionary.rawTable._controls;
            var entries = dictionary.rawTable._entries;
            var bucketMask = dictionary.rawTable._bucket_mask;
            var hashComparer = dictionary._comparer;
            Debug.Assert(controls != null);
            if (entries is null) return ref Unsafe.NullRef<SwissTable<TKey, TValue>.Entry>();
            var targetGroup = TGroup.Create(h2(hash));
            var probeSeq = new ProbeSeq(hash, bucketMask);

            fixed (byte* ptr = &controls[0]) {
                if (hashComparer == null && typeof(TKey).IsValueType) {
                    return ref ProbeValueTypeLoop<TGroup, TBitMask, TKey, TValue>(
                        ptr, entries, probeSeq, targetGroup, key, bucketMask);
                }
                if (hashComparer == null) {
                    return ref ProbeReferenceTypeLoop<TGroup, TBitMask, TKey, TValue>(
                        ptr, entries, probeSeq, targetGroup, key, bucketMask);
                }
                return ref ProbeComparerLoop<TGroup, TBitMask, TKey, TValue>(
                    ptr, entries, probeSeq, targetGroup, key, bucketMask, hashComparer);
            }
        }

        private static unsafe ref SwissTable<TKey, TValue>.Entry ProbeValueTypeLoop<TGroup, TBitMask, TKey, TValue>(
            byte* ptr, SwissTable<TKey, TValue>.Entry[] entries, ProbeSeq probeSeq,
            TGroup targetGroup, TKey key, int bucketMask)
            where TGroup : unmanaged, IGroup<TBitMask, TGroup>
            where TBitMask : unmanaged, IBitMask<TBitMask>
            where TKey : notnull
        {
            while (true) {
                var group = TGroup.Load(ptr + probeSeq.pos);
                var bitmask = group.MatchGroup(targetGroup);
                while (bitmask.AnyBitSet()) {
                    var bit = bitmask.LowestSetBitNonzero();
                    bitmask = bitmask.RemoveLowestBit();
                    var index = (probeSeq.pos + bit) & bucketMask;
                    ref var entry = ref entries[index];
                    if (EqualityComparer<TKey>.Default.Equals(key, entry.Key)) return ref entry;
                }
                if (group.MatchEmpty().AnyBitSet()) return ref Unsafe.NullRef<SwissTable<TKey, TValue>.Entry>();
                probeSeq.move_next();
            }
        }

        private static unsafe ref SwissTable<TKey, TValue>.Entry ProbeReferenceTypeLoop<TGroup, TBitMask, TKey, TValue>(
            byte* ptr, SwissTable<TKey, TValue>.Entry[] entries, ProbeSeq probeSeq,
            TGroup targetGroup, TKey key, int bucketMask)
            where TGroup : unmanaged, IGroup<TBitMask, TGroup>
            where TBitMask : unmanaged, IBitMask<TBitMask>
            where TKey : notnull
        {
            EqualityComparer<TKey> defaultComparer = EqualityComparer<TKey>.Default;
            while (true) {
                var group = TGroup.Load(ptr + probeSeq.pos);
                var bitmask = group.MatchGroup(targetGroup);
                while (bitmask.AnyBitSet()) {
                    var bit = bitmask.LowestSetBitNonzero();
                    bitmask = bitmask.RemoveLowestBit();
                    var index = (probeSeq.pos + bit) & bucketMask;
                    ref var entry = ref entries[index];
                    if (defaultComparer.Equals(key, entry.Key)) return ref entry;
                }
                if (group.MatchEmpty().AnyBitSet()) return ref Unsafe.NullRef<SwissTable<TKey, TValue>.Entry>();
                probeSeq.move_next();
            }
        }

        private static unsafe ref SwissTable<TKey, TValue>.Entry ProbeComparerLoop<TGroup, TBitMask, TKey, TValue>(
            byte* ptr, SwissTable<TKey, TValue>.Entry[] entries, ProbeSeq probeSeq,
            TGroup targetGroup, TKey key, int bucketMask, IEqualityComparer<TKey> hashComparer)
            where TGroup : unmanaged, IGroup<TBitMask, TGroup>
            where TBitMask : unmanaged, IBitMask<TBitMask>
            where TKey : notnull
        {
            while (true) {
                var group = TGroup.Load(ptr + probeSeq.pos);
                var bitmask = group.MatchGroup(targetGroup);
                while (bitmask.AnyBitSet()) {
                    var bit = bitmask.LowestSetBitNonzero();
                    bitmask = bitmask.RemoveLowestBit();
                    var index = (probeSeq.pos + bit) & bucketMask;
                    ref var entry = ref entries[index];
                    if (hashComparer.Equals(key, entry.Key)) return ref entry;
                }
                if (group.MatchEmpty().AnyBitSet()) return ref Unsafe.NullRef<SwissTable<TKey, TValue>.Entry>();
                probeSeq.move_next();
            }
        }
}
}
