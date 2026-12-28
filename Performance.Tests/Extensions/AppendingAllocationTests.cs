using System.Globalization;

using Performance.Buffers;
using Performance.Tests;

namespace Performance.Extensions.UnitTests;

/// <summary>
/// Checks that <see cref="Appending"/> allocates nothing once the writer is large enough.
/// </summary>
public class AppendingAllocationTests
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly string Name = "Käse";
    private static int s_number = -1_234_567;
    private static double s_power = -3.14159;
    private static DayOfWeek s_day = DayOfWeek.Friday;
    private static FileAccess s_flags = FileAccess.ReadWrite;

    [Fact]
    public void Integers()
        => AssertAllocatesNothing(w => w.Append($"port {s_number}{s_number,12}"), w => w.Append($"port {s_number}{s_number,12}"));

    [Fact]
    public void FormattedNumbers()
        => AssertAllocatesNothing(
            w => w.Append(German, $"rx {s_power:F2} dBm {s_number,-14:N0}"),
            w => w.Append(German, $"rx {s_power:F2} dBm {s_number,-14:N0}"));

    [Fact]
    public void Strings()
        => AssertAllocatesNothing(
            w => w.Append($"{Name}{Name,9}{Name.AsSpan(1),-9}{'é'}{true}"),
            w => w.Append($"{Name}{Name,9}{Name.AsSpan(1),-9}{'é'}{true}{"é"u8,3}"));

    [Fact]
    public void Enums()
        => AssertAllocatesNothing(
            w => w.Append($"{s_day}{s_day,9}{s_day:D}{s_flags}"),
            w => w.Append($"{s_day}{s_day,9}{s_day:D}{s_flags}"));

    [Fact]
    public void Nullables()
        => AssertAllocatesNothing(
            w => w.Append($"{(int?)s_number}{(DayOfWeek?)s_day}{(double?)null}"),
            w => w.Append($"{(int?)s_number}{(DayOfWeek?)s_day}{(double?)null}"));

    private static void AssertAllocatesNothing(
        Action<ResizableSpanWriter<char>> appendChars, Action<ResizableByteWriter> appendBytes)
    {
        using var chars = new ResizableSpanWriter<char>(1_024);
        using var bytes = new ResizableByteWriter(1_024);

        AllocationAssert.AllocatesNothing(() =>
        {
            for (int i = 0; i < 1_000; i++)
            {
                chars.Reset();
                appendChars(chars);
            }
        });
        AllocationAssert.AllocatesNothing(() =>
        {
            for (int i = 0; i < 1_000; i++)
            {
                bytes.Reset();
                appendBytes(bytes);
            }
        });
    }
}
