using Performance.Benchmarks.Benches;

using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests;

/// <summary>
/// Checks that the methods compared in a benchmark do the same work, and still do on a second call, since
/// BenchmarkDotNet calls each one many times on the same instance.
/// </summary>
public class AddedBenchTests
{
    [Theory]
    [InlineData(256)]
    [InlineData(65_536)]
    public void WriterGrowth_EveryMethodWritesTheWholePayload(int totalItems)
    {
        var bench = new WriterGrowthBench { TotalItems = totalItems };
        bench.GlobalSetup();

        for (int call = 0; call < 2; call++)
        {
            Assert.Equal(totalItems, bench.MemoryStream_Fill());
            Assert.Equal(totalItems, bench.ArrayBufferWriter_Fill());
            Assert.Equal(totalItems, bench.ResizableByteWriter_Fill());
            Assert.Equal(totalItems, bench.ResizableByteWriter_Presized());
            Assert.Equal(totalItems, bench.LinkedPool_Fill());
            Assert.Equal(totalItems, bench.StringBuilder_Fill());
            Assert.Equal(totalItems, bench.ResizableSpanWriter_Fill());
        }
    }

    [Theory]
    [InlineData(64)]
    [InlineData(4_096)]
    public async Task StreamApi_EveryMethodWritesTheSameAmountAsItsCounterpart(int chunkSize)
    {
        var bench = new ResizableByteWriterStreamApiBench { ChunkSize = chunkSize };
        bench.GlobalSetup();

        for (int call = 0; call < 2; call++)
        {
            Assert.Equal(65_536, await bench.MemoryStream_WriteAsync());
            Assert.Equal(65_536, await bench.Writer_WriteAsync());
            Assert.Equal(65_536, bench.Writer_BufferWriterExtension());
            Assert.Equal(chunkSize, bench.MemoryStream_WriteByte());
            Assert.Equal(chunkSize, bench.Writer_WriteByte());
        }
    }

    [Fact]
    public void ByteSplit_BothMethodsFindTheSameTokens()
    {
        var bench = new ByteWhitespaceSplitBench { Length = 1_024 };
        bench.GlobalSetup();

        int expected = bench.DecodeThenSplit();

        Assert.InRange(expected, 1, 1_023);
        Assert.Equal(expected, bench.SplitBytes());
    }

    [Theory]
    [InlineData(0.002)]
    [InlineData(0.20)]
    public void SeparatorSplit_EveryMethodCoversTheSameText(double separatorRatio)
    {
        var bench = new SpanSplitEnumeratorBench { Length = 1_024, SeparatorRatio = separatorRatio };
        bench.Setup();

        int expected = bench.StringSplit();

        Assert.Equal(expected, bench.SpanSplitEnumerator());
        Assert.Equal(expected, bench.MemoryExtensionsSplit());
        Assert.Equal(expected, bench.ManualIndexOfLoop());
    }

    [Theory]
    [InlineData(0.002, 3)]
    [InlineData(0.20, 8)]
    public void AnySeparatorSplit_EveryMethodCoversTheSameText(double separatorRatio, int separatorCount)
    {
        var bench = new SpanSplitAnyEnumeratorBench { Length = 8_192, SeparatorRatio = separatorRatio, SeparatorCount = separatorCount };
        bench.GlobalSetup();

        int expected = bench.StringSplit();

        Assert.InRange(expected, 1, 8_191);
        Assert.Equal(expected, bench.SpanSplitAny());
        Assert.Equal(expected, bench.MemoryExtensionsSplitAny());
    }

    [Theory]
    [InlineData(4_096)]
    [InlineData(4_194_304)]
    public void LinkedRead_BothMethodsReadEverything(int totalBytes)
    {
        var bench = new ReusableLinkedArrayBufferWriterReadBench { TotalBytes = totalBytes };
        bench.GlobalSetup();

        for (int call = 0; call < 2; call++)
        {
            Assert.Equal(totalBytes, bench.ReadThroughArray());
            Assert.Equal(totalBytes, bench.ReadThroughSequence());
        }
    }

    [Theory]
    [InlineData(SeparatorKind.Ascii)]
    [InlineData(SeparatorKind.Mixed)]
    [InlineData(SeparatorKind.UnicodeOnly)]
    public void SeparatorSplit_EveryMethodFindsTheSameTokens(SeparatorKind separators)
    {
        var bench = new WhitespaceSplitSeparatorBench { Length = 4_096, Separators = separators };
        bench.GlobalSetup();

        int expected = bench.StringSplit();

        Assert.InRange(expected, 1, 4_095);
        Assert.Equal(expected, bench.Original());
        Assert.Equal(expected, bench.Current());
    }
}
