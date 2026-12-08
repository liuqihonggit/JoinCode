namespace Structura.Collections
{
    internal static partial class SwissTableHelper
    {
        /// <summary>
        /// 根据当前平台 SIMD 支持情况分派加载控制字节组并返回"满桶"匹配位掩码。
        /// </summary>
        /// <param name="controls">控制字节数组。</param>
        /// <param name="index">控制字节起始偏移。</param>
        /// <returns>包含满桶匹配位掩码的 <see cref="BitMaskUnion"/>。</returns>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static BitMaskUnion DispatchGetMatchFullBitMask(byte[] controls, int index)
        {
            if (Avx2.IsSupported)
            {
                return GetMatchFullBitMaskForAvx2(controls, index);
            }
            else
            if (Sse2.IsSupported)
            {
                return GetMatchFullBitMaskForSse2(controls, index);
            }
            else
            {
                return GetMatchFullBitMaskForFallback(controls, index);
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe BitMaskUnion GetMatchFullBitMaskForAvx2(byte[] controls, int index)
        {
            BitMaskUnion result = default;
            fixed (byte* ctrl = &controls[index])
            {
                result.avx2BitMask = Avx2Group.Load(ctrl).MatchFull();
            }
            return result;
        }
        /// <summary>
        /// 根据当前平台 SIMD 支持情况分派推进字典枚举器到下一个有效条目。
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
        public static ref SwissTable<TKey, TValue>.Entry DispatchMoveNextDictionary<TKey, TValue>(
            int version,
            int tolerantVersion,
            in SwissTable<TKey, TValue> dictionary,
            ref int currentCtrlOffset,
            ref BitMaskUnion currentBitMask
            )
            where TKey : notnull
        {
            if (Avx2.IsSupported)
            {
                return ref MoveNextDictionaryForAvx2(version, tolerantVersion, in dictionary, ref currentCtrlOffset, ref currentBitMask);
            }
            else
            if (Sse2.IsSupported)
            {
                return ref MoveNextDictionaryForSse2(version, tolerantVersion, in dictionary, ref currentCtrlOffset, ref currentBitMask);
            }
            else
            {
                return ref MoveNextDictionaryForFallback(version, tolerantVersion, in dictionary, ref currentCtrlOffset, ref currentBitMask);
            }
        }
        /// <summary>
        /// 使用 AVX2 指令推进字典枚举器到下一个有效条目。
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
        public static ref SwissTable<TKey, TValue>.Entry MoveNextDictionaryForAvx2<TKey, TValue>(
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

            ref var realBitMask = ref currentBitMask.avx2BitMask;

            if (version != dictionary._version)
            {
                ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumFailedVersion();
            }
            if (tolerantVersion != dictionary._tolerantVersion)
            {
                var newBitMask = GetMatchFullBitMaskForAvx2(controls, currentCtrlOffset).avx2BitMask;
                realBitMask = realBitMask.And(newBitMask);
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
                realBitMask = GetMatchFullBitMaskForAvx2(controls, currentCtrlOffset).avx2BitMask;
            }
        }
        /// <summary>
        /// 根据当前平台 SIMD 支持情况分派判断擦除某桶后是否可安全地将其控制字节置为 EMPTY。
        /// </summary>
        /// <param name="bucketMask">桶位掩码。</param>
        /// <param name="controls">控制字节数组。</param>
        /// <param name="index">待擦除桶的索引。</param>
        /// <returns>若可安全置为 EMPTY 返回 <c>true</c>；否则返回 <c>false</c>。</returns>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool DispatchIsEraseSafeToSetEmptyControlFlag(int bucketMask, byte[] controls, int index)
        {
            if (Avx2.IsSupported)
            {
                return IsEraseSafeToSetEmptyControlFlagForAvx2(bucketMask, controls, index);
            }
            else
            if (Sse2.IsSupported)
            {
                return IsEraseSafeToSetEmptyControlFlagForSse2(bucketMask, controls, index);
            }
            else
            {
                return IsEraseSafeToSetEmptyControlFlagForFallback(bucketMask, controls, index);
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe bool IsEraseSafeToSetEmptyControlFlagForAvx2(int bucketMask, byte[] controls, int index)
        {
            Debug.Assert(bucketMask == GetBucketMaskFromControlsLength(controls.Length));
            int indexBefore = unchecked((index - GROUP_WIDTH) & bucketMask);
            fixed (byte* ptr_before = &controls[indexBefore])
            fixed (byte* ptr = &controls[index])
            {
                var empty_before = Avx2Group.Load(ptr_before).MatchEmpty();
                var empty_after = Avx2Group.Load(ptr).MatchEmpty();
                return empty_before.LeadingZeros() + empty_after.TrailingZeros() < GROUP_WIDTH;
            }
        }
        /// <summary>
        /// 根据当前平台 SIMD 支持情况分派在字典中查找指定键对应的桶条目引用。
        /// </summary>
        /// <typeparam name="TKey">字典键类型。</typeparam>
        /// <typeparam name="TValue">字典值类型。</typeparam>
        /// <param name="dictionary">目标字典。</param>
        /// <param name="key">要查找的键。</param>
        /// <param name="hashOfKey">键的哈希值。</param>
        /// <returns>匹配条目的引用；若未找到则返回 <see cref="Unsafe.NullRef{T}"/>。</returns>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref SwissTable<TKey, TValue>.Entry DispatchFindBucketOfDictionary<TKey, TValue>(SwissTable<TKey, TValue> dictionary, TKey key, int hashOfKey)
        where TKey : notnull
        {
            if (Avx2.IsSupported)
            {
                return ref FindBucketOfDictionaryForAvx2(dictionary, key, hashOfKey);
            }
            else
            if (Sse2.IsSupported)
            {
                return ref FindBucketOfDictionaryForSse2(dictionary, key, hashOfKey);
            }
            else
            {
                return ref FindBucketOfDictionaryForFallback(dictionary, key, hashOfKey);
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe ref SwissTable<TKey, TValue>.Entry FindBucketOfDictionaryForAvx2<TKey, TValue>(SwissTable<TKey, TValue> dictionary, TKey key, int hash)
        where TKey : notnull
            => ref ProbeCoreFindBucketOfDictionary<Avx2Group, Avx2BitMask, TKey, TValue>(dictionary, key, hash);
        /// <summary>
        /// Find the index of given key, negative means not found.
        /// </summary>
        /// <typeparam name="TKey"></typeparam>
        /// <typeparam name="TValue"></typeparam>
        /// <param name="dictionary"></param>
        /// <param name="key"></param>
        /// <returns>
        /// negative return value means not found
        /// </returns>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int DispatchFindBucketIndexOfDictionary<TKey, TValue>(SwissTable<TKey, TValue> dictionary, TKey key)
    where TKey : notnull
        {
            if (Avx2.IsSupported)
            {
                return FindBucketIndexOfDictionaryForAvx2(dictionary, key);
            }
            else
            if (Sse2.IsSupported)
            {
                return FindBucketIndexOfDictionaryForSse2(dictionary, key);
            }
            else
            {
                return FindBucketIndexOfDictionaryForFallback(dictionary, key);
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe int FindBucketIndexOfDictionaryForAvx2<TKey, TValue>(SwissTable<TKey, TValue> dictionary, TKey key)
           where TKey : notnull
        {
            var controls = dictionary.rawTable._controls;
            var entries = dictionary.rawTable._entries;
            var bucketMask = dictionary.rawTable._bucket_mask;

            var hashComparer = dictionary._comparer;

            Debug.Assert(controls != null);

            var hash = hashComparer == null ? key.GetHashCode() : hashComparer.GetHashCode(key);
            var h2_hash = h2(hash);
            var targetGroup = Avx2Group.Create(h2_hash);
            var probeSeq = new ProbeSeq(hash, bucketMask);

            if (hashComparer == null)
            {
                if (typeof(TKey).IsValueType)
                {
                    fixed (byte* ptr = &controls[0])
                    {
                        while (true)
                        {
                            var group = Avx2Group.Load(ptr + probeSeq.pos);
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
                            var group = Avx2Group.Load(ptr + probeSeq.pos);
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
                        var group = Avx2Group.Load(ptr + probeSeq.pos);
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
        /// <summary>
        /// 根据当前平台 SIMD 支持情况分派将字典中所有键值对拷贝到目标数组。
        /// </summary>
        /// <typeparam name="TKey">字典键类型。</typeparam>
        /// <typeparam name="TValue">字典值类型。</typeparam>
        /// <param name="dictionary">源字典。</param>
        /// <param name="destArray">目标数组。</param>
        /// <param name="index">目标数组起始写入偏移。</param>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void DispatchCopyToArrayFromDictionaryWorker<TKey, TValue>(SwissTable<TKey, TValue> dictionary, KeyValuePair<TKey, TValue>[] destArray, int index)
            where TKey : notnull
        {
            if (Avx2.IsSupported)
            {
                CopyToArrayFromDictionaryWorkerForAvx2(dictionary, destArray, index);
            }
            else
            if (Sse2.IsSupported)
            {
                CopyToArrayFromDictionaryWorkerForSse2(dictionary, destArray, index);
            }
            else
            {
                CopyToArrayFromDictionaryWorkerForFallback(dictionary, destArray, index);
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe void CopyToArrayFromDictionaryWorkerForAvx2<TKey, TValue>(SwissTable<TKey, TValue> dictionary, KeyValuePair<TKey, TValue>[] destArray, int index)
            where TKey : notnull
        {
            int offset = 0;
            var controls = dictionary.rawTable._controls;
            var entries = dictionary.rawTable._entries;
            var buckets = entries?.Length ?? 0;

            Debug.Assert(controls != null);

            fixed (byte* ptr = &controls[0])
            {
                var bitMask = Avx2Group.Load(ptr).MatchFull();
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
                    bitMask = Avx2Group.Load(ptr + offset).MatchFull();
                }
            }
        }
        /// <summary>
        /// 根据当前平台 SIMD 支持情况分派查找给定哈希值在控制字节数组中可插入的槽位。
        /// </summary>
        /// <param name="hash">键的哈希值。</param>
        /// <param name="controls">控制字节数组。</param>
        /// <param name="bucketMask">桶位掩码。</param>
        /// <returns>可插入槽位的索引。</returns>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int DispatchFindInsertSlot(int hash, byte[] controls, int bucketMask)
        {
            if (Avx2.IsSupported)
            {
                return FindInsertSlotForAvx2(hash, controls, bucketMask);
            }
            else
            if (Sse2.IsSupported)
            {
                return FindInsertSlotForSse2(hash, controls, bucketMask);
            }
            else
            {
                return FindInsertSlotForFallback(hash, controls, bucketMask);
            }
        }
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe int FindInsertSlotForAvx2(int hash, byte[] controls, int bucketMask)
        {
            Debug.Assert(bucketMask == GetBucketMaskFromControlsLength(controls.Length));
            ProbeSeq probeSeq = new ProbeSeq(hash, bucketMask);
            fixed (byte* ptr = &controls[0])
            {
                while (true)
                {
                    // TODO: maybe we should lock even fix the whole loop.
                    // I am not sure which would be faster.
                    var bit = Avx2Group.Load(ptr + probeSeq.pos)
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
                        return Avx2Group.Load(ptr)
                            .MatchEmptyOrDeleted()
                            .LowestSetBitNonzero();
                    }
                    probeSeq.move_next();
                }
            }
        }
    }
}
