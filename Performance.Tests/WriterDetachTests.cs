using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Performance.Buffers;

namespace Performance.Tests;

/// <summary>
/// What <c>Detach</c> promises, checked in the same way for both writers. The writers share no type that has
/// the method, so each derived class says how to reach it.
/// </summary>
public abstract class WriterDetachTests<TWriter> where TWriter : IBufferWriter<byte>, IDisposable
{
    protected abstract TWriter Create(ArrayPool<byte> pool, int initialCapacity = 0);

    protected abstract IMemoryOwner<byte> Detach(TWriter writer);

    protected abstract void Write(TWriter writer, ReadOnlySpan<byte> items);

    protected abstract byte[] Written(TWriter writer);

    protected abstract void Reset(TWriter writer);

    // -------- Contents --------

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(256, 0, 1)]
    [InlineData(256 + RecordingArrayPool.Extra, 0, 1)] // fills the first array to the end
    [InlineData(256 + RecordingArrayPool.Extra + 1, 0, 2)]
    [InlineData(100_000, 0, 10)]
    [InlineData(64 + RecordingArrayPool.Extra, 64, 1)]
    [InlineData(64 + RecordingArrayPool.Extra + 1, 64, 2)]
    [InlineData(1_000, 4_096, 1)]
    public void Detach_Hands_Over_Exactly_What_Was_Written(int length, int initialCapacity, int rented)
    {
        var pool = new RecordingArrayPool<byte>();
        using var writer = Create(pool, initialCapacity);
        var expected = Bytes(length, seed: 1);
        for (int offset = 0; offset < length; offset += 100)
            Write(writer, expected.AsSpan(offset, Math.Min(100, length - offset)));
        Assert.Equal(rented, pool.Rented.Count);

        using var owner = Detach(writer);

        Assert.Equal(length, owner.Memory.Length);
        Assert.Equal(expected, owner.Memory.ToArray());
        Assert.Same(pool.Rented[^1], ArrayOf(owner)); // the writer's own array, not a copy
        Assert.Equal(rented, pool.Rented.Count);
        Assert.Equal(rented - 1, pool.Returned.Count); // only the arrays it outgrew
    }

    [Fact]
    public void Detached_Memory_Is_The_Written_Part_And_The_Writers_Own_Memory_The_Whole_Array()
    {
        var pool = new RecordingArrayPool<byte>();
        using var writer = Create(pool);
        Write(writer, Bytes(10, seed: 1));

        Assert.Equal(pool.Rented[0].Length, ((IMemoryOwner<byte>)writer).Memory.Length);
        using var owner = Detach(writer);

        Assert.Equal(10, owner.Memory.Length);
    }

    // -------- The writer afterwards --------

    [Fact]
    public void Detach_Leaves_The_Writer_Like_A_New_One_Without_Capacity()
    {
        var pool = new RecordingArrayPool<byte>();
        using var writer = Create(pool, initialCapacity: 5_000);
        Write(writer, Bytes(10, seed: 1));

        using var owner = Detach(writer);

        Assert.Empty(Written(writer));
        Assert.Equal(0, ((IMemoryOwner<byte>)writer).Memory.Length);
        Assert.Equal([5_000], pool.RequestedLengths); // nothing rented until the next write

        Write(writer, [7]);

        Assert.Equal([5_000, 256], pool.RequestedLengths);
        Assert.Equal([7], Written(writer));
    }

    [Fact]
    public void Writer_And_Detached_Data_Never_Change_Each_Other()
    {
        using var writer = Create(new RecordingArrayPool<byte>());
        var first = Bytes(300, seed: 1);
        var second = Bytes(300, seed: 2);
        Write(writer, first);

        using var owner = Detach(writer);
        Write(writer, second);

        Assert.Equal(first, owner.Memory.ToArray());

        owner.Memory.Span.Fill(0xEE);

        Assert.Equal(second, Written(writer));
    }

    [Fact]
    public void One_Writer_Can_Detach_Again_And_Again()
    {
        var pool = new RecordingArrayPool<byte>();
        var writer = Create(pool);
        var owners = new List<IMemoryOwner<byte>>();
        for (int round = 0; round < 5; round++)
        {
            Write(writer, Bytes(200 * (round + 1), seed: round));
            owners.Add(Detach(writer));
        }
        writer.Dispose();

        for (int round = 0; round < 5; round++)
            Assert.Equal(Bytes(200 * (round + 1), seed: round), owners[round].Memory.ToArray());

        owners.ForEach(owner => owner.Dispose());
        pool.AssertEachArrayReturnedOnce();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Detach_Drops_The_Reservation(bool writeFirst)
    {
        using var writer = Create(new RecordingArrayPool<byte>());
        var written = writeFirst ? Bytes(10, seed: 1) : [];
        Write(writer, written);
        writer.GetSpan(4).Fill(0xEE);

        using var owner = Detach(writer);

        Assert.Equal(written, owner.Memory.ToArray()); // reserved is not written
        Assert.Throws<InvalidOperationException>(() => writer.Advance(1)); // as after Reset
        Assert.Empty(Written(writer));

        writer.GetSpan(1)[0] = 7;
        writer.Advance(1);

        Assert.Equal([7], Written(writer));
        Assert.Equal(written, owner.Memory.ToArray());
    }

    // -------- Returning the arrays --------

    /// <summary>W disposes the writer, 1 and 2 dispose the first and the second owner.</summary>
    [Theory]
    [InlineData("W12")]
    [InlineData("W21")]
    [InlineData("1W2")]
    [InlineData("2W1")]
    [InlineData("12W")]
    [InlineData("21W")]
    public void Each_Array_Is_Returned_Once_In_Any_Order_Of_Disposal(string order)
    {
        var pool = new RecordingArrayPool<byte>();
        var writer = Create(pool);
        Write(writer, Bytes(300, seed: 1));
        var first = Detach(writer);
        Write(writer, Bytes(400, seed: 2));
        var second = Detach(writer);
        Write(writer, Bytes(500, seed: 3));
        Assert.Equal(3, pool.Rented.Count);
        Assert.Empty(pool.Returned);

        for (int step = 0; step < order.Length; step++)
        {
            IDisposable disposed = order[step] switch { 'W' => writer, '1' => first, _ => second };
            disposed.Dispose();
            Assert.Equal(step + 1, pool.Returned.Count);

            // The pool wipes what it gets back, so this also shows that nobody returned a foreign array.
            var remaining = order[(step + 1)..];
            if (remaining.Contains('W')) Assert.Equal(Bytes(500, seed: 3), Written(writer));
            if (remaining.Contains('1')) Assert.Equal(Bytes(300, seed: 1), first.Memory.ToArray());
            if (remaining.Contains('2')) Assert.Equal(Bytes(400, seed: 2), second.Memory.ToArray());
        }

        pool.AssertEachArrayReturnedOnce();
    }

    [Fact]
    public void Arrays_Go_Back_To_The_Pool_They_Came_From()
    {
        var pool = new RecordingArrayPool<byte>();
        var otherPool = new RecordingArrayPool<byte>();
        using var writer = Create(pool);
        using var otherWriter = Create(otherPool);
        Write(writer, Bytes(10, seed: 1));
        Write(otherWriter, Bytes(10, seed: 2));
        var owner = Detach(writer);
        var otherOwner = Detach(otherWriter);

        owner.Dispose();

        Assert.Same(pool.Rented[0], Assert.Single(pool.Returned).Array);
        Assert.Empty(otherPool.Returned);

        otherOwner.Dispose();

        Assert.Same(otherPool.Rented[0], Assert.Single(otherPool.Returned).Array);
        Assert.Single(pool.Returned);
    }

    [Fact]
    public void Detach_Works_With_The_Shared_Pool()
    {
        using var writer = Create(ArrayPool<byte>.Shared);
        for (int round = 0; round < 3; round++)
        {
            Write(writer, Bytes(1_000, seed: round));
            using var owner = Detach(writer);
            Assert.Equal(Bytes(1_000, seed: round), owner.Memory.ToArray());
        }
    }

    [Fact]
    public void Owner_That_Is_Never_Disposed_Does_Not_Disturb_The_Writer()
    {
        var pool = new RecordingArrayPool<byte>();
        var writer = Create(pool);
        Write(writer, Bytes(10, seed: 1));
        _ = Detach(writer);

        Write(writer, Bytes(20, seed: 2));
        Assert.Equal(Bytes(20, seed: 2), Written(writer));
        writer.Dispose();

        Assert.Same(pool.Rented[1], Assert.Single(pool.Returned).Array);
    }

    // -------- Disposing the owner --------

    [Fact]
    public void Disposing_The_Owner_Again_Does_Nothing()
    {
        var pool = new RecordingArrayPool<byte>();
        using var writer = Create(pool);
        Write(writer, Bytes(10, seed: 1));
        var owner = Detach(writer);

        owner.Dispose();
        owner.Dispose();

        Assert.Single(pool.Returned);
        Assert.Throws<ObjectDisposedException>(() => owner.Memory);
    }

    [Fact]
    public void Disposing_The_Owner_While_Another_Thread_Returns_The_Array_Does_Nothing()
    {
        var pool = new RecordingArrayPool<byte>();
        using var writer = Create(pool);
        Write(writer, Bytes(10, seed: 1));
        var owner = Detach(writer);
        Exception? thrown = null;
        pool.Returning = () =>
        {
            pool.Returning = null;
            var other = new Thread(() => thrown = Record.Exception(owner.Dispose));
            other.Start();
            other.Join();
        };

        owner.Dispose();

        Assert.Null(pool.Returning);
        Assert.Null(thrown);
        Assert.Single(pool.Returned);
    }

    [Fact]
    public void Disposing_The_Owner_From_Many_Threads_At_Once_Returns_The_Array_Once()
    {
        const int threadCount = 4;
        var pool = new RecordingArrayPool<byte>();
        using var writer = Create(pool);
        var owners = new IMemoryOwner<byte>[5_000];
        for (int i = 0; i < owners.Length; i++)
        {
            Write(writer, [1]);
            owners[i] = Detach(writer);
        }

        int arrived = 0;
        var threads = new Thread[threadCount];
        var thrown = new Exception?[threadCount];
        for (int i = 0; i < threads.Length; i++)
        {
            int index = i;
            threads[i] = new Thread(() =>
            {
                for (int round = 0; round < owners.Length; round++)
                {
                    // Spinning lets the threads go within nanoseconds of each other; a Barrier wakes them one by one.
                    Interlocked.Increment(ref arrived);
                    var spin = new SpinWait();
                    while (Volatile.Read(ref arrived) < threadCount * (round + 1)) spin.SpinOnce(sleep1Threshold: -1);

                    thrown[index] ??= Record.Exception(owners[round].Dispose); // uncaught, it would leave the others waiting
                }
            });
            threads[i].Start();
        }
        foreach (var thread in threads) thread.Join();

        Assert.All(thrown, Assert.Null);
        pool.AssertEachArrayReturnedOnce();
    }

    // -------- Nothing written --------

    [Fact]
    public void Detach_From_A_New_Writer_Gives_Empty_Memory_And_Leaves_The_Pool_Alone()
    {
        var pool = new RecordingArrayPool<byte>();
        var writer = Create(pool);

        var owner = Detach(writer);

        Assert.Equal(0, owner.Memory.Length);
        owner.Dispose();
        Assert.Throws<ObjectDisposedException>(() => owner.Memory);
        writer.Dispose();
        Assert.Empty(pool.Rented);
        Assert.Empty(pool.Returned);
    }

    [Theory]
    [InlineData("capacity")]
    [InlineData("reservation")]
    [InlineData("reset")]
    public void Detach_Returns_An_Array_That_Holds_Nothing_Right_Away(string rentedBy)
    {
        var pool = new RecordingArrayPool<byte>();
        var writer = Create(pool, rentedBy == "capacity" ? 100 : 0);
        if (rentedBy == "reservation") writer.GetSpan(100);
        if (rentedBy == "reset")
        {
            Write(writer, Bytes(100, seed: 1));
            Reset(writer);
        }
        Assert.Single(pool.Rented);
        Assert.Empty(pool.Returned);

        var owner = Detach(writer);

        Assert.Equal(0, owner.Memory.Length);
        Assert.Same(pool.Rented[0], Assert.Single(pool.Returned).Array);

        Write(writer, [7]); // must not land in the array that was just returned

        Assert.Equal(2, pool.Rented.Count);
        Assert.Equal([7], Written(writer));

        owner.Dispose();
        writer.Dispose();
        pool.AssertEachArrayReturnedOnce();
    }

    // -------- Disposed writer --------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Detach_On_A_Disposed_Writer_Throws(bool writeFirst)
    {
        var pool = new RecordingArrayPool<byte>();
        var writer = Create(pool);
        if (writeFirst) Write(writer, Bytes(10, seed: 1));
        writer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => Detach(writer));

        pool.AssertEachArrayReturnedOnce();
    }

    // -------- Allocation --------

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1_000_000)]
    public void Detach_Allocates_Only_The_Owner(int length)
    {
        using var writer = Create(ArrayPool<byte>.Shared);
        var payload = Bytes(length, seed: 1);
        var kept = new object[1]; // keeps what is measured on the heap
        long detached = 0;
        long oneOwner = 0;

        // Repeated until both agree: the first rounds warm up, and one round alone can be off for the reason that
        // AllocationAssert gives.
        for (int round = 0; round < 100 && (detached == 0 || detached != oneOwner); round++)
        {
            Write(writer, payload);
            long before = GC.GetAllocatedBytesForCurrentThread();
            var owner = Detach(writer);
            kept[0] = owner;
            detached = GC.GetAllocatedBytesForCurrentThread() - before;
            owner.Dispose();

            var ownerType = owner.GetType();
            before = GC.GetAllocatedBytesForCurrentThread();
            kept[0] = RuntimeHelpers.GetUninitializedObject(ownerType);
            oneOwner = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Assert.InRange(oneOwner, 1, 100);
        Assert.Equal(oneOwner, detached);
    }

    private static byte[] Bytes(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static byte[]? ArrayOf(IMemoryOwner<byte> owner)
    {
        Assert.True(MemoryMarshal.TryGetArray<byte>(owner.Memory, out var segment));
        return segment.Array;
    }
}

public sealed class ResizableByteWriterDetachTests : WriterDetachTests<ResizableByteWriter>
{
    protected override ResizableByteWriter Create(ArrayPool<byte> pool, int initialCapacity) => new(pool, initialCapacity);

    protected override IMemoryOwner<byte> Detach(ResizableByteWriter writer) => writer.Detach();

    protected override void Write(ResizableByteWriter writer, ReadOnlySpan<byte> items) => writer.Write(items);

    protected override byte[] Written(ResizableByteWriter writer)
    {
        Assert.Equal(writer.Length, writer.WrittenSpan.Length);
        return writer.WrittenSpan.ToArray();
    }

    protected override void Reset(ResizableByteWriter writer) => writer.Reset();
}

public sealed class ResizableSpanWriterDetachTests : WriterDetachTests<ResizableSpanWriter<byte>>
{
    protected override ResizableSpanWriter<byte> Create(ArrayPool<byte> pool, int initialCapacity) => new(pool, initialCapacity);

    protected override IMemoryOwner<byte> Detach(ResizableSpanWriter<byte> writer) => writer.Detach();

    protected override void Write(ResizableSpanWriter<byte> writer, ReadOnlySpan<byte> items) => writer.Write(items);

    protected override byte[] Written(ResizableSpanWriter<byte> writer) => writer.WrittenSpan.ToArray();

    protected override void Reset(ResizableSpanWriter<byte> writer) => writer.Reset();

    // -------- Clearing --------

    private readonly record struct Named(int Number, string Name);

    private readonly record struct Point(int X, int Y);

    [Fact]
    public void Arrays_Of_References_Are_Cleared() => AssertCleared("text", expected: true);

    [Fact]
    public void Arrays_Of_Structs_That_Contain_A_Reference_Are_Cleared() => AssertCleared(new Named(1, "one"), expected: true);

    [Fact]
    public void Arrays_Of_Plain_Values_Are_Not_Cleared()
    {
        AssertCleared(42, expected: false);
        AssertCleared(new Point(1, 2), expected: false);
    }

    private static void AssertCleared<T>(T item, bool expected)
    {
        var pool = new RecordingArrayPool<T>();
        using var writer = new ResizableSpanWriter<T>(pool);
        writer.Write([item, item]);
        var owner = writer.Detach();
        Assert.Equal([item, item], owner.Memory.ToArray());

        owner.Dispose();

        Assert.Equal(expected, Assert.Single(pool.Returned).Cleared);

        // Items put in a reservation that was never advanced over count as not written, but they are there.
        writer.GetSpan(1)[0] = item;
        writer.Detach().Dispose();

        Assert.Equal(2, pool.Returned.Count);
        Assert.Equal(expected, pool.Returned[1].Cleared);
    }
}

file static class RecordingArrayPool
{
    /// <summary>How much longer each array is than asked for.</summary>
    public const int Extra = 3;
}

/// <summary>
/// Records what is rented and returned. Arrays are longer than asked for, as those of real pools often are, no
/// array is rented out twice, and whatever comes back is wiped, as if the next user had overwritten it.
/// </summary>
file sealed class RecordingArrayPool<T> : ArrayPool<T>
{
    private readonly Lock _lock = new();

    public List<int> RequestedLengths { get; } = [];

    public List<T[]> Rented { get; } = [];

    public List<(T[] Array, bool Cleared)> Returned { get; } = [];

    /// <summary>Runs at the start of every return.</summary>
    public Action? Returning { get; set; }

    public override T[] Rent(int minimumLength)
    {
        var array = new T[minimumLength + RecordingArrayPool.Extra];
        lock (_lock)
        {
            RequestedLengths.Add(minimumLength);
            Rented.Add(array);
        }
        return array;
    }

    public override void Return(T[] array, bool clearArray = false)
    {
        Returning?.Invoke();
        lock (_lock) Returned.Add((array, clearArray));
        Array.Clear(array);
    }

    public void AssertEachArrayReturnedOnce()
    {
        Assert.Equal(Rented.Count, Returned.Count);
        Assert.True(new HashSet<T[]>(Rented).SetEquals(Returned.Select(returned => returned.Array))); // by reference
    }
}
