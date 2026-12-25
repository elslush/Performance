using System;
using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Performance.Buffers;

/// <summary>
/// A high-performance, pooled, resizable buffer writer for generic types.
/// Implements <see cref="IBufferWriter{T}"/> and <see cref="IMemoryOwner{T}"/>
/// to provide a flexible and efficient way to build arrays dynamically.
/// </summary>
public sealed class ResizableSpanWriter<T> : IBufferWriter<T>, IMemoryOwner<T>
{
    /// <summary>
    /// The underlying array rented from the pool. Can be null if disposed.
    /// </summary>
    private T[]? _array;

    /// <summary>
    /// The <see cref="ArrayPool{T}"/> instance used to rent and return the buffer.
    /// </summary>
    private readonly ArrayPool<T> _pool;
    /// <summary>
    /// The least free space offered when a caller asks for a buffer without giving a size.
    /// </summary>
    private const int DefaultSizeHint = 8;

    /// <summary>
    /// The least room a writer without an initial capacity starts with. Small payloads then fit at once
    /// instead of growing step by step.
    /// </summary>
    private const int FirstCapacity = 256;

    /// <summary>
    /// The number of items written to the buffer; the current position of the writer.
    /// </summary>
    private int _index;

    /// <summary>
    /// Number of items reserved by the latest GetSpan/GetMemory call.
    /// </summary>
    private int _available;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResizableSpanWriter{T}"/> class.
    /// </summary>
    public ResizableSpanWriter()
        : this(ArrayPool<T>.Shared)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ResizableSpanWriter{T}"/> class.
    /// </summary>
    /// <param name="initialCapacity">The incremental size to grow the buffer.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="initialCapacity"/> is not valid.</exception>
    public ResizableSpanWriter(int initialCapacity = 0)
        : this(ArrayPool<T>.Shared, initialCapacity)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ResizableSpanWriter{T}"/> class.
    /// </summary>
    /// <param name="pool">The <see cref="ArrayPool{T}"/> instance to use.</param>
    /// <param name="initialCapacity">The minimum capacity with which to initialize the underlying buffer.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="initialCapacity"/> is not valid.</exception>
    public ResizableSpanWriter(ArrayPool<T> pool, int initialCapacity = 0)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);

        _pool = pool;
        _index = 0;
        _available = 0;
        _array = initialCapacity == 0 ? [] : pool.Rent(initialCapacity);
    }

    /// <summary>
    /// Resets the writer to the beginning of the buffer, allowing it to be reused.
    /// The underlying allocated buffer is retained for performance.
    /// </summary>
    public void Reset()
    {
        ThrowIfDisposed();
        if (_index > 0 && RuntimeHelpers.IsReferenceOrContainsReferences<T>() && _array is not null)
            Array.Clear(_array, 0, _index);
        _index = 0;
        _available = 0;
    }

    /// <summary>
    /// Hands the written items over to the caller without copying them, and leaves the writer empty.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The memory of the returned owner is exactly the written items. That differs from the writer itself, whose
    /// <see cref="IMemoryOwner{T}.Memory"/> is the whole rented array, including the unused rest.
    /// </para>
    /// <para>
    /// The writer can be used again at once and is independent of the owner: either can be disposed first. It
    /// starts over like a new writer without an initial capacity, so the next write rents another array. Any
    /// reservation is dropped, and spans or memory obtained from the writer earlier must no longer be used.
    /// </para>
    /// <para>
    /// Disposing the owner returns the array to the pool of this writer, cleared if it may hold references. It
    /// may be disposed more than once and from several threads. An owner that is never disposed does no harm:
    /// its array is garbage collected instead of being reused.
    /// </para>
    /// <para>
    /// If nothing has been written, the memory is empty, and an array the writer had already rented goes back to
    /// the pool right away.
    /// </para>
    /// </remarks>
    /// <returns>The owner of the written items. Its memory throws <see cref="ObjectDisposedException"/> once disposed.</returns>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public IMemoryOwner<T> Detach()
    {
        ThrowIfDisposed();
        var array = _array!;
        var isEmpty = _index == 0;
        var owner = new PooledArrayOwner<T>(_pool, isEmpty ? [] : array, _index);

        _array = [];
        _index = 0;
        _available = 0;
        if (isEmpty) ReturnToPool(array);
        return owner;
    }

    /// <summary>
    /// Gets the data written to the underlying buffer so far as a <see cref="ReadOnlyMemory{T}"/>.
    /// </summary>
    public ReadOnlyMemory<T> WrittenMemory
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            ThrowIfDisposed();
            return new ReadOnlyMemory<T>(_array, 0, _index);
        }
    }

    /// <summary>
    /// Gets the data written to the underlying buffer so far as a <see cref="ReadOnlySpan{T}"/>.
    /// </summary>
    public ReadOnlySpan<T> WrittenSpan
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            ThrowIfDisposed();
            return new Span<T>(_array, 0, _index);
        }
    }

    /// <inheritdoc />
    Memory<T> IMemoryOwner<T>.Memory
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            ThrowIfDisposed();
            return new Memory<T>(_array);
        }
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        if (count == 0)
        {
            ThrowIfDisposed();
            _available = 0;
            return;
        }

        if (count > _available)
        {
            if (_array is null)
                ThrowDisposed();
            throw new InvalidOperationException("Cannot advance past the end of the reserved buffer segment.");
        }

        _index += count;
        _available = 0;
    }

    /// <inheritdoc />
    /// <remarks>
    /// A positive <paramref name="sizeHint"/> returns exactly that many items. Zero returns all the free space.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Memory<T> GetMemory(int sizeHint = 0)
    {
        Reserve(sizeHint);
        return new Memory<T>(_array, _index, _available);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A positive <paramref name="sizeHint"/> returns exactly that many items. Zero returns all the free space.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Span<T> GetSpan(int sizeHint = 0)
    {
        Reserve(sizeHint);
        return new Span<T>(_array, _index, _available);
    }

    /// <summary>
    /// Appends a span of items to the end of the buffer, automatically growing the buffer if necessary.
    /// </summary>
    /// <param name="items">A <see cref="ReadOnlySpan{T}"/> of items to append.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(ReadOnlySpan<T> items) => Copy(items);

    /// <summary>
    /// Appends a memory block of items to the end of the buffer, automatically growing the buffer if necessary.
    /// </summary>
    /// <param name="items">A <see cref="ReadOnlyMemory{T}"/> of items to append.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(ReadOnlyMemory<T> items) => Copy(items.Span);

    /// <summary>
    /// Appends an array of items to the end of the buffer, automatically growing the buffer if necessary.
    /// </summary>
    /// <param name="items">An array of items to append.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(T[] items) => Copy(items);

    /// <summary>
    /// Appends a single item to the end of the buffer, automatically growing the buffer if necessary.
    /// </summary>
    /// <param name="item">Item to append.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(T item)
    {
        _available = 0;
        Grow(1);
        _array![_index] = item;
        _index += 1;
    }

    /// <summary>
    /// Internal helper to copy data to the underlying buffer and advance the index.
    /// </summary>
    /// <param name="items">Items to add.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Copy(ReadOnlySpan<T> items)
    {
        _available = 0;
        ThrowIfDisposed();
        var newIndex = checked(_index + items.Length);
        if (newIndex <= _array!.Length)
        {
            items.CopyTo(new Span<T>(_array, _index, items.Length));
        }
        else
        {
            var replaced = Expand(newIndex);
            items.CopyTo(new Span<T>(_array, _index, items.Length));
            ReturnToPool(replaced); // Only now: items may be a slice of this very array.
        }
        _index = newIndex;
    }

    /// <summary>
    /// Makes room for the caller's next write and records how much of it Advance may consume.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Reserve(int sizeHint)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        Grow(sizeHint == 0 ? DefaultSizeHint : sizeHint);
        _available = sizeHint == 0 ? _array!.Length - _index : sizeHint;
    }

    /// <summary>
    /// Ensures the buffer has enough space for an upcoming write operation.
    /// If not, it rents a larger buffer and copies the existing data.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Grow(int size)
    {
        ThrowIfDisposed();
        var newIndex = checked(_index + size);
        if (newIndex <= _array!.Length) return;

        ReturnToPool(Expand(newIndex));
    }

    /// <summary>
    /// Moves the written data to an array with room for <paramref name="required"/> items.
    /// </summary>
    /// <returns>The replaced array, to pass to <see cref="ReturnToPool"/> once nothing reads from it.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private T[] Expand(int required)
    {
        var replaced = _array!;
        if (replaced.Length == 0) required = Math.Max(required, FirstCapacity);
        var newBuffer = _pool.Rent(MathEx.PowerOfTwoCapacity(required));
        new ReadOnlySpan<T>(replaced, 0, _index).CopyTo(newBuffer);
        _array = newBuffer;
        return replaced;
    }

    /// <summary>
    /// Hands an array back to the pool, unless it is the empty one a new writer starts with. Arrays that
    /// may hold references are cleared, so the pool does not keep those objects alive.
    /// </summary>
    private void ReturnToPool(T[] array)
    {
        if (array.Length > 0) _pool.Return(array, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_array is null) return;
        ReturnToPool(_array);
        _array = null;
        _available = 0;
    }

    /// <summary>
    /// Throws an <see cref="ObjectDisposedException"/> if the writer has been disposed.
    /// </summary>
    [StackTraceHidden]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ThrowIfDisposed()
    {
        if (_array is null)
        {
            ThrowDisposed();
        }
    }

    [StackTraceHidden]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowDisposed()
    {
        throw new ObjectDisposedException(nameof(ResizableSpanWriter<T>));
    }
}
