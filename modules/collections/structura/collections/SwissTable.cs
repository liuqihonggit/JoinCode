// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.



namespace Structura.Collections
{
    /// <summary>
    /// 高性能可变哈希表，基于开放寻址法与 SIMD 批量探测实现，类似 Rust hashbrown。
    /// 使用控制字节（control bytes）标记桶状态，并通过 SIMD 指令一次性探测整组桶以加速查找。
    /// </summary>
    /// <typeparam name="TKey">键类型，不可为 null。</typeparam>
    /// <typeparam name="TValue">值类型。</typeparam>
    [DebuggerDisplay("Count = {Count}")]
    public partial class SwissTable<TKey, TValue> : IDictionary<TKey, TValue>, IDictionary, IReadOnlyDictionary<TKey, TValue> where TKey : notnull
    {
        // Term define:
        //   Capacity: The maximum number of non-empty items that a hash table can hold before scaling. (come from `EnsureCapacity`)
        //   count: the real count of stored items
        //   growth_left: due to the existing of tombstone, non-empty does not mean there is indeed a value.
        //   bucket: `Entry` in the code, which could hold a key-value pair

        // capacity = count + grow_left
        // entries.Length = capacity + tombstone + left_by_load_factor

        // this contains all meaningfull data but _version and _comparer
        // Why comparer is not in inner table:
        // When resize(which is more common), we always need to allocate everything but comparer.
        // Only when construct from another collection, user could assign a new comparer, we decide to treat this situation as a edge case.
        internal struct RawTableInner
        {
            // Number of elements that can be inserted before we need to grow the table
            // This need to be calculated individually, for the tombstone("DELETE")
            internal int _growth_left;
            // TODO: If we could make _controls memory aligned(explicit memory layout or _dummy variable?), we could use load_align rather than load to speed up
            // TODO: maybe _controls could be Span and allocate memory from unmanaged memory?
            internal byte[] _controls;
            internal Entry[]? _entries;
            // number of real values stored in the map
            // `items` in rust
            internal int _count;
            internal int _bucket_mask;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal void set_ctrl_h2(int index, int hash)
            {
                set_ctrl(index, h2(hash));
            }

            /// Sets a control byte, and possibly also the replicated control byte at
            /// the end of the array.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal void set_ctrl(int index, byte ctrl)
            {
                // Replicate the first Group::WIDTH control bytes at the end of
                // the array without using a branch:
                // - If index >= Group::WIDTH then index == index2.
                // - Otherwise index2 == self.bucket_mask + 1 + index.
                //
                // The very last replicated control byte is never actually read because
                // we mask the initial index for unaligned loads, but we write it
                // anyways because it makes the set_ctrl implementation simpler.
                //
                // If there are fewer buckets than Group::WIDTH then this code will
                // replicate the buckets at the end of the trailing group. For example
                // with 2 buckets and a group size of 4, the control bytes will look
                // like this:
                //
                //     Real    |             Replicated
                // ---------------------------------------------
                // | [A] | [B] | [EMPTY] | [EMPTY] | [A] | [B] |
                // ---------------------------------------------
                var index2 = ((index - GROUP_WIDTH) & _bucket_mask) + GROUP_WIDTH;
                _controls[index] = ctrl;
                _controls[index2] = ctrl;
            }

            // always insert a new one
            // not check replace, caller should make sure
            internal int find_insert_slot(int hash)
            {
                return DispatchFindInsertSlot(hash, _controls, _bucket_mask);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal void record_item_insert_at(int index, byte old_ctrl, int hash)
            {
                _growth_left -= special_is_empty_with_int_return(old_ctrl);
                set_ctrl_h2(index, hash);
                _count += 1;
            }
        }

        internal IEqualityComparer<TKey>? _comparer;

        // Add/扩容/Clear 递增，Enumerator 检测到此变化立即抛 InvalidOperationException。
        internal int _version;

