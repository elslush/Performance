using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Performance.Enumerators;

/// <summary>
/// Allocation-free, stack-only enumerator that splits a <see cref="ReadOnlySpan{T}"/>
/// on **whitespace**, returning contiguous non-whitespace tokens as <see cref="ReadOnlySpan{T}"/> slices.
/// </summary>
/// <remarks>
/// <para>
/// - **Whitespace definition:** Unicode-correct: exactly the characters <see cref="char.IsWhiteSpace(char)"/> accepts.
/// </para>
/// <para>
/// - **No empty tokens:** Consecutive whitespace is coalesced; leading/trailing whitespace is skipped.
/// </para>
/// <para>
/// - **Performance:** O(n), whatever the whitespace and however long the tokens. The text is read in blocks of 64
///   characters. Vector instructions turn each block into a bit map of where tokens start and end, and tokens
///   are then read off the map without looking at the text again.
/// </para>
/// <para>
/// - **ref struct:** Lives on the stack; cannot be boxed, captured, or used across await/yield boundaries.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// ReadOnlySpan&lt;char&gt; s = "  foo\tbar\u00A0baz  ".AsSpan(); // includes a non-breaking space
/// foreach (var token in new WhitespaceSplitEnumerator(s))
/// {
///     // tokens: "foo", "bar", "baz"
/// }
/// </code>
/// </example>
public ref struct WhitespaceSplitEnumerator
{
    private readonly ReadOnlySpan<char> _span;
    private TokenScanner<char, UnicodeWhitespace> _scanner;

    /// <summary>Creates an enumerator over <paramref name="span"/> that yields non-whitespace tokens.</summary>
    public WhitespaceSplitEnumerator(ReadOnlySpan<char> span)
    {
        // Clears everything at once. Clearing the scanner on its own takes several small writes, and the copy that
        // foreach makes right afterwards would have to wait for them, longer than it takes to split a short text.
        this = default;
        _span = span;
    }

    /// <summary>The current token produced by the last successful <see cref="MoveNext"/>.</summary>
    public ReadOnlySpan<char> Current { get; private set; }

    /// <summary>Returns the enumerator itself (required for <c>foreach</c> pattern).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly WhitespaceSplitEnumerator GetEnumerator() => this;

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

    private readonly struct UnicodeWhitespace : IWhitespace<char>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static ulong Read(ReadOnlySpan<char> text, int start)
        {
            var block = Block.Read(text, start, new Reader());
            return block.NonAscii == 0 ? block.Whitespace : AddUnicode(block.Whitespace, block.NonAscii, text[start..]);
        }

        /// <summary>Looks at the characters outside ASCII one by one, which the vectors only point out.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong AddUnicode(ulong whitespace, ulong nonAscii, ReadOnlySpan<char> block)
        {
            for (; nonAscii != 0; nonAscii &= nonAscii - 1)
            {
                int i = BitOperations.TrailingZeroCount(nonAscii);
                if (char.IsWhiteSpace(block[i])) whitespace |= 1UL << i;
            }
            return whitespace;
        }
    }

    private struct Reader : IBlockReader<char>
    {
        /// <summary>ASCII whitespace.</summary>
        public ulong Whitespace;

        /// <summary>Everything outside ASCII, whitespace or not.</summary>
        public ulong NonAscii;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(char element, int position)
        {
            // All whitespace, as there is no need to put anything off here.
            if (char.IsWhiteSpace(element)) Whitespace |= 1UL << position;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(ReadOnlySpan<char> elements, int position)
        {
            // Characters above 0xFF become 0xFF, so everything outside ASCII keeps its top bit.
            var units = MemoryMarshal.Cast<char, ushort>(elements);
            var characters = Vector128.NarrowWithSaturation(Vector128.Create(units), Vector128.Create(units[Vector128<ushort>.Count..]));

            Whitespace |= Block.Place(AsciiWhitespace.Find(characters), position);
            NonAscii |= Block.Place(characters, position);
        }
    }
}
