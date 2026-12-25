using System;
using System.Buffers;

using Performance.Buffers;
using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests.Allocation;

/// <summary>
/// Allocation / pool-interaction tests for <see cref="ResizableByteWriter"/> that
/// verify that a warm reuse-across-Reset cycle that stays within the
/// already-rented capacity performs NO new pool rent and adds no per-write managed
/// allocation beyond the initial <see cref="ArrayPool{T}"/> rental.
/// </summary>
public class ResizableByteWriterAllocationTests
{
    /// <summary>
    /// write -> Reset -> write, staying within the initially rented capacity, must
    /// NOT rent again. The instrumented <see cref="CountingArrayPool{T}"/> counts every
    /// <c>Rent</c> call; after the single warm-up rent the count must stay fixed across
    /// many reuse cycles.
    /// </summary>
    [Fact]
    public void ReuseAcrossReset_WithinCapacity_PerformsNoNewRent()
    {
        // Arrange: rent an initial buffer large enough for the payload so the
        // steady-state loop never needs to grow.
        var pool = new CountingArrayPool<byte>();
        var payload = new byte[256];
        new Random(42).NextBytes(payload);

        using var writer = new ResizableByteWriter(pool, initialCapacity: payload.Length);

        // The constructor performs exactly one rent for the initial capacity.
        Assert.Equal(1, pool.RentCount);

        // Act: many warm reuse cycles that stay within capacity.
        for (int i = 0; i < 1_000; i++)
        {
            writer.Write(payload);
            Assert.Equal(payload.Length, writer.Length);
            writer.Reset();
            Assert.Equal(0, writer.Length);
        }

        // Assert: NO additional rent happened - the single initial rental is reused.
        Assert.Equal(1, pool.RentCount);
    }

    /// <summary>
    /// Sanity check that the counting pool actually observes a growth-triggered rent,
    /// so the "no new rent" assertion above is meaningful (not a pool that never rents).
    /// Writing past the initial capacity must rent again.
    /// </summary>
    [Fact]
    public void WriteBeyondCapacity_DoesRentAgain()
    {
        var pool = new CountingArrayPool<byte>();
        using var writer = new ResizableByteWriter(pool, initialCapacity: 16);
        Assert.Equal(1, pool.RentCount);

        // Force growth past the 16-byte initial capacity.
        writer.Write(new byte[64]);

        Assert.True(pool.RentCount >= 2, $"Expected a growth rent; RentCount={pool.RentCount}");
    }

    /// <summary>
    /// Measures steady-state managed allocation of the no-growth reuse loop using
    /// <see cref="GC.GetAllocatedBytesForCurrentThread"/> around a WARMED loop
    /// (writer allocated once, JIT warmed). Reports and asserts bytes-per-iteration.
    /// Verifies the "0 bytes" target for the reuse loop.
    /// </summary>
    [Fact]
    public void WarmReuseLoop_AllocatesZeroBytesPerIteration()
    {
        var payload = new byte[256];
        new Random(7).NextBytes(payload);

        // Allocate the writer ONCE, outside measurement; rent the initial buffer up front.
        using var writer = new ResizableByteWriter(ArrayPool<byte>.Shared, initialCapacity: payload.Length);

        // Warm up: JIT the write/Reset paths and let the first-touch allocations settle.
        for (int i = 0; i < 10_000; i++)
        {
            writer.Write(payload);
            writer.Reset();
        }

        const int iterations = 1_000_000;

        // Measure a warmed, no-growth reuse loop.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            writer.Write(payload);
            writer.Reset();
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        long totalBytes = after - before;
        double bytesPerIteration = (double)totalBytes / iterations;

        // The reuse loop must not allocate on the managed heap: the buffer is retained
        // across Reset and CopyTo writes into the existing array.
        Assert.Equal(0, totalBytes);
        Assert.Equal(0d, bytesPerIteration);
    }
}
