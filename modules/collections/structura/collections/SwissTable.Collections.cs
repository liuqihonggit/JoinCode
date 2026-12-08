namespace Structura.Collections
{
    public partial class SwissTable<TKey, TValue> where TKey : notnull
    {
        /// <summary>
        /// A helper class containing APIs exposed through <c>CollectionsMarshal</c>.
        /// These methods are relatively niche and only used in specific scenarios, so adding them in a separate type avoids
        /// the additional overhead on each <see cref="SwissTable{TKey, TValue}"/> instantiation, especially in AOT scenarios.
        /// </summary>
        public static class CollectionsMarshalHelper
        {
            /// <summary>
            /// 获取指定键对应值的引用，若键不存在则添加默认值并返回该引用。
            /// 镜像 <c>CollectionsMarshal.GetValueRefOrAddDefault</c> 的语义。
            /// </summary>
            /// <param name="dictionary">目标字典。</param>
            /// <param name="key">要查找或添加的键。</param>
            /// <param name="exists">键已存在时输出 <c>true</c>；新添加时输出 <c>false</c>。</param>
            /// <returns>键对应值的引用。</returns>

            public static ref TValue GetValueRefOrAddDefault(SwissTable<TKey, TValue> dictionary, TKey key, out bool exists)
            {
                // NOTE: this method is mirrored by SwissTable<TKey, TValue>.TryInsert above.
                // If you make any changes here, make sure to keep that version in sync as well.

                ref var bucket = ref dictionary.FindBucket(key);
                // replace
                if (!Unsafe.IsNullRef(ref bucket))
                {
                    exists = true;
                    return ref bucket.Value;
                }
                // insert new
                var hashCode = dictionary.GetHashCodeOfKey(key);
                // We can avoid growing the table once we have reached our load
                // factor if we are replacing a tombstone(Delete). This works since the
                // number of EMPTY slots does not change in this case.
                var index = dictionary.rawTable.find_insert_slot(hashCode);
                var old_ctrl = dictionary.rawTable._controls[index];
                if (dictionary.rawTable._growth_left == 0 && special_is_empty(old_ctrl))
                {
                    dictionary.EnsureCapacityWorker(dictionary.rawTable._count + 1);
                    index = dictionary.rawTable.find_insert_slot(hashCode);
                }
                Debug.Assert(dictionary.rawTable._entries != null);
                dictionary.rawTable.record_item_insert_at(index, old_ctrl, hashCode);
                dictionary.rawTable._entries[index].Key = key;
                dictionary.rawTable._entries[index].Value = default;
                dictionary._version++;
                exists = false;
                return ref dictionary.rawTable._entries[index].Value;
            }
        }

        /// <summary>
        /// object 契约不携带 TValue 的可空性（null 合法性已由 ThrowHelper 校验），
        /// 此处局部关闭可空分析完成强转，读取端由调用方按字典语义使用。
        /// </summary>
#nullable disable
        private static TValue CastFromObject(object value) => (TValue)value;
#nullable restore

        internal struct Entry
        {
            [AllowNull]
            internal TKey Key;
            [AllowNull]
            internal TValue Value;
        }

        // allocate and initialize when with real capacity
        // Note that the _entries might still not allocated
        // this means we do not want to use any existing data, including resize or use dictionary initialize
        // `realisticCapacity` is any positive number
        [SkipLocalsInit]
        private void InitializeInnerTable(int realisticCapacity)
        {
            if (realisticCapacity < 0)
            {
                ThrowHelper.ThrowArgumentOutOfRangeException(ExceptionArgument.capacity);
            }

            if (realisticCapacity == 0)
            {
                this.rawTable = NewEmptyInnerTable();
                return;
            }
            var idealCapacity = capacity_to_buckets(realisticCapacity);
            this.rawTable = NewInnerTableWithControlUninitialized(idealCapacity);
            Array.Fill(this.rawTable._controls, EMPTY);
        }

        // TODO: check whether we need NonRandomizedStringEqualityComparer
        // If we need rehash, we should learn from rust.
        // resize to 0 capaciry is a special simple case, Which is not handled here.
        private void Grow(int realisticCapacity)
        {
            Debug.Assert(this.rawTable._entries != null);
            var idealCapacity = capacity_to_buckets(realisticCapacity);
            GrowWorker(idealCapacity);
        }

        [SkipLocalsInit]
        private void GrowWorker(int idealEntryLength)
        {
            Debug.Assert(idealEntryLength >= rawTable._count);

            var newTable = NewInnerTableWithControlUninitialized(idealEntryLength);
            Array.Fill(newTable._controls, EMPTY);

            Debug.Assert(rawTable._entries != null);
            Debug.Assert(newTable._entries != null);
            Debug.Assert(newTable._count == 0);
            Debug.Assert(newTable._growth_left >= rawTable._count);

            // We can use a simple version of insert() here since:
            // - there are no DELETED entries.
            // - we know there is the same enough space in the table.
            byte[] oldCtrls = rawTable._controls;
            Entry[] oldEntries = rawTable._entries;
            Entry[] newEntries = newTable._entries;
            int length = rawTable._entries.Length;
            // TODO: Maybe we could use IBITMASK to accllerate
            for (int i = 0; i < length; i++)
            {
                if (is_full(oldCtrls[i]))
                {
                    var key = oldEntries[i].Key;
                    var hash = GetHashCodeOfKey(key);
                    var index = newTable.find_insert_slot(hash);
                    newTable.set_ctrl_h2(index, hash);
                    newEntries[index] = oldEntries[i];
                }
            }
            newTable._growth_left -= rawTable._count;
            newTable._count = rawTable._count;

            this.rawTable = newTable;
        }

        /// <summary>
        /// Ensures that the dictionary can hold up to 'capacity' entries without any further expansion of its backing storage
        /// </summary>
        public int EnsureCapacity(int capacity)
        {
            // "capacity" is `this._count + this._growth_left` in the new implementation
            if (capacity < 0)
            {
                ThrowHelper.ThrowArgumentOutOfRangeException(ExceptionArgument.capacity);
            }
            int currentCapacity = this.rawTable._count + this.rawTable._growth_left;
            if (currentCapacity >= capacity)
            {
                return currentCapacity;
            }

            EnsureCapacityWorker(capacity);

            return this.rawTable._count + this.rawTable._growth_left;
        }

        private void EnsureCapacityWorker(int capacity)
        {
            _version++;

            if (this.rawTable._entries == null)
            {
                this.InitializeInnerTable(capacity);
            }
            else
            {
                this.Grow(capacity);
            }
        }
        /// <summary>
        /// Sets the capacity of this dictionary to what it would be if it had been originally initialized with all its entries
        /// </summary>
        /// <remarks>
        /// This method can be used to minimize the memory overhead
        /// once it is known that no new elements will be added.
        ///
        /// To allocate minimum size storage array, execute the following statements:
        ///
        /// dictionary.Clear();
        /// dictionary.TrimExcess();
        /// </remarks>
        public void TrimExcess() => TrimExcess(Count);

        /// <summary>
        /// Sets the capacity of this dictionary to hold up 'capacity' entries without any further expansion of its backing storage
        /// </summary>
        /// <remarks>
        /// This method can be used to minimize the memory overhead
        /// once it is known that no new elements will be added.
        /// </remarks>
        public void TrimExcess(int capacity)
        {
            if (capacity < 0)
            {
                ThrowHelper.ThrowArgumentOutOfRangeException(ExceptionArgument.capacity);
            }

            if (capacity < Count)
            {
                ThrowHelper.ThrowArgumentOutOfRangeException(ExceptionArgument.capacity);
            }

            if (capacity == 0)
            {
                _version++;
                // TODO: No need to initialize if _entry is null.
                this.InitializeInnerTable(capacity);
                return;
            }

            var idealBuckets = capacity_to_buckets(capacity);

            _version++;
            this.GrowWorker(idealBuckets);
        }

        /// <summary>
        /// Creates a new empty hash table without allocating any memory, using the
        /// given allocator.
        ///
        /// In effect this returns a table with exactly 1 bucket. However we can
        /// leave the data pointer dangling since that bucket is never written to
        /// due to our load factor forcing us to always have at least 1 free bucket.
        /// </summary>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static RawTableInner NewEmptyInnerTable()
        {
            return new RawTableInner
            {
                _bucket_mask = 0,
                _controls = DispatchGetEmptyControls(),
                _entries = null,
                _growth_left = 0,
                _count = 0
            };
        }

        /// <summary>
        /// Allocates a new hash table with the given number of buckets.
        ///
        /// The control bytes are initialized with EMPTY.
        /// </summary>
        // unlike rust, we never cares about out of memory
        // TODO: Maybe ref to improve performance?
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static RawTableInner NewInnerTableWithControlUninitialized(int buckets)
        {
            Debug.Assert(BitOperations.IsPow2(buckets));
            return new RawTableInner
            {
                _bucket_mask = buckets - 1,
                _controls = new byte[buckets + GROUP_WIDTH],
                _entries = new Entry[buckets],
                _growth_left = bucket_mask_to_capacity(buckets - 1),
                _count = 0
            };
        }

        internal ref TValue FindValue(TKey key)
        {
            // TODO: We might choose to dulpcate here too just like FindBucketIndex, but not now.
            ref Entry bucket = ref FindBucket(key);
            if (Unsafe.IsNullRef(ref bucket))
            {
                return ref Unsafe.NullRef<TValue>();
            }
            return ref bucket.Value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ref Entry FindBucket(TKey key)
        {
            if (key == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.key);
            }
            var hash = GetHashCodeOfKey(key);
            return ref DispatchFindBucketOfDictionary(this, key, hash);
        }

        // Sometimes we need to reuse hash, do not calcualte it twice
        // the caller should check key is not null, for it should get hash first.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ref Entry FindBucket(TKey key, int hashOfKey)
        {
            return ref DispatchFindBucketOfDictionary(this, key, hashOfKey);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindBucketIndex(TKey key)
        {
            if (key == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.key);
            }
            return DispatchFindBucketIndexOfDictionary(this, key);
        }

        private TValue erase(int index)
        {
            // Attention, we could not just only set mark to `Deleted` to assume it is deleted, the reference is still here, and GC would not collect it.
            Debug.Assert(is_full(rawTable._controls[index]));
            Debug.Assert(rawTable._entries != null, "entries should be non-null");
            var isEraseSafeToSetEmptyControlFlag = DispatchIsEraseSafeToSetEmptyControlFlag(rawTable._bucket_mask, rawTable._controls, index);
            TValue res;
            byte ctrl;
            if (isEraseSafeToSetEmptyControlFlag)
            {
                ctrl = EMPTY;
                rawTable._growth_left += 1;
            }
            else
            {
                ctrl = DELETED;
            }

            this.rawTable.set_ctrl(index, ctrl);
            rawTable._count -= 1;

            res = this.rawTable._entries[index].Value;

            // TODO: maybe we could remove this branch to improve perf. Or maybe CLR has optimised this.
            if (RuntimeHelpers.IsReferenceOrContainsReferences<TKey>())
            {
                this.rawTable._entries[index].Key = default;
            }

            if (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>())
            {
                this.rawTable._entries[index].Value = default;
            }

            return res;
        }

        /// Returns the number of buckets needed to hold the given number of items,
        /// taking the maximum load factor into account.
        private static int capacity_to_buckets(int cap)
        {
            Debug.Assert(cap > 0);
            var capacity = (uint)cap;

            // For small tables we require at least 1 empty bucket so that lookups are
            // guaranteed to terminate if an element doesn't exist in the table.
            if (capacity < 8)
            {
                // We don't bother with a table size of 2 buckets since that can only
                // hold a single element. Instead we skip directly to a 4 bucket table
                // which can hold 3 elements.
                return (capacity < 4 ? 4 : 8);
            }

            // Otherwise require 1/8 buckets to be empty (87.5% load)
            //
            // Be careful when modifying this, calculate_layout relies on the
            // overflow check here.
            uint adjusted_capacity;
            switch (capacity)
            {
                // 0x01FFFFFF is the max value that would not overflow when *8
                case <= 0x01FFFFFF:
                    adjusted_capacity = unchecked(capacity * 8 / 7);
                    break;
                // 0x37FFFFFF is the max value that smaller than 0x0400_0000 after *8/7
                case <= 0x37FFFFFF:
                    return 0x4000_0000;
                default:
                    throw new Exception("capacity overflow");
            }

            // Any overflows will have been caught by the checked_mul. Also, any
            // rounding errors from the division above will be cleaned up by
            // next_power_of_two (which can't overflow because of the previous divison).
            return nextPowerOfTwo(adjusted_capacity);

            static int nextPowerOfTwo(uint num)
            {
                return (int)(0x01u << (32 - BitOperations.LeadingZeroCount(num)));
            }
        }

        /// Returns the maximum effective capacity for the given bucket mask, taking
        /// the maximum load factor into account.
        private static int bucket_mask_to_capacity(int bucket_mask)
        {
            if (bucket_mask < 8)
            {
                // For tables with 1/2/4/8 buckets, we always reserve one empty slot.
                // Keep in mind that the bucket mask is one less than the bucket count.
                return bucket_mask;
            }
            else
            {
                // For larger tables we reserve 12.5% of the slots as empty.
                return ((bucket_mask + 1) >> 3) * 7; // bucket_mask / 8 * 7, but it will generate a bit more complex for int, maybe we should use uint?
            }
        }
    }
}
