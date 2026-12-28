using System.Reflection;

using BenchmarkDotNet.Attributes;

using Performance.Benchmarks.Benches;
using Performance.Buffers;

using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests;

public class ReusableLinkedArrayBufferWriterLargePayloadBenchTests
{
    [Fact]
    public void PublishedParameters_AreCoveredByExecutableCases()
    {
        int[] expectedTotalBytes = [262_144, 1_048_576, 4_194_304, 16_777_216];
        int[] expectedChunkSizes = [256, 4_096, 65_536];
        var expectedCases = expectedTotalBytes
            .SelectMany(totalBytes => expectedChunkSizes.Select(chunkSize => (totalBytes, chunkSize)))
            .ToArray();
        var executableCases = PublishedCartesianCases()
            .Select(row => ((int)row[0], (int)row[1]))
            .ToArray();

        Assert.Equal(expectedTotalBytes, GetPublishedParameters(
            nameof(ReusableLinkedArrayBufferWriterLargePayloadBench.TotalBytes)));
        Assert.Equal(expectedChunkSizes, GetPublishedParameters(
            nameof(ReusableLinkedArrayBufferWriterLargePayloadBench.ChunkSize)));
        Assert.Equal(12, executableCases.Length);
        Assert.Equal(expectedCases, executableCases);
    }

    public static IEnumerable<object[]> PublishedCartesianCases()
    {
        foreach (int totalBytes in GetPublishedParameters(
                     nameof(ReusableLinkedArrayBufferWriterLargePayloadBench.TotalBytes)))
        {
            foreach (int chunkSize in GetPublishedParameters(
                         nameof(ReusableLinkedArrayBufferWriterLargePayloadBench.ChunkSize)))
            {
                yield return [totalBytes, chunkSize];
            }
        }
    }

