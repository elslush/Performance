using System.Buffers;

using Performance.Buffers;

namespace Performance.Tests;

public sealed class ReusableLinkedArrayBufferWriterSequenceTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 100_000)]
    [InlineData(false, 3_000_000)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 262_144)]
    [InlineData(true, 262_145)]
    [InlineData(true, 3_000_000)]
    public void Sequence_And_Stream_Hold_The_Written_Data(bool useFirstBuffer, int length)
    {
        var expected = CreateData(length);
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer, pinned: false);
        writer.Write(expected);

        var sequence = writer.AsReadOnlySequence();
        Assert.Equal(length, sequence.Length);
        Assert.True(sequence.ToArray().AsSpan().SequenceEqual(expected));

        using var stream = writer.AsStream();
        Assert.True(ReadAll(stream).AsSpan().SequenceEqual(expected));
    }

    [Fact]
    public void Large_Data_Is_Not_Copied()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(CreateData(3_000_000));

        var pieces = new List<ReadOnlyMemory<byte>>();
        foreach (var memory in writer) pieces.Add(memory);
        Assert.True(pieces.Count > 1);

        int index = 0;
        foreach (var memory in writer.AsReadOnlySequence())
        {
            Assert.True(memory.Equals(pieces[index++])); // the same memory, not only the same bytes
        }
        Assert.Equal(pieces.Count, index);
    }

    [Fact]
    public void Slicing_Across_Pieces_Finds_The_Right_Bytes()
    {
        var data = CreateData(1_000_000);
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false);
        writer.Write(data);
        var sequence = writer.AsReadOnlySequence();

        for (int start = 262_100; start < 262_200; start++)
        {
            Assert.Equal(data.AsSpan(start, 200).ToArray(), sequence.Slice(start, 200).ToArray());
        }
    }

    [Fact]
    public void Writing_More_Leaves_An_Earlier_Sequence_As_It_Was()
    {
        var first = CreateData(300_000);
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(first);
        var earlier = writer.AsReadOnlySequence();

        writer.Write(CreateData(2_000_000));

        Assert.True(earlier.ToArray().AsSpan().SequenceEqual(first));
        Assert.Equal(2_300_000, writer.AsReadOnlySequence().Length);
    }

    [Fact]
    public void Disposing_The_Stream_Leaves_The_Writer_Usable()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2 });
        writer.AsStream().Dispose();

        writer.WriteByte(3);

        Assert.Equal(new byte[] { 1, 2, 3 }, writer.ToArrayAndReset());
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static byte[] CreateData(int length)
    {
        var data = new byte[length];
        new Random(length).NextBytes(data);
        return data;
    }
}
