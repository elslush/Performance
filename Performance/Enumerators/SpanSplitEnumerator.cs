using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Performance.Enumerators;

///
/// <summary>
/// A lightweight, allocation-free enumerator that splits a <see cref="ReadOnlySpan{T}"/>
/// by a single-element separator and yields each segment as a <see cref="ReadOnlySpan{T}"/>.
/// </summary>
/// <typeparam name="T">
/// Element type of the span. Must implement <see cref="IEquatable{T}"/> so
/// <see cref="MemoryExtensions.IndexOf"/> can locate the separator.
/// </typeparam>
/// <remarks>
/// <para>
/// - This is a <c>ref struct</c>; it lives on the stack and cannot be boxed, captured,
///   stored in fields on reference types, or used across async/yield boundaries.
/// </para>
/// <para>
/// - Matches the "enumerator pattern" (<c>GetEnumerator</c>, <c>MoveNext</c>, <c>Current</c>)
///   so it can be used directly in <c>foreach</c> without allocations.
/// </para>
/// <para>
/// - Consecutive separators yield empty segments. A trailing separator yields a final
///   empty segment. An empty input yields a single empty segment—consistent with many
///   split semantics.
/// </para>
/// <para>
/// - Time complexity: O(n). Separators far apart are found with <see cref="MemoryExtensions.IndexOf"/>. When one
///   follows closely, the next 64 elements are searched at once, for the element types of one or two bytes that
///   text and protocols use. Many short segments then cost far less than one search each.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// ReadOnlySpan&lt;char&gt; s = "a,,b,".AsSpan();
/// foreach (var part in new SpanSplitEnumerator&lt;char&gt;(s, ','))
/// {
///     // parts: "a"  ""  "b"  ""
/// }
/// </code>
/// </example>
///
public ref struct SpanSplitEnumerator<T> where T : IEquatable<T>
{
    private readonly ReadOnlySpan<T> _span;
    private Separator _separator;
    private SegmentScanner _scanner;

    /// <summary>
    /// Initializes a new enumerator over <paramref name="span"/> splitting by <paramref name="separator"/>.
    /// </summary>
    public SpanSplitEnumerator(ReadOnlySpan<T> span, T separator)
    {
        // Clears everything at once. Clearing the scanner on its own takes several small writes, and the copy that
        // foreach makes right afterwards would have to wait for them, longer than it takes to split a short text.
        this = default;
        _span = span;
        _separator = new Separator(separator);
    }

    /// <summary>
    /// The current segment produced by the most recent call to <see cref="MoveNext"/>.
    /// </summary>
    public ReadOnlySpan<T> Current { get; private set; }

    /// <summary>
    /// Returns the enumerator itself. Required for <c>foreach</c> pattern.
    /// </summary>
    public readonly SpanSplitEnumerator<T> GetEnumerator() => this;

    /// <summary>
    /// Advances to the next segment. Returns <c>true</c> if a segment is available;
    /// otherwise <c>false</c>.
    /// </summary>
    public bool MoveNext()
    {
        if (!_scanner.MoveNext(_span, ref _separator, out int start, out int end)) return false;

        Current = _span[start..end];
        return true;
    }

    private readonly struct Separator(T separator) : ISeparators<T>
    {
        public bool PrepareBlocks() => Block.IsText<T>();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong Read(ReadOnlySpan<T> text, int start) => Block.Read(text, start, new Reader(separator)).Separators;

        public int IndexIn(ReadOnlySpan<T> text) => text.IndexOf(separator);
    }

    private struct Reader(T separator) : IBlockReader<T>
    {
        public ulong Separators;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(T element, int position)
        {
            if (element.Equals(separator)) Separators |= 1UL << position;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(ReadOnlySpan<T> elements, int position) => Separators |= Block.Place(Find(elements), position);

        /// <summary>Sets all bits of each byte whose element is the separator.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly Vector128<byte> Find(ReadOnlySpan<T> elements)
        {
            if (Unsafe.SizeOf<T>() == sizeof(byte))
            {
                return Vector128.Equals(Vector128.Create(Block.As<T, byte>(elements)), Vector128.Create(Unsafe.BitCast<T, byte>(separator)));
            }

            var units = Block.As<T, ushort>(elements);
            var wanted = Vector128.Create(Unsafe.BitCast<T, ushort>(separator));
            return Vector128.Narrow(
                Vector128.Equals(Vector128.Create(units), wanted),
                Vector128.Equals(Vector128.Create(units[Vector128<ushort>.Count..]), wanted));
        }
    }
}
