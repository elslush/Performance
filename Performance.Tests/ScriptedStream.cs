namespace Performance.Tests;

/// <summary>
/// A readable stream for tests: hands out its data in pieces of a chosen size, counts what was taken, and can fail.
/// </summary>
internal sealed class ScriptedStream(byte[] data) : Stream
{
    private int _position;

    /// <summary>The most bytes one read returns.</summary>
    public int PieceSize { get; init; } = int.MaxValue;

    /// <summary>Whether reads complete later instead of at once.</summary>
    public bool IsSlow { get; init; }

    /// <summary>The length to report, or null for a stream that cannot tell.</summary>
    public long? ReportedLength { get; init; }

    /// <summary>What to throw once everything before this position has been read.</summary>
    public (int Position, Exception Exception)? Failure { get; init; }

    public int BytesTaken => _position;

    public int Reads { get; private set; }

    public bool IsDisposed { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => ReportedLength is not null;

    public override bool CanWrite => false;

    public override long Length => ReportedLength ?? throw new NotSupportedException();

    public override long Position
    {
        get => _position;
        set => _position = (int)value;
    }

    public override int Read(Span<byte> buffer)
    {
        Reads++;
        int end = data.Length;
        if (Failure is { } failure)
        {
            if (_position == failure.Position) throw failure.Exception;
            end = failure.Position;
        }

        int count = Math.Min(Math.Min(buffer.Length, PieceSize), end - _position);
        data.AsSpan(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (IsSlow) await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        return Read(buffer.Span);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        base.Dispose(disposing);
    }

    public static byte[] CreateData(int length)
    {
        var data = new byte[length];
        new Random(length).NextBytes(data);
        return data;
    }
}
