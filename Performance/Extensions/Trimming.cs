using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Performance.Extensions;

/// <summary>
/// Trimming helpers for <see cref="Memory{T}"/> and
/// <see cref="ReadOnlySpan{T}"/> that remove leading/trailing ASCII
/// whitespace bytes (space, tab, CR, LF, VT, FF) without allocations.
/// </summary>
/// <remarks>
/// - Default trim set is ASCII: 0x20 (space), 0x09 (tab), 0x0D (CR), 0x0A (LF), 0x0B (VT), 0x0C (FF).
/// - All overloads return slices into the original buffer without copying.
/// </remarks>
public static class Trimming
{
    private static readonly SearchValues<byte> Whitespace =
        SearchValues.Create(stackalloc byte[] { 0x20, 0x09, 0x0A, 0x0B, 0x0C, 0x0D });

    /// <summary>
    /// Trims leading and trailing ASCII whitespace from a <see cref="Memory{T}"/>.
    /// </summary>
    /// <param name="memory">The buffer to trim.</param>
    /// <returns>
    /// A <see cref="Memory{T}"/> view of <paramref name="memory"/> with
    /// leading and trailing ASCII whitespace removed. If empty, returns the input.
    /// </returns>
    public static Memory<byte> Trim(this Memory<byte> memory)
    {
        if (memory.IsEmpty) return memory;

        var span = memory.Span;
        var (start, length) = ComputeTrim(span);
        return memory.Slice(start, length);
    }

    /// <summary>
    /// Trims leading and trailing ASCII whitespace from a <see cref="ReadOnlySpan{T}"/>.
    /// </summary>
    /// <param name="span">The input bytes.</param>
    /// <returns>
    /// A slice of <paramref name="span"/> with leading/trailing ASCII whitespace removed.
    /// Returns the original span if it is empty.
    /// </returns>
    public static ReadOnlySpan<byte> Trim(this ReadOnlySpan<byte> span)
    {
        if (span.IsEmpty) return span;

        var (start, length) = ComputeTrim(span);
        return span.Slice(start, length);
    }

    /// <summary>
    /// Trims only the leading ASCII whitespace from a <see cref="ReadOnlySpan{T}"/>.
    /// </summary>
    /// <param name="span">The input bytes.</param>
    /// <returns>
    /// A slice of <paramref name="span"/> starting at the first non-ASCII-whitespace byte.
    /// Returns the original span if it is empty.
    /// </returns>
    public static ReadOnlySpan<byte> TrimStart(this ReadOnlySpan<byte> span)
    {
        int start = IndexOfFirstNonWhitespace(span);
        if (start < 0) start = span.Length;
        return span[start..];
    }

    /// <summary>
    /// Trims only the leading ASCII whitespace from a <see cref="Memory{T}"/>.
    /// </summary>
    /// <param name="memory">The buffer to trim.</param>
    /// <returns>
    /// A <see cref="Memory{T}"/> view of <paramref name="memory"/> with
    /// leading ASCII whitespace removed. If empty, returns the input.
    /// </returns>
    public static Memory<byte> TrimStart(this Memory<byte> memory)
    {
        int start = IndexOfFirstNonWhitespace(memory.Span);
        if (start < 0) start = memory.Length;
        return memory[start..];
    }

    /// <summary>
    /// Trims only the trailing ASCII whitespace from a <see cref="ReadOnlySpan{T}"/>.
    /// </summary>
    /// <param name="span">The input bytes.</param>
    /// <returns>
    /// A slice of <paramref name="span"/> ending at the last non-ASCII-whitespace byte.
    /// Returns the original span if it is empty.
    /// </returns>
    public static ReadOnlySpan<byte> TrimEnd(this ReadOnlySpan<byte> span)
    {
        int end = LastIndexOfNonWhitespace(span);
        return span[..(end + 1)];
    }

    /// <summary>
    /// Trims only the trailing ASCII whitespace from a <see cref="Memory{T}"/>.
    /// </summary>
    /// <param name="memory">The buffer to trim.</param>
    /// <returns>
    /// A <see cref="Memory{T}"/> view of <paramref name="memory"/> with
    /// trailing ASCII whitespace removed. If empty, returns the input.
    /// </returns>
    public static Memory<byte> TrimEnd(this Memory<byte> memory)
    {
        int end = LastIndexOfNonWhitespace(memory.Span);
        return memory[..(end + 1)];
    }

    // Compute start index and length of the trimmed slice.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (int start, int length) ComputeTrim(ReadOnlySpan<byte> span)
    {
        int start = IndexOfFirstNonWhitespace(span);
        if (start < 0) return (span.Length, 0);

        int end = LastIndexOfNonWhitespace(span);
        return (start, end - start + 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int IndexOfFirstNonWhitespace(ReadOnlySpan<byte> span)
    {
        return span.IndexOfAnyExcept(Whitespace);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int LastIndexOfNonWhitespace(ReadOnlySpan<byte> span)
    {
        return span.LastIndexOfAnyExcept(Whitespace);
    }
}