        // Remove 递增（不递增 _version）。Enumerator 检测到此变化时不抛异常，而是用 And 重算 BitMask 容忍并发删除。
        // 设计理由：Remove 不改变表结构（只设 tombstone），枚举器可通过 BitMask.And(新 BitMask) 安全地跳过已删条目。
        internal int _tolerantVersion;

        internal RawTableInner rawTable;

        /// <summary>
        /// 获取哈希表中实际存储的键值对数量。
        /// </summary>
        public int Count => this.rawTable._count;

        // The real space that the swisstable allocated
        // always be the power of 2
        // This means the upper bound is not Int32.MaxValue(0x7FFFF_FFFF), but 0x4000_0000
        // TODO: Should we throw an expection if user try to grow again when it has been largest?
        // This is hard(impossible?) to be larger, for the length of array is limited to 0x7FFFF_FFFF
        internal int _buckets => this.rawTable._bucket_mask + 1;

        /// <summary>
        /// 初始化一个空的 <see cref="SwissTable{TKey, TValue}"/> 实例，使用默认容量和默认相等比较器。
        /// </summary>
        public SwissTable() : this(0, null) { }

        /// <summary>
        /// 初始化一个具有指定初始容量的空 <see cref="SwissTable{TKey, TValue}"/> 实例，使用默认相等比较器。
        /// </summary>
        /// <param name="capacity">初始容量，哈希表在扩容前最多可容纳该数量的元素。</param>
        public SwissTable(int capacity) : this(capacity, null) { }

        /// <summary>
        /// 初始化一个空的 <see cref="SwissTable{TKey, TValue}"/> 实例，使用指定的相等比较器。
        /// </summary>
        /// <param name="comparer">用于键比较的相等比较器，为 null 时使用默认比较器。</param>
        public SwissTable(IEqualityComparer<TKey>? comparer) : this(0, comparer) { }

        /// <summary>
        /// 初始化一个具有指定初始容量和相等比较器的空 <see cref="SwissTable{TKey, TValue}"/> 实例。
        /// </summary>
        /// <param name="capacity">初始容量，哈希表在扩容前最多可容纳该数量的元素。</param>
        /// <param name="comparer">用于键比较的相等比较器，为 null 时使用默认比较器。</param>
        public SwissTable(int capacity, IEqualityComparer<TKey>? comparer)
        {
            InitializeInnerTable(capacity);

            InitializeComparer(comparer);
        }

        private void InitializeComparer(IEqualityComparer<TKey>? comparer)
        {
            if (comparer is not null && comparer != EqualityComparer<TKey>.Default)
            {
                this._comparer = comparer;
            }
        }

        /// <summary>
        /// 初始化一个新 <see cref="SwissTable{TKey, TValue}"/> 实例，包含从指定字典复制的所有键值对，使用默认相等比较器。
        /// </summary>
        /// <param name="dictionary">源字典，其元素将被复制到新实例中。</param>
        public SwissTable(IDictionary<TKey, TValue> dictionary) : this(dictionary, null) { }

        /// <summary>
        /// 初始化一个新 <see cref="SwissTable{TKey, TValue}"/> 实例，包含从指定字典复制的所有键值对，并使用指定的相等比较器。
        /// </summary>
        /// <param name="dictionary">源字典，其元素将被复制到新实例中。</param>
        /// <param name="comparer">用于键比较的相等比较器，为 null 时使用默认比较器。</param>
        public SwissTable(IDictionary<TKey, TValue> dictionary, IEqualityComparer<TKey>? comparer)
        {
            InitializeComparer(comparer);
            if (dictionary == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.dictionary);
            }

            CloneFromCollection(dictionary);
        }

        /// <summary>
        /// 初始化一个新 <see cref="SwissTable{TKey, TValue}"/> 实例，包含从指定集合复制的所有键值对，使用默认相等比较器。
        /// </summary>
        /// <param name="collection">源键值对集合，其元素将被复制到新实例中。</param>
        public SwissTable(IEnumerable<KeyValuePair<TKey, TValue>> collection) : this(collection, null) { }

