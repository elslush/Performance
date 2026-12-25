using BenchmarkDotNet.Attributes;

using Performance.Buffers;

namespace Performance.Benchmarks.Benches;

/// <summary>Reading what a linked writer holds through a stream, with and without copying it to an array first.</summary>
[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class ReusableLinkedArrayBufferWriterReadBench
{
    [Params(4_096, 262_144, 4_194_304)]
    public int TotalBytes;

    private readonly byte[] _destination = new byte[16_384];
    private ReusableLinkedArrayBufferWriter _writer = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        var data = new byte[TotalBytes];
        new Random(42).NextBytes(data);
        _writer = new(useFirstBuffer: false, pinned: false);
        _writer.Write(data);
    }

    [Benchmark(Baseline = true, Description = "ToArray + MemoryStream")]
    public long ReadThroughArray()
    {
        using var stream = new MemoryStream(_writer.ToArray());
        return ReadAll(stream);
    }

    [Benchmark(Description = "AsStream")]
    public long ReadThroughSequence()
    {
        using var stream = _writer.AsStream();
        return ReadAll(stream);
    }

    private long ReadAll(Stream stream)
    {
        long total = 0;
        int read;
        while ((read = stream.Read(_destination)) > 0) total += read;
        return total;
    }
}
