using BenchmarkDotNet.Attributes;

using Performance.Buffers;

namespace Performance.Benchmarks.Benches;

[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class ReusableLinkedArrayBufferWriterLargePayloadBench
{
    private const ulong ChecksumOffset = 14_695_981_039_346_656_037UL;
    private const ulong ChecksumPrime = 1_099_511_628_211UL;

    [Params(262_144, 1_048_576, 4_194_304, 16_777_216)]
    public int TotalBytes;

    [Params(256, 4_096, 65_536)]
    public int ChunkSize;

    private byte[] _source = null!;
    private ResizableByteWriter _resizableWriter = null!;
    private ReusableLinkedArrayBufferWriter _linkedWriter = null!;
    private CountingWriteStream _streamSink = null!;
    private CountingSegmentConsumer _segmentSink = null!;

    internal long StreamBytesWritten => _streamSink.BytesWritten;
    internal int StreamWriteCalls => _streamSink.WriteCalls;
    internal int MinStreamWriteBytes => _streamSink.MinWriteBytes;
    internal int MaxStreamWriteBytes => _streamSink.MaxWriteBytes;
    internal ulong StreamChecksum => _streamSink.Checksum;
    internal long SegmentBytesConsumed => _segmentSink.BytesConsumed;
    internal int SegmentsConsumed => _segmentSink.SegmentsConsumed;
    internal int MinSegmentBytes => _segmentSink.MinSegmentBytes;
    internal int MaxSegmentBytes => _segmentSink.MaxSegmentBytes;
    internal ulong SegmentChecksum => _segmentSink.Checksum;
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
        _streamSink = new CountingWriteStream { VerifyContent = VerifyContent };
        _segmentSink = new CountingSegmentConsumer { VerifyContent = VerifyContent };
    }

    // Not an iteration cleanup: that would limit BenchmarkDotNet to one call per iteration, which is too
    // short to time. Each benchmark resets what it uses instead.
    [GlobalCleanup]
    public void Cleanup()
    {
        _resizableWriter.Reset();
        _linkedWriter.Reset();
        _streamSink.Reset();
        _segmentSink.Reset();
    }

    [Benchmark(Baseline = true, Description = "Resizable.Fill+SingleFlush")]
    public async ValueTask<ulong> Resizable_FillThenSingleFlushAsync()
    {
        _streamSink.Reset();
        FillResizableWritePath();
        await _streamSink.WriteAsync(_resizableWriter.WrittenMemory, CancellationToken.None).ConfigureAwait(false);
        _resizableWriter.Reset();
        return _streamSink.Checksum;
    }

    [Benchmark(Description = "Linked.Fill+SegmentFlush")]
    public async ValueTask<ulong> Linked_FillThenSegmentFlushAsync()
    {
        _streamSink.Reset();
        FillLinkedWritePath(_linkedWriter);
        await _linkedWriter.WriteToAndResetAsync(_streamSink, CancellationToken.None).ConfigureAwait(false);
        return _streamSink.Checksum;
    }

    [Benchmark(Description = "Linked.Fill+ToArray+SingleFlush")]
    public async ValueTask<ulong> Linked_FillThenToArraySingleFlushAsync()
    {
        _streamSink.Reset();
        FillLinkedWritePath(_linkedWriter);
        var contiguous = _linkedWriter.ToArrayAndReset();
        await _streamSink.WriteAsync(contiguous, CancellationToken.None).ConfigureAwait(false);
        return _streamSink.Checksum;
    }

    [Benchmark(Description = "Resizable.Fill+SegmentConsume")]
    public ulong Resizable_FillThenSegmentConsume()
    {
        _segmentSink.Reset();
        FillResizableWritePath();
        _segmentSink.Consume(_resizableWriter.WrittenMemory);
        _resizableWriter.Reset();
        return _segmentSink.Checksum;
    }

    [Benchmark(Description = "Linked.Fill+SegmentConsume")]
    public ulong Linked_FillThenSegmentConsume()
    {
        _segmentSink.Reset();
        FillLinkedWritePath(_linkedWriter);
        foreach (var segment in _linkedWriter)
        {
            _segmentSink.Consume(segment);
        }
        _linkedWriter.Reset();
        return _segmentSink.Checksum;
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

    private sealed class CountingWriteStream : Stream
    {
        public bool VerifyContent { get; init; }

        private long _bytesWritten;
        private int _writeCalls;
        private int _minWriteBytes = int.MaxValue;
        private int _maxWriteBytes;
        private ulong _checksum = ChecksumOffset;

        public long BytesWritten => _bytesWritten;
        public int WriteCalls => _writeCalls;
        public int MinWriteBytes => _writeCalls == 0 ? 0 : _minWriteBytes;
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
            _minWriteBytes = int.MaxValue;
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
            _minWriteBytes = Math.Min(_minWriteBytes, buffer.Length);
            _maxWriteBytes = Math.Max(_maxWriteBytes, buffer.Length);
            if (!VerifyContent) return;
            foreach (byte value in buffer)
            {
                _checksum = unchecked((_checksum ^ value) * ChecksumPrime);
            }
        }
    }

    private sealed class CountingSegmentConsumer
    {
        public bool VerifyContent { get; init; }

        private long _bytesConsumed;
        private int _segmentsConsumed;
        private int _minSegmentBytes = int.MaxValue;
        private int _maxSegmentBytes;
        private ulong _checksum = ChecksumOffset;

        public long BytesConsumed => _bytesConsumed;
        public int SegmentsConsumed => _segmentsConsumed;
        public int MinSegmentBytes => _segmentsConsumed == 0 ? 0 : _minSegmentBytes;
        public int MaxSegmentBytes => _maxSegmentBytes;
        public ulong Checksum => _checksum;

        public void Consume(ReadOnlyMemory<byte> segment)
        {
            _bytesConsumed += segment.Length;
            _segmentsConsumed++;
            _minSegmentBytes = Math.Min(_minSegmentBytes, segment.Length);
            _maxSegmentBytes = Math.Max(_maxSegmentBytes, segment.Length);
            if (!VerifyContent) return;
            foreach (byte value in segment.Span)
            {
                _checksum = unchecked((_checksum ^ value) * ChecksumPrime);
            }
        }

        public void Reset()
        {
            _bytesConsumed = 0;
            _segmentsConsumed = 0;
            _minSegmentBytes = int.MaxValue;
            _maxSegmentBytes = 0;
            _checksum = ChecksumOffset;
        }
    }
}