        /// <summary>
        /// 初始化一个新 <see cref="SwissTable{TKey, TValue}"/> 实例，包含从指定集合复制的所有键值对，并使用指定的相等比较器。
        /// </summary>
        /// <param name="collection">源键值对集合，其元素将被复制到新实例中。</param>
        /// <param name="comparer">用于键比较的相等比较器，为 null 时使用默认比较器。</param>
        public SwissTable(IEnumerable<KeyValuePair<TKey, TValue>> collection, IEqualityComparer<TKey>? comparer)
        {
            InitializeComparer(comparer);
            if (collection == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.collection);
            }

            CloneFromCollection(collection);
        }

        /// <summary>
        /// 获取用于确定键相等性的 <see cref="IEqualityComparer{TKey}"/>。
        /// 若构造时未指定比较器，则返回 <see cref="EqualityComparer{T}"/> 的默认实例。
        /// </summary>
        public IEqualityComparer<TKey> Comparer
        {
            get
            {
                return _comparer ?? EqualityComparer<TKey>.Default;
            }
        }

        private void CloneFromCollection(IEnumerable<KeyValuePair<TKey, TValue>> collection)
        {
            // Initialize could be specified for Dicitonary, defer initialize

            // It is likely that the passed-in dictionary is SwissTable<TKey,TValue>. When this is the case,
            // avoid the enumerator allocation and overhead by looping through the entries array directly.
            // We only do this when dictionary is SwissTable<TKey,TValue> and not a subclass, to maintain
            // back-compat with subclasses that may have overridden the enumerator behavior.
            if (collection.GetType() == typeof(SwissTable<TKey, TValue>))
            {
                SwissTable<TKey, TValue> source = (SwissTable<TKey, TValue>)collection;
                CloneFromDictionary(source);
                return;
            }

            InitializeInnerTable((collection as ICollection<KeyValuePair<TKey, TValue>>)?.Count ?? 0);
            // Fallback path for IEnumerable that isn't a non-subclassed SwissTable<TKey,TValue>.
            foreach (KeyValuePair<TKey, TValue> pair in collection)
            {
                Add(pair.Key, pair.Value);
            }
        }

        private void CloneFromDictionary(SwissTable<TKey, TValue> source)
        {
            if (source.Count == 0)
            {
                // TODO: maybe just InitializeInnerTable(0)? could CLR optimsie this?
                this.rawTable = NewEmptyInnerTable();
                return;
            }

            var oldEntries = source.rawTable._entries;
            byte[] oldCtrls = source.rawTable._controls;

            Debug.Assert(oldEntries != null);

            this.rawTable = NewInnerTableWithControlUninitialized(source._buckets);

            if (this._comparer == source._comparer)
            {
                // here is why we initial non-empty innter-table with uninitialized array.
                Array.Copy(source.rawTable._controls, this.rawTable._controls, oldCtrls.Length);
                Debug.Assert(this.rawTable._entries != null);
                var newEntries = this.rawTable._entries;
                for (int i = 0; i < oldEntries.Length; i++)
                {
                    if (is_full(this.rawTable._controls[i]))
                    {
                        newEntries[i] = oldEntries[i];
                    }
                }
                this.rawTable._growth_left = bucket_mask_to_capacity(this.rawTable._bucket_mask) - source.rawTable._count;
                this.rawTable._count = source.rawTable._count;
                return;
            }

            Array.Fill(this.rawTable._controls, EMPTY);
            // TODO: Maybe we could use IBITMASK to accllerate
            for (int i = 0; i < oldEntries.Length; i++)
            {
                if (is_full(oldCtrls[i]))
                {
                    Add(oldEntries[i].Key, oldEntries[i].Value);
                }
            }
            return;
        }

        /// <summary>
        /// 将指定的键值对添加到哈希表中。若键已存在，则抛出异常。
        /// </summary>
        /// <param name="key">要添加的键，不可为 null。</param>
        /// <param name="value">要添加的值。</param>
        public void Add(TKey key, TValue value)
        {
            bool modified = TryInsert(key, value, InsertionBehavior.ThrowOnExisting);
            Debug.Assert(modified); // If there was an existing key and the Add failed, an exception will already have been thrown.
        }

