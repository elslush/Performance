using System.Text.Json;

using Performance.Buffers;

namespace Performance.Tests;

public sealed class LimitedReadStreamTests
{
    public enum Way
    {
        Array,
        Span,
        Byte,
        ArrayAsync,
        MemoryAsync,
        CopyTo,
        CopyToAsync,
    }

    public static TheoryData<Way> EveryWay => new(Enum.GetValues<Way>());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(EveryWay))]
    public async Task Accepts_The_Limit_And_Refuses_One_More(Way way)
    {
        foreach (int limit in (int[])[0, 1, 99, 100, 101, 5_000])
        {
            var data = ScriptedStream.CreateData(limit + 1);
            foreach (int pieceSize in (int[])[30, int.MaxValue])
            {
                var fits = new LimitedReadStream(new ScriptedStream(data[..limit]) { PieceSize = pieceSize, IsSlow = true }, limit);
                Assert.Equal(data[..limit], await ReadAll(fits, way));

                var source = new ScriptedStream(data) { PieceSize = pieceSize, IsSlow = true };
                var tooLong = new LimitedReadStream(source, limit);
                var exception = await Assert.ThrowsAsync<StreamLimitExceededException>(() => ReadAll(tooLong, way));
                Assert.Equal(limit, exception.MaximumLength);

                int reads = source.Reads;
                await Assert.ThrowsAsync<StreamLimitExceededException>(() => ReadAll(tooLong, way));
                Assert.Equal(reads, source.Reads); // the source is left alone from then on
            }
        }
    }

    [Theory]
    [MemberData(nameof(EveryWay))]
    public async Task Takes_At_Most_One_Byte_Too_Many(Way way)
    {
        var source = new ScriptedStream(new byte[1_000_000]);

        await Assert.ThrowsAsync<StreamLimitExceededException>(() => ReadAll(new LimitedReadStream(source, 1_000), way));

        Assert.Equal(1_001, source.BytesTaken);
    }

    /// <summary>The reader must not be handed anything beyond the limit first and learn about it later.</summary>
    [Fact]
    public async Task The_Read_That_Finds_Too_Much_Throws()
    {
        using var stream = new LimitedReadStream(new ScriptedStream(new byte[20]) { PieceSize = 5 }, 10);
        Assert.Equal(5, stream.Read(new byte[100]));
        Assert.Equal(5, await stream.ReadAsync(new byte[100], Token));
        Assert.Throws<StreamLimitExceededException>(() => stream.Read(new byte[100]));

        using var atOnce = new LimitedReadStream(new ScriptedStream(new byte[20]), 10);
        Assert.Throws<StreamLimitExceededException>(() => atOnce.Read(new byte[100]));
    }

    [Fact]
    public void Empty_Read_Passes_Through()
    {
        var source = new ScriptedStream([1, 2]);
        using var stream = new LimitedReadStream(source, 2);

        Assert.Equal(0, stream.Read([]));
        Assert.Equal(1, source.Reads);
        Assert.Equal(1, stream.ReadByte());
    }

    [Fact]
    public void Largest_Limit_Does_Not_Overflow()
    {
        using var stream = new LimitedReadStream(new ScriptedStream([1, 2, 3]), long.MaxValue);
        Assert.Equal(3, stream.Read(new byte[10]));
        Assert.Equal(0, stream.Read(new byte[10]));
    }

    [Fact]
    public async Task Json_Within_The_Limit_Is_Read_And_Beyond_It_Refused()
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new string('a', 50_000));

        using var fits = new LimitedReadStream(new ScriptedStream(json) { PieceSize = 1_000 }, json.Length);
        Assert.Equal(50_000, (await JsonSerializer.DeserializeAsync<string>(fits, cancellationToken: Token))!.Length);

        using var tooLong = new LimitedReadStream(new ScriptedStream(json) { PieceSize = 1_000 }, json.Length - 1);
        await Assert.ThrowsAsync<StreamLimitExceededException>(
            async () => await JsonSerializer.DeserializeAsync<string>(tooLong, cancellationToken: Token));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Disposes_The_Source_Unless_Told_Otherwise(bool leaveOpen, bool isAsync)
    {
        var source = new ScriptedStream([]);
        var stream = new LimitedReadStream(source, 1, leaveOpen);

        if (isAsync) await stream.DisposeAsync();
        else stream.Dispose();

        Assert.Equal(!leaveOpen, source.IsDisposed);
    }

    [Fact]
    public void Only_Reads()
    {
        using var stream = new LimitedReadStream(new ScriptedStream(new byte[5]) { ReportedLength = 5 }, 5);

        Assert.True(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.False(stream.CanWrite);
        stream.Flush();
        Assert.Throws<NotSupportedException>(() => stream.Length);
        Assert.Throws<NotSupportedException>(() => stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(1));
        Assert.Throws<NotSupportedException>(() => stream.Write([1], 0, 1));
    }

    [Fact]
    public void Bad_Arguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new LimitedReadStream(null!, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LimitedReadStream(new ScriptedStream([]), -1));
        using var stream = new LimitedReadStream(new ScriptedStream([]), 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.Read(new byte[2], 1, 2));
        Assert.Throws<ArgumentNullException>(() => { _ = stream.ReadAsync(null!, 0, 0, Token); });
    }

    private static async Task<byte[]> ReadAll(Stream stream, Way way)
    {
        using var all = new MemoryStream();
        var buffer = new byte[100];
        switch (way)
        {
            case Way.CopyTo:
                stream.CopyTo(all);
                return all.ToArray();
            case Way.CopyToAsync:
                await stream.CopyToAsync(all, Token);
                return all.ToArray();
            case Way.Byte:
                int value;
                while ((value = stream.ReadByte()) >= 0) all.WriteByte((byte)value);
                return all.ToArray();
        }

        while (true)
        {
            int read = way switch
            {
                Way.Array => stream.Read(buffer, 5, 90),
                Way.Span => stream.Read(buffer.AsSpan(5, 90)),
                Way.ArrayAsync => await stream.ReadAsync(buffer, 5, 90, Token),
                _ => await stream.ReadAsync(buffer.AsMemory(5, 90), Token),
            };
            if (read == 0) return all.ToArray();
            all.Write(buffer, 5, read);
        }
    }
}
