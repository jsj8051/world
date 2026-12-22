using System;
using System.Collections;
using System.Collections.Generic;

namespace World.Utils;

/// <summary>对外只提供值读取和连续扫描。外部草稿复制一次，独占缓冲区可直接移交。</summary>
public sealed class ReadOnlyColumn<T> : IReadOnlyList<T>
{
	readonly T[] _items;
	internal ReadOnlyColumn(T[] owned) => _items = owned ?? throw new ArgumentNullException(nameof(owned));
	public static ReadOnlyColumn<T> Empty { get; } = new(Array.Empty<T>());
	public int Length => _items.Length;
	public int Count => Length;
	public T this[int index] => _items[index];
	public ReadOnlySpan<T> AsSpan() => _items;
	internal bool Owns(T[] source) => ReferenceEquals(_items, source);
	public T[] ToArray() => (T[])_items.Clone();
	public ReadOnlySpan<T>.Enumerator GetEnumerator() => AsSpan().GetEnumerator();
	IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
	IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
}

public static class ReadOnlyColumn
{
	/// <summary>调用后原持有者不得再写入或对外传递数组。</summary>
	internal static ReadOnlyColumn<T> Own<T>(T[] owned) => new(owned);

	public static ReadOnlyColumn<T> Copy<T>(T[] source) =>
		new((T[])(source ?? throw new ArgumentNullException(nameof(source))).Clone());
}

/// <summary>嵌套列中的单行。用值类型避免为每行额外分配一个包装对象。</summary>
public readonly struct ReadOnlyRow<T> : IReadOnlyList<T>
{
	readonly T[] _items;
	internal ReadOnlyRow(T[] owned) => _items = owned ?? throw new ArgumentNullException(nameof(owned));
	public int Length => _items.Length;
	public int Count => Length;
	public T this[int index] => _items[index];
	public ReadOnlySpan<T> AsSpan() => _items;
	public ReadOnlySpan<T>.Enumerator GetEnumerator() => AsSpan().GetEnumerator();
	IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
	IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
}
