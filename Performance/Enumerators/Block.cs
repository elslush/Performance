using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Performance.Enumerators;

/// <summary>
/// Collects what a splitter needs to know about a block, as maps with one bit per element. Starts out empty.
/// </summary>
internal interface IBlockReader<T>
{
    /// <summary>Reads one element, which belongs at bit <paramref name="position"/>.</summary>
    void Read(T element, int position);

    /// <summary>
    /// Reads 16 elements, the first of which belongs at bit <paramref name="position"/>. See <see cref="Block.Place"/>.
    /// </summary>
    void Read(ReadOnlySpan<T> elements, int position);
}

/// <summary>
/// Reads text 64 elements at a time. The splitters look at the text once and then only follow the bits. Uses
/// 128-bit vectors, so there is one path for every processor.
/// </summary>
internal static class Block
{
    public const int Size = 64;

    /// <summary>
    /// Whether elements have one or two bytes and are equal exactly when their bits are. Other types of the
    /// same size may not be.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsText<T>() =>
        typeof(T) == typeof(byte) || typeof(T) == typeof(sbyte)
        || typeof(T) == typeof(char) || typeof(T) == typeof(short) || typeof(T) == typeof(ushort);

    /// <summary>The same elements as an integer of the same size.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ReadOnlySpan<TInteger> As<T, TInteger>(ReadOnlySpan<T> elements) =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, TInteger>(ref MemoryMarshal.GetReference(elements)), elements.Length);

    /// <summary>
    /// Reads the block at <paramref name="start"/>, which is shorter at the end of the text.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static TReader Read<T, TReader>(ReadOnlySpan<T> text, int start, TReader reader)
        where TReader : struct, IBlockReader<T>, allows ref struct
    {
        if (text.Length < Vector128<byte>.Count) return ReadOneByOne(text[start..], reader);

        int count = Math.Min(Size, text.Length - start);
        for (int offset = 0; offset < count; offset += Vector128<byte>.Count)
        {
            // Near the end of the text, step back to read a full vector. Its first elements were then read
            // before, or belong to the previous block and have a negative position.
            int from = Math.Min(start + offset, text.Length - Vector128<byte>.Count);
            reader.Read(text.Slice(from, Vector128<byte>.Count), from - start);
        }
        return reader;
    }

    // Kept out of the method above, which would otherwise cost short texts more to enter than to read.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TReader ReadOneByOne<T, TReader>(ReadOnlySpan<T> text, TReader reader)
        where TReader : struct, IBlockReader<T>, allows ref struct
    {
        for (int i = 0; i < text.Length; i++) reader.Read(text[i], i);
        return reader;
    }

    /// <summary>
    /// The top bit of each byte, moved to where it belongs in the map. Drops those before the block.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong Place(Vector128<byte> matches, int position)
    {
        ulong bits = matches.ExtractMostSignificantBits();
        return position >= 0 ? bits << position : bits >> -position;
    }
}
