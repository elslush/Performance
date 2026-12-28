using System.Numerics;
using System.Runtime.CompilerServices;

namespace Performance.Enumerators;

/// <summary>Tells which elements of a text are whitespace.</summary>
internal interface IWhitespace<T>
{
    /// <summary>One bit for each element of the block at <paramref name="start"/>, set if it is whitespace.</summary>
    static abstract ulong Read(ReadOnlySpan<T> text, int start);
}

/// <summary>
/// Finds the tokens between whitespace. The state that <see cref="WhitespaceSplitEnumerator"/> and
/// <see cref="ByteWhitespaceSplitEnumerator"/> share; they pass in the same text on every call.
/// </summary>
internal struct TokenScanner<T, TWhitespace>
    where TWhitespace : IWhitespace<T>
{
    // One bit per element of the current block, set where the text changes from whitespace to token or back.
    // Bits are cleared as they are used.
    private ulong _changes;

    // 1 if the last element of the current block belongs to a token, which then continues in the next block.
    private ulong _inToken;

    private int _nextBlock;

    /// <summary>Finds the next token. Returns false, now and from then on, if there is none.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext(ReadOnlySpan<T> text, out ReadOnlySpan<T> token)
    {
        int start = NextChange(text);
        if (start == text.Length)
        {
            token = default;
            return false;
        }

        token = text[start..NextChange(text)];
        return true;
    }

    /// <summary>The next position where a token starts or ends, or the length of the text if there is none.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int NextChange(ReadOnlySpan<T> text)
    {
        if (_changes == 0 && !ReadBlocks(text)) return text.Length;

        int position = _nextBlock - Block.Size + BitOperations.TrailingZeroCount(_changes);
        _changes &= _changes - 1;
        return position;
    }

    /// <summary>Reads blocks until one has a change in it. Returns false at the end of the text.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool ReadBlocks(ReadOnlySpan<T> text)
    {
        // Unsigned, because _nextBlock can pass int.MaxValue at the end of the longest possible text.
        while ((uint)_nextBlock < (uint)text.Length)
        {
            ulong token = ~TWhitespace.Read(text, _nextBlock);

            // What follows the text counts as whitespace, so that it ends the last token.
            int count = text.Length - _nextBlock;
            if (count < Block.Size) token &= (1UL << count) - 1;

            _changes = token ^ ((token << 1) | _inToken);
            _inToken = token >> (Block.Size - 1);
            _nextBlock += Block.Size;
            if (_changes != 0) return true;
        }
        return false;
    }
}
