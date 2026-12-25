using System.Text;

using BenchmarkDotNet.Attributes;

using Performance.Enumerators;

namespace Performance.Benchmarks.Benches;

/// <summary>Reading CSV fields in blocks, against looking at one byte after the other.</summary>
[MemoryDiagnoser]
[HideColumns("Error", "StdDev", "Median")]
public class CsvFieldEnumeratorBench
{
    private const int Length = 65_536;

    /// <summary>Quoted fields have a comma in them, and every fourth one has doubled quotes as well.</summary>
    [Params(0, 25)]
    public int QuotedPercent;

    private byte[] _text = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        var random = new Random(42);
        var text = new StringBuilder(Length);
        for (int column = 1; text.Length < Length - 64; column++)
        {
            bool isQuoted = random.Next(100) < QuotedPercent;
            if (isQuoted) text.Append('"');
            for (int length = 1 + random.Next(16); length > 0; length--) text.Append((char)('a' + random.Next(26)));
            if (isQuoted) text.Append(random.Next(4) == 0 ? ", \"\"x\"\"\"" : ", x\"");
            text.Append(column % 8 == 0 ? "\r\n" : ",");
        }
        text.Append('x', Length - 2 - text.Length).Append("\r\n");
        _text = Encoding.UTF8.GetBytes(text.ToString());
    }

    // Both add up the length of the fields and the number of records.

    [Benchmark(Baseline = true, Description = "Byte by byte")]
    public int ByteByByte()
    {
        ReadOnlySpan<byte> text = _text;
        int total = 0;
        int start = 0;
        bool inQuotes = false;
        for (int i = 0; i < text.Length; i++)
        {
            byte element = text[i];
            if (element == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (!inQuotes && (element == ',' || element == '\n'))
            {
                var field = text[start..i];
                if (element == '\n')
                {
                    if (!field.IsEmpty && field[^1] == '\r') field = field[..^1];
                    total++;
                }
                if (field.Length > 1 && field[0] == '"' && field[^1] == '"') field = field[1..^1];
                total += field.Length;
                start = i + 1;
            }
        }
        return total;
    }

    [Benchmark(Description = "CsvFieldEnumerator<byte>")]
    public int Enumerator()
    {
        int total = 0;
        var fields = new CsvFieldEnumerator<byte>(_text);
        while (fields.MoveNext())
        {
            total += fields.Current.Length;
            if (fields.IsLastInRecord) total++;
        }
        return total;
    }
}
