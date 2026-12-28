using System.Buffers;
using System.Text;

using BenchmarkDotNet.Attributes;

using Performance.Buffers;

namespace Performance.Benchmarks.Benches;

/// <summary>
/// A new writer for every payload, filled from empty: the cost of renting, growing and returning, which the
/// other writer benchmarks leave out because they reuse a writer that is already large enough.
/// </summary>
[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class WriterGrowthBench
{
    private const int ChunkSize = 64;

    [Params(256, 4_096, 65_536, 1_048_576)]
    public int TotalItems;

    private byte[] _bytes = null!;
    private char[] _chars = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _bytes = new byte[TotalItems];
        new Random(42).NextBytes(_bytes);
        _chars = Array.ConvertAll(_bytes, value => (char)('a' + value % 26));
    }

    [Benchmark(Baseline = true, Description = "MemoryStream")]
    public long MemoryStream_Fill()
    {
        using var stream = new MemoryStream();
        for (int offset = 0; offset < _bytes.Length; offset += ChunkSize)
            stream.Write(_bytes.AsSpan(offset, ChunkSize));
        return stream.Length;
    }

    [Benchmark(Description = "ArrayBufferWriter<byte>")]
    public int ArrayBufferWriter_Fill()
    {
        var writer = new ArrayBufferWriter<byte>();
        for (int offset = 0; offset < _bytes.Length; offset += ChunkSize)
            writer.Write(_bytes.AsSpan(offset, ChunkSize));
        return writer.WrittenCount;
    }

    [Benchmark(Description = "ResizableByteWriter")]
    public int ResizableByteWriter_Fill()
    {
        using var writer = new ResizableByteWriter();
        for (int offset = 0; offset < _bytes.Length; offset += ChunkSize)
            writer.Write(_bytes.AsSpan(offset, ChunkSize));
        return writer.WrittenSpan.Length;
    }

    [Benchmark(Description = "ResizableByteWriter(known size)")]
    public int ResizableByteWriter_Presized()
    {
        using var writer = new ResizableByteWriter(TotalItems);
        for (int offset = 0; offset < _bytes.Length; offset += ChunkSize)
            writer.Write(_bytes.AsSpan(offset, ChunkSize));
        return writer.WrittenSpan.Length;
    }

    [Benchmark(Description = "LinkedPool")]
    public int LinkedPool_Fill()
    {
        var writer = ReusableLinkedArrayBufferWriterPool.Rent();
        for (int offset = 0; offset < _bytes.Length; offset += ChunkSize)
            writer.Write(_bytes.AsSpan(offset, ChunkSize));
        int written = writer.TotalWritten;
        ReusableLinkedArrayBufferWriterPool.Return(writer);
        return written;
    }

    [Benchmark(Description = "StringBuilder")]
    public int StringBuilder_Fill()
    {
        var builder = new StringBuilder();
        for (int offset = 0; offset < _chars.Length; offset += ChunkSize)
            builder.Append(_chars.AsSpan(offset, ChunkSize));
        return builder.Length;
    }

    [Benchmark(Description = "ResizableSpanWriter<char>")]
    public int ResizableSpanWriter_Fill()
    {
        using var writer = new ResizableSpanWriter<char>();
        for (int offset = 0; offset < _chars.Length; offset += ChunkSize)
            writer.Write(_chars.AsSpan(offset, ChunkSize));
        return writer.WrittenSpan.Length;
    }
}
