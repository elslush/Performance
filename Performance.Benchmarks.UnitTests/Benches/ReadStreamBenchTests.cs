using Performance.Benchmarks.Benches;

using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests;

public class ReadStreamBenchTests
{
    [Theory]
    [InlineData(4_096)]
    [InlineData(1_048_576)]
    public async Task BothMethodsReadEverything_AlsoOnASecondCall(int totalBytes)
    {
        var bench = new ReadStreamBench { TotalBytes = totalBytes };
        bench.GlobalSetup();

        for (int call = 0; call < 2; call++)
        {
            Assert.Equal(totalBytes, await bench.CopyToMemoryStream());
            Assert.Equal(totalBytes, await bench.ReadIntoWriter());
        }
    }
}
