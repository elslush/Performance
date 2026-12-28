using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Performance.Buffers;

/// <summary>
/// A high-performance, pooled, resizable buffer writer for byte sequences.
/// Implements <see cref="Stream"/>, <see cref="IBufferWriter{T}"/>, and <see cref="IMemoryOwner{T}"/>
/// to provide a flexible and efficient way to build byte arrays dynamically.
/// </summary>
[SuppressMessage(
    "Naming",
    "CA1710:Identifiers should have correct suffix",
    Justification = "The type represents a writer API while deriving from Stream for compatibility.")]
public sealed class ResizableByteWriter : Stream, IBufferWriter<byte>, IMemoryOwner<byte>
{
    /// <summary>
    /// The underlying byte array rented from the pool. Can be null if disposed.
    /// </summary>
    private byte[]? _array;

    /// <summary>
    /// The <see cref="ArrayPool{T}"/> instance used to rent and return the buffer.
    /// </summary>
    private readonly ArrayPool<byte> _pool;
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
    /// The least room to start reading a stream of unknown length with.
    /// </summary>
    private const int FirstReadSize = 4096;



    /// <summary>
    /// The number of bytes written to the buffer; the current position of the writer.
    /// </summary>
    private int _index;

    /// <summary>
    /// The number of bytes reserved by the last call to GetSpan or GetMemory.
    /// This is used to validate the count passed to Advance.
    /// </summary>
    private int _available;

