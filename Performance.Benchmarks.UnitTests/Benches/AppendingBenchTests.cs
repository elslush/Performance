using System.Text;

using Performance.Benchmarks.Benches;

using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests;

/// <summary>
/// Checks that the methods compared in <see cref="AppendingBench"/> write the same text, and still do on a
/// second call.
/// </summary>
public class AppendingBenchTests
{
    [Fact]
    public void EveryMethodWritesTheSameText()
    {
        var bench = new AppendingBench();
        bench.GlobalSetup();

        bench.StringThenWrite();
        string expected = bench.Chars.WrittenSpan.ToString();
        Assert.StartsWith($"port 0 Ethernet1/1 rx {-14.5:F2} dBm\nport 1 ", expected);
        Assert.Equal(16, expected.Count(c => c == '\n'));

        for (int call = 0; call < 2; call++)
        {
            Assert.Equal(expected.Length, bench.StringThenWrite());
            Assert.Equal(expected, bench.Chars.WrittenSpan.ToString());

            Assert.Equal(expected.Length, bench.StringBuilderAppend());
            Assert.Equal(expected, bench.Builder.ToString());

            bench.Chars.Reset(); // so that what the first method wrote cannot pass for this one's text
            Assert.Equal(expected.Length, bench.CharWriterAppend());
            Assert.Equal(expected, bench.Chars.WrittenSpan.ToString());

            Assert.Equal(expected.Length, bench.ByteWriterAppend());
            Assert.Equal(expected, Encoding.UTF8.GetString(bench.Bytes.WrittenSpan));
        }
    }
}
