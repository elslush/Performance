using System.Buffers;

using Performance.Buffers;

namespace Performance.Tests;

public sealed class ResizableByteWriterReadFromTests
{
    /// <summary>Every test runs with both methods, which must do the same.</summary>
    public static TheoryData<bool> SyncAndAsync => [false, true];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(SyncAndAsync))]
    public async Task Appends_Everything_Whatever_The_Sizes(bool isAsync)
    {
        foreach (int length in (int[])[0, 1, 255, 256, 4095, 4096, 4097, 70_000, 1 << 20])
        {
            foreach (int pieceSize in (int[])[7, 4096, int.MaxValue])
            {
                if (length / pieceSize > 20_000) continue;
                foreach (bool tellsLength in (bool[])[false, true])
                {
                    var data = ScriptedStream.CreateData(length);
                    var source = new ScriptedStream(data) { PieceSize = pieceSize, IsSlow = pieceSize != 7, ReportedLength = tellsLength ? length : null };
                    using var writer = new ResizableByteWriter();
                    writer.Write([1, 2, 3]);

                    Assert.Equal(length, await Read(writer, source, long.MaxValue, isAsync));

                    Assert.True(writer.WrittenSpan[..3].SequenceEqual(new byte[] { 1, 2, 3 }));
                    Assert.True(writer.WrittenSpan[3..].SequenceEqual(data));
                    Assert.False(source.IsDisposed);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(SyncAndAsync))]
    public async Task Accepts_The_Limit_And_Refuses_One_More(bool isAsync)
    {
        foreach (int limit in (int[])[0, 1, 255, 256, 257, 4095, 4096, 5000, 100_000])
        {
            var data = ScriptedStream.CreateData(limit + 1);
            foreach (int pieceSize in (int[])[333, int.MaxValue])
            {
                using var writer = new ResizableByteWriter();
                Assert.Equal(limit, await Read(writer, new ScriptedStream(data[..limit]) { PieceSize = pieceSize }, limit, isAsync));
                Assert.True(writer.WrittenSpan.SequenceEqual(data.AsSpan(0, limit)));

                writer.Reset();
                writer.WriteByte(9);
                var tooLong = new ScriptedStream(data) { PieceSize = pieceSize };
                var exception = await Assert.ThrowsAsync<StreamLimitExceededException>(() => Read(writer, tooLong, limit, isAsync));

                Assert.Equal(limit, exception.MaximumLength);
                Assert.Equal(new byte[] { 9 }, writer.WrittenSpan.ToArray());
            }
        }
    }

    [Theory]
    [MemberData(nameof(SyncAndAsync))]
    public async Task Takes_At_Most_One_Byte_Too_Many_And_Little_Memory(bool isAsync)
    {
        var pool = new RecordingPool();
        using var writer = new ResizableByteWriter(pool);
        var source = new ScriptedStream(new byte[10_000_000]);

        await Assert.ThrowsAsync<StreamLimitExceededException>(() => Read(writer, source, 1_000, isAsync));

        Assert.Equal(1_001, source.BytesTaken);
        Assert.All(pool.Rented, length => Assert.InRange(length, 1, 1_024));
    }

    [Theory]
    [MemberData(nameof(SyncAndAsync))]
    public async Task Refuses_A_Known_Length_Before_Reading(bool isAsync)
    {
        using var writer = new ResizableByteWriter();
        var source = new ScriptedStream(new byte[2_000]) { ReportedLength = 2_000 };

        await Assert.ThrowsAsync<StreamLimitExceededException>(() => Read(writer, source, 1_999, isAsync));
        Assert.Equal(0, source.Reads);

        source.Position = 1;
        Assert.Equal(1_999, await Read(writer, source, 1_999, isAsync)); // only the rest counts
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 500)]
    [InlineData(false, 900_000)]
    [InlineData(true, 0)]
    [InlineData(true, 500)]
    [InlineData(true, 900_000)]
    public async Task Does_Not_Rely_On_The_Reported_Length(bool isAsync, long reportedLength)
    {
        var data = ScriptedStream.CreateData(50_000);
        using var writer = new ResizableByteWriter();

        Assert.Equal(50_000, await Read(writer, new ScriptedStream(data) { ReportedLength = reportedLength }, 1_000_000, isAsync));
        Assert.True(writer.WrittenSpan.SequenceEqual(data));

        writer.Reset();
        if (reportedLength > 40_000) return; // refused for its reported length already
        await Assert.ThrowsAsync<StreamLimitExceededException>(
            () => Read(writer, new ScriptedStream(data) { ReportedLength = reportedLength }, 40_000, isAsync));
        Assert.Equal(0, writer.Length);
    }

    [Theory]
    [MemberData(nameof(SyncAndAsync))]
    public async Task Known_Length_Needs_One_Array(bool isAsync)
    {
        // 262,144 fills an array to the last byte, so finding the end of the stream needs room as well.
        foreach (int length in (int[])[0, 100, 262_143, 262_144, 300_000])
        {
            var pool = new RecordingPool();
            using var writer = new ResizableByteWriter(pool);

            await Read(writer, new ScriptedStream(new byte[length]) { ReportedLength = length }, 1_000_000, isAsync);

            Assert.Single(pool.Rented);
        }
    }

    [Theory]
    [MemberData(nameof(SyncAndAsync))]
    public async Task Failure_Leaves_The_Writer_As_It_Was(bool isAsync)
    {
        foreach (int position in (int[])[0, 1, 10_000])
        {
            var failure = new IOException("The connection broke.");
            using var writer = new ResizableByteWriter();
            writer.Write([1, 2, 3]);

            var thrown = await Assert.ThrowsAsync<IOException>(
                () => Read(writer, new ScriptedStream(new byte[20_000]) { Failure = (position, failure) }, 1_000_000, isAsync));

            Assert.Same(failure, thrown);
            Assert.Equal(new byte[] { 1, 2, 3 }, writer.WrittenSpan.ToArray());
            Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
            writer.WriteByte(4);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, writer.WrittenSpan.ToArray());
        }
    }

    [Fact]
    public async Task Cancelling_Leaves_The_Writer_As_It_Was()
    {
        using var cancellation = new CancellationTokenSource();
        using var writer = new ResizableByteWriter();
        writer.WriteByte(7);
        var source = new ScriptedStream(new byte[100_000]) { PieceSize = 100, IsSlow = true };

        var reading = writer.ReadFromAsync(source, 1_000_000, cancellation.Token);
        await cancellation.CancelAsync();
        try
        {
            await reading;
            Assert.Fail("Reading 1,000 slow pieces was not expected to finish before the cancellation.");
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Equal(new byte[] { 7 }, writer.WrittenSpan.ToArray());
    }

    [Theory]
    [MemberData(nameof(SyncAndAsync))]
    public async Task Cancels_An_Earlier_Reservation(bool isAsync)
    {
        using var writer = new ResizableByteWriter(initialCapacity: 64);
        _ = writer.GetSpan(16);

        await Read(writer, new ScriptedStream([]), 10, isAsync);

        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
    }

    [Theory]
    [MemberData(nameof(SyncAndAsync))]
    public async Task Bad_Arguments_Throw_And_Change_Nothing(bool isAsync)
    {
        var writer = new ResizableByteWriter();
        writer.WriteByte(1);

        await Assert.ThrowsAsync<ArgumentNullException>(() => Read(writer, null!, 1, isAsync));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Read(writer, new ScriptedStream([]), -1, isAsync));
        await Assert.ThrowsAsync<NotSupportedException>(() => Read(writer, new ResizableByteWriter(), 1, isAsync)); // write-only
        Assert.Equal(new byte[] { 1 }, writer.WrittenSpan.ToArray());

        writer.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => Read(writer, new ScriptedStream([]), 1, isAsync));
    }

    [Fact]
    public async Task Result_Can_Be_Handed_Over()
    {
        var data = ScriptedStream.CreateData(100_000);
        using var writer = new ResizableByteWriter();
        await writer.ReadFromAsync(new ScriptedStream(data), 100_000, Token);

        using var owner = writer.Detach();

        Assert.True(owner.Memory.Span.SequenceEqual(data));
    }

    private static async Task<int> Read(ResizableByteWriter writer, Stream source, long maximumLength, bool isAsync)
        => isAsync ? await writer.ReadFromAsync(source, maximumLength, Token) : writer.ReadFrom(source, maximumLength);

    private sealed class RecordingPool : ArrayPool<byte>
    {
        public List<int> Rented { get; } = [];

        public override byte[] Rent(int minimumLength)
        {
            Rented.Add(minimumLength);
            return new byte[minimumLength];
        }

        public override void Return(byte[] array, bool clearArray = false) { }
    }
}
