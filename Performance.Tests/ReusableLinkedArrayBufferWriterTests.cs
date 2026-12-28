using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

using Performance.Buffers;

using Xunit;

namespace Performance.Tests;

public sealed class ReusableLinkedArrayBufferWriterTests
{
    [Fact]
    public void Constructor_WithoutFirstBuffer_UsesSentinel()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        Assert.Empty(writer.DangerousGetFirstBuffer());
        Assert.Equal(0, writer.TotalWritten);
        Assert.Equal(0, writer.WrittenCount);
        Assert.Equal(ReadOnlyMemory<byte>.Empty, writer.WrittenMemory);
    }

    [Fact]
    public void Constructor_WithFirstBuffer_AllocatesInitialBuffer()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false);

        Assert.True(writer.DangerousGetFirstBuffer().Length >= 262_144);
        Assert.Empty(writer.WrittenSpan.ToArray());
    }

    [Fact]
    public void GetSpan_DefaultSizeHint_ReturnsWritableSpan()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        var span = writer.GetSpan();

        Assert.True(span.Length >= 8);
    }

    [Fact]
    public void GetMemory_DefaultSizeHint_ReturnsWritableMemory()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        var memory = writer.GetMemory();

        Assert.True(memory.Length >= 8);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void GetSpan_NegativeSizeHint_ThrowsArgumentOutOfRangeException(int sizeHint)
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        Assert.Throws<ArgumentOutOfRangeException>(() => writer.GetSpan(sizeHint));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void GetMemory_NegativeSizeHint_ThrowsArgumentOutOfRangeException(int sizeHint)
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        Assert.Throws<ArgumentOutOfRangeException>(() => writer.GetMemory(sizeHint));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Advance_Negative_ThrowsArgumentOutOfRangeException(int count)
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        Assert.Throws<ArgumentOutOfRangeException>(() => writer.Advance(count));
    }

    [Fact]
    public void Advance_WithoutReservation_ThrowsInvalidOperationException()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        var ex = Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
        Assert.Equal("Cannot advance past the end of the reserved buffer segment.", ex.Message);
    }

    [Fact]
    public void Advance_ZeroWithoutReservation_IsNoOp()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        writer.Advance(0);

        Assert.Equal(0, writer.TotalWritten);
    }

    [Fact]
    public void Advance_OverReservation_ThrowsInvalidOperationException()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        _ = writer.GetSpan(4);

        Assert.Throws<InvalidOperationException>(() => writer.Advance(int.MaxValue));
    }

    [Fact]
    public void Advance_ZeroWithReservation_ClearsReservation()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        _ = writer.GetSpan(16);

        writer.Advance(0);

        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
    }

    [Fact]
    public void GetSpan_WriteThenAdvance_WritesData()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        var span = writer.GetSpan(4);
        span[0] = 1;
        span[1] = 2;
        span[2] = 3;
        span[3] = 4;

        writer.Advance(4);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, writer.WrittenSpan.ToArray());
        Assert.Equal(4, writer.TotalWritten);
    }

    [Fact]
    public void GetMemory_WriteThenAdvance_WritesData()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        var memory = writer.GetMemory(3);
        memory.Span[0] = 9;
        memory.Span[1] = 8;
        memory.Span[2] = 7;

        writer.Advance(3);

        Assert.Equal(new byte[] { 9, 8, 7 }, writer.WrittenMemory.ToArray());
    }

    [Fact]
    public void WriteByte_Appends()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        writer.WriteByte(1);
        writer.WriteByte(2);
        writer.WriteByte(3);

        Assert.Equal(new byte[] { 1, 2, 3 }, writer.WrittenSpan.ToArray());
    }

    [Fact]
    public void Write_Array_Span_Memory_Accumulates()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        writer.Write(new byte[] { 1, 2 });
        writer.Write(new byte[] { 3, 4 }.AsSpan());
        writer.Write(new byte[] { 5, 6 }.AsMemory());

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, writer.WrittenMemory.ToArray());
    }

    [Fact]
    public void Write_EmptySpan_DoesNotChangeContent()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2, 3 });

        writer.Write(ReadOnlySpan<byte>.Empty);

        Assert.Equal(new byte[] { 1, 2, 3 }, writer.WrittenSpan.ToArray());
    }

    [Fact]
    public void Write_NullArray_ThrowsArgumentNullException()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        Assert.Throws<ArgumentNullException>(() => writer.Write((byte[])null!));
    }

    [Fact]
    public void DirectWrite_InvalidatesOutstandingReservation()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        _ = writer.GetSpan(32);

        writer.Write(new byte[] { 7, 8, 9 });

        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
        Assert.Equal(new byte[] { 7, 8, 9 }, writer.WrittenSpan.ToArray());
    }

    [Fact]
    public void WriteByte_InvalidatesOutstandingReservation()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        _ = writer.GetMemory(32);

        writer.WriteByte(42);

        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
        Assert.Equal(new byte[] { 42 }, writer.WrittenSpan.ToArray());
    }

    [Fact]
    public void Reset_OnEmptyWriter_IsSafe()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        writer.Reset();
        writer.Reset();

        Assert.Equal(0, writer.TotalWritten);
    }

    [Fact]
    public void Reset_AfterWrites_ClearsContent()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2, 3 });

        writer.Reset();

        Assert.Equal(0, writer.TotalWritten);
        Assert.Empty(writer.WrittenSpan.ToArray());
    }

    [Fact]
    public void Reset_AfterGetSpanWithoutAdvance_ClearsReservation()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        _ = writer.GetSpan(10);

        writer.Reset();

        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
    }

    [Fact]
    public void Reset_AfterGetMemoryWithoutAdvance_ClearsReservation()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        _ = writer.GetMemory(10);

        writer.Reset();

        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
    }

    [Fact]
    public void ToArray_Empty_ReturnsArrayEmpty()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        var data = writer.ToArray();

        Assert.Empty(data);
    }

    [Fact]
    public void ToArray_DoesNotResetWriter()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2, 3 });

        var data = writer.ToArray();

        Assert.Equal(new byte[] { 1, 2, 3 }, data);
        Assert.Equal(3, writer.TotalWritten);
        Assert.Equal(new byte[] { 1, 2, 3 }, writer.WrittenSpan.ToArray());
    }

    [Fact]
    public void ToArrayAndReset_Empty_ClearsOutstandingReservation()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        _ = writer.GetSpan(5);

        var data = writer.ToArrayAndReset();

        Assert.Empty(data);
        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
    }

    [Fact]
    public void ToArrayAndReset_ReturnsData_AndResetsState()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 5, 6, 7, 8 });

        var data = writer.ToArrayAndReset();

        Assert.Equal(new byte[] { 5, 6, 7, 8 }, data);
        Assert.Equal(0, writer.TotalWritten);
        Assert.Empty(writer.WrittenSpan.ToArray());
    }

    [Fact]
    public void ToArrayAndReset_MultiSegment_ConcatenatesInOrder()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        var first = CreateSequence(0, 262_144);
        var second = CreateSequence(10, 128);

        writer.Write(first);
        writer.Write(second);

        var data = writer.ToArrayAndReset();

        Assert.Equal(first.Length + second.Length, data.Length);
        Assert.True(data.AsSpan(0, first.Length).SequenceEqual(first));
        Assert.True(data.AsSpan(first.Length).SequenceEqual(second));
        Assert.Equal(0, writer.TotalWritten);
    }

    [Fact]
    public async Task WriteToAndResetAsync_Empty_ClearsOutstandingReservation()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        _ = writer.GetMemory(16);
        await using var stream = new MemoryStream();

        await writer.WriteToAndResetAsync(stream, TestContext.Current.CancellationToken);

        Assert.Empty(stream.ToArray());
        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
    }

    [Fact]
    public async Task WriteToAndResetAsync_WritesAndResets()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 4, 5, 6, 7 });
        await using var stream = new MemoryStream();

        await writer.WriteToAndResetAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal(new byte[] { 4, 5, 6, 7 }, stream.ToArray());
        Assert.Equal(0, writer.TotalWritten);
    }

    [Fact]
    public async Task WriteToAndResetAsync_MultiSegment_WritesAllData()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        var first = CreateSequence(0, 262_144);
        var second = CreateSequence(20, 64);
        writer.Write(first);
        writer.Write(second);
        await using var stream = new MemoryStream();

        await writer.WriteToAndResetAsync(stream, TestContext.Current.CancellationToken);

        var data = stream.ToArray();
        Assert.Equal(first.Length + second.Length, data.Length);
        Assert.True(data.AsSpan(0, first.Length).SequenceEqual(first));
        Assert.True(data.AsSpan(first.Length).SequenceEqual(second));
        Assert.Equal(0, writer.TotalWritten);
    }

    [Fact]
    public void TryGetWrittenMemory_Empty_ReturnsTrueWithEmpty()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        var success = writer.TryGetWrittenMemory(out var memory);

        Assert.True(success);
        Assert.Equal(ReadOnlyMemory<byte>.Empty, memory);
    }

    [Fact]
    public void TryGetWrittenMemory_SingleCurrentSegment_ReturnsTrue()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2, 3, 4 });

        var success = writer.TryGetWrittenMemory(out var memory);

        Assert.True(success);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, memory.ToArray());
    }

    [Fact]
    public void TryGetWrittenMemory_UseFirstBufferOnly_ReturnsTrue()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false);
        var span = writer.GetSpan(4);
        span[0] = 11;
        span[1] = 12;
        span[2] = 13;
        span[3] = 14;
        writer.Advance(4);

        var success = writer.TryGetWrittenMemory(out var memory);

        Assert.True(success);
        Assert.Equal(new byte[] { 11, 12, 13, 14 }, memory.ToArray());
    }

    [Fact]
    public void TryGetWrittenMemory_MultiSegment_ReturnsFalse()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(CreateSequence(0, 262_144));
        writer.Write(new byte[] { 1 }); // force next segment

        var success = writer.TryGetWrittenMemory(out var memory);

        Assert.False(success);
        Assert.Equal(default, memory);
    }

    [Fact]
    public void WrittenMemory_MultiSegment_MatchesToArray()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(CreateSequence(0, 262_144));
        writer.Write(CreateSequence(100, 32));

        var written = writer.WrittenMemory.ToArray();
        var copy = writer.ToArray();

        Assert.Equal(copy, written);
    }

    [Fact]
    public void Enumerator_Empty_HasNoItems()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        var enumerator = writer.GetEnumerator();
        var hasValue = enumerator.MoveNext();

        Assert.False(hasValue);
    }

    [Fact]
    public void Enumerator_FirstBufferOnly_YieldsSingleChunk()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false);
        writer.Write(new byte[] { 7, 8, 9 });

        var chunks = writer.GetEnumerator().ToEnumerable().Select(x => x.ToArray()).ToList();

        Assert.Single(chunks);
        Assert.Equal(new byte[] { 7, 8, 9 }, chunks[0]);
    }

    [Fact]
    public void Enumerator_MultiSegment_YieldsChunksInOrder()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(CreateSequence(0, 262_144));
        writer.Write(new byte[] { 9, 8, 7, 6 });

        var chunks = writer.GetEnumerator().ToEnumerable().Select(x => x.ToArray()).ToList();

        Assert.True(chunks.Count >= 2);
        Assert.True(chunks[0].SequenceEqual(CreateSequence(0, 262_144)));
        Assert.True(chunks[^1].SequenceEqual(new byte[] { 9, 8, 7, 6 }));
    }

    [Fact]
    public void Enumerator_Reset_ThrowsNotSupportedException()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        var enumerator = writer.GetEnumerator();

        Assert.Throws<NotSupportedException>(() => enumerator.Reset());
    }

    [Fact]
    public void Enumerator_NonGenericCurrent_ThrowsNotSupportedException()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1 });
        IEnumerator enumerator = writer.GetEnumerator();

        _ = enumerator.MoveNext();
        Assert.Throws<NotSupportedException>(() => _ = enumerator.Current);
    }

    [Fact]
    public void Pool_ReturnThenRent_ReusesInstance_AndResets()
    {
        var writer = ReusableLinkedArrayBufferWriterPool.Rent();
        writer.Write(new byte[] { 1, 2, 3 });

        ReusableLinkedArrayBufferWriterPool.Return(writer);
        var reused = ReusableLinkedArrayBufferWriterPool.Rent();

        Assert.Same(writer, reused);
        Assert.Equal(0, reused.TotalWritten);
        Assert.Empty(reused.WrittenSpan.ToArray());
    }

    [Fact]
    public void Pool_SecondReturn_Throws_AndKeepsOneEntry()
    {
        var writer = ReusableLinkedArrayBufferWriterPool.Rent();
        ReusableLinkedArrayBufferWriterPool.Return(writer);

        Assert.Throws<InvalidOperationException>(() => ReusableLinkedArrayBufferWriterPool.Return(writer));

        var pooled = DrainPoolInFifoOrder();
        Assert.Single(pooled, candidate => ReferenceEquals(candidate, writer));
        RestorePoolInFifoOrder(pooled); // a rented writer can be returned again
    }

    /// <summary>
    /// Past 2 GiB the size no longer fits the int properties. The count is set directly, because writing
    /// that much would need more memory than a test should take.
    /// </summary>
    [Fact]
    public async Task BeyondTwoGiB_SizeThrows_ButTheDataIsStillSent()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2 });
        TotalWrittenField(writer) = uint.MaxValue; // one more byte would wrap a 32-bit count to 0
        writer.WriteByte(3);

        Assert.Throws<OverflowException>(() => writer.TotalWritten);
        Assert.Throws<OverflowException>(() => writer.WrittenCount);
        Assert.Throws<OverflowException>(() => writer.ToArray());

        var stream = new SegmentRecordingStream();
        await writer.WriteToAndResetAsync(stream, TestContext.Current.CancellationToken);

        AssertRecordedBytes([1, 2, 3], stream.Writes);
        AssertWriterIsEmptyAndReusable(writer);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "totalWritten")]
    private static extern ref long TotalWrittenField(ReusableLinkedArrayBufferWriter writer);

    [Fact]
    public async Task WriteToAndResetAsync_SkipsEmptyPieces()
    {
        // The write is too large for the first buffer, which stays empty.
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false);
        writer.GetSpan(300_000).Fill(7);
        writer.Advance(300_000);
        // The reservation is too large for the rest of that segment, and is never advanced.
        _ = writer.GetSpan(5_000_000);

        var stream = new SegmentRecordingStream();
        await writer.WriteToAndResetAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal(300_000, Assert.Single(stream.Writes).Length);
    }

    [Fact]
    public void DangerousFirstBuffer_UseFirstBufferTrue_RetainedAcrossReset()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false);
        var before = writer.DangerousGetFirstBuffer();
        writer.Write(new byte[] { 1, 2, 3 });
        writer.Reset();
        var after = writer.DangerousGetFirstBuffer();

        Assert.Same(before, after);
    }

    private static byte[] CreateSequence(int seed, int count)
    {
        var data = new byte[count];
        for (int i = 0; i < count; i++)
        {
            data[i] = (byte)((seed + i) % 251);
        }
        return data;
    }

    // -------- Pinned buffer construction --------

    [Fact]
    public void Constructor_Pinned_AllocatesInitialBuffer()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: true);

        Assert.True(writer.DangerousGetFirstBuffer().Length >= 262_144);
        Assert.Equal(0, writer.TotalWritten);
    }

    [Fact]
    public void Constructor_NotPinned_NoFirstBuffer_Works()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: true);

        Assert.Empty(writer.DangerousGetFirstBuffer());
        Assert.Equal(0, writer.TotalWritten);
    }

    // -------- WrittenCount and TotalWritten agree --------

    [Fact]
    public void WrittenCount_Equals_TotalWritten()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2, 3 });

        Assert.Equal(writer.TotalWritten, writer.WrittenCount);
        Assert.Equal(3, writer.WrittenCount);
    }

    // -------- Write reuse after ToArrayAndReset --------

    [Fact]
    public void ToArrayAndReset_ThenWrite_ProducesCorrectData()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2, 3 });
        _ = writer.ToArrayAndReset();

        writer.Write(new byte[] { 4, 5 });

        Assert.Equal(new byte[] { 4, 5 }, writer.WrittenSpan.ToArray());
        Assert.Equal(2, writer.TotalWritten);
    }

    // -------- Write reuse after WriteToAndResetAsync --------

    [Fact]
    public async Task WriteToAndResetAsync_ThenWrite_ProducesCorrectData()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2, 3 });
        await using var stream = new MemoryStream();
        await writer.WriteToAndResetAsync(stream, TestContext.Current.CancellationToken);

        writer.Write(new byte[] { 7, 8 });

        Assert.Equal(new byte[] { 7, 8 }, writer.WrittenSpan.ToArray());
    }

    // -------- firstBuffer + extra segments --------

    [Fact]
    public void FirstBuffer_Plus_ExtraSegments_AccumulatesCorrectly()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false);
        var first = CreateSequence(0, 262_144);
        var second = CreateSequence(50, 1024);

        writer.Write(first);
        writer.Write(second);

        Assert.Equal(first.Length + second.Length, writer.TotalWritten);
        var result = writer.ToArray();
        Assert.True(result.AsSpan(0, first.Length).SequenceEqual(first));
        Assert.True(result.AsSpan(first.Length).SequenceEqual(second));
    }

    // -------- WriteByte interleaved with Write --------

    [Fact]
    public void WriteByte_Interleaved_With_Write_Accumulates()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        writer.WriteByte(1);
        writer.Write(new byte[] { 2, 3 });
        writer.WriteByte(4);
        writer.Write(new byte[] { 5, 6, 7 }.AsSpan());
        writer.WriteByte(8);

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, writer.WrittenSpan.ToArray());
        Assert.Equal(8, writer.TotalWritten);
    }

    // -------- Write empty array --------

    [Fact]
    public void Write_EmptyArray_DoesNotThrow()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(Array.Empty<byte>());

        Assert.Equal(0, writer.TotalWritten);
    }

    // -------- Multiple resets --------

    [Fact]
    public void Multiple_Reset_Cycles_Work()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false);

        for (int i = 0; i < 5; i++)
        {
            writer.Write(new byte[] { (byte)i, (byte)(i + 1) });
            Assert.Equal(2, writer.TotalWritten);
            writer.Reset();
            Assert.Equal(0, writer.TotalWritten);
        }
    }

    // -------- Multiple independent instances --------

    [Fact]
    public void Constructor_Multiple_CreatesIndependentInstances()
    {
        var w1 = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        var w2 = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        w1.Write(new byte[] { 1, 2 });
        w2.Write(new byte[] { 3, 4, 5 });

        Assert.NotSame(w1, w2);
        Assert.Equal(2, w1.TotalWritten);
        Assert.Equal(3, w2.TotalWritten);
    }

    // -------- GetSpan/GetMemory interleaving --------

    [Fact]
    public void GetMemory_After_GetSpan_UsesLatestReservation()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        _ = writer.GetSpan(4);
        var mem = writer.GetMemory(8);
        mem.Span[0] = 99;
        writer.Advance(1);

        Assert.Equal(new byte[] { 99 }, writer.WrittenSpan.ToArray());
    }

    // -------- Large write that exceeds multiple buffers --------

    [Fact]
    public void Write_VeryLargePayload_SpansMultipleSegments()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        var data = CreateSequence(0, 1_000_000);

        writer.Write(data);

        Assert.Equal(1_000_000, writer.TotalWritten);
        Assert.True(writer.WrittenSpan.SequenceEqual(data));
    }

    // -------- Enumerator Dispose is safe --------

    [Fact]
    public void Enumerator_Dispose_IsSafe()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 1, 2 });

        var enumerator = writer.GetEnumerator();
        while (enumerator.MoveNext()) { }
        enumerator.Dispose(); // should not throw
    }

    // -------- TryGetWrittenMemory with firstBuffer and spill --------

    [Fact]
    public void TryGetWrittenMemory_FirstBuffer_WithSpill_ReturnsFalse()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false);
        writer.Write(CreateSequence(0, 262_144));
        writer.Write(new byte[] { 1 }); // spills to next segment

        var success = writer.TryGetWrittenMemory(out _);

        Assert.False(success);
    }

    // -------- WrittenMemory convenience on single segment --------

    [Fact]
    public void WrittenMemory_SingleSegment_MatchesWrittenSpan()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(new byte[] { 10, 20, 30 });

        Assert.Equal(writer.WrittenSpan.ToArray(), writer.WrittenMemory.ToArray());
    }

    // -------- Whole-writer behaviour --------

    [Fact]
    public void ReservationsWriteSurfacesAndReset_AreOrderedValidatedAndReusable()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);

        var first = writer.GetSpan();
        Assert.True(first.Length >= 262_144);
        first[0] = 1;
        first[1] = 2;
        writer.Advance(2);

        var memory = writer.GetMemory(2);
        memory.Span[0] = 3;
        memory.Span[1] = 4;
        writer.Advance(2);
        writer.WriteByte(5);
        writer.Write(new byte[] { 6, 7 });
        writer.Write(new byte[] { 8, 9 }.AsSpan());
        writer.Write(new byte[] { 10, 11 }.AsMemory());

        Assert.Equal(11, writer.TotalWritten);
        Assert.Equal(writer.TotalWritten, writer.WrittenCount);
        Assert.Equal(Enumerable.Range(1, 11).Select(x => (byte)x), writer.ToArray());
        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));

        writer.Reset();
        AssertWriterIsEmptyAndReusable(writer);

        var largeReservation = writer.GetMemory(600_000);
        Assert.True(largeReservation.Length >= 600_000);
        Assert.Throws<InvalidOperationException>(() => writer.Advance(largeReservation.Length + 1));
        writer.Reset();
        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
    }

    [Fact]
    public async Task PoolConcurrentRentReturn_HasNoDuplicateActiveOrDirtyWriters()
    {
        const int workerCount = 16;
        const int cyclesPerWorker = 100;
        var ambientWriters = DrainPoolInFifoOrder();
        var active = new ConcurrentDictionary<ReusableLinkedArrayBufferWriter, byte>(ReferenceEqualityComparer.Instance);
        var observed = new ConcurrentDictionary<ReusableLinkedArrayBufferWriter, byte>(ReferenceEqualityComparer.Instance);
        var duplicateActive = 0;
        var dirtyRents = 0;
        var staleReservations = 0;
        var synchronizationFailures = 0;
        var completedCycles = 0;
        var peakActive = 0;

        try
        {
            // Seed a known FIFO state so the test proves that isolation preserves both
            // pre-existing identities and their order, rather than merely assuming empty state.
            var seedFirst = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
            var seedSecond = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
            ReusableLinkedArrayBufferWriterPool.Return(seedFirst);
            ReusableLinkedArrayBufferWriterPool.Return(seedSecond);
            var preservedSeededState = DrainPoolInFifoOrder();
            Assert.Collection(
                preservedSeededState,
                writer => Assert.Same(seedFirst, writer),
                writer => Assert.Same(seedSecond, writer));

            List<ReusableLinkedArrayBufferWriter> generatedWriters;
            try
            {
                using var initialRentalBarrier = new Barrier(workerCount);
                var workers = Enumerable.Range(0, workerCount).Select(workerIndex =>
                    Task.Factory.StartNew(() =>
                    {
                        ReusableLinkedArrayBufferWriter? writer = null;
                        try
                        {
                            for (var cycle = 0; cycle < cyclesPerWorker; cycle++)
                            {
                                writer = ReusableLinkedArrayBufferWriterPool.Rent();
                                if (!active.TryAdd(writer, 0))
                                {
                                    Interlocked.Increment(ref duplicateActive);
                                }
                                observed.TryAdd(writer, 0);

                                var activeCount = active.Count;
                                var priorPeak = Volatile.Read(ref peakActive);
                                while (activeCount > priorPeak)
                                {
                                    var observedPeak = Interlocked.CompareExchange(ref peakActive, activeCount, priorPeak);
                                    if (observedPeak == priorPeak)
                                    {
                                        break;
                                    }
                                    priorPeak = observedPeak;
                                }

                                // Every worker must hold its first rental until all sixteen have one.
                                // LongRunning gives the barrier dedicated threads, avoiding thread-pool starvation.
                                if (cycle == 0 && !initialRentalBarrier.SignalAndWait(TimeSpan.FromSeconds(30)))
                                {
                                    Interlocked.Increment(ref synchronizationFailures);
                                }

                                var enumerator = writer.GetEnumerator();
                                if (writer.TotalWritten != 0 || writer.WrittenCount != 0 || enumerator.MoveNext())
                                {
                                    Interlocked.Increment(ref dirtyRents);
                                }

                                try
                                {
                                    writer.Advance(1);
                                    Interlocked.Increment(ref staleReservations);
                                }
                                catch (InvalidOperationException)
                                {
                                }

                                writer.WriteByte((byte)workerIndex);
                                _ = writer.GetSpan(32);
                                Interlocked.Increment(ref completedCycles);

                                active.TryRemove(writer, out _);
                                ReusableLinkedArrayBufferWriterPool.Return(writer);
                                writer = null;
                            }
                        }
                        finally
                        {
                            if (writer is not null)
                            {
                                active.TryRemove(writer, out _);
                                ReusableLinkedArrayBufferWriterPool.Return(writer);
                            }
                        }
                    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

                await Task.WhenAll(workers);

                Assert.Equal(0, synchronizationFailures);
                Assert.Equal(workerCount, peakActive);
                Assert.Equal(0, duplicateActive);
                Assert.Equal(0, dirtyRents);
                Assert.Equal(0, staleReservations);
                Assert.Equal(workerCount * cyclesPerWorker, completedCycles);
                Assert.Empty(active);
                Assert.True(observed.Count >= workerCount);
            }
            finally
            {
                // Task.WhenAll only completes after each worker's finally has returned its
                // last owned writer, so draining here cannot steal an actively owned writer.
                generatedWriters = DrainPoolInFifoOrder();
                RestorePoolInFifoOrder(preservedSeededState);
            }

            Assert.Equal(workerCount, generatedWriters.Count);
            Assert.All(generatedWriters, writer => Assert.True(observed.ContainsKey(writer)));

            var restoredFirst = ReusableLinkedArrayBufferWriterPool.Rent();
            var restoredSecond = ReusableLinkedArrayBufferWriterPool.Rent();
            Assert.Same(seedFirst, restoredFirst);
            Assert.Same(seedSecond, restoredSecond);
            AssertWriterIsClean(restoredFirst);
            AssertWriterIsClean(restoredSecond);
        }
        finally
        {
            // Remove every test-owned entry, then restore the exact pre-test FIFO.
            _ = DrainPoolInFifoOrder();
            RestorePoolInFifoOrder(ambientWriters);
        }
    }

    [Fact]
    public void ToArrayAndReset_CoversEmptySingleFirstBufferSpillAndMultiSegmentCases()
    {
        var cases = new[]
        {
            (Writer: new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false), Data: Array.Empty<byte>(), ReserveOnly: true),
            (Writer: new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false), Data: CreateSequence(3, 31), ReserveOnly: false),
            (Writer: new ReusableLinkedArrayBufferWriter(useFirstBuffer: true, pinned: false), Data: CreateSequence(7, 262_145), ReserveOnly: false),
            (Writer: new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false), Data: CreateSequence(11, 1_000_000), ReserveOnly: false)
        };

        foreach (var (writer, data, reserveOnly) in cases)
        {
            if (reserveOnly)
            {
                _ = writer.GetSpan(17);
            }
            else
            {
                writer.Write(data);
            }

            var segmentCountBefore = CountSegments(writer);
            Assert.Equal(data, writer.ToArray());
            Assert.Equal(data.Length, writer.TotalWritten);
            Assert.Equal(segmentCountBefore, CountSegments(writer));

            Assert.Equal(data, writer.ToArrayAndReset());
            AssertWriterIsEmptyAndReusable(writer);
        }
    }

    [Fact]
    public async Task MillionByteStreaming_WritesMultipleOrderedCallsWithoutPreconcatenation()
    {
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        var expected = CreateSequence(19, 1_000_000);
        writer.Write(expected);
        var segmentCount = CountSegments(writer);
        await using var stream = new SegmentRecordingStream();

        await writer.WriteToAndResetAsync(stream, TestContext.Current.CancellationToken);

        Assert.True(segmentCount > 1);
        Assert.Equal(segmentCount, stream.WriteCalls);
        Assert.True(stream.WriteCalls > 1);
        Assert.All(stream.Writes, segment => Assert.InRange(segment.Length, 1, expected.Length - 1));
        Assert.Equal(expected.Length, stream.BytesWritten);
        AssertRecordedBytes(expected, stream.Writes);
        AssertWriterIsEmptyAndReusable(writer);
    }

    [Fact]
    public async Task LaterSegmentFailure_PropagatesOriginalAndAlwaysReleasesState()
    {
        var writer = CreateMillionByteWriter(out _);
        var expectedFailure = new IOException("sentinel later-segment failure");
        await using var stream = new SegmentRecordingStream(failOnCall: 2, exception: expectedFailure);

        var actualFailure = await Assert.ThrowsAsync<IOException>(
            async () => await writer.WriteToAndResetAsync(stream, TestContext.Current.CancellationToken));

        Assert.Same(expectedFailure, actualFailure);
        Assert.Equal(2, stream.WriteCalls);
        Assert.Single(stream.Writes);
        AssertWriterIsEmptyAndReusable(writer);
    }

    [Fact]
    public async Task LaterSegmentCancellation_PropagatesTokenAndAlwaysReleasesState()
    {
        var writer = CreateMillionByteWriter(out _);
        using var source = new CancellationTokenSource();
        await using var stream = new SegmentRecordingStream(failOnCall: 2, cancellationSource: source);

        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await writer.WriteToAndResetAsync(stream, source.Token));

        Assert.True(source.IsCancellationRequested);
        Assert.Equal(source.Token, cancellation.CancellationToken);
        Assert.Equal(2, stream.WriteCalls);
        Assert.Single(stream.Writes);
        AssertWriterIsEmptyAndReusable(writer);
    }

    [Fact]
    public void DirectForeach_YieldsEveryNonemptySegmentOnceInExactOrderWithoutReset()
    {
        var writer = CreateMillionByteWriter(out var expected);
        var offset = 0;
        var segmentCount = 0;
        var checksum = 0L;

        foreach (var segment in writer)
        {
            Assert.False(segment.IsEmpty);
            Assert.True(segment.Span.SequenceEqual(expected.AsSpan(offset, segment.Length)));
            foreach (var value in segment.Span)
            {
                checksum += value;
            }
            offset += segment.Length;
            segmentCount++;
        }

        Assert.True(segmentCount > 1);
        Assert.Equal(expected.Length, offset);
        Assert.Equal(expected.Sum(value => (long)value), checksum);
        Assert.Equal(expected.Length, writer.TotalWritten);
        Assert.Equal(segmentCount, CountSegments(writer));
    }

    private static ReusableLinkedArrayBufferWriter CreateMillionByteWriter(out byte[] expected)
    {
        expected = CreateSequence(23, 1_000_000);
        var writer = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        writer.Write(expected);
        Assert.True(CountSegments(writer) > 1);
        return writer;
    }

    private static int CountSegments(ReusableLinkedArrayBufferWriter writer)
    {
        var count = 0;
        foreach (var segment in writer)
        {
            Assert.False(segment.IsEmpty);
            count++;
        }
        return count;
    }

    private static List<ReusableLinkedArrayBufferWriter> DrainPoolInFifoOrder()
    {
        var sentinel = new ReusableLinkedArrayBufferWriter(useFirstBuffer: false, pinned: false);
        ReusableLinkedArrayBufferWriterPool.Return(sentinel);
        var writers = new List<ReusableLinkedArrayBufferWriter>();
        while (true)
        {
            var writer = ReusableLinkedArrayBufferWriterPool.Rent();
            if (ReferenceEquals(writer, sentinel))
            {
                return writers;
            }
            writers.Add(writer);
        }
    }

    private static void RestorePoolInFifoOrder(IEnumerable<ReusableLinkedArrayBufferWriter> writers)
    {
        foreach (var writer in writers)
        {
            ReusableLinkedArrayBufferWriterPool.Return(writer);
        }
    }

    private static void AssertWriterIsClean(ReusableLinkedArrayBufferWriter writer)
    {
        Assert.Equal(0, writer.TotalWritten);
        Assert.Equal(0, writer.WrittenCount);
        var enumerator = writer.GetEnumerator();
        Assert.False(enumerator.MoveNext());
        Assert.Throws<InvalidOperationException>(() => writer.Advance(1));
    }

    private static void AssertWriterIsEmptyAndReusable(ReusableLinkedArrayBufferWriter writer)
    {
        AssertWriterIsClean(writer);

        writer.Write(new byte[] { 41, 42, 43 });
        Assert.Equal(new byte[] { 41, 42, 43 }, writer.ToArrayAndReset());
    }

    private static void AssertRecordedBytes(byte[] expected, IReadOnlyList<byte[]> writes)
    {
        var offset = 0;
        foreach (var write in writes)
        {
            Assert.True(write.AsSpan().SequenceEqual(expected.AsSpan(offset, write.Length)));
            offset += write.Length;
        }
        Assert.Equal(expected.Length, offset);
    }

    private sealed class SegmentRecordingStream : Stream
    {
        private readonly int? failOnCall;
        private readonly Exception? exception;
        private readonly CancellationTokenSource? cancellationSource;

        public SegmentRecordingStream(
            int? failOnCall = null,
            Exception? exception = null,
            CancellationTokenSource? cancellationSource = null)
        {
            this.failOnCall = failOnCall;
            this.exception = exception;
            this.cancellationSource = cancellationSource;
        }

        public List<byte[]> Writes { get; } = new();
        public int WriteCalls { get; private set; }
        public int BytesWritten => Writes.Sum(write => write.Length);
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            WriteCalls++;
            if (WriteCalls == failOnCall)
            {
                if (cancellationSource is not null)
                {
                    cancellationSource.Cancel();
                    return ValueTask.FromCanceled(cancellationSource.Token);
                }

                return ValueTask.FromException(exception!);
            }

            Writes.Add(buffer.ToArray());
            return ValueTask.CompletedTask;
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

internal static class ReusableLinkedArrayBufferWriterTestExtensions
{
    public static System.Collections.Generic.IEnumerable<Memory<byte>> ToEnumerable(this ReusableLinkedArrayBufferWriter.Enumerator enumerator)
    {
        while (enumerator.MoveNext())
        {
            yield return enumerator.Current;
        }
    }
}
