using BenchmarkDotNet.Attributes;

using Performance.Buffers;

namespace Performance.Benchmarks.Benches;

[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class ReusableLinkedArrayBufferWriterShortStreamingBench
{
    private const ulong ChecksumOffset = 14_695_981_039_346_656_037UL;
    private const ulong ChecksumPrime = 1_099_511_628_211UL;

    [Params(64, 256, 1_024, 4_096)]
    public int TotalBytes;

    [Params(8, 32, 128)]
    public int ChunkSize;

    private byte[] _source = null!;
    private ResizableByteWriter _resizableWriter = null!;
    private ReusableLinkedArrayBufferWriter _linkedWriter = null!;
    private ReusableLinkedArrayBufferWriter _linkedFirstWriter = null!;
    private CountingWriteStream _sink = null!;

    internal long BytesWritten => _sink.BytesWritten;
    internal int WriteCalls => _sink.WriteCalls;
    internal int MaxWriteBytes => _sink.MaxWriteBytes;
    internal ulong Checksum => _sink.Checksum;
    internal ulong SourceChecksum => ComputeChecksum(_source);

    /// <summary>
    /// Set by the tests to check every byte that arrives. Off when timing: the checksum takes far longer
    /// than the writers do, so it would hide them.
    /// </summary>
    internal bool VerifyContent { get; set; }

    [GlobalSetup]
    public void GlobalSetup()
    {
        _source = new byte[TotalBytes];
        new Random(42).NextBytes(_source);

        _resizableWriter = new();
        _linkedWriter = new(useFirstBuffer: false, pinned: false);
        _linkedFirstWriter = new(useFirstBuffer: true, pinned: false);
        _sink = new CountingWriteStream { VerifyContent = VerifyContent };
    }

    // Not an iteration cleanup: that would limit BenchmarkDotNet to one call per iteration, which is too
    // short to time. Each benchmark resets what it uses instead.
    [GlobalCleanup]
    public void Cleanup()
    {
        _resizableWriter.Reset();
        _linkedWriter.Reset();
        _linkedFirstWriter.Reset();
        _sink.Reset();
    }

    [Benchmark(Baseline = true, Description = "Resizable.Write+FlushAsync")]
    public async ValueTask<ulong> Resizable_WriteThenFlushAsync()
    {
        _sink.Reset();
        FillResizableWritePath();
        await _sink.WriteAsync(_resizableWriter.WrittenMemory, CancellationToken.None).ConfigureAwait(false);
        _resizableWriter.Reset();
        return _sink.Checksum;
    }

    [Benchmark(Description = "Linked.Write+WriteToResetAsync")]
    public async ValueTask<ulong> Linked_WriteThenFlushAsync()
    {
        _sink.Reset();
        FillLinkedWritePath(_linkedWriter);
        await _linkedWriter.WriteToAndResetAsync(_sink, CancellationToken.None).ConfigureAwait(false);
        return _sink.Checksum;
    }

    [Benchmark(Description = "Linked.GetSpan+WriteToResetAsync")]
    public async ValueTask<ulong> Linked_SpanThenFlushAsync()
    {
        _sink.Reset();
        FillLinkedSpanAdvancePath(_linkedWriter);
        await _linkedWriter.WriteToAndResetAsync(_sink, CancellationToken.None).ConfigureAwait(false);
        return _sink.Checksum;
    }

    [Benchmark(Description = "LinkedFirst.Write+WriteToResetAsync")]
    public async ValueTask<ulong> LinkedFirst_WriteThenFlushAsync()
    {
        _sink.Reset();
        FillLinkedWritePath(_linkedFirstWriter);
        await _linkedFirstWriter.WriteToAndResetAsync(_sink, CancellationToken.None).ConfigureAwait(false);
        return _sink.Checksum;
    }

    [Benchmark(Description = "LinkedPool.Rent+Write+Flush+Return")]
    public async ValueTask<ulong> LinkedPool_WriteThenFlushAsync()
    {
        _sink.Reset();
        var writer = ReusableLinkedArrayBufferWriterPool.Rent();
        FillLinkedWritePath(writer);
        await writer.WriteToAndResetAsync(_sink, CancellationToken.None).ConfigureAwait(false);
        ReusableLinkedArrayBufferWriterPool.Return(writer);
        return _sink.Checksum;
    }

    [Benchmark(Description = "LinkedPool.Rent+Span+Flush+Return")]
    public async ValueTask<ulong> LinkedPool_SpanThenFlushAsync()
    {
        _sink.Reset();
        var writer = ReusableLinkedArrayBufferWriterPool.Rent();
        FillLinkedSpanAdvancePath(writer);
        await writer.WriteToAndResetAsync(_sink, CancellationToken.None).ConfigureAwait(false);
        ReusableLinkedArrayBufferWriterPool.Return(writer);
        return _sink.Checksum;
    }

    private static ulong ComputeChecksum(ReadOnlySpan<byte> source)
    {
        ulong checksum = ChecksumOffset;
        foreach (byte value in source)
        {
            checksum = unchecked((checksum ^ value) * ChecksumPrime);
        }

        return checksum;
    }

    private void FillResizableWritePath()
    {
        for (int offset = 0; offset < _source.Length; offset += ChunkSize)
        {
            int count = Math.Min(ChunkSize, _source.Length - offset);
            _resizableWriter.Write(_source.AsSpan(offset, count));
        }
    }

    private void FillLinkedWritePath(ReusableLinkedArrayBufferWriter writer)
    {
        for (int offset = 0; offset < _source.Length; offset += ChunkSize)
        {
            int count = Math.Min(ChunkSize, _source.Length - offset);
            writer.Write(_source.AsSpan(offset, count));
        }
    }

    private void FillLinkedSpanAdvancePath(ReusableLinkedArrayBufferWriter writer)
    {
        for (int offset = 0; offset < _source.Length; offset += ChunkSize)
        {
            int count = Math.Min(ChunkSize, _source.Length - offset);
            var span = writer.GetSpan(count);
            _source.AsSpan(offset, count).CopyTo(span);
            writer.Advance(count);
        }
    }

    private sealed class CountingWriteStream : Stream
    {
        public bool VerifyContent { get; init; }

        private long _bytesWritten;
        private int _writeCalls;
        private int _maxWriteBytes;
        private ulong _checksum = ChecksumOffset;

        public long BytesWritten => _bytesWritten;
        public int WriteCalls => _writeCalls;
        public int MaxWriteBytes => _maxWriteBytes;
        public ulong Checksum => _checksum;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _bytesWritten;
        public override long Position
        {
            get => _bytesWritten;
            set => throw new NotSupportedException();
        }

        public void Reset()
        {
            _bytesWritten = 0;
            _writeCalls = 0;
            _maxWriteBytes = 0;
            _checksum = ChecksumOffset;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            Record(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Record(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Record(buffer.AsSpan(offset, count));
            return Task.CompletedTask;
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Record(buffer.Span);
            return ValueTask.CompletedTask;
        }

        private void Record(ReadOnlySpan<byte> buffer)
        {
            _bytesWritten += buffer.Length;
            _writeCalls++;
            _maxWriteBytes = Math.Max(_maxWriteBytes, buffer.Length);
            if (!VerifyContent) return;
            foreach (byte value in buffer)
            {
                _checksum = unchecked((_checksum ^ value) * ChecksumPrime);
            }
        }
    }
}
