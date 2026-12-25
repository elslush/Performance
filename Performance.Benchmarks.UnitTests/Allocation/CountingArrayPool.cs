using System.Buffers;

namespace Performance.Benchmarks.Benches.UnitTests.Allocation;

/// <summary>
/// An <see cref="ArrayPool{T}"/> decorator that counts <see cref="Rent"/> and
/// <see cref="Return"/> calls so tests can assert on pool interactions
/// deterministically. Rented arrays are delegated to an inner pool
/// (<see cref="ArrayPool{T}.Shared"/> by default), so behavior is identical to
/// the real pool aside from the instrumentation.
/// </summary>
/// <typeparam name="T">The element type of the pooled arrays.</typeparam>
internal sealed class CountingArrayPool<T> : ArrayPool<T>
{
    private readonly ArrayPool<T> _inner;

    /// <summary>
    /// Initializes a new instance that delegates to the supplied inner pool
    /// (or <see cref="ArrayPool{T}.Shared"/> when none is given).
    /// </summary>
    public CountingArrayPool(ArrayPool<T>? inner = null)
    {
        _inner = inner ?? Shared;
    }

    /// <summary>The number of times <see cref="Rent"/> has been called.</summary>
    public int RentCount { get; private set; }

    /// <summary>The number of times <see cref="Return"/> has been called.</summary>
    public int ReturnCount { get; private set; }

    /// <inheritdoc />
    public override T[] Rent(int minimumLength)
    {
        RentCount++;
        return _inner.Rent(minimumLength);
    }

    /// <inheritdoc />
    public override void Return(T[] array, bool clearArray = false)
    {
        ReturnCount++;
        _inner.Return(array, clearArray);
    }
}
