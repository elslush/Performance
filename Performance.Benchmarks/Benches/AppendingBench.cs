using System.Text;

using BenchmarkDotNet.Attributes;

using Performance.Buffers;
using Performance.Extensions;

namespace Performance.Benchmarks.Benches;

/// <summary>
/// Writes 16 lines of interpolated text into something that is already large enough: by way of a string for
/// each line, or by formatting the values in place.
/// </summary>
[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class AppendingBench
{
    private const int Lines = 16;

    private readonly string[] _names = new string[Lines];
    private readonly double[] _powers = new double[Lines];

    // The unit tests compare what these hold.
    internal readonly ResizableSpanWriter<char> Chars = new();
    internal readonly ResizableByteWriter Bytes = new();
    internal readonly StringBuilder Builder = new();

    [GlobalSetup]
    public void GlobalSetup()
    {
        for (int n = 0; n < Lines; n++)
        {
            _names[n] = $"Ethernet1/{n + 1}";
            _powers[n] = -14.5 + n * 0.8125;
        }
    }

    [Benchmark(Baseline = true, Description = "string, then Write")]
    public int StringThenWrite()
    {
        Chars.Reset();
        for (int n = 0; n < Lines; n++)
        {
            string line = $"port {n} {_names[n]} rx {_powers[n]:F2} dBm\n";
            Chars.Write(line.AsSpan());
        }

        return Chars.WrittenSpan.Length;
    }

    [Benchmark(Description = "StringBuilder.Append")]
    public int StringBuilderAppend()
    {
        Builder.Clear();
        for (int n = 0; n < Lines; n++)
            Builder.Append($"port {n} {_names[n]} rx {_powers[n]:F2} dBm\n");
        return Builder.Length;
    }

    [Benchmark(Description = "ResizableSpanWriter<char>.Append")]
    public int CharWriterAppend()
    {
        Chars.Reset();
        for (int n = 0; n < Lines; n++)
            Chars.Append($"port {n} {_names[n]} rx {_powers[n]:F2} dBm\n");
        return Chars.WrittenSpan.Length;
    }

    [Benchmark(Description = "ResizableByteWriter.Append")]
    public int ByteWriterAppend()
    {
        Bytes.Reset();
        for (int n = 0; n < Lines; n++)
            Bytes.Append($"port {n} {_names[n]} rx {_powers[n]:F2} dBm\n");
        return Bytes.WrittenSpan.Length;
    }
}
