# Performance

My collection of high-performance data structures designed for efficient memory management and fast operations in .NET applications.

## Overview

This library provides high-performance alternatives to standard .NET collections and utilities that prioritize memory efficiency and speed. The components are built with performance in mind, utilizing techniques like array pooling, zero-allocation operations, and efficient memory management patterns.

## Key Components

### 1. ResizableByteWriter
A high-performance byte writer that implements `Stream` and `IBufferWriter<byte>` interfaces. It efficiently manages memory allocation and provides methods for writing data with automatic buffer resizing.

Key features:
- Implements `Stream` interface for compatibility with existing code
- Implements `IBufferWriter<byte>` for efficient buffer management
- `Append($"...")` writes interpolated text as UTF-8 without creating a string first
- Uses array pooling for optimal memory reuse
- Automatically grows buffers using power-of-two sizing strategy
- Provides both `GetSpan()` and `GetMemory()` methods for efficient writing
- Supports reset and dispose operations
- `Detach()` hands the written bytes over to the caller without copying them
- `ReadFrom()` and `ReadFromAsync()` read a whole stream straight into the buffer, up to a limit

### 2. ResizableSpanWriter<T>
A generic version of the byte writer that works with any type `T`. Provides similar functionality to `ResizableByteWriter` but for any data type.

Key features:
- Generic type support
- `Append($"...")` writes interpolated text to a writer of characters without creating a string first
- Implements `IBufferWriter<T>` and `IMemoryOwner<T>` interfaces
- Efficient memory management with array pooling
- Automatic buffer growth with power-of-two sizing
- Support for various write operations including single items, spans, and arrays
- `Detach()` hands the written items over to the caller without copying them

### 3. SpanSplitEnumerator<T>
A high-performance enumerator for splitting spans by a separator element. Designed to work with any type that implements `IEquatable<T>`.

Key features:
- Zero-allocation enumeration
- Efficient splitting of spans without creating intermediate arrays
- Works with any comparable type
- Supports both character and byte splitting
- Reads 64 elements at a time when separators are close together

### 4. SpanSplitAnyEnumerator<T>
Splits on any of several separators, such as `,` `;` and `|`.

Key features:
- Zero-allocation enumeration
- Reads 64 elements at a time when separators are ASCII and close together, however many there are

### 5. WhitespaceSplitEnumerator
A highly optimized enumerator for splitting strings on whitespace characters. Specifically designed for performance with Unicode whitespace handling.

Key features:
- Extremely fast ASCII whitespace detection
- Unicode-aware whitespace handling
- Zero-allocation enumeration
- Optimized for common whitespace patterns

### 6. ByteWhitespaceSplitEnumerator
Splits bytes on ASCII whitespace, for text that has not been decoded, such as UTF-8 from a network or a serial port.

Key features:
- No decoding needed to find the tokens
- Zero-allocation enumeration
- Never cuts a UTF-8 character in half

### 7. ReusableLinkedArrayBufferWriter
A byte writer that adds pooled segments instead of growing one array, for large payloads. `ReusableLinkedArrayBufferWriterPool` keeps writers for reuse.

Key features:
- Never copies what was already written
- Sends the data segment by segment with `WriteToAndResetAsync`
- `AsReadOnlySequence()` and `AsStream()` read the data without copying it

### 8. Trimming Extensions
High-performance trimming extensions for memory and span operations that efficiently remove whitespace characters from the start and end of sequences.

Key features:
- Zero-allocation trimming for byte sequences
- Efficient handling of common whitespace characters (space, tab, carriage return, line feed) via `SearchValues`
- Fast start/end detection without allocating intermediate buffers
- Extension methods for both Memory<byte> and ReadOnlySpan<byte> plus selective TrimStart support
- Support for Trim and TrimStart operations

### 9. CsvFieldEnumerator<T>
Reads the fields of CSV text (RFC 4180) from UTF-8 bytes or characters.

Key features:
- Separators and line breaks between quotes stay in the field
- Tells where records end, and copies fields with doubled quotes out unescaped
- Zero-allocation enumeration, 64 elements at a time
- Never throws on malformed text. A stray quote inside an unquoted field, as in `5" pipe,3`, protects separators up to the next quote, which differs from Excel

