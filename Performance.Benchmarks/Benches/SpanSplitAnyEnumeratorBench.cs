using System.Text;

using BenchmarkDotNet.Attributes;

using Performance.Enumerators;

namespace Performance.Benchmarks.Benches;

[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class SpanSplitAnyEnumeratorBench
{
    [Params(128, 8_192)]
    public int Length;

    [Params(0.002, 0.05, 0.20)]
    public double SeparatorRatio;

    [Params(3, 8)]
    public int SeparatorCount;

    private string _input = string.Empty;
    private char[] _separators = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _separators = ",;|\t:/=&"[..SeparatorCount].ToCharArray();
        var random = new Random(42);
        var text = new StringBuilder(Length);
        while (text.Length < Length)
        {
            text.Append(random.NextDouble() < SeparatorRatio ? _separators[random.Next(SeparatorCount)] : (char)('a' + random.Next(26)));
        }
        _input = text.ToString();
    }

    [Benchmark(Baseline = true, Description = "MemoryExtensions.SplitAny")]
    public int MemoryExtensionsSplitAny()
    {
        int total = 0;
        var input = _input.AsSpan();
        foreach (Range segment in input.SplitAny(_separators.AsSpan())) total += input[segment].Length;
        return total;
    }

    [Benchmark(Description = "SpanSplitAnyEnumerator<char>")]
    public int SpanSplitAny()
    {
        int total = 0;
        foreach (var segment in new SpanSplitAnyEnumerator<char>(_input, _separators)) total += segment.Length;
        return total;
    }

    [Benchmark(Description = "string.Split")]
    public int StringSplit()
    {
        int total = 0;
        foreach (string segment in _input.Split(_separators)) total += segment.Length;
        return total;
    }
}