        /// <summary>
        /// 确定哈希表是否包含指定的键。
        /// </summary>
        /// <param name="key">要查找的键，不可为 null。</param>
        /// <returns>若哈希表包含该键则返回 true，否则返回 false。</returns>
        public bool ContainsKey(TKey key) =>
            !Unsafe.IsNullRef(ref FindBucket(key));

        /// <summary>
        /// 确定哈希表是否包含指定的值。
        /// </summary>
        /// <param name="value">要查找的值。</param>
        /// <returns>若哈希表包含该值则返回 true，否则返回 false。</returns>
        public bool ContainsValue(TValue value)
        {
            // TODO: "inline" to get better performance
            foreach (var item in new ValueCollection(this))
            {
                if (EqualityComparer<TValue>.Default.Equals(item, value))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 从哈希表中移除具有指定键的元素。
        /// </summary>
        /// <param name="key">要移除的元素的键，不可为 null。</param>
        /// <returns>若成功移除元素则返回 true；若键不存在则返回 false。</returns>
        public bool Remove(TKey key)
        {
            // TODO: maybe need to duplicate most of code with `Remove(TKey key, out TValue value)` for performance issue, see C# old implementation
            if (key == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.key);
            }
            if (this.rawTable._entries != null)
            {
                var index = this.FindBucketIndex(key);
                if (index >= 0)
                {
                    this.erase(index);
                    _tolerantVersion++;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 从哈希表中移除具有指定键的元素，并通过输出参数返回被移除元素的值。
        /// </summary>
        /// <param name="key">要移除的元素的键，不可为 null。</param>
        /// <param name="value">当成功移除时，包含被移除元素的值；否则包含该类型的默认值。</param>
        /// <returns>若成功移除元素则返回 true；若键不存在则返回 false。</returns>
        public bool Remove(TKey key, [MaybeNullWhen(false)] out TValue value)
        {
            // TODO: maybe need to duplicate most of code with `Remove(TKey key, out TValue value)` for performance issue, see C# old implementation
            if (key == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.key);
            }
            if (this.rawTable._entries != null)
            {
                var index = this.FindBucketIndex(key);
                if (index >= 0)
                {
                    value = this.erase(index);
                    _tolerantVersion++;
                    return true;
                }
            }
            value = default;
            return false;
        }

        /// <summary>
        /// 尝试将指定的键值对添加到哈希表中。若键已存在则不修改现有元素。
        /// </summary>
        /// <param name="key">要添加的键，不可为 null。</param>
        /// <param name="value">要添加的值。</param>
        /// <returns>若键不存在且成功添加则返回 true；若键已存在则返回 false。</returns>
        public bool TryAdd(TKey key, TValue value) =>
            TryInsert(key, value, InsertionBehavior.None);

        private KeyCollection? _keys;
        /// <summary>
        /// 获取包含哈希表中所有键的 <see cref="KeyCollection"/>。
        /// </summary>
        public KeyCollection Keys => _keys ??= new KeyCollection(this);

        private ValueCollection? _values;
        /// <summary>
        /// 获取包含哈希表中所有值的 <see cref="ValueCollection"/>。
        /// </summary>
        public ValueCollection Values => _values ??= new ValueCollection(this);

        /// <summary>
        /// 获取或设置与指定键关联的值。获取时若键不存在则抛出 <see cref="KeyNotFoundException"/>；设置时若键已存在则覆盖原值，否则添加新键值对。
        /// </summary>
        /// <param name="key">要获取或设置的键，不可为 null。</param>
        /// <returns>与指定键关联的值。</returns>
        public TValue this[TKey key]
        {
            get
            {
                ref Entry entry = ref FindBucket(key);
                if (!Unsafe.IsNullRef(ref entry))
                {
                    return entry.Value;
                }

                ThrowHelper.ThrowKeyNotFoundException(key);
                return default;
            }
            set
            {
                bool modified = TryInsert(key, value, InsertionBehavior.OverwriteExisting);
                Debug.Assert(modified);
            }
        }

        /// <summary>
        /// 尝试获取与指定键关联的值。
        /// </summary>
        /// <param name="key">要查找的键，不可为 null。</param>
        /// <param name="value">当找到键时，包含关联的值；否则包含该类型的默认值。</param>
        /// <returns>若找到键则返回 true；否则返回 false。</returns>
        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
        {
            ref Entry entry = ref FindBucket(key);
            if (!Unsafe.IsNullRef(ref entry))
            {
                value = entry.Value;
                return true;
            }

            value = default;
            return false;
        }

        /// <summary>
        /// 从哈希表中移除所有键值对，将控制字节重置为空状态并清空条目数组。
        /// </summary>
        public void Clear()
        {
            int count = rawTable._count;
            if (count > 0)
            {
                Debug.Assert(rawTable._entries != null, "_entries should be non-null");

                Array.Fill(rawTable._controls, EMPTY);
                rawTable._count = 0;
                rawTable._growth_left = SwissTable<TKey, TValue>.bucket_mask_to_capacity(rawTable._bucket_mask);
                if (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>()
                    || RuntimeHelpers.IsReferenceOrContainsReferences<TKey>())
                {
                    Array.Clear(rawTable._entries);
                }
                _version++;
                _tolerantVersion++;
            }
        }

        private static bool IsCompatibleKey(object key)
        {
            if (key == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.key);
            }
            return key is TKey;
        }

        private void CopyTo(KeyValuePair<TKey, TValue>[] array, int index)
        {
            if (array == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.array);
            }

            if ((uint)index > (uint)array.Length)
            {
                ThrowHelper.ThrowIndexArgumentOutOfRange_NeedNonNegNumException();
            }

            if (array.Length - index < Count)
            {
                ThrowHelper.ThrowArgumentException(ExceptionResource.Arg_ArrayPlusOffTooSmall);
            }

            CopyToWorker(array, index);
        }

        // This method not check whether array and index, maybe the name should be CopyToUnsafe?
        private void CopyToWorker(KeyValuePair<TKey, TValue>[] array, int index)
        {
            // TODO: maybe we could fix the array then it might be safe to use load_align
            DispatchCopyToArrayFromDictionaryWorker(this, array, index);
        }

        #region IDictionary
        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => this;

        bool IDictionary.IsFixedSize => false;

        bool IDictionary.IsReadOnly => false;

        ICollection IDictionary.Keys => Keys;

        ICollection IDictionary.Values => Values;

        object? IDictionary.this[object key]
        {
            get
            {
                if (IsCompatibleKey(key))
                {
                    ref Entry entry = ref FindBucket((TKey)key);
                    if (!Unsafe.IsNullRef(ref entry))
                    {
                        return entry.Value;
                    }
                }

                return null;
            }
            set
            {
                if (key == null)
                {
                    ThrowHelper.ThrowArgumentNullException(ExceptionArgument.key);
                }
                ThrowHelper.IfNullAndNullsAreIllegalThenThrow<TValue>(value, ExceptionArgument.value);

                try
                {
                    TKey tempKey = (TKey)key;
                    try
                    {
                        this[tempKey] = CastFromObject(value);
                    }
                    catch (InvalidCastException)
                    {
                        ThrowHelper.ThrowWrongValueTypeArgumentException(value, typeof(TValue));
                    }
                }
                catch (InvalidCastException)
                {
                    ThrowHelper.ThrowWrongKeyTypeArgumentException(key, typeof(TKey));
                }
            }
        }

        void IDictionary.Add(object key, object? value)
        {
            if (key == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.key);
            }
            ThrowHelper.IfNullAndNullsAreIllegalThenThrow<TValue>(value, ExceptionArgument.value);

            try
            {
                TKey tempKey = (TKey)key;

                try
                {
                    Add(tempKey, CastFromObject(value));
                }
                catch (InvalidCastException)
                {
                    ThrowHelper.ThrowWrongValueTypeArgumentException(value, typeof(TValue));
                }
            }
            catch (InvalidCastException)
            {
                ThrowHelper.ThrowWrongKeyTypeArgumentException(key, typeof(TKey));
            }
        }

