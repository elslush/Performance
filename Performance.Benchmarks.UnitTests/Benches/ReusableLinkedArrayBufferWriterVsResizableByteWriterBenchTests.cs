using System.Reflection;

using BenchmarkDotNet.Attributes;

using Performance.Benchmarks.Benches;
using Performance.Buffers;

using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests;

public class ReusableLinkedArrayBufferWriterVsResizableByteWriterBenchTests
{
    [Fact]
    public void PublishedParameters_AreCoveredByExecutableCases()
    {
        int[] expectedTotalBytes = [4_096, 65_536];
        int[] expectedChunkSizes = [16, 256, 4_096];
        var expectedCases = expectedTotalBytes
            .SelectMany(totalBytes => expectedChunkSizes.Select(chunkSize => (totalBytes, chunkSize)))
            .ToArray();
        var executableCases = PublishedCartesianCases()
            .Select(row => ((int)row[0], (int)row[1]))
            .ToArray();

        Assert.Equal(expectedTotalBytes, GetPublishedParameters(
            nameof(ReusableLinkedArrayBufferWriterVsResizableByteWriterBench.TotalBytes)));
        Assert.Equal(expectedChunkSizes, GetPublishedParameters(
            nameof(ReusableLinkedArrayBufferWriterVsResizableByteWriterBench.ChunkSize)));
        Assert.Equal(6, executableCases.Length);
        Assert.Equal(expectedCases, executableCases);
    }

    public static IEnumerable<object[]> PublishedCartesianCases()
    {
        foreach (int totalBytes in GetPublishedParameters(
                     nameof(ReusableLinkedArrayBufferWriterVsResizableByteWriterBench.TotalBytes)))
        {
            foreach (int chunkSize in GetPublishedParameters(
                         nameof(ReusableLinkedArrayBufferWriterVsResizableByteWriterBench.ChunkSize)))
            {
                yield return [totalBytes, chunkSize];
            }
        }
    }

    [Fact]
    public void GlobalSetup_InitializesWriters_AndSource()
    {
        var bench = new ReusableLinkedArrayBufferWriterVsResizableByteWriterBench
        {
            TotalBytes = 65_536,
            ChunkSize = 16
        };

        bench.GlobalSetup();

        var source = GetField<byte[]>(bench, "_source");
        var resizable = GetField<ResizableByteWriter>(bench, "_resizableWriter");
        var linked = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");

        Assert.NotNull(source);
        Assert.Equal(65_536, source.Length);
        Assert.Equal(0, resizable.WrittenSpan.Length);
        Assert.Equal(0, linked.TotalWritten);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public void Resizable_WriteChunked_WritesExpectedCount_AndCleanupResets(int totalBytes, int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        int result = bench.Resizable_WriteChunked();

        var writer = GetField<ResizableByteWriter>(bench, "_resizableWriter");
        Assert.Equal(totalBytes, result);
        Assert.Equal(totalBytes, writer.WrittenSpan.Length);

        bench.Cleanup();
        Assert.Equal(0, writer.WrittenSpan.Length);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public void Linked_WriteChunked_WritesExpectedCount_AndCleanupResets(int totalBytes, int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        int result = bench.Linked_WriteChunked();

        var writer = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");
        Assert.Equal(totalBytes, result);
        Assert.Equal(totalBytes, writer.TotalWritten);

        bench.Cleanup();
        Assert.Equal(0, writer.TotalWritten);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public void Resizable_WriteSpanAdvanceChunked_WritesExpectedCount_AndCleanupResets(int totalBytes, int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        int result = bench.Resizable_WriteSpanAdvanceChunked();

        var writer = GetField<ResizableByteWriter>(bench, "_resizableWriter");
        Assert.Equal(totalBytes, result);
        Assert.Equal(totalBytes, writer.WrittenSpan.Length);

        bench.Cleanup();
        Assert.Equal(0, writer.WrittenSpan.Length);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public void Linked_WriteSpanAdvanceChunked_WritesExpectedCount_AndCleanupResets(int totalBytes, int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        int result = bench.Linked_WriteSpanAdvanceChunked();

        var writer = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");
        Assert.Equal(totalBytes, result);
        Assert.Equal(totalBytes, writer.TotalWritten);

        bench.Cleanup();
        Assert.Equal(0, writer.TotalWritten);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public void LinkedPool_RentWriteReturn_LeavesPooledWriterReset(int totalBytes, int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        int result = bench.LinkedPool_RentWriteReturn();

        Assert.Equal(totalBytes, result);
        var pooled = ReusableLinkedArrayBufferWriterPool.Rent();
        Assert.Equal(0, pooled.TotalWritten);
        ReusableLinkedArrayBufferWriterPool.Return(pooled);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public void LinkedPool_RentSpanAdvanceReturn_LeavesPooledWriterReset(int totalBytes, int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        int result = bench.LinkedPool_RentSpanAdvanceReturn();

        Assert.Equal(totalBytes, result);
        var pooled = ReusableLinkedArrayBufferWriterPool.Rent();
        Assert.Equal(0, pooled.TotalWritten);
        ReusableLinkedArrayBufferWriterPool.Return(pooled);
    }

    private static ReusableLinkedArrayBufferWriterVsResizableByteWriterBench CreateBench(int totalBytes, int chunkSize)
    {
        var bench = new ReusableLinkedArrayBufferWriterVsResizableByteWriterBench
        {
            TotalBytes = totalBytes,
            ChunkSize = chunkSize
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

    private static int[] GetPublishedParameters(string fieldName)
    {
        var field = typeof(ReusableLinkedArrayBufferWriterVsResizableByteWriterBench).GetField(fieldName);
        Assert.NotNull(field);

        var parameters = field!.GetCustomAttribute<ParamsAttribute>();
        Assert.NotNull(parameters);
        return parameters!.Values.Cast<int>().ToArray();
    }
}
