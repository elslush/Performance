using System;
using System.Buffers;

using Performance.Buffers;

// Native-AOT proof harness.
//
// Touches BOTH buffer writer types on paths that exercise rent, grow, write,
// reset-reuse, WrittenSpan/WrittenMemory and dispose, so the whole public
// surface is rooted for the ILC (native-AOT) compiler. If any Buffers type
// were not trim/AOT safe, publishing this with PublishAot=true would warn/error.

int total = 0;

// ---- ResizableByteWriter ----
{
    var payload = new byte[256];
    for (int i = 0; i < payload.Length; i++) payload[i] = (byte)i;

    using var writer = new ResizableByteWriter(ArrayPool<byte>.Shared, initialCapacity: payload.Length);

    // write within capacity, then reuse-across-Reset (no growth)
    writer.Write(payload);
    writer.Reset();
    writer.Write(payload);

    // GetSpan / Advance path
    var span = writer.GetSpan(16);
    span[0] = 0xAB;
    writer.Advance(1);

    // GetMemory path + single byte
    _ = writer.GetMemory(8);
    writer.WriteByte(0xCD);

    total += writer.WrittenSpan.Length;
    total += writer.WrittenMemory.Length;

    // Force a growth rent to exercise the Grow path under AOT.
    writer.Write(new byte[4096]);
    total += (int)writer.Length;
}

// ---- ResizableSpanWriter<T> for a value type and a reference type ----
total += ExerciseSpanWriter<int>();
total += ExerciseSpanWriter<string>(); // reference type -> exercises the Array.Clear-on-Reset path

Console.WriteLine($"AOT harness OK; sink={total}");
return 0;

static int ExerciseSpanWriter<T>()
{
    var writer = new ResizableSpanWriter<T>(ArrayPool<T>.Shared, initialCapacity: 64);
    try
    {
        var span = writer.GetSpan(32);
        _ = span.Length;
        writer.Advance(4);
        writer.Reset();

        _ = writer.GetMemory(16);
        writer.Advance(0);

        // grow past initial capacity
        var big = new T[128];
        writer.Write(big);

        int len = writer.WrittenSpan.Length + writer.WrittenMemory.Length;
        writer.Reset(); // reference types clear on reset
        return len;
    }
    finally
    {
        writer.Dispose();
    }
}
