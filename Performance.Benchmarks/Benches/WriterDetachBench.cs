using System.Buffers;

using BenchmarkDotNet.Attributes;

using Performance.Buffers;

namespace Performance.Benchmarks.Benches;

/// <summary>
/// Getting a finished payload out of a writer: copying it to an array of its own, against handing over the
/// array it was written to. Both fill a new writer first, in one write, so neither pays for growing.
/// </summary>
[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class WriterDetachBench
{
    [Params(4_096, 262_144, 4_194_304)]
    public int TotalBytes;

    private byte[] _payload = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _payload = new byte[TotalBytes];
        new Random(42).NextBytes(_payload);
    }

    [Benchmark(Baseline = true, Description = "WrittenSpan.ToArray()")]
    public byte[] FillAndCopy()
    {
        using var writer = new ResizableByteWriter();
        writer.Write(_payload);
        return writer.WrittenSpan.ToArray();
    }

    [Benchmark(Description = "Detach(), then dispose the owner")]
    public int FillDetachAndDispose()
    {
        using var owner = FillAndDetach();
        return owner.Memory.Length;
    }

    /// <summary>The measured work up to the point where the caller has the bytes, so that a test can see them.</summary>
    internal IMemoryOwner<byte> FillAndDetach()
    {
        using var writer = new ResizableByteWriter();
        writer.Write(_payload);
        return writer.Detach();
    }
}