    [Fact]
    public void GlobalSetup_InitializesSource_Writers_AndSinks()
    {
        var bench = CreateBench(262_144, 4_096);

        var source = GetField<byte[]>(bench, "_source");
        var resizable = GetField<ResizableByteWriter>(bench, "_resizableWriter");
        var linked = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");

        Assert.Equal(262_144, source.Length);
        Assert.Equal(0, resizable.WrittenSpan.Length);
        Assert.Equal(0, linked.TotalWritten);
        Assert.Equal(0L, bench.StreamBytesWritten);
        Assert.Equal(0, bench.StreamWriteCalls);
        Assert.Equal(0L, bench.SegmentBytesConsumed);
        Assert.Equal(0, bench.SegmentsConsumed);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public async Task Resizable_FillThenSingleFlushAsync_WritesOrderedPayload_Once_AndResetsWriter(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = await bench.Resizable_FillThenSingleFlushAsync();

        var resizable = GetField<ResizableByteWriter>(bench, "_resizableWriter");
        Assert.Equal(totalBytes, bench.StreamBytesWritten);
        Assert.Equal(1, bench.StreamWriteCalls);
        Assert.Equal(totalBytes, bench.MaxStreamWriteBytes);
        Assert.Equal(bench.SourceChecksum, bench.StreamChecksum);
        Assert.Equal(bench.SourceChecksum, result);
        Assert.Equal(0, resizable.WrittenSpan.Length);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public async Task Linked_FillThenSegmentFlushAsync_PreservesOrder_UsesDirectSegments_AndResetsWriter(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = await bench.Linked_FillThenSegmentFlushAsync();

        var linked = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");
        Assert.Equal(totalBytes, bench.StreamBytesWritten);
        Assert.Equal(bench.SourceChecksum, bench.StreamChecksum);
        Assert.Equal(bench.SourceChecksum, result);
        Assert.Equal(0, linked.TotalWritten);

        if (totalBytes > 262_144)
        {
            Assert.True(bench.StreamWriteCalls > 1);
            Assert.InRange(bench.MinStreamWriteBytes, 1, totalBytes - 1);
            Assert.True(bench.MaxStreamWriteBytes < totalBytes);
        }
        else
        {
            Assert.Equal(1, bench.StreamWriteCalls);
        }
    }

    [Fact]
    public async Task Linked_FillThenSegmentFlushAsync_ResetWriterSupportsSubsequentReuse()
    {
        var bench = CreateBench(1_048_576, 65_536);
        var linked = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");

        ulong firstResult = await bench.Linked_FillThenSegmentFlushAsync();
        Assert.Equal(0, linked.TotalWritten);
        Assert.Equal(bench.SourceChecksum, firstResult);

        bench.Cleanup();
        ulong secondResult = await bench.Linked_FillThenSegmentFlushAsync();

        Assert.Same(linked, GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter"));
        Assert.Equal(0, linked.TotalWritten);
        Assert.Equal(1_048_576L, bench.StreamBytesWritten);
        Assert.True(bench.StreamWriteCalls > 1);
        Assert.Equal(bench.SourceChecksum, secondResult);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public async Task Linked_FillThenToArraySingleFlushAsync_MaterializesComparisonPath_Once_AndResetsWriter(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = await bench.Linked_FillThenToArraySingleFlushAsync();

        var linked = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");
        Assert.Equal(totalBytes, bench.StreamBytesWritten);
        Assert.Equal(1, bench.StreamWriteCalls);
        Assert.Equal(totalBytes, bench.MaxStreamWriteBytes);
        Assert.Equal(bench.SourceChecksum, bench.StreamChecksum);
        Assert.Equal(bench.SourceChecksum, result);
        Assert.Equal(0, linked.TotalWritten);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public void Resizable_FillThenSegmentConsume_ConsumesOrderedPayload_AsOneView_AndResetsWriter(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = bench.Resizable_FillThenSegmentConsume();

        var resizable = GetField<ResizableByteWriter>(bench, "_resizableWriter");
        Assert.Equal(totalBytes, bench.SegmentBytesConsumed);
        Assert.Equal(1, bench.SegmentsConsumed);
        Assert.Equal(totalBytes, bench.MaxSegmentBytes);
        Assert.Equal(bench.SourceChecksum, bench.SegmentChecksum);
        Assert.Equal(bench.SourceChecksum, result);
        Assert.Equal(0, resizable.WrittenSpan.Length);
    }

    [Theory]
    [MemberData(nameof(PublishedCartesianCases))]
    public void Linked_FillThenSegmentConsume_EnumeratesOrderedNonEmptyViews_AndResetsWriter(
        int totalBytes,
        int chunkSize)
    {
        var bench = CreateBench(totalBytes, chunkSize);

        ulong result = bench.Linked_FillThenSegmentConsume();

        var linked = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");
        Assert.Equal(totalBytes, bench.SegmentBytesConsumed);
        if (totalBytes > 262_144)
        {
            Assert.True(bench.SegmentsConsumed > 1);
            Assert.InRange(bench.MinSegmentBytes, 1, totalBytes - 1);
            Assert.InRange(bench.MaxSegmentBytes, 1, totalBytes - 1);
        }
        else
        {
            Assert.Equal(1, bench.SegmentsConsumed);
            Assert.Equal(totalBytes, bench.MinSegmentBytes);
            Assert.Equal(totalBytes, bench.MaxSegmentBytes);
        }
        Assert.Equal(bench.SourceChecksum, bench.SegmentChecksum);
        Assert.Equal(bench.SourceChecksum, result);
        Assert.Equal(0, linked.TotalWritten);
    }

    [Fact]
    public async Task Cleanup_ResetsWriters_AndSinks()
    {
        var bench = CreateBench(1_048_576, 4_096);
        await bench.Resizable_FillThenSingleFlushAsync();
        bench.Linked_FillThenSegmentConsume();

        bench.Cleanup();

        var resizable = GetField<ResizableByteWriter>(bench, "_resizableWriter");
        var linked = GetField<ReusableLinkedArrayBufferWriter>(bench, "_linkedWriter");

        Assert.Equal(0, resizable.WrittenSpan.Length);
        Assert.Equal(0, linked.TotalWritten);
        Assert.Equal(0L, bench.StreamBytesWritten);
        Assert.Equal(0, bench.StreamWriteCalls);
        Assert.Equal(0, bench.MinStreamWriteBytes);
        Assert.Equal(0, bench.MaxStreamWriteBytes);
        Assert.Equal(0L, bench.SegmentBytesConsumed);
        Assert.Equal(0, bench.SegmentsConsumed);
        Assert.Equal(0, bench.MinSegmentBytes);
        Assert.Equal(0, bench.MaxSegmentBytes);
    }

    private static ReusableLinkedArrayBufferWriterLargePayloadBench CreateBench(int totalBytes, int chunkSize)
    {
        var bench = new ReusableLinkedArrayBufferWriterLargePayloadBench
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

    private static int[] GetPublishedParameters(string fieldName)
    {
        var field = typeof(ReusableLinkedArrayBufferWriterLargePayloadBench).GetField(fieldName);
        Assert.NotNull(field);

        var parameters = field!.GetCustomAttribute<ParamsAttribute>();
        Assert.NotNull(parameters);
        return parameters!.Values.Cast<int>().ToArray();
    }
}