    /// <summary>
    /// Tracks the disposed state of the writer to prevent use-after-free errors.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResizableByteWriter"/> class using the shared <see cref="ArrayPool{T}"/>.
    /// </summary>
    public ResizableByteWriter() : this(ArrayPool<byte>.Shared) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="ResizableByteWriter"/> class with a specified initial capacity.
    /// </summary>
    /// <param name="initialCapacity">The minimum initial capacity of the buffer.</param>
    public ResizableByteWriter(int initialCapacity = 0) : this(ArrayPool<byte>.Shared, initialCapacity) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="ResizableByteWriter"/> class with a specific array pool and initial capacity.
    /// </summary>
    /// <param name="pool">The array pool to use for buffer management.</param>
    /// <param name="initialCapacity">The minimum initial capacity of the buffer.</param>
    public ResizableByteWriter(ArrayPool<byte> pool, int initialCapacity = 0)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);
        _pool = pool;
        _index = 0;
        _available = 0;
        _disposed = false;
        _array = initialCapacity == 0 ? [] : pool.Rent(initialCapacity);
    }

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    /// <inheritdoc />
    /// <remarks>
    /// Writing here only copies memory, so it finishes before returning. The base class would queue
    /// each write to the thread pool instead.
    /// </remarks>
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);

        try
        {
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }
        catch (Exception exception)
        {
            return Task.FromException(exception);
        }
    }

    /// <inheritdoc />
    /// <remarks>Finishes before returning, like the array overload.</remarks>
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled(cancellationToken);

        try
        {
            Copy(buffer.Span);
            return ValueTask.CompletedTask;
        }
        catch (Exception exception)
        {
            return ValueTask.FromException(exception);
        }
    }

    /// <inheritdoc />
    public override long Length
    {
        get
        {
            ThrowIfDisposed();
            return _index;
        }
    }

    /// <inheritdoc />
    public override bool CanRead => false;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => true;

    /// <inheritdoc />
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public override void Flush() { }

    /// <inheritdoc />
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Appends everything that is left in a stream, straight into the buffer of this writer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The limit is required, so that a sender cannot make the writer take as much memory as it likes. At most one
    /// byte more than allowed is taken from the source, which shows that there is more. If the source can tell its
    /// length, a longer one is refused before anything is read.
    /// </para>
    /// <para>
    /// If this throws, for whatever reason, the writer holds what it held before the call. The source is not
    /// disposed.
    /// </para>
    /// </remarks>
    /// <param name="source">The stream to read to its end.</param>
    /// <param name="maximumLength">The number of bytes that is allowed.</param>
    /// <returns>The number of bytes that was appended.</returns>
    /// <exception cref="StreamLimitExceededException">The stream holds more than <paramref name="maximumLength"/> bytes.</exception>
    /// <exception cref="OverflowException">The stream holds more than fits in one array.</exception>
    public int ReadFrom(Stream source, long maximumLength)
    {
        int start = PrepareToRead(source, maximumLength);
        try
        {
            while (true)
            {
                int read = source.Read(ReserveForReading(start, maximumLength).Span);
                if (read == 0) return FinishReading(start);
                AcceptRead(read, start, maximumLength);
            }
        }
        catch
        {
            CancelReading(start);
            throw;
        }
    }

    /// <summary>
    /// Appends everything that is left in a stream, straight into the buffer of this writer. Do not use the writer
    /// until this has completed.
    /// </summary>
    /// <remarks><inheritdoc cref="ReadFrom" path="/remarks/node()" /></remarks>
    /// <param name="source">The stream to read to its end.</param>
    /// <param name="maximumLength">The number of bytes that is allowed.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <returns>The number of bytes that was appended.</returns>
    /// <exception cref="StreamLimitExceededException">The stream holds more than <paramref name="maximumLength"/> bytes.</exception>
    /// <exception cref="OverflowException">The stream holds more than fits in one array.</exception>
    public async ValueTask<int> ReadFromAsync(Stream source, long maximumLength, CancellationToken cancellationToken = default)
    {
        int start = PrepareToRead(source, maximumLength);
        try
        {
            while (true)
            {
                int read = await source.ReadAsync(ReserveForReading(start, maximumLength), cancellationToken).ConfigureAwait(false);
                if (read == 0) return FinishReading(start);
                AcceptRead(read, start, maximumLength);
            }
        }
        catch
        {
            CancelReading(start);
            throw;
        }
    }

    /// <summary>
    /// Checks the arguments and makes room for the whole source if it can tell its length.
    /// </summary>
    /// <returns>Where the data of the source will start.</returns>
    private int PrepareToRead(Stream source, long maximumLength)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumLength);
        ThrowIfDisposed();
        _available = 0;

        long expected = Math.Min(maximumLength, FirstReadSize - 1);
        if (source.CanSeek)
        {
            expected = Math.Max(0, source.Length - source.Position);
            if (expected > maximumLength) throw new StreamLimitExceededException(maximumLength);
        }

        // One more, so that the read that finds the end does not have to grow the buffer.
        Grow((int)Math.Min(expected + 1, int.MaxValue));
        return _index;
    }

    /// <summary>
    /// The free space, but at most one byte more than is still allowed.
    /// </summary>
    private Memory<byte> ReserveForReading(int start, long maximumLength)
    {
        Grow(1);
        int free = _array!.Length - _index;
        long allowed = maximumLength - (_index - start);
        _available = allowed < free ? (int)allowed + 1 : free;
        return new Memory<byte>(_array, _index, _available);
    }

    private void AcceptRead(int read, int start, long maximumLength)
    {
        Advance(read);
        if (_index - start > maximumLength) throw new StreamLimitExceededException(maximumLength);
    }

    private int FinishReading(int start)
    {
        _available = 0;
        return _index - start;
    }

    private void CancelReading(int start)
    {
        _index = start;
        _available = 0;
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <summary>
    /// Resets the writer to the beginning of the buffer, allowing it to be reused.
    /// The underlying allocated buffer is retained for performance.
    /// </summary>
    public void Reset()
    {
        ThrowIfDisposed();
        _index = 0;
        _available = 0;
    }

    /// <summary>
    /// Hands the written bytes over to the caller without copying them, and leaves the writer empty.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The memory of the returned owner is exactly the written bytes. That differs from the writer itself, whose
    /// <see cref="IMemoryOwner{T}.Memory"/> is the whole rented array, including the unused rest.
    /// </para>
    /// <para>
    /// The writer can be used again at once and is independent of the owner: either can be disposed first. It
    /// starts over like a new writer without an initial capacity, so the next write rents another array. Any
    /// reservation is dropped, and spans or memory obtained from the writer earlier must no longer be used.
    /// </para>
    /// <para>
    /// Disposing the owner returns the array to the pool of this writer. It may be disposed more than once and
    /// from several threads. An owner that is never disposed does no harm: its array is garbage collected
    /// instead of being reused.
    /// </para>
    /// <para>
    /// If nothing has been written, the memory is empty, and an array the writer had already rented goes back to
    /// the pool right away.
    /// </para>
    /// </remarks>
    /// <returns>The owner of the written bytes. Its memory throws <see cref="ObjectDisposedException"/> once disposed.</returns>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public IMemoryOwner<byte> Detach()
    {
        ThrowIfDisposed();
        var array = _array!;
        var isEmpty = _index == 0;
        var owner = new PooledArrayOwner<byte>(_pool, isEmpty ? [] : array, _index);

        _array = [];
        _index = 0;
        _available = 0;
        if (isEmpty) ReturnToPool(array);
        return owner;
    }

    /// <summary>
    /// Gets the data written to the buffer so far as a <see cref="ReadOnlyMemory{T}"/>.
    /// </summary>
    public ReadOnlyMemory<byte> WrittenMemory
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            ThrowIfDisposed();
            return new ReadOnlyMemory<byte>(_array, 0, _index);
        }
    }

    /// <summary>
    /// Gets the data written to the buffer so far as a <see cref="ReadOnlySpan{T}"/>.
    /// </summary>
    public ReadOnlySpan<byte> WrittenSpan
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            ThrowIfDisposed();
            return new Span<byte>(_array, 0, _index);
        }
    }

    /// <summary>
    /// Gets the entire underlying memory buffer, including unused space.
    /// </summary>
    Memory<byte> IMemoryOwner<byte>.Memory
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            ThrowIfDisposed();
            return new Memory<byte>(_array);
        }
    }

    /// <inheritdoc />
    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ThrowIfDisposed();

        if (count > _available)
            throw new InvalidOperationException("Cannot advance past the end of the reserved buffer segment.");

        _index += count;
        _available = 0; // The reservation is consumed after advancing.
    }

    /// <inheritdoc />
    /// <remarks>
    /// A positive <paramref name="sizeHint"/> returns exactly that many bytes. Zero returns all the free space.
    /// </remarks>
    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        Reserve(sizeHint);
        return new Memory<byte>(_array, _index, _available);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A positive <paramref name="sizeHint"/> returns exactly that many bytes. Zero returns all the free space.
    /// </remarks>
    public Span<byte> GetSpan(int sizeHint = 0)
    {
        Reserve(sizeHint);
        return new Span<byte>(_array, _index, _available);
    }

    /// <summary>
    /// Writes a span of bytes to the buffer.
    /// </summary>
    /// <param name="items">The data to write.</param>
    public new void Write(ReadOnlySpan<byte> items) => Copy(items);

    /// <summary>
    /// Writes a memory block of bytes to the buffer.
    /// </summary>
    /// <param name="items">The data to write.</param>
    public void Write(ReadOnlyMemory<byte> items) => Copy(items.Span);

    /// <summary>
    /// Writes an array of bytes to the buffer.
    /// </summary>
    /// <param name="items">The data to write.</param>
    public void Write(byte[] items) => Copy(items);

    /// <summary>
    /// Writes a single byte to the buffer.
    /// </summary>
    /// <param name="value">The byte to write.</param>
    public override void WriteByte(byte value)
    {
        _available = 0; // Direct writes invalidate any outstanding reservation.
        Grow(1);
        _array![_index] = value;
        _index += 1;
    }

    /// <summary>
    /// Internal helper to copy data and advance the index.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Copy(ReadOnlySpan<byte> items)
    {
        _available = 0; // Direct writes invalidate any outstanding reservation.
        ThrowIfDisposed();
        var newIndex = checked(_index + items.Length);
        if (newIndex <= _array!.Length)
        {
            items.CopyTo(new Span<byte>(_array, _index, items.Length));
        }
        else
        {
            var replaced = Expand(newIndex);
            items.CopyTo(new Span<byte>(_array, _index, items.Length));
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
    /// Moves the written data to an array with room for <paramref name="required"/> bytes.
    /// </summary>
    /// <returns>The replaced array, to pass to <see cref="ReturnToPool"/> once nothing reads from it.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private byte[] Expand(int required)
    {
        var replaced = _array!;
        if (replaced.Length == 0) required = Math.Max(required, FirstCapacity);
        var newBuffer = _pool.Rent(MathEx.PowerOfTwoCapacity(required));
        new ReadOnlySpan<byte>(replaced, 0, _index).CopyTo(newBuffer);
        _array = newBuffer;
        return replaced;
    }

    /// <summary>
    /// Hands an array back to the pool, unless it is the empty one a new writer starts with.
    /// </summary>
    private void ReturnToPool(byte[] array)
    {
        if (array.Length > 0) _pool.Return(array);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (_disposed) return;

        _disposed = true;

        if (disposing && _array is not null)
        {
            ReturnToPool(_array);
        }
        _array = null;
        base.Dispose(disposing);
    }

    /// <summary>
    /// Throws an <see cref="ObjectDisposedException"/> if the writer has been disposed.
    /// </summary>
    [StackTraceHidden]
    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
