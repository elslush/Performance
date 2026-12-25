using System.Buffers;

using BenchmarkDotNet.Attributes;

using Performance.Buffers;

namespace Performance.Benchmarks.Benches;

/// <summary>
/// The ways code that only knows <see cref="Stream"/> or <see cref="IBufferWriter{T}"/> reaches the writer,
/// next to <see cref="MemoryStream"/>. Both are already large enough, so nothing grows.
/// </summary>
[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class ResizableByteWriterStreamApiBench
{
    private const int TotalBytes = 65_536;

    [Params(64, 4_096)]
    public int ChunkSize;

    private byte[] _source = null!;
    private MemoryStream _memoryStream = null!;
    private ResizableByteWriter _writer = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _source = new byte[TotalBytes];
        new Random(42).NextBytes(_source);
        _memoryStream = new MemoryStream(TotalBytes);
        _writer = new ResizableByteWriter(TotalBytes);
    }

    [Benchmark(Baseline = true, Description = "MemoryStream.WriteAsync")]
    public ValueTask<long> MemoryStream_WriteAsync()
    {
        _memoryStream.SetLength(0);
        return WriteAllAsync(_memoryStream);
    }

    [Benchmark(Description = "Writer.WriteAsync")]
    public ValueTask<long> Writer_WriteAsync()
    {
        _writer.Reset();
        return WriteAllAsync(_writer);
    }

    [Benchmark(Description = "MemoryStream.WriteByte")]
    public long MemoryStream_WriteByte()
    {
        _memoryStream.SetLength(0);
        foreach (byte value in _source.AsSpan(0, ChunkSize)) _memoryStream.WriteByte(value);
        return _memoryStream.Length;
    }

    [Benchmark(Description = "Writer.WriteByte")]
    public long Writer_WriteByte()
    {
        _writer.Reset();
        foreach (byte value in _source.AsSpan(0, ChunkSize)) _writer.WriteByte(value);
        return _writer.Length;
    }

    /// <summary>The extension method for any buffer writer, which asks for space without giving a size.</summary>
    [Benchmark(Description = "IBufferWriter.Write(extension)")]
    public long Writer_BufferWriterExtension()
    {
        _writer.Reset();
        for (int offset = 0; offset < _source.Length; offset += ChunkSize)
            BuffersExtensions.Write(_writer, _source.AsSpan(offset, ChunkSize));
        return _writer.Length;
    }

    private async ValueTask<long> WriteAllAsync(Stream stream)
    {
        for (int offset = 0; offset < _source.Length; offset += ChunkSize)
            await stream.WriteAsync(_source.AsMemory(offset, ChunkSize)).ConfigureAwait(false);
        return stream.Length;
    }
}
