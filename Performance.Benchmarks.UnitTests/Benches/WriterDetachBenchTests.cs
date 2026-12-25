using Performance.Benchmarks.Benches;

using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests;

/// <summary>
/// Checks that copying and detaching give the same bytes, and still do on a second call, when the arrays
/// returned by the first one are used again.
/// </summary>
public class WriterDetachBenchTests
{
    [Theory]
    [InlineData(4_096)]
    [InlineData(262_144)]
    [InlineData(4_194_304)]
    public void BothMethodsGiveTheSameBytes(int totalBytes)
    {
        var bench = new WriterDetachBench { TotalBytes = totalBytes };
        bench.GlobalSetup();
        var expected = new byte[totalBytes];
        new Random(42).NextBytes(expected);

        for (int call = 0; call < 2; call++)
        {
            Assert.True(expected.AsSpan().SequenceEqual(bench.FillAndCopy()));
            using (var owner = bench.FillAndDetach())
            {
                Assert.True(expected.AsSpan().SequenceEqual(owner.Memory.Span));
            }
            Assert.Equal(totalBytes, bench.FillDetachAndDispose());
        }
    }
}
