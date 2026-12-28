using System.Text;

using BenchmarkDotNet.Attributes;

using Performance.Enumerators;

namespace Performance.Benchmarks.Benches;

/// <summary>Splitting text that arrives as bytes, against decoding it first.</summary>
[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class ByteWhitespaceSplitBench
{
    [Params(40, 1_024, 65_536)]
    public int Length;

    private byte[] _bytes = null!;
    private char[] _decoded = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        var random = new Random(42);
        var text = new StringBuilder(Length + 16);
        while (text.Length < Length)
        {
            for (int length = 1 + random.Next(12); length > 0; length--) text.Append((char)('a' + random.Next(26)));
            text.Append(random.Next(8) == 0 ? '\n' : ' ');
        }
        _bytes = Encoding.UTF8.GetBytes(text.ToString(0, Length));
        _decoded = new char[Length];
    }

    [Benchmark(Baseline = true, Description = "Decode, then WhitespaceSplitEnumerator")]
    public int DecodeThenSplit()
    {
        int total = 0;
        int length = Encoding.UTF8.GetChars(_bytes, _decoded);
        foreach (var token in new WhitespaceSplitEnumerator(_decoded.AsSpan(0, length))) total += token.Length;
        return total;
    }

    [Benchmark(Description = "ByteWhitespaceSplitEnumerator")]
    public int SplitBytes()
    {
        int total = 0;
        foreach (var token in new ByteWhitespaceSplitEnumerator(_bytes)) total += token.Length;
        return total;
    }
}
