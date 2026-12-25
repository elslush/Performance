namespace Performance.Buffers;

/// <summary>
/// Thrown when a stream holds more data than the reader was willing to take.
/// </summary>
/// <param name="maximumLength">The number of bytes that was allowed.</param>
public sealed class StreamLimitExceededException(long maximumLength)
    : IOException($"The stream is longer than the {maximumLength} bytes that are allowed.")
{
    /// <summary>
    /// The number of bytes that was allowed.
    /// </summary>
    public long MaximumLength { get; } = maximumLength;
}
