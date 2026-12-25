using System.Numerics;
using System.Runtime.CompilerServices;

namespace Performance.Enumerators;

/// <summary>What a text is split on.</summary>
internal interface ISeparators<T>
{
    /// <summary>
    /// Gets ready for <see cref="Read"/>, the first time that separators turn out to be close together. Returns
    /// false if it cannot be used for these separators.
    /// </summary>
    bool PrepareBlocks();

    /// <summary>One bit for each element of the block at <paramref name="start"/>, set if it is a separator.</summary>
    ulong Read(ReadOnlySpan<T> text, int start);

    /// <summary>The position of the first separator, or a negative number if there is none.</summary>
    int IndexIn(ReadOnlySpan<T> text);
}

/// <summary>
/// Finds the segments between separators. The state that <see cref="SpanSplitEnumerator{T}"/> and
/// <see cref="SpanSplitAnyEnumerator{T}"/> share; they pass in the same text and separators on every call.
/// </summary>
internal struct SegmentScanner
{
    private const int Finished = -1;
    private const int NotFound = -1;

    // Where the next segment starts, or Finished.
    private int _start;

    // One bit per element of the last block that was read, set for each separator not used yet.
    private ulong _separators;

    // The end of that block.
    private int _searched;

    // Whether to read the next block at once, rather than search for the next separator.
    private bool _isDense;

    /// <summary>Finds the next segment. Returns false, now and from then on, if there is none.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext<T, TSeparators>(ReadOnlySpan<T> text, scoped ref TSeparators separators, out int start, out int end)
        where TSeparators : struct, ISeparators<T>, allows ref struct
    {
        start = _start;
        if (start == Finished)
        {
            end = Finished;
            return false;
        }

        if (_separators != 0)
        {
            end = _searched - Block.Size + BitOperations.TrailingZeroCount(_separators);
            _separators &= _separators - 1;
        }
        else
        {
            end = Search(text, ref separators);
        }

        if (end == NotFound)
        {
            end = text.Length;
            _start = Finished;
        }
        else
        {
            _start = end + 1;
        }
        return true;
    }

    /// <summary>The position of the next separator, once those in the last block are used up.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int Search<T, TSeparators>(ReadOnlySpan<T> text, scoped ref TSeparators separators)
        where TSeparators : struct, ISeparators<T>, allows ref struct
    {
        int from = Math.Max(_start, _searched);
        if (from >= text.Length) return NotFound;

        if (_isDense)
        {
            ulong found = separators.Read(text, from);
            _searched = from + Block.Size;
            if (found != 0)
            {
                _separators = found & (found - 1);
                return from + BitOperations.TrailingZeroCount(found);
            }

            _isDense = false;
            from = _searched;
            if ((uint)from >= (uint)text.Length) return NotFound; // unsigned, because it can pass int.MaxValue
        }

        int index = separators.IndexIn(text[from..]);
        if (index < 0) return NotFound;

        // After a short segment, the next ones are probably short as well.
        int position = from + index;
        _isDense = position - _start < Block.Size && separators.PrepareBlocks();
        return position;
    }
}