### 10. LimitedReadStream
Reads another stream up to a limit, for code that takes a `Stream` and would otherwise read whatever a sender sends.

Key features:
- Throws `StreamLimitExceededException` for a longer stream instead of quietly cutting it off
- Takes at most one byte more than allowed from the source

## Why This Library Is Useful

1. **Memory Efficiency**: All components utilize array pooling to minimize garbage collection pressure
2. **Performance**: Optimized algorithms and minimal allocations for high-throughput scenarios
3. **Flexibility**: Multiple interfaces implemented for broad compatibility
4. **Type Safety**: Generic versions maintain compile-time type safety
5. **Modern Patterns**: Follows .NET best practices for buffer management and memory usage

## Example Usage

### ResizableByteWriter Usage
```csharp
using Performance.Buffers;

// Create a byte writer with initial capacity
using var writer = new ResizableByteWriter(initialCapacity: 1024);

// Write individual bytes
writer.WriteByte(1);
writer.WriteByte(2);

// Write byte arrays
writer.Write(new byte[] { 3, 4, 5 });

// Write spans
var data = new byte[] { 6, 7, 8, 9 };
writer.Write(data.AsSpan(1, 2)); // Writes bytes 7 and 8

// Access written data
var writtenBytes = writer.WrittenSpan;
Console.WriteLine($"Written {writtenBytes.Length} bytes");
```

### ResizableSpanWriter<T> Usage
```csharp
using Performance.Buffers;

// Create a span writer for integers
using var writer = new ResizableSpanWriter<int>();

// Write individual items
writer.Write(1);
writer.Write(2);

// Write arrays
writer.Write(new int[] { 3, 4, 5 });

// Write spans
var data = new int[] { 6, 7, 8, 9 };
writer.Write(data.AsSpan(1, 2)); // Writes 7 and 8

// Access written data
var writtenItems = writer.WrittenSpan;
Console.WriteLine($"Written {writtenItems.Length} items");
```

### Handing Over a Writer's Buffer
```csharp
using System.Buffers;
using Performance.Buffers;

using var writer = new ResizableByteWriter();
writer.Write(new byte[] { 1, 2, 3 });

// The caller now owns the array, and nothing was copied. The writer is empty and can be used again.
using IMemoryOwner<byte> result = writer.Detach();
Console.WriteLine($"{result.Memory.Length} bytes"); // exactly what was written
```

### Reading a Stream
```csharp
using System.Text.Json;
using Performance.Buffers;

// All of it into memory, up to 1 MB
using var body = new MemoryStream("[1, 2, 3]"u8.ToArray());
using var writer = new ResizableByteWriter();
try
{
    int length = writer.ReadFrom(body, maximumLength: 1_048_576);
    Console.WriteLine($"{length} bytes");
}
catch (StreamLimitExceededException exception)
{
    Console.WriteLine($"More than {exception.MaximumLength} bytes"); // the writer is still empty
}

// Or as a stream, for code that reads one
body.Position = 0;
using var limited = new LimitedReadStream(body, maximumLength: 1_048_576);
Console.WriteLine($"{JsonSerializer.Deserialize<int[]>(limited)!.Length} numbers");
```

### SpanSplitEnumerator Usage
```csharp
using Performance.Enumerators;

// Split a string by comma
string input = "apple,banana,cherry,date";
foreach (var segment in new SpanSplitEnumerator<char>(input.AsSpan(), ','))
{
    Console.WriteLine($"Found: '{segment.ToString()}'");
}

// Split a byte array by delimiter
byte[] data = { 1, 2, 0, 3, 0, 4 };
foreach (var segment in new SpanSplitEnumerator<byte>(data.AsSpan(), 0))
{
    Console.WriteLine($"Found: [{string.Join(",", segment.ToArray())}]");
}
```

### SpanSplitAnyEnumerator Usage
```csharp
using Performance.Enumerators;

foreach (var part in new SpanSplitAnyEnumerator<char>("a,b;c|d", ",;|"))
{
    Console.WriteLine($"Part: '{part}'");
}
```

### ReusableLinkedArrayBufferWriter Usage
```csharp
using Performance.Buffers;

var writer = ReusableLinkedArrayBufferWriterPool.Rent();
writer.Write(new byte[1_000_000]);

// Hand the data to code that takes a stream, without copying it to an array first
using (var stream = writer.AsStream())
{
    stream.CopyTo(Stream.Null);
}

// Only now: this reuses the memory that the stream was reading
ReusableLinkedArrayBufferWriterPool.Return(writer);
```

