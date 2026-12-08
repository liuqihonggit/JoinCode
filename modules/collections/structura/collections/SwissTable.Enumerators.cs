namespace Structura.Collections
{
    public partial class SwissTable<TKey, TValue> where TKey : notnull
    {
        /// <summary>
        /// 遍历 <see cref="SwissTable{TKey, TValue}"/> 中所有键值对的枚举器结构。
        /// 通过控制字节位掩码与 SIMD 批量探测加速遍历过程。
        /// </summary>
        public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>, IDictionaryEnumerator
        {
            private readonly SwissTable<TKey, TValue> _dictionary;
            private readonly int _version;
            private readonly int _tolerantVersion;
            private KeyValuePair<TKey, TValue> _current;
            private BitMaskUnion _currentBitMask;
            internal int _currentCtrlOffset;
            private readonly int _getEnumeratorRetType;
            private bool _isValid; // valid when _current has correct value.
            internal const int DictEntry = 1;
            internal const int KeyValuePair = 2;

            internal Enumerator(SwissTable<TKey, TValue> dictionary, int getEnumeratorRetType)
            {
                _dictionary = dictionary;
                _version = dictionary._version;
                _tolerantVersion = dictionary._tolerantVersion;
                _getEnumeratorRetType = getEnumeratorRetType;
                _current = default;
                _currentCtrlOffset = 0;
                _isValid = false;
                _currentBitMask = DispatchGetMatchFullBitMask(_dictionary.rawTable._controls, 0);
            }

            #region IDictionaryEnumerator
            DictionaryEntry IDictionaryEnumerator.Entry
            {
                get
                {
                    if (!_isValid)
                    {
                        ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumOpCantHappen();
                    }
                    Debug.Assert(_current.Key != null);
                    return new DictionaryEntry(_current.Key, _current.Value);
                }
            }

            object IDictionaryEnumerator.Key
            {
                get
                {
                    if (!_isValid)
                    {
                        ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumOpCantHappen();
                    }
                    Debug.Assert(_current.Key != null);
                    return _current.Key;
                }
            }

            object? IDictionaryEnumerator.Value
            {
                get
                {
                    if (!_isValid)
                    {
                        ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumOpCantHappen();
                    }
                    return _current.Value;
                }
            }
            #endregion

            #region IEnumerator<KeyValuePair<TKey, TValue>>
            /// <summary>
            /// 获取枚举器当前指向的键值对。
            /// </summary>
            public KeyValuePair<TKey, TValue> Current => this._current;

            object? IEnumerator.Current
            {
                get
                {
                    if (!_isValid)
                    {
                        ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumOpCantHappen();
                    }

                    Debug.Assert(_current.Key != null);

                    if (_getEnumeratorRetType == DictEntry)
                    {
                        return new DictionaryEntry(_current.Key, _current.Value);
                    }

                    return new KeyValuePair<TKey, TValue>(_current.Key, _current.Value);
                }
            }

            /// <summary>
            /// 释放枚举器占用的资源。本枚举器无托管或非托管资源需要释放，方法体为空。
            /// </summary>
            public void Dispose() { }

            /// <summary>
            /// 将枚举器推进到哈希表的下一个元素。
            /// </summary>
            /// <returns>若成功推进到下一个元素则返回 true；若已遍历到末尾则返回 false。</returns>
            public bool MoveNext()
            {
                ref var entry = ref DispatchMoveNextDictionary(_version, _tolerantVersion, _dictionary, ref _currentCtrlOffset, ref _currentBitMask);
                if (!Unsafe.IsNullRef(ref entry))
                {
                    _isValid = true;
                    _current = new KeyValuePair<TKey, TValue>(entry.Key, entry.Value);
                    return true;
                }
                else
                {
                    this._current = default;
                    _isValid = false;
                    return false;
                }
            }
            void IEnumerator.Reset()
            {
                if (_version != _dictionary._version)
                {
                    ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumFailedVersion();
                }
                _current = default;
                _currentCtrlOffset = 0;
                _isValid = false;
                _currentBitMask = DispatchGetMatchFullBitMask(_dictionary.rawTable._controls, 0);
            }
            #endregion
        }

        /// <summary>
        /// 表示 <see cref="SwissTable{TKey, TValue}"/> 中键的集合，不包含重复元素。
        /// 本集合为关联哈希表的实时视图，对哈希表的修改会立即反映到本集合中。
        /// </summary>
        [DebuggerDisplay("Count = {Count}")]
        public sealed class KeyCollection : ICollection<TKey>, ICollection, IReadOnlyCollection<TKey>
        {
            private readonly SwissTable<TKey, TValue> _dictionary;

            /// <summary>
            /// 初始化 <see cref="KeyCollection"/> 的新实例，作为指定哈希表的键视图。
            /// </summary>
            /// <param name="dictionary">关联的哈希表，不可为 null。</param>
            public KeyCollection(SwissTable<TKey, TValue> dictionary)
            {
                if (dictionary == null)
                {
                    ThrowHelper.ThrowArgumentNullException(ExceptionArgument.dictionary);
                }

                _dictionary = dictionary;
            }

            /// <summary>
            /// 返回一个遍历键集合的 <see cref="Enumerator"/>。
            /// </summary>
            /// <returns>可用于遍历键集合的枚举器。</returns>
            public Enumerator GetEnumerator() => new Enumerator(_dictionary);

            /// <summary>
            /// 从指定索引开始，将键集合的元素复制到目标数组。
            /// </summary>
            /// <param name="array">目标数组，不可为 null。</param>
            /// <param name="index">目标数组中开始写入的零起始索引。</param>
            public void CopyTo(TKey[] array, int index)
            {
                if (array == null)
                {
                    ThrowHelper.ThrowArgumentNullException(ExceptionArgument.array);
                }

                Debug.Assert(array != null);

                if (index < 0 || index > array.Length)
                {
                    ThrowHelper.ThrowIndexArgumentOutOfRange_NeedNonNegNumException();
                }

                if (array.Length - index < _dictionary.Count)
                {
                    ThrowHelper.ThrowArgumentException(ExceptionResource.Arg_ArrayPlusOffTooSmall);
                }
                // TODO: we might also use SIMD to pass through the control bytes, which would provide better performance for spare situation.
                foreach (var item in this)
                {
                    array[index++] = item;
                }
            }

            /// <summary>
            /// 获取键集合中包含的键数量。
            /// </summary>
            public int Count => _dictionary.Count;

            bool ICollection<TKey>.IsReadOnly => true;

            void ICollection<TKey>.Add(TKey item) =>
                ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_KeyCollectionSet);

            void ICollection<TKey>.Clear() =>
                ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_KeyCollectionSet);

            bool ICollection<TKey>.Contains(TKey item) =>
                _dictionary.ContainsKey(item);

            bool ICollection<TKey>.Remove(TKey item)
            {
                ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_KeyCollectionSet);
                return false;
            }

            IEnumerator<TKey> IEnumerable<TKey>.GetEnumerator() => new Enumerator(_dictionary);

            IEnumerator IEnumerable.GetEnumerator() => new Enumerator(_dictionary);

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

                if (array.Length - index < _dictionary.Count)
                {
                    ThrowHelper.ThrowArgumentException(ExceptionResource.Arg_ArrayPlusOffTooSmall);
                }

                if (array is TKey[] keys)
                {
                    CopyTo(keys, index);
                }
                else
                {
                    object?[]? objects = array as object?[];

                    if (objects == null)
                    {
                        ThrowHelper.ThrowArgumentException_Argument_InvalidArrayType();
                    }

                    try
                    {
                        foreach (var item in this)
                        {
                            objects[index++] = item;
                        }
                    }
                    catch (ArrayTypeMismatchException)
                    {
                        ThrowHelper.ThrowArgumentException_Argument_InvalidArrayType();
                    }
                }
            }

            bool ICollection.IsSynchronized => false;

            object ICollection.SyncRoot => ((ICollection)_dictionary).SyncRoot;

            /// <summary>
            /// 遍历 <see cref="KeyCollection"/> 中所有键的枚举器结构。
            /// 通过控制字节位掩码与 SIMD 批量探测加速遍历过程。
            /// </summary>
            public struct Enumerator : IEnumerator<TKey>, IEnumerator
            {
                private readonly SwissTable<TKey, TValue> _dictionary;
                private readonly int _version;
                private readonly int _tolerantVersion;
                private BitMaskUnion _currentBitMask;
                internal int _currentCtrlOffset;
                private bool _isValid; // valid when _current has correct value.
                [AllowNull]
                private TKey _current;

                internal Enumerator(SwissTable<TKey, TValue> dictionary)
                {
                    _dictionary = dictionary;
                    _version = dictionary._version;
                    _tolerantVersion = dictionary._tolerantVersion;
                    _current = default;
                    _currentCtrlOffset = 0;
                    _isValid = false;
                    _currentBitMask = DispatchGetMatchFullBitMask(_dictionary.rawTable._controls, 0);
                }

                /// <summary>
                /// 释放枚举器占用的资源。本枚举器无托管或非托管资源需要释放，方法体为空。
                /// </summary>
                public void Dispose() { }

                /// <summary>
                /// 将枚举器推进到键集合的下一个元素。
                /// </summary>
                /// <returns>若成功推进到下一个元素则返回 true；若已遍历到末尾则返回 false。</returns>
                public bool MoveNext()
                {
                    ref var entry = ref DispatchMoveNextDictionary(_version, _tolerantVersion, _dictionary, ref _currentCtrlOffset, ref _currentBitMask);
                    if (!Unsafe.IsNullRef(ref entry))
                    {
                        _isValid = true;
                        _current = entry.Key;
                        return true;
                    }
                    else
                    {
                        this._current = default;
                        _isValid = false;
                        return false;
                    }
                }

                /// <summary>
                /// 获取枚举器当前指向的键。
                /// </summary>

                public TKey Current => _current;

                object? IEnumerator.Current
                {
                    get
                    {
                        if (!_isValid)
                        {
                            ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumOpCantHappen();
                        }

                        return _current;
                    }
                }

                void IEnumerator.Reset()
                {
                    if (_version != _dictionary._version)
                    {
                        ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumFailedVersion();
                    }

                    _current = default;
                    _currentCtrlOffset = 0;
                    _isValid = false;
                    _currentBitMask = DispatchGetMatchFullBitMask(_dictionary.rawTable._controls, 0);
                }
            }
        }

        /// <summary>
        /// 表示 <see cref="SwissTable{TKey, TValue}"/> 中值的集合，可能包含重复元素。
        /// 本集合为关联哈希表的实时视图，对哈希表的修改会立即反映到本集合中。
        /// </summary>
        [DebuggerDisplay("Count = {Count}")]
        public sealed class ValueCollection : ICollection<TValue>, ICollection, IReadOnlyCollection<TValue>
        {
            private readonly SwissTable<TKey, TValue> _dictionary;

            /// <summary>
            /// 初始化 <see cref="ValueCollection"/> 的新实例，作为指定哈希表的值视图。
            /// </summary>
            /// <param name="dictionary">关联的哈希表，不可为 null。</param>
            public ValueCollection(SwissTable<TKey, TValue> dictionary)
            {
                if (dictionary == null)
                {
                    ThrowHelper.ThrowArgumentNullException(ExceptionArgument.dictionary);
                }

                _dictionary = dictionary;
            }

            /// <summary>
            /// 返回一个遍历值集合的 <see cref="Enumerator"/>。
            /// </summary>
            /// <returns>可用于遍历值集合的枚举器。</returns>
            public Enumerator GetEnumerator() => new Enumerator(_dictionary);

            /// <summary>
            /// 从指定索引开始，将值集合的元素复制到目标数组。
            /// </summary>
            /// <param name="array">目标数组，不可为 null。</param>
            /// <param name="index">目标数组中开始写入的零起始索引。</param>
            public void CopyTo(TValue[] array, int index)
            {
                if (array == null)
                {
                    ThrowHelper.ThrowArgumentNullException(ExceptionArgument.array);
                }

                if ((uint)index > array.Length)
                {
                    ThrowHelper.ThrowIndexArgumentOutOfRange_NeedNonNegNumException();
                }

                if (array.Length - index < _dictionary.Count)
                {
                    ThrowHelper.ThrowArgumentException(ExceptionResource.Arg_ArrayPlusOffTooSmall);
                }

                foreach (var item in this)
                {
                    array[index++] = item;
                }
            }

            /// <summary>
            /// 获取值集合中包含的值数量。
            /// </summary>
            public int Count => _dictionary.Count;

            bool ICollection<TValue>.IsReadOnly => true;

            void ICollection<TValue>.Add(TValue item) =>
                ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_ValueCollectionSet);

            bool ICollection<TValue>.Remove(TValue item)
            {
                ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_ValueCollectionSet);
                return false;
            }

            void ICollection<TValue>.Clear() =>
                ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_ValueCollectionSet);

            bool ICollection<TValue>.Contains(TValue item) => _dictionary.ContainsValue(item);

            IEnumerator<TValue> IEnumerable<TValue>.GetEnumerator() => new Enumerator(_dictionary);

            IEnumerator IEnumerable.GetEnumerator() => new Enumerator(_dictionary);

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

                if (array.Length - index < _dictionary.Count)
                {
                    ThrowHelper.ThrowArgumentException(ExceptionResource.Arg_ArrayPlusOffTooSmall);
                }

                if (array is TValue[] values)
                {
                    CopyTo(values, index);
                }
                else
                {
                    object?[]? objects = array as object?[];

                    if (objects == null)
                    {
                        ThrowHelper.ThrowArgumentException_Argument_InvalidArrayType();
                    }

                    try
                    {
                        foreach (var item in this)
                        {
                            objects[index++] = item;
                        }
                    }
                    catch (ArrayTypeMismatchException)
                    {
                        ThrowHelper.ThrowArgumentException_Argument_InvalidArrayType();
                    }
                }
            }

            bool ICollection.IsSynchronized => false;

            object ICollection.SyncRoot => ((ICollection)_dictionary).SyncRoot;

            /// <summary>
            /// 遍历 <see cref="ValueCollection"/> 中所有值的枚举器结构。
            /// 通过控制字节位掩码与 SIMD 批量探测加速遍历过程。
            /// </summary>
            public struct Enumerator : IEnumerator<TValue>, IEnumerator
            {
                private readonly SwissTable<TKey, TValue> _dictionary;
                private readonly int _version;
                private readonly int _tolerantVersion;
                private BitMaskUnion _currentBitMask;
                internal int _currentCtrlOffset;
                private bool _isValid; // valid when _current has correct value.
                [AllowNull]
                private TValue _current;

                internal Enumerator(SwissTable<TKey, TValue> dictionary)
                {
                    _dictionary = dictionary;
                    _version = dictionary._version;
                    _tolerantVersion = dictionary._tolerantVersion;
                    _current = default;
                    _currentCtrlOffset = 0;
                    _isValid = false;
                    _currentBitMask = DispatchGetMatchFullBitMask(_dictionary.rawTable._controls, 0);
                }

                /// <summary>
                /// 释放枚举器占用的资源。本枚举器无托管或非托管资源需要释放，方法体为空。
                /// </summary>
                public void Dispose() { }

                /// <summary>
                /// 将枚举器推进到值集合的下一个元素。
                /// </summary>
                /// <returns>若成功推进到下一个元素则返回 true；若已遍历到末尾则返回 false。</returns>
                public bool MoveNext()
                {
                    ref var entry = ref DispatchMoveNextDictionary(_version, _tolerantVersion, _dictionary, ref _currentCtrlOffset, ref _currentBitMask);
                    if (!Unsafe.IsNullRef(ref entry))
                    {
                        _isValid = true;
                        _current = entry.Value;
                        return true;
                    }
                    else
                    {
                        this._current = default;
                        _isValid = false;
                        return false;
                    }
                }

                /// <summary>
                /// 获取枚举器当前指向的值。
                /// </summary>

                public TValue Current => _current;

                object? IEnumerator.Current
                {
                    get
                    {
                        if (!_isValid)
                        {
                            ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumOpCantHappen();
                        }

                        return _current;
                    }
                }

                void IEnumerator.Reset()
                {
                    if (_version != _dictionary._version)
                    {
                        ThrowHelper.ThrowInvalidOperationException_InvalidOperation_EnumFailedVersion();
                    }

                    _current = default;
                    _currentCtrlOffset = 0;
                    _isValid = false;
                    _currentBitMask = DispatchGetMatchFullBitMask(_dictionary.rawTable._controls, 0);
                }
            }
        }
    }
}
