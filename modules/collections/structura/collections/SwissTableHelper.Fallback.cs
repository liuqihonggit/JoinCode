namespace Structura.Collections
{
    internal static partial class SwissTableHelper
    {
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe BitMaskUnion GetMatchFullBitMaskForFallback(byte[] controls, int index)
        {
            BitMaskUnion result = default;
            fixed (byte* ctrl = &controls[index])
            {
                result.fallbackBitMask = FallbackGroup.Load(ctrl).MatchFull();
            }
            return result;
        }
        /// <summary>
        /// 使用回退实现（无 SIMD）推进字典枚举器到下一个有效条目。
        /// </summary>
        /// <typeparam name="TKey">字典键类型。</typeparam>
        /// <typeparam name="TValue">字典值类型。</typeparam>
        /// <param name="version">枚举开始时记录的版本号。</param>
        /// <param name="tolerantVersion">枚举开始时记录的容忍版本号。</param>
        /// <param name="dictionary">目标字典。</param>
        /// <param name="currentCtrlOffset">当前控制字节偏移（引用传递，会被推进）。</param>
        /// <param name="currentBitMask">当前位掩码（引用传递，会被更新）。</param>
        /// <returns>下一个有效条目的引用；若已遍历结束则返回 <see cref="Unsafe.NullRef{T}"/>。</returns>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref SwissTable<TKey, TValue>.Entry MoveNextDictionaryForFallback<TKey, TValue>(
            int version,
            int tolerantVersion,
            in SwissTable<TKey, TValue> dictionary,
            ref int currentCtrlOffset,
            ref BitMaskUnion currentBitMask
            )
            where TKey : notnull
        {
            var controls = dictionary.rawTable._controls;
            var entries = dictionary.rawTable._entries;

            ref var realBitMask = ref currentBitMask.fallbackBitMask;

            if (version != dictionary._version)
            {
                ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumFailedVersion();
            }
            if (tolerantVersion != dictionary._tolerantVersion)
            {
                var newBitMask = GetMatchFullBitMaskForFallback(controls, currentCtrlOffset);
                realBitMask = realBitMask.And(newBitMask.fallbackBitMask);
            }
            while (true)
            {
                var lowest_set_bit = realBitMask.LowestSetBit();
                if (lowest_set_bit >= 0)
                {
                    Debug.Assert(entries != null);
                    realBitMask = realBitMask.RemoveLowestBit();
                    ref var entry = ref entries[currentCtrlOffset + lowest_set_bit];
                    return ref entry;
                }

                currentCtrlOffset += GROUP_WIDTH;
                if (currentCtrlOffset >= dictionary._buckets)
                {
                    return ref Unsafe.NullRef<SwissTable<TKey, TValue>.Entry>();
                }
                realBitMask = GetMatchFullBitMaskForFallback(controls, currentCtrlOffset).fallbackBitMask;
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe bool IsEraseSafeToSetEmptyControlFlagForFallback(int bucketMask, byte[] controls, int index)
        {
            Debug.Assert(bucketMask == GetBucketMaskFromControlsLength(controls.Length));
            int indexBefore = unchecked((index - GROUP_WIDTH) & bucketMask);
            fixed (byte* ptr_before = &controls[indexBefore])
            fixed (byte* ptr = &controls[index])
            {
                var empty_before = FallbackGroup.Load(ptr_before).MatchEmpty();
                var empty_after = FallbackGroup.Load(ptr).MatchEmpty();
                return empty_before.LeadingZeros() + empty_after.TrailingZeros() < GROUP_WIDTH;
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe ref SwissTable<TKey, TValue>.Entry FindBucketOfDictionaryForFallback<TKey, TValue>(SwissTable<TKey, TValue> dictionary, TKey key, int hash)
        where TKey : notnull
            => ref ProbeCoreFindBucketOfDictionary<FallbackGroup, FallbackBitMask, TKey, TValue>(dictionary, key, hash);
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe int FindBucketIndexOfDictionaryForFallback<TKey, TValue>(SwissTable<TKey, TValue> dictionary, TKey key)
           where TKey : notnull
        {
            var controls = dictionary.rawTable._controls;
            var entries = dictionary.rawTable._entries;
            var bucketMask = dictionary.rawTable._bucket_mask;

            var hashComparer = dictionary._comparer;

            Debug.Assert(controls != null);

            var hash = hashComparer == null ? key.GetHashCode() : hashComparer.GetHashCode(key);
            var h2_hash = h2(hash);
            var targetGroup = FallbackGroup.Create(h2_hash);
            var probeSeq = new ProbeSeq(hash, bucketMask);

            if (hashComparer == null)
            {
                if (typeof(TKey).IsValueType)
                {
                    fixed (byte* ptr = &controls[0])
                    {
                        while (true)
                        {
                            var group = FallbackGroup.Load(ptr + probeSeq.pos);
                            var bitmask = group.MatchGroup(targetGroup);
                            // TODO: Iterator and performance, if not influence, iterator would be clearer.
                            while (bitmask.AnyBitSet())
                            {
                                // there must be set bit
                                Debug.Assert(entries != null);
                                var bit = bitmask.LowestSetBitNonzero();
                                bitmask = bitmask.RemoveLowestBit();
                                var index = (probeSeq.pos + bit) & bucketMask;
                                ref var entry = ref entries[index];
                                if (EqualityComparer<TKey>.Default.Equals(key, entry.Key))
                                {
                                    return index;
                                }
                            }
                            if (group.MatchEmpty().AnyBitSet())
                            {
                                return -1;
                            }
                            probeSeq.move_next();
                        }
                    }
                }
                else
                {
                    EqualityComparer<TKey> defaultComparer = EqualityComparer<TKey>.Default;
                    fixed (byte* ptr = &controls[0])
                    {
                        while (true)
                        {
                            var group = FallbackGroup.Load(ptr + probeSeq.pos);
                            var bitmask = group.MatchGroup(targetGroup);
                            // TODO: Iterator and performance, if not influence, iterator would be clearer.
                            while (bitmask.AnyBitSet())
                            {
                                // there must be set bit
                                Debug.Assert(entries != null);
                                var bit = bitmask.LowestSetBitNonzero();
                                bitmask = bitmask.RemoveLowestBit();
                                var index = (probeSeq.pos + bit) & bucketMask;
                                ref var entry = ref entries[index];
                                if (defaultComparer.Equals(key, entry.Key))
                                {
                                    return index;
                                }
                            }
                            if (group.MatchEmpty().AnyBitSet())
                            {
                                return -1;
                            }
                            probeSeq.move_next();
                        }
                    }
                }
            }
            else
            {
                fixed (byte* ptr = &controls[0])
                {
                    while (true)
                    {
                        var group = FallbackGroup.Load(ptr + probeSeq.pos);
                        var bitmask = group.MatchGroup(targetGroup);
                        // TODO: Iterator and performance, if not influence, iterator would be clearer.
                        while (bitmask.AnyBitSet())
                        {
                            // there must be set bit
                            Debug.Assert(entries != null);
                            var bit = bitmask.LowestSetBitNonzero();
                            bitmask = bitmask.RemoveLowestBit();
                            var index = (probeSeq.pos + bit) & bucketMask;
                            ref var entry = ref entries[index];
                            if (hashComparer.Equals(key, entry.Key))
                            {
                                return index;
                            }
                        }
                        if (group.MatchEmpty().AnyBitSet())
                        {
                            return -1;
                        }
                        probeSeq.move_next();
                    }
                }
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe void CopyToArrayFromDictionaryWorkerForFallback<TKey, TValue>(SwissTable<TKey, TValue> dictionary, KeyValuePair<TKey, TValue>[] destArray, int index)
            where TKey : notnull
        {
            int offset = 0;
            var controls = dictionary.rawTable._controls;
            var entries = dictionary.rawTable._entries;
            var buckets = entries?.Length ?? 0;

            Debug.Assert(controls != null);

            fixed (byte* ptr = &controls[0])
            {
                var bitMask = FallbackGroup.Load(ptr).MatchFull();
                while (true)
                {
                    var lowestSetBit = bitMask.LowestSetBit();
                    if (lowestSetBit >= 0)
                    {
                        Debug.Assert(entries != null);
                        bitMask = bitMask.RemoveLowestBit();
                        ref var entry = ref entries[offset + lowestSetBit];
                        destArray[index++] = new KeyValuePair<TKey, TValue>(entry.Key, entry.Value);
                        continue;
                    }
                    offset += GROUP_WIDTH;
                    if (offset >= buckets)
                    {
                        break;
                    }
                    bitMask = FallbackGroup.Load(ptr + offset).MatchFull();
                }
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe int FindInsertSlotForFallback(int hash, byte[] controls, int bucketMask)
        {
            Debug.Assert(bucketMask == GetBucketMaskFromControlsLength(controls.Length));
            ProbeSeq probeSeq = new ProbeSeq(hash, bucketMask);
            fixed (byte* ptr = &controls[0])
            {
                while (true)
                {
                    // TODO: maybe we should lock even fix the whole loop.
                    // I am not sure which would be faster.
                    var bit = FallbackGroup.Load(ptr + probeSeq.pos)
                        .MatchEmptyOrDeleted()
                        .LowestSetBit();
                    if (bit >= 0)
                    {
                        var result = (probeSeq.pos + bit) & bucketMask;

                        // In tables smaller than the group width, trailing control
                        // bytes outside the range of the table are filled with
                        // EMPTY entries. These will unfortunately trigger a
                        // match, but once masked may point to a full bucket that
                        // is already occupied. We detect this situation here and
                        // perform a second scan starting at the begining of the
                        // table. This second scan is guaranteed to find an empty
                        // slot (due to the load factor) before hitting the trailing
                        // control bytes (containing EMPTY).
                        if (!is_full(*(ptr + result)))
                        {
                            return result;
                        }
                        Debug.Assert(bucketMask < GROUP_WIDTH);
                        Debug.Assert(probeSeq.pos != 0);
                        return FallbackGroup.Load(ptr)
                            .MatchEmptyOrDeleted()
                            .LowestSetBitNonzero();
                    }
                    probeSeq.move_next();
                }
            }
        }
    }
}