        bool IDictionary.Contains(object key)
        {
            if (IsCompatibleKey(key))
            {
                return ContainsKey((TKey)key);
            }

            return false;
        }

        IDictionaryEnumerator IDictionary.GetEnumerator() => new Enumerator(this, Enumerator.DictEntry);

        void IDictionary.Remove(object key)
        {
            if (IsCompatibleKey(key))
            {
                Remove((TKey)key);
            }
        }

        void ICollection.CopyTo(Array array, int index)
        {
            if (array == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.array);
            }

            if (array.Rank != 1)
            {
                ThrowHelper.ThrowArgumentException(ExceptionResource.Arg_RankMultiDimNotSupported);
            }

            if (array.GetLowerBound(0) != 0)
            {
                ThrowHelper.ThrowArgumentException(ExceptionResource.Arg_NonZeroLowerBound);
            }

            if ((uint)index > (uint)array.Length)
            {
                ThrowHelper.ThrowIndexArgumentOutOfRange_NeedNonNegNumException();
            }

            if (array.Length - index < Count)
            {
                ThrowHelper.ThrowArgumentException(ExceptionResource.Arg_ArrayPlusOffTooSmall);
            }

            if (array is KeyValuePair<TKey, TValue>[] pairs)
            {
                CopyToKvp(pairs, index);
            }
            else if (array is DictionaryEntry[] dictEntryArray)
            {
                CopyToDictEntry(dictEntryArray, index);
            }
            else
            {
                object?[]? objects = array as object?[];

                if (objects == null)
                {
                    ThrowHelper.ThrowArgumentException_Argument_InvalidArrayType();
                }

                CopyToObjectBox(objects, index);
            }
        }

        /// <summary>
        /// 将字典条目复制到 KeyValuePair 数组。纯函数:给定字典内容和目标数组,确定性地写入。
        /// </summary>
        internal void CopyToKvp(KeyValuePair<TKey, TValue>[] array, int index)
        {
            CopyToWorker(array, index);
        }

        /// <summary>
        /// 将字典条目复制到 DictionaryEntry 数组。纯函数:给定字典内容和目标数组,确定性地写入 DictionaryEntry。
        /// </summary>
        internal void CopyToDictEntry(DictionaryEntry[] array, int index)
        {
            foreach (var item in this)
            {
                array[index++] = new DictionaryEntry(item.Key, item.Value);
            }
        }

        /// <summary>
        /// 将字典条目装箱复制到 object 数组。纯函数:给定字典内容和目标数组,确定性地写入装箱的 KeyValuePair。
        /// </summary>
        internal void CopyToObjectBox(object?[] array, int index)
        {
            try
            {
                foreach (var item in this)
                {
                    array[index++] = new KeyValuePair<TKey, TValue>(item.Key, item.Value);
                }
            }
            catch (ArrayTypeMismatchException)
            {
                ThrowHelper.ThrowArgumentException_Argument_InvalidArrayType();
            }
        }
        #endregion

        #region IReadOnlyDictionary<TKey, TValue>
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;

        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
        #endregion

        #region IDictionary<TKey, TValue>
        ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
        ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
        #endregion

        #region ICollection<KeyValuePair<TKey, TValue>>
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;

        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> keyValuePair) =>
            Add(keyValuePair.Key, keyValuePair.Value);

        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> keyValuePair)
        {
            ref Entry bucket = ref FindBucket(keyValuePair.Key);
            if (!Unsafe.IsNullRef(ref bucket) && EqualityComparer<TValue>.Default.Equals(bucket.Value, keyValuePair.Value))
            {
                return true;
            }

            return false;
        }

        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int index) =>
            CopyTo(array, index);


        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> keyValuePair)
        {
            ref Entry bucket = ref FindBucket(keyValuePair.Key);
            if (!Unsafe.IsNullRef(ref bucket) && EqualityComparer<TValue>.Default.Equals(bucket.Value, keyValuePair.Value))
            {
                Remove(keyValuePair.Key);
                return true;
            }

            return false;
        }
        #endregion

        #region IEnumerable<KeyValuePair<TKey, TValue>>
        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() =>
            new Enumerator(this, Enumerator.KeyValuePair);
        #endregion

        #region IEnumerable
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this, Enumerator.KeyValuePair);
        #endregion

        /// <summary>
        /// 返回一个遍历哈希表中所有键值对的 <see cref="Enumerator"/>。
        /// </summary>
        /// <returns>可用于遍历哈希表的枚举器。</returns>
        public Enumerator GetEnumerator() => new Enumerator(this, Enumerator.KeyValuePair);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int GetHashCodeOfKey(TKey key)
        {
            return (this._comparer == null) ? key.GetHashCode() : this._comparer.GetHashCode(key);
        }

        /// <summary>
        /// The real implementation of any public insert behavior
        /// Do some extra work other than insert
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <param name="behavior"></param>
        /// <returns></returns>
        private bool TryInsert(TKey key, TValue value, InsertionBehavior behavior)
        {
            // NOTE: this method is mirrored in CollectionsMarshal.GetValueRefOrAddDefault below.
            // If you make any changes here, make sure to keep that version in sync as well.
            if (key == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.key);
            }
            var hashOfKey = this.GetHashCodeOfKey(key);
            ref var bucket = ref this.FindBucket(key, hashOfKey);
            // replace
            if (!Unsafe.IsNullRef(ref bucket))
            {
                return TryReplaceExisting(ref bucket, key, value, behavior);
            }
            InsertNewBucket(key, value, hashOfKey);
            return true;
        }

        /// <summary>
        /// 替换已存在键的值。纯决策函数:根据 <paramref name="behavior"/> 决定覆盖、抛异常或不操作。
        /// </summary>
        /// <param name="bucket">已找到的条目引用(非空)。</param>
        /// <param name="key">键(用于抛异常时报告)。</param>
        /// <param name="value">新值。</param>
        /// <param name="behavior">插入行为:OverwriteExisting 覆盖、ThrowOnExisting 抛异常、None 不操作。</param>
        /// <returns>OverwriteExisting 返回 true;None 返回 false;ThrowOnExisting 抛异常不返回。</returns>
        internal bool TryReplaceExisting(ref Entry bucket, TKey key, TValue value, InsertionBehavior behavior)
        {
            if (behavior == InsertionBehavior.OverwriteExisting)
            {
                bucket.Key = key;
                bucket.Value = value;
                return true;
            }
            if (behavior == InsertionBehavior.ThrowOnExisting)
            {
                ThrowHelper.ThrowAddingDuplicateWithKeyArgumentException(key);
            }
            // InsertionBehavior.None
            return false;
        }

        /// <summary>
        /// 在新桶位插入键值对。纯副作用函数:找到插入槽位、必要时扩容、记录插入、写入条目。
        /// </summary>
        /// <param name="key">键。</param>
        /// <param name="value">值。</param>
        /// <param name="hashOfKey">键的哈希值。</param>
        internal void InsertNewBucket(TKey key, TValue value, int hashOfKey)
        {
            // We can avoid growing the table once we have reached our load
            // factor if we are replacing a tombstone(Delete). This works since the
            // number of EMPTY slots does not change in this case.
            var index = this.rawTable.find_insert_slot(hashOfKey);
            var old_ctrl = rawTable._controls[index];
            if (this.rawTable._growth_left == 0 && special_is_empty(old_ctrl))
            {
                this.EnsureCapacityWorker(this.rawTable._count + 1);
                index = this.rawTable.find_insert_slot(hashOfKey);
            }
            Debug.Assert(rawTable._entries != null);
            this.rawTable.record_item_insert_at(index, old_ctrl, hashOfKey);
            ref var targetEntry = ref this.rawTable._entries[index];
            targetEntry.Key = key;
            targetEntry.Value = value;
            _version++;
        }
    }
}
