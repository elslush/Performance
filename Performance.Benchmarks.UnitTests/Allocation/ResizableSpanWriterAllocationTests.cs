using System;
using System.Buffers;

using Performance.Buffers;
using Xunit;

namespace Performance.Benchmarks.Benches.UnitTests.Allocation;

/// <summary>
/// Allocation / pool-interaction tests for <see cref="ResizableSpanWriter{T}"/> that
/// verify that a warm reuse-across-Reset cycle that stays within the
/// already-rented capacity performs NO new pool rent and adds no per-write managed
/// allocation beyond the initial <see cref="ArrayPool{T}"/> rental. Exercised with a
/// value element type (<see cref="int"/>) which is the no-clear, no-references path.
/// </summary>
public class ResizableSpanWriterAllocationTests
{
    /// <summary>
    /// write -> Reset -> write, staying within the initially rented capacity, must
    /// NOT rent again. The instrumented <see cref="CountingArrayPool{T}"/> counts every
    /// <c>Rent</c> call.
    /// </summary>
    [Fact]
    public void ReuseAcrossReset_WithinCapacity_PerformsNoNewRent()
    {
        var pool = new CountingArrayPool<int>();
        var payload = new int[256];
        for (int i = 0; i < payload.Length; i++) payload[i] = i;

        using var writer = new ResizableSpanWriter<int>(pool, initialCapacity: payload.Length);

        // Exactly one rent for the initial capacity.
        Assert.Equal(1, pool.RentCount);

        for (int i = 0; i < 1_000; i++)
        {
            writer.Write(payload);
            Assert.Equal(payload.Length, writer.WrittenSpan.Length);
            writer.Reset();
            Assert.Equal(0, writer.WrittenSpan.Length);
        }

        Assert.Equal(1, pool.RentCount);
    }

    /// <summary>
    /// Sanity check that the counting pool observes a growth-triggered rent, so the
    /// "no new rent" assertion is meaningful.
    /// </summary>
    [Fact]
    public void WriteBeyondCapacity_DoesRentAgain()
    {
        var pool = new CountingArrayPool<int>();
        using var writer = new ResizableSpanWriter<int>(pool, initialCapacity: 16);
        Assert.Equal(1, pool.RentCount);

        writer.Write(new int[64]);

        Assert.True(pool.RentCount >= 2, $"Expected a growth rent; RentCount={pool.RentCount}");
    }

    /// <summary>
    /// Measures steady-state managed allocation of the no-growth reuse loop using
    /// <see cref="GC.GetAllocatedBytesForCurrentThread"/> around a WARMED loop.
    /// Verifies the "0 bytes" target for the reuse loop.
    /// </summary>
    [Fact]
    public void WarmReuseLoop_AllocatesZeroBytesPerIteration()
    {
        var payload = new int[256];
        for (int i = 0; i < payload.Length; i++) payload[i] = i;

        using var writer = new ResizableSpanWriter<int>(ArrayPool<int>.Shared, initialCapacity: payload.Length);

        for (int i = 0; i < 10_000; i++)
        {
            writer.Write(payload);
            writer.Reset();
        }

        const int iterations = 1_000_000;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            writer.Write(payload);
            writer.Reset();
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        long totalBytes = after - before;
        double bytesPerIteration = (double)totalBytes / iterations;

        Assert.Equal(0, totalBytes);
        Assert.Equal(0d, bytesPerIteration);
    }
}
