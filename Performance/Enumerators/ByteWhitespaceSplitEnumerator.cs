using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Performance.Enumerators;

/// <summary>
/// Splits bytes on ASCII whitespace without allocating, for text that has not been decoded, such as UTF-8 from
/// a network or a serial port. Yields the tokens between the whitespace as slices of the input.
/// </summary>
/// <remarks>
/// <para>
/// Whitespace is space, tab, LF, VT, FF and CR, as in <see cref="Extensions.Trimming"/>. Whitespace outside
/// ASCII, such as a no-break space, stays part of a token: use <see cref="WhitespaceSplitEnumerator"/> on
/// decoded text to split on that as well.
/// </para>
/// <para>
/// Consecutive whitespace counts as one, and none at the start or end produces an empty token. UTF-8 characters
/// are never cut in half, because no byte of a longer character looks like ASCII.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// foreach (var token in new ByteWhitespaceSplitEnumerator("Gi1/0/1  connected  trunk"u8))
/// {
///     // tokens: "Gi1/0/1", "connected", "trunk"
/// }
/// </code>
/// </example>
public ref struct ByteWhitespaceSplitEnumerator
{
    private readonly ReadOnlySpan<byte> _span;
    private TokenScanner<byte, AsciiWhitespace> _scanner;

    /// <summary>Creates an enumerator over <paramref name="span"/> that yields non-whitespace tokens.</summary>
    public ByteWhitespaceSplitEnumerator(ReadOnlySpan<byte> span)
    {
        // Clears everything at once. Clearing the scanner on its own takes several small writes, and the copy that
        // foreach makes right afterwards would have to wait for them, longer than it takes to split a short text.
        this = default;
        _span = span;
    }

    /// <summary>The current token produced by the last successful <see cref="MoveNext"/>.</summary>
    public ReadOnlySpan<byte> Current { get; private set; }

    /// <summary>Returns the enumerator itself (required for <c>foreach</c> pattern).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly ByteWhitespaceSplitEnumerator GetEnumerator() => this;

    /// <summary>
    /// Advances to the next token. Returns <c>true</c> and sets <see cref="Current"/> if a token exists; otherwise <c>false</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        if (!_scanner.MoveNext(_span, out var token)) return false;

        Current = token;
        return true;
    }
}

/// <summary>Space, tab, LF, VT, FF and CR.</summary>
internal readonly struct AsciiWhitespace : IWhitespace<byte>
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ulong Read(ReadOnlySpan<byte> text, int start) => Block.Read(text, start, new Reader()).Whitespace;

    /// <summary>Sets all bits of each byte that is whitespace.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector128<byte> Find(Vector128<byte> characters) =>
        Vector128.Equals(characters, Vector128.Create((byte)' '))
        | Vector128.LessThanOrEqual(characters - Vector128.Create((byte)'\t'), Vector128.Create((byte)('\r' - '\t')));

    private struct Reader : IBlockReader<byte>
    {
        public ulong Whitespace;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(byte element, int position)
        {
            if (element is (byte)' ' or (>= (byte)'\t' and <= (byte)'\r')) Whitespace |= 1UL << position;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(ReadOnlySpan<byte> elements, int position) =>
            Whitespace |= Block.Place(Find(Vector128.Create(elements)), position);
    }
}
