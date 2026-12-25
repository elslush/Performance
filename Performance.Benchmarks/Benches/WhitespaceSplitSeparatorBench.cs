using System.Text;

using BenchmarkDotNet.Attributes;

using Performance.Benchmarks.Whitespace;
using Performance.Enumerators;

namespace Performance.Benchmarks.Benches;

public enum SeparatorKind
{
    Ascii,
    Mixed,
    UnicodeOnly,
}

/// <summary>
/// Splitting by the kind of whitespace and the length of the text. Time per character should not depend on
/// the length: if it does, the splitter is reading the text more than once.
/// </summary>
[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class WhitespaceSplitSeparatorBench
{
    [Params(80, 4_096, 65_536)]
    public int Length;

    [Params(SeparatorKind.Ascii, SeparatorKind.Mixed, SeparatorKind.UnicodeOnly)]
    public SeparatorKind Separators;

    private string _text = string.Empty;

    [GlobalSetup]
    public void GlobalSetup()
    {
        string separators = Separators switch
        {
            SeparatorKind.Ascii => " \t\r\n",
            SeparatorKind.Mixed => " \t 　",
            _ => "   　",
        };
        var random = new Random(42);
        var text = new StringBuilder(Length + 16);
        while (text.Length < Length)
        {
            for (int length = 1 + random.Next(12); length > 0; length--) text.Append((char)('a' + random.Next(26)));
            text.Append(separators[random.Next(separators.Length)]);
        }
        _text = text.ToString(0, Length);
    }

    [Benchmark(Baseline = true, Description = "Original")]
    public int Original()
    {
        int total = 0;
        foreach (var token in new OriginalWhitespaceSplitEnumerator(_text)) total += token.Length;
        return total;
    }

    [Benchmark(Description = "WhitespaceSplitEnumerator")]
    public int Current()
    {
        int total = 0;
        foreach (var token in new WhitespaceSplitEnumerator(_text)) total += token.Length;
        return total;
    }

    [Benchmark(Description = "string.Split")]
    public int StringSplit()
    {
        int total = 0;
        foreach (string token in _text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) total += token.Length;
        return total;
    }
}
