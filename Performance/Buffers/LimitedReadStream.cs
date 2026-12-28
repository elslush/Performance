namespace Performance.Buffers;

/// <summary>
/// Reads another stream up to a limit, and throws <see cref="StreamLimitExceededException"/> if it turns out to be
/// longer. For code that takes a <see cref="Stream"/> and would otherwise read as much as a sender cares to send.
/// </summary>
/// <remarks>
/// <para>
/// A stream of exactly the allowed length is fine. To tell that apart from a longer one, up to one byte more than
/// allowed is taken from the source. The read that finds it throws, and so does every later one.
/// </para>
/// <para>
/// To read a whole stream into memory, use <see cref="ResizableByteWriter.ReadFromAsync"/> instead.
/// </para>
/// </remarks>
public sealed class LimitedReadStream : Stream
{
    private readonly Stream _source;
    private readonly long _maximumLength;
    private readonly bool _leaveOpen;

    /// <summary>
    /// How many bytes may still be read. Negative once the source has turned out to be too long.
    /// </summary>
    private long _remaining;

    /// <summary>
    /// Creates a stream that reads at most <paramref name="maximumLength"/> bytes of <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The stream to read.</param>
    /// <param name="maximumLength">The number of bytes that is allowed.</param>
    /// <param name="leaveOpen">Whether to leave <paramref name="source"/> open when this stream is disposed.</param>
    public LimitedReadStream(Stream source, long maximumLength, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumLength);

        _source = source;
        _maximumLength = maximumLength;
        _remaining = maximumLength;
        _leaveOpen = leaveOpen;
    }

    /// <inheritdoc />
    public override bool CanRead => _source.CanRead;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc />
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return Read(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc />
    public override int Read(Span<byte> buffer) => Count(_source.Read(buffer[..Limit(buffer.Length)]));

    /// <inheritdoc />
    public override int ReadByte()
    {
        byte value = 0;
        return Read(new Span<byte>(ref value)) == 0 ? -1 : value;
    }

    /// <inheritdoc />
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc />
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => Count(await _source.ReadAsync(buffer[..Limit(buffer.Length)], cancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    public override void Flush() { }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_leaveOpen) _source.Dispose();
        base.Dispose(disposing);
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        if (!_leaveOpen) await _source.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// How much of a request to pass on: at most one byte more than allowed, which shows that there is more.
    /// </summary>
    private int Limit(int requested)
    {
        if (_remaining < 0) throw new StreamLimitExceededException(_maximumLength);
        return requested <= _remaining ? requested : (int)_remaining + 1;
    }

    private int Count(int read)
    {
        _remaining -= read;
        return _remaining >= 0 ? read : throw new StreamLimitExceededException(_maximumLength);
    }
}