### WhitespaceSplitEnumerator Usage
```csharp
using Performance.Enumerators;

// Split a string on whitespace
string input = "  Hello   world\t\n  from\t  .NET  ";
foreach (var token in new WhitespaceSplitEnumerator(input.AsSpan()))
{
    Console.WriteLine($"Token: '{token.ToString()}'");
}
// Output:
// Token: 'Hello'
// Token: 'world'
// Token: 'from'
// Token: '.NET'
```

### ByteWhitespaceSplitEnumerator Usage
```csharp
using System.Text;
using Performance.Enumerators;

foreach (var token in new ByteWhitespaceSplitEnumerator("Gi1/0/1  connected  trunk"u8))
{
    Console.WriteLine($"Token: '{Encoding.UTF8.GetString(token)}'");
}
```

### CsvFieldEnumerator Usage
```csharp
using System.Text;
using Performance.Enumerators;

var fields = new CsvFieldEnumerator<byte>("port,note\nGi1/0/1,\"up, trunk\"\n"u8);
while (fields.MoveNext())
{
    Console.Write(Encoding.UTF8.GetString(fields.Current));
    Console.Write(fields.IsLastInRecord ? "\n" : " | ");
}
// Output:
// port | note
// Gi1/0/1 | up, trunk
```

### Trimming Extensions Usage
```csharp
using Performance.Extensions;

// Trim whitespace from a byte span
byte[] data = { 0x20, 0x09, 0x48, 0x65, 0x6C, 0x6C, 0x6F, 0x20, 0x0D, 0x0A };
ReadOnlySpan<byte> trimmed = data.AsSpan().Trim();
Console.WriteLine($"Trimmed length: {trimmed.Length}");

// Trim start of a memory
Memory<byte> memory = new byte[] { 0x20, 0x09, 0x48, 0x65, 0x6C, 0x6C, 0x6F };
Memory<byte> trimmedMemory = memory.TrimStart();
Console.WriteLine($"Trimmed start length: {trimmedMemory.Length}");
```

### Appending Extensions Usage
```csharp
using System.Globalization;
using Performance.Buffers;
using Performance.Extensions;

using var utf8 = new ResizableByteWriter();
for (int port = 1; port <= 3; port++)
{
    utf8.Append(CultureInfo.InvariantCulture, $"port {port,2} rx {-3.29 * port:F2} dBm\n");
}
Console.WriteLine($"{utf8.Length} bytes of UTF-8");
```

## Benchmarks

Run the full benchmark suite (ResizableByteWriter, ResizableSpanWriter, chunked streaming writes, SpanSplit, Trimming, WhitespaceSplit) with the BenchmarkSwitcher entrypoint:

```bash
dotnet run -c Release --project Performance.Benchmarks -- --filter *
```

To focus on a single area, filter by class or benchmark name:

```bash
dotnet run -c Release --project Performance.Benchmarks -- --filter *TrimmingBench*
```

```bash
dotnet run -c Release --project Performance.Benchmarks -- --filter *ResizableByteWriterStreamingBench*
```

```bash
dotnet run -c Release --project Performance.Benchmarks -- --filter *ResizableSpanWriterStreamingBench*
```

```bash
dotnet run -c Release --project Performance.Benchmarks -- --filter *SpanSplitEnumeratorBench*
```

Baselines use the previous implementations (kept in the `Original/` folder) so performance deltas are easy to spot.
## Performance Benefits

- **Reduced Allocations**: Buffer pooling minimizes garbage collection pressure
- **Zero-Cost Enumeration**: Enumerators don't allocate during iteration
- **Efficient Memory Layout**: Sequential memory access patterns for cache efficiency
- **Automatic Growth**: Smart buffer sizing prevents frequent reallocations
- **Stream Compatibility**: Integrates seamlessly with existing stream-based APIs
- **Zero-Allocation Trimming**: Trimming operations don't allocate memory

## Testing

The library includes comprehensive unit tests covering all major functionality, edge cases, and performance scenarios. Tests validate correctness, memory management, and performance characteristics.

## License

MIT License - see LICENSE file for details.
