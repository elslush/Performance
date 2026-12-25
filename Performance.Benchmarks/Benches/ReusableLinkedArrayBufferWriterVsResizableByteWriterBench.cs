using BenchmarkDotNet.Attributes;

using Performance.Buffers;

namespace Performance.Benchmarks.Benches;

[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class ReusableLinkedArrayBufferWriterVsResizableByteWriterBench
{
    [Params(4_096, 65_536)]
    public int TotalBytes;

    [Params(16, 256, 4_096)]
    public int ChunkSize;

    private byte[] _source = null!;
    private ResizableByteWriter _resizableWriter = null!;
    private ReusableLinkedArrayBufferWriter _linkedWriter = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _source = new byte[TotalBytes];
        new Random(42).NextBytes(_source);

        _resizableWriter = new();
        _linkedWriter = new(useFirstBuffer: false, pinned: false);
    }

    // Not an iteration cleanup: that would limit BenchmarkDotNet to one call per iteration, which is too
    // short to time. Each benchmark resets what it uses instead.
    [GlobalCleanup]
    public void Cleanup()
    {
        _resizableWriter.Reset();
        _linkedWriter.Reset();
    }

    [Benchmark(Baseline = true, Description = "Resizable.Write(chunked)")]
    public int Resizable_WriteChunked()
    {
        _resizableWriter.Reset();
        for (int offset = 0; offset < _source.Length; offset += ChunkSize)
        {
            int count = Math.Min(ChunkSize, _source.Length - offset);
            _resizableWriter.Write(_source.AsSpan(offset, count));
        }

        return _resizableWriter.WrittenSpan.Length;
    }

    [Benchmark(Description = "Linked.Write(chunked)")]
    public int Linked_WriteChunked()
    {
        _linkedWriter.Reset();
        for (int offset = 0; offset < _source.Length; offset += ChunkSize)
        {
            int count = Math.Min(ChunkSize, _source.Length - offset);
            _linkedWriter.Write(_source.AsSpan(offset, count));
        }

        return _linkedWriter.TotalWritten;
    }

    [Benchmark(Description = "Resizable.GetSpan+Advance(chunked)")]
    public int Resizable_WriteSpanAdvanceChunked()
    {
        _resizableWriter.Reset();
        for (int offset = 0; offset < _source.Length; offset += ChunkSize)
        {
            int count = Math.Min(ChunkSize, _source.Length - offset);
            var span = _resizableWriter.GetSpan(count);
            _source.AsSpan(offset, count).CopyTo(span);
            _resizableWriter.Advance(count);
        }

        return _resizableWriter.WrittenSpan.Length;
    }

    [Benchmark(Description = "Linked.GetSpan+Advance(chunked)")]
    public int Linked_WriteSpanAdvanceChunked()
    {
        _linkedWriter.Reset();
        for (int offset = 0; offset < _source.Length; offset += ChunkSize)
        {
            int count = Math.Min(ChunkSize, _source.Length - offset);
            var span = _linkedWriter.GetSpan(count);
            _source.AsSpan(offset, count).CopyTo(span);
            _linkedWriter.Advance(count);
        }

        return _linkedWriter.TotalWritten;
    }

    [Benchmark(Description = "LinkedPool.Rent+Write+Return")]
    public int LinkedPool_RentWriteReturn()
    {
        var writer = ReusableLinkedArrayBufferWriterPool.Rent();
        try
        {
            for (int offset = 0; offset < _source.Length; offset += ChunkSize)
            {
                int count = Math.Min(ChunkSize, _source.Length - offset);
                writer.Write(_source.AsSpan(offset, count));
            }

            return writer.TotalWritten;
        }
        finally
        {
            ReusableLinkedArrayBufferWriterPool.Return(writer);
        }
    }

    [Benchmark(Description = "LinkedPool.Rent+Span+Return")]
    public int LinkedPool_RentSpanAdvanceReturn()
    {
        var writer = ReusableLinkedArrayBufferWriterPool.Rent();
        try
        {
            for (int offset = 0; offset < _source.Length; offset += ChunkSize)
            {
                int count = Math.Min(ChunkSize, _source.Length - offset);
                var span = writer.GetSpan(count);
                _source.AsSpan(offset, count).CopyTo(span);
                writer.Advance(count);
            }

            return writer.TotalWritten;
        }
        finally
        {
            ReusableLinkedArrayBufferWriterPool.Return(writer);
        }
    }
}
