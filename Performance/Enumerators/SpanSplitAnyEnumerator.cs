using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Performance.Enumerators;

/// <summary>
/// Splits a span on any of several separators without allocating, and yields each segment as a slice of the
/// input. Like <see cref="SpanSplitEnumerator{T}"/>, which is faster for a single separator.
/// </summary>
/// <remarks>
/// <para>
/// Consecutive separators yield empty segments, and so does one at the start or end. An empty input yields a
/// single empty segment. Without any separators, the whole input is one segment.
/// </para>
/// <para>
/// When separators are close together and all of them are ASCII, 64 elements are classified at once, and more
/// separators do not make that slower. Otherwise each one is searched for.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// foreach (var part in new SpanSplitAnyEnumerator&lt;char&gt;("a,b;c|d", ",;|"))
/// {
///     // parts: "a", "b", "c", "d"
/// }
/// </code>
/// </example>
/// <typeparam name="T">Element type of the span.</typeparam>
public ref struct SpanSplitAnyEnumerator<T> where T : IEquatable<T>
{
    private readonly ReadOnlySpan<T> _span;
    private Separators _separators;
    private SegmentScanner _scanner;

    /// <summary>
    /// Creates an enumerator over <paramref name="span"/> that splits on each of <paramref name="separators"/>.
    /// </summary>
    public SpanSplitAnyEnumerator(ReadOnlySpan<T> span, ReadOnlySpan<T> separators)
    {
        // Clears everything at once. Clearing the scanner on its own takes several small writes, and the copy that
        // foreach makes right afterwards would have to wait for them, longer than it takes to split a short text.
        this = default;
        _span = span;
        _separators = new Separators(separators);
    }

    /// <summary>The current segment produced by the last successful <see cref="MoveNext"/>.</summary>
    public ReadOnlySpan<T> Current { get; private set; }

    /// <summary>Returns the enumerator itself (required for <c>foreach</c> pattern).</summary>
    public readonly SpanSplitAnyEnumerator<T> GetEnumerator() => this;

    /// <summary>
    /// Advances to the next segment. Returns <c>true</c> and sets <see cref="Current"/> if there is one; otherwise <c>false</c>.
    /// </summary>
    public bool MoveNext()
    {
        if (!_scanner.MoveNext(_span, ref _separators, out int start, out int end)) return false;

        Current = _span[start..end];
        return true;
    }

    private ref struct Separators(ReadOnlySpan<T> values) : ISeparators<T>
    {
        private readonly ReadOnlySpan<T> _values = values;

        // For each low half of a byte, one bit per high half that makes it a separator. ASCII has 8 high halves,
        // so any set of ASCII characters fits.
        private Vector128<byte> _highHalves;

        private bool _isPrepared;

        public bool PrepareBlocks()
        {
            if (_isPrepared) return true;
            if (!Block.IsText<T>()) return false;

            Span<byte> highHalves = stackalloc byte[Vector128<byte>.Count];
            highHalves.Clear();
            foreach (T value in _values)
            {
                int code = Unsafe.SizeOf<T>() == sizeof(byte) ? Unsafe.BitCast<T, byte>(value) : Unsafe.BitCast<T, ushort>(value);
                if (code > 0x7F) return false;
                highHalves[code & 0xF] |= (byte)(1 << (code >> 4));
            }
            _highHalves = Vector128.Create(highHalves);
            _isPrepared = true;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ulong Read(ReadOnlySpan<T> text, int start) => Block.Read(text, start, new Reader(_values, _highHalves)).Found;

        public readonly int IndexIn(ReadOnlySpan<T> text) => text.IndexOfAny(_values);
    }

    private ref struct Reader(ReadOnlySpan<T> values, Vector128<byte> highHalves) : IBlockReader<T>
    {
        private readonly ReadOnlySpan<T> _values = values;

        public ulong Found;

        public void Read(T element, int position)
        {
            if (_values.Contains(element)) Found |= 1UL << position;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(ReadOnlySpan<T> elements, int position) => Found |= Block.Place(Find(elements), position);

        /// <summary>Sets all bits of each byte whose element is a separator.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly Vector128<byte> Find(ReadOnlySpan<T> elements)
        {
            Vector128<byte> characters;
            if (Unsafe.SizeOf<T>() == sizeof(byte))
            {
                characters = Vector128.Create(Block.As<T, byte>(elements));
            }
            else
            {
                // Characters above 0xFF become 0xFF, which is not ASCII either.
                var units = Block.As<T, ushort>(elements);
                characters = Vector128.NarrowWithSaturation(Vector128.Create(units), Vector128.Create(units[Vector128<ushort>.Count..]));
            }

            // Look up the low half of each character, and in the answer the bit of its high half. The second
            // table has no bits for the high halves outside ASCII. Every index is below 16.
            var highBits = Vector128.Create((byte)1, 2, 4, 8, 16, 32, 64, 128, 0, 0, 0, 0, 0, 0, 0, 0);
            var allowed = Vector128.ShuffleNative(highHalves, characters & Vector128.Create((byte)0xF));
            var actual = Vector128.ShuffleNative(highBits, characters >>> 4);
            return ~Vector128.Equals(allowed & actual, Vector128<byte>.Zero);
        }
    }
}
