using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Performance.Enumerators;

/// <summary>
/// Reads the fields of CSV text (RFC 4180) without allocating, from UTF-8 bytes or from characters. Yields each
/// field as a slice of the input, without the quotes around it.
/// </summary>
/// <typeparam name="T">
/// <see cref="byte"/> or <see cref="char"/>. The constructor throws <see cref="NotSupportedException"/> for other types.
/// </typeparam>
/// <remarks>
/// <para>
/// A record ends with LF or CRLF, and <see cref="IsLastInRecord"/> is set on its last field. A line break at the
/// very end of the text does not start another record. An empty line is a record with one empty field, and an
/// empty text has no fields. A CR without an LF is part of the field, and so are spaces and a byte order mark.
/// </para>
/// <para>
/// Separators and line breaks between quotes are part of the field. Doubled quotes in a quoted field stay
/// doubled, because a slice cannot leave anything out: see <see cref="HasEscapedQuotes"/> and
/// <see cref="CopyUnescapedTo"/>.
/// </para>
/// <para>
/// Malformed text never throws, and nothing in it is dropped:
/// </para>
/// <list type="bullet">
/// <item><description>A quote that is never closed makes the field run to the end of the text, and sets <see cref="IsUnclosed"/>.</description></item>
/// <item><description>Quotes inside an unquoted field protect separators too, and stay in the field: <c>a"b,c"d</c> is one field.</description></item>
/// <item><description>A field that starts with a quote but ends with something else, such as <c>"a"b</c>, keeps all its quotes.</description></item>
/// </list>
/// <para>
/// The text is read once, in blocks of 64 elements, whatever the length of the fields.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var fields = new CsvFieldEnumerator&lt;byte&gt;("name,note\r\nGi1/0/1,\"up, \"\"trunk\"\"\"\r\n"u8);
/// while (fields.MoveNext()) // or foreach, when only the fields matter
/// {
///     // name
///     // note             IsLastInRecord
///     // Gi1/0/1
///     // up, ""trunk""    IsLastInRecord, HasEscapedQuotes
/// }
/// </code>
/// </example>
public ref struct CsvFieldEnumerator<T> where T : unmanaged, IBinaryInteger<T>
{
    private readonly ReadOnlySpan<T> _text;
    private readonly T _separator;

    // One bit per element of the current block, set for each separator or LF outside quotes that is not used yet.
    private ulong _ends;

    // All bits set if the current block ends between quotes, which then continue in the next block. Otherwise 0.
    private ulong _inQuotes;

    private int _nextBlock;

    // Where the next field starts.
    private int _start;

    // Whether the last field ended with a separator, so that another one follows even at the end of the text.
    private bool _isAfterSeparator;

    // Whether quotes were removed from around the current field.
    private bool _isQuoted;

    /// <summary>Creates an enumerator over the fields of <paramref name="text"/>, separated by commas.</summary>
    public CsvFieldEnumerator(ReadOnlySpan<T> text) : this(text, T.CreateTruncating(','))
    {
    }

    /// <summary>
    /// Creates an enumerator over the fields of <paramref name="text"/>. The separator cannot be a quote, CR or LF.
    /// </summary>
    public CsvFieldEnumerator(ReadOnlySpan<T> text, T separator)
    {
        // Costs nothing: the check is gone once the method is compiled for a type.
        if (typeof(T) != typeof(byte) && typeof(T) != typeof(char))
        {
            throw new NotSupportedException("CSV text is made of bytes (UTF-8) or characters.");
        }
        ArgumentOutOfRangeException.ThrowIfEqual(separator, Quote);
        ArgumentOutOfRangeException.ThrowIfEqual(separator, CarriageReturn);
        ArgumentOutOfRangeException.ThrowIfEqual(separator, LineFeed);

        _text = text;
        _separator = separator;
    }

    /// <summary>The current field, without the quotes around it. Doubled quotes in it are still doubled.</summary>
    public ReadOnlySpan<T> Current { get; private set; }

    /// <summary>Whether the current field is the last one of its record.</summary>
    public readonly bool IsLastInRecord => !_isAfterSeparator;

    /// <summary>Whether the current field ran to the end of the text because a quote in it was never closed.</summary>
    public bool IsUnclosed { get; private set; }

    /// <summary>
    /// Whether the current field was quoted and has doubled quotes in it, which <see cref="CopyUnescapedTo"/>
    /// turns into single ones. Searches the field on every call.
    /// </summary>
    public readonly bool HasEscapedQuotes => _isQuoted && Current.IndexOf([Quote, Quote]) >= 0;

    private static T Quote => T.CreateTruncating('"');

    private static T CarriageReturn => T.CreateTruncating('\r');

    private static T LineFeed => T.CreateTruncating('\n');

    /// <summary>Returns the enumerator itself (required for <c>foreach</c> pattern).</summary>
    public readonly CsvFieldEnumerator<T> GetEnumerator() => this;

    /// <summary>
    /// Advances to the next field. Returns <c>true</c> and sets <see cref="Current"/> if a field exists; otherwise <c>false</c>.
    /// </summary>
    public bool MoveNext()
    {
        if (_ends == 0 && !ReadBlocks()) return MoveToRest();

        int end = _nextBlock - Block.Size + BitOperations.TrailingZeroCount(_ends);
        _ends &= _ends - 1;

        int next = end + 1;
        _isAfterSeparator = _text[end] != LineFeed;
        if (!_isAfterSeparator && end > _start && _text[end - 1] == CarriageReturn) end--;

        SetCurrent(_text[_start..end]);
        _start = next;
        return true;
    }

    /// <summary>
    /// Copies the current field to <paramref name="destination"/> with every doubled quote as a single one, and
    /// returns the length of the copy. Copies the field as it is if there is nothing to unescape.
    /// </summary>
    /// <param name="destination">As long as <see cref="Current"/> is always enough.</param>
    /// <exception cref="ArgumentException">The destination is too short. Part of the field may have been copied.</exception>
    public readonly int CopyUnescapedTo(Span<T> destination)
    {
        var rest = Current;
        int length = 0;
        if (_isQuoted)
        {
            for (int pair; (pair = rest.IndexOf([Quote, Quote])) >= 0; rest = rest[(pair + 2)..])
            {
                rest[..(pair + 1)].CopyTo(destination[length..]);
                length += pair + 1;
            }
        }
        rest.CopyTo(destination[length..]);
        return length + rest.Length;
    }

    /// <summary>Reads blocks until a field ends in one. Returns false at the end of the text.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool ReadBlocks()
    {
        // Unsigned, because _nextBlock can pass int.MaxValue at the end of the longest possible text.
        while ((uint)_nextBlock < (uint)_text.Length)
        {
            var block = Block.Read(_text, _nextBlock, new Reader(_separator));

            // Each bit becomes the parity of the quotes up to there, which is 1 from an opening quote until the
            // closing one. A doubled quote closes and opens again, with nothing in between.
            ulong quoted = block.Quotes;
            quoted ^= quoted << 1;
            quoted ^= quoted << 2;
            quoted ^= quoted << 4;
            quoted ^= quoted << 8;
            quoted ^= quoted << 16;
            quoted ^= quoted << 32;
            quoted ^= _inQuotes;

            _inQuotes = 0 - (quoted >> (Block.Size - 1));
            _ends = block.Ends & ~quoted;
            _nextBlock += Block.Size;
            if (_ends != 0) return true;
        }
        return false;
    }

    /// <summary>Moves to the field that ends with the text, if there is one.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool MoveToRest()
    {
        if (_start == _text.Length && !_isAfterSeparator) return false;

        SetCurrent(_text[_start..]);
        if (_inQuotes != 0)
        {
            // The last quote opened something, so it is not the end of a quoted field even if the text ends there.
            IsUnclosed = true;
            _isQuoted = _text[_start] == Quote;
            Current = _text[(_isQuoted ? _start + 1 : _start)..];
        }
        _start = _text.Length;
        _isAfterSeparator = false;
        return true;
    }

    /// <summary>Removes the quotes around a field that ended outside quotes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SetCurrent(ReadOnlySpan<T> field)
    {
        _isQuoted = field.Length > 1 && field[0] == Quote && field[^1] == Quote;
        Current = _isQuoted ? field[1..^1] : field;
    }

    private struct Reader(T separator) : IBlockReader<T>
    {
        public ulong Quotes;

        /// <summary>Separators and LFs, also those between quotes.</summary>
        public ulong Ends;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(T element, int position)
        {
            if (element == Quote) Quotes |= 1UL << position;
            if (element == separator || element == LineFeed) Ends |= 1UL << position;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(ReadOnlySpan<T> elements, int position)
        {
            Quotes |= Block.Place(Find(elements, Quote), position);
            Ends |= Block.Place(Find(elements, separator) | Find(elements, LineFeed), position);
        }

        /// <summary>Sets all bits of each byte whose element is <paramref name="wanted"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<byte> Find(ReadOnlySpan<T> elements, T wanted)
        {
            if (typeof(T) == typeof(byte))
            {
                return Vector128.Equals(
                    Vector128.Create(MemoryMarshal.Cast<T, byte>(elements)),
                    Vector128.Create(byte.CreateTruncating(wanted)));
            }

            // As signed numbers the results are -1 and 0, which saturation leaves alone.
            var units = MemoryMarshal.Cast<T, ushort>(elements);
            var unit = Vector128.Create(ushort.CreateTruncating(wanted));
            return Vector128.NarrowWithSaturation(
                Vector128.Equals(Vector128.Create(units), unit).AsInt16(),
                Vector128.Equals(Vector128.Create(units[Vector128<ushort>.Count..]), unit).AsInt16()).AsByte();
        }
    }
}
