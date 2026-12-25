using Performance.Benchmarks.Benches;

using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests;

public class CsvFieldEnumeratorBenchTests
{
    /// <summary>On a second call too, since BenchmarkDotNet calls each method many times on the same instance.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void BothMethodsReadTheSameFields(int quotedPercent)
    {
        var bench = new CsvFieldEnumeratorBench { QuotedPercent = quotedPercent };
        bench.GlobalSetup();

        int expected = bench.ByteByByte();

        Assert.InRange(expected, 1, 65_535);
        for (int call = 0; call < 2; call++)
        {
            Assert.Equal(expected, bench.ByteByByte());
            Assert.Equal(expected, bench.Enumerator());
        }
    }
}
