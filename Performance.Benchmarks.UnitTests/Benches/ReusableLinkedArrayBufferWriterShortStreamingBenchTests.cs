using System.Reflection;

using BenchmarkDotNet.Attributes;

using Performance.Benchmarks.Benches;
using Performance.Buffers;

using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests;

public class ReusableLinkedArrayBufferWriterShortStreamingBenchTests
{
    [Fact]
    public void PublishedParameters_AreCoveredByExecutableCases()
    {
        int[] expectedTotalBytes = [64, 256, 1_024, 4_096];
        int[] expectedChunkSizes = [8, 32, 128];
        var expectedCases = expectedTotalBytes
            .SelectMany(totalBytes => expectedChunkSizes.Select(chunkSize => (totalBytes, chunkSize)))
            .ToArray();
        var executableCases = PublishedCartesianCases()
            .Select(row => ((int)row[0], (int)row[1]))
            .ToArray();

        Assert.Equal(expectedTotalBytes, GetPublishedParameters(
            nameof(ReusableLinkedArrayBufferWriterShortStreamingBench.TotalBytes)));
        Assert.Equal(expectedChunkSizes, GetPublishedParameters(
            nameof(ReusableLinkedArrayBufferWriterShortStreamingBench.ChunkSize)));
        Assert.Equal(12, executableCases.Length);
        Assert.Equal(expectedCases, executableCases);
    }

    public static IEnumerable<object[]> PublishedCartesianCases()
    {
        foreach (int totalBytes in GetPublishedParameters(
                     nameof(ReusableLinkedArrayBufferWriterShortStreamingBench.TotalBytes)))
        {
            foreach (int chunkSize in GetPublishedParameters(
                         nameof(ReusableLinkedArrayBufferWriterShortStreamingBench.ChunkSize)))
            {
                yield return [totalBytes, chunkSize];
            }
        }
    }

    [Fact]
    public void GlobalSetup_InitializesWriters_Source_AndSink()
    {
        var bench = new ReusableLinkedArrayBufferWriterShortStreamingBench
        {
            TotalBytes = 1_024,
            ChunkSize = 32
        };

        bench.GlobalSetup();

        var source = GetField<byte[]>(bench, "_source");
        var resizable = GetField<ResizableByteWriter>(bench, "_resizableWriter");
        var linked = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");
        var linkedFirst = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedFirstWriter");

        Assert.Equal(1_024, source.Length);
        Assert.Equal(0, resizable.WrittenSpan.Length);
        Assert.Equal(0, linked.TotalWritten);
        Assert.Equal(0, linkedFirst.TotalWritten);
        Assert.Equal(0L, bench.BytesWritten);
        Assert.Equal(0, bench.WriteCalls);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public async Task Resizable_WriteThenFlushAsync_WritesExpectedBytes_AndCleanupResetsSink(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = await bench.Resizable_WriteThenFlushAsync();

        var writer = GetField<ResizableByteWriter>(bench, "_resizableWriter");
        AssertStreamObservation(bench, totalBytes, result);
        Assert.Equal(0, writer.WrittenSpan.Length);

        bench.Cleanup();
        Assert.Equal(0L, bench.BytesWritten);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public async Task Linked_WriteThenFlushAsync_WritesExpectedBytes_AndResetsWriter(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = await bench.Linked_WriteThenFlushAsync();

        var writer = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");
        AssertStreamObservation(bench, totalBytes, result);
        Assert.Equal(0, writer.TotalWritten);

        bench.Cleanup();
        Assert.Equal(0L, bench.BytesWritten);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public async Task Linked_SpanThenFlushAsync_WritesExpectedBytes_AndResetsWriter(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = await bench.Linked_SpanThenFlushAsync();

        var writer = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");
        AssertStreamObservation(bench, totalBytes, result);
        Assert.Equal(0, writer.TotalWritten);

        bench.Cleanup();
        Assert.Equal(0L, bench.BytesWritten);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public async Task LinkedFirst_WriteThenFlushAsync_WritesExpectedBytes_AndResetsWriter(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = await bench.LinkedFirst_WriteThenFlushAsync();

        var writer = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedFirstWriter");
        AssertStreamObservation(bench, totalBytes, result);
        Assert.Equal(0, writer.TotalWritten);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public async Task LinkedPool_WriteThenFlushAsync_WritesExpectedBytes_AndReturnedWriterIsReset(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = await bench.LinkedPool_WriteThenFlushAsync();

        AssertStreamObservation(bench, totalBytes, result);

        var pooledWriter = ReusableLinkedArrayBufferWriterPool.Rent();
        Assert.Equal(0, pooledWriter.TotalWritten);
        ReusableLinkedArrayBufferWriterPool.Return(pooledWriter);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public async Task LinkedPool_SpanThenFlushAsync_WritesExpectedBytes_AndReturnedWriterIsReset(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = await bench.LinkedPool_SpanThenFlushAsync();

        AssertStreamObservation(bench, totalBytes, result);

        var pooledWriter = ReusableLinkedArrayBufferWriterPool.Rent();
        Assert.Equal(0, pooledWriter.TotalWritten);
        ReusableLinkedArrayBufferWriterPool.Return(pooledWriter);
    }

    private static ReusableLinkedArrayBufferWriterShortStreamingBench CreateBench(int totalBytes, int chunkSize)
    {
        var bench = new ReusableLinkedArrayBufferWriterShortStreamingBench
        {
            TotalBytes = totalBytes,
            ChunkSize = chunkSize,
            VerifyContent = true
        };
        bench.GlobalSetup();
        return bench;
    }

    private static T GetField<T>(object instance, string fieldName) where T : class
    {
        var field = instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);

        var value = field!.GetValue(instance);
        Assert.NotNull(value);
        return (T)value!;
    }

    private static void AssertStreamObservation(
        ReusableLinkedArrayBufferWriterShortStreamingBench bench,
        int totalBytes,
        ulong result)
    {
        Assert.Equal(totalBytes, bench.BytesWritten);
        Assert.Equal(1, bench.WriteCalls);
        Assert.Equal(totalBytes, bench.MaxWriteBytes);
        Assert.Equal(bench.SourceChecksum, bench.Checksum);
        Assert.Equal(bench.SourceChecksum, result);
    }

    private static int[] GetPublishedParameters(string fieldName)
    {
        var field = typeof(ReusableLinkedArrayBufferWriterShortStreamingBench).GetField(fieldName);
        Assert.NotNull(field);

        var parameters = field!.GetCustomAttribute<ParamsAttribute>();
        Assert.NotNull(parameters);
        return parameters!.Values.Cast<int>().ToArray();
    }
}
