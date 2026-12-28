using BenchmarkDotNet.Attributes;

using Performance.Buffers;

namespace Performance.Benchmarks.Benches;

/// <summary>
/// Getting a whole stream of unknown length into memory. It arrives in pieces of 16 KB, as from a network.
/// </summary>
[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class ReadStreamBench
{
    [Params(4_096, 1_048_576, 33_554_432)]
    public int TotalBytes;

    private byte[] _data = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _data = new byte[TotalBytes];
        new Random(42).NextBytes(_data);
    }

    [Benchmark(Baseline = true, Description = "MemoryStream, then ToArray")]
    public async Task<int> CopyToMemoryStream()
    {
        using var source = new PiecewiseStream(_data);
        using var all = new MemoryStream();
        await source.CopyToAsync(all);
        return all.ToArray().Length;
    }

    [Benchmark(Description = "ReadFromAsync, then Detach")]
    public async Task<int> ReadIntoWriter()
    {
        using var source = new PiecewiseStream(_data);
        using var writer = new ResizableByteWriter();
        await writer.ReadFromAsync(source, maximumLength: 100_000_000);
        using var owner = writer.Detach();
        return owner.Memory.Length;
    }

    private sealed class PiecewiseStream(byte[] data) : Stream
    {
        private const int PieceSize = 16_384;

        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int count = Math.Min(Math.Min(buffer.Length, PieceSize), data.Length - _position);
            data.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Read(buffer.Span));

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
