using System.Buffers;
using System.Runtime.CompilerServices;

namespace Performance.Buffers;

/// <summary>
/// Owns an array that a writer has handed over, and returns it to its pool when disposed.
/// </summary>
/// <remarks>
/// There is no finalizer: if nobody disposes the owner, the array is collected like any other object and the
/// pool rents out a new one instead.
/// </remarks>
internal sealed class PooledArrayOwner<T> : IMemoryOwner<T>
{
    /// <summary>
    /// The pool that <see cref="_array"/> was rented from.
    /// </summary>
    private readonly ArrayPool<T> _pool;

    /// <summary>
    /// The number of items at the start of the array that belong to the caller.
    /// </summary>
    private readonly int _length;

    /// <summary>
    /// The array, or null once disposed. An empty array was not rented and is not returned.
    /// </summary>
    private T[]? _array;

    public PooledArrayOwner(ArrayPool<T> pool, T[] array, int length)
    {
        _pool = pool;
        _array = array;
        _length = length;
    }

    /// <summary>
    /// Gets exactly the items that were written, without the unused rest of the array.
    /// </summary>
    public Memory<T> Memory
    {
        get
        {
            var array = _array;
            ObjectDisposedException.ThrowIf(array is null, this);
            return new Memory<T>(array, 0, _length);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Only one caller can take the array, so it is returned once however often this runs.
        var array = Interlocked.Exchange(ref _array, null);
        if (array is { Length: > 0 }) _pool.Return(array, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
    }
}
