using System.Text;

using Performance.Enumerators;
using Performance.Extensions;

namespace Performance.Tests;

public sealed class ByteWhitespaceSplitEnumeratorTests
{
    [Fact]
    public void Splits_A_Line_And_Skips_Repeated_Whitespace()
    {
        Assert.Equal(
            ["Gi1/0/1", "connected", "trunk", "a-full"],
            Tokens("  Gi1/0/1  connected\ttrunk\r\n\v\fa-full \r\n"u8.ToArray()));
    }

    [Fact]
    public void Nothing_But_Whitespace_Has_No_Tokens()
    {
        Assert.Empty(Tokens([]));
        Assert.Empty(Tokens("   "u8.ToArray()));
        Assert.Empty(Tokens(Encoding.ASCII.GetBytes(new string(' ', 200))));
        foreach (var _ in default(ByteWhitespaceSplitEnumerator)) Assert.Fail("A default enumerator has no text.");
    }

    [Fact]
    public void MoveNext_After_The_End_Stays_False()
    {
        var enumerator = new ByteWhitespaceSplitEnumerator("one"u8);
        Assert.True(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
    }

    [Fact]
    public void Tokens_Are_Slices_Of_The_Input()
    {
        byte[] input = "ab cd"u8.ToArray();
        var enumerator = new ByteWhitespaceSplitEnumerator(input);
        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.Current.Overlaps(input, out int offset));
        Assert.Equal(-3, offset);
    }

    /// <summary>
    /// Trimming a token must not find anything left to remove. Longer texts are read as vectors, shorter
    /// ones byte by byte, and both have to treat every byte the same.
    /// </summary>
    [Fact]
    public void Every_Byte_Splits_Exactly_When_Trimming_Removes_It()
    {
        for (int value = 0; value <= byte.MaxValue; value++)
        {
            bool isWhitespace = ((ReadOnlySpan<byte>)[(byte)value]).Trim().IsEmpty;
            byte[] shortText = [(byte)'a', (byte)value, (byte)'b'];
            byte[] longText = [.. shortText, .. "andagoodmanybytesmore"u8];

            Assert.Equal(isWhitespace ? 2 : 1, Tokens(shortText).Count);
            Assert.Equal(isWhitespace ? 2 : 1, Tokens(longText).Count);
        }
    }

    [Theory]
    [InlineData((byte)'a', (byte)' ')]
    [InlineData((byte)' ', (byte)'a')]
    [InlineData((byte)0xE9, (byte)'\n')]
    public void Every_Length_And_Position_Around_Block_Edges(byte fill, byte odd)
    {
        for (int length = 1; length <= 150; length++)
        {
            for (int position = 0; position < length; position++)
            {
                var input = new byte[length];
                input.AsSpan().Fill(fill);
                input[position] = odd;
                Assert.Equal(Reference(input), Tokens(input));
            }
        }
    }

    [Fact]
    public void Utf8_Tokens_Match_Splitting_The_Decoded_Text()
    {
        const string text = "caf\u00E9 \u65E5\u672C\u8A9E\tna\u00EFve \uD83D\uDE00 end";
        var expected = new List<string>();
        foreach (var token in new WhitespaceSplitEnumerator(text)) expected.Add(token.ToString());

        var actual = new List<string>();
        foreach (var token in new ByteWhitespaceSplitEnumerator(Encoding.UTF8.GetBytes(text))) actual.Add(Encoding.UTF8.GetString(token));

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Allocates_Nothing()
    {
        byte[] input = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("some words ", 100)));

        int count = 0;
        AllocationAssert.AllocatesNothing(() => count = Count(input));

        Assert.Equal(200, count);
    }

    private static int Count(byte[] input)
    {
        int count = 0;
        foreach (var _ in new ByteWhitespaceSplitEnumerator(input)) count++;
        return count;
    }

    private static List<string> Tokens(byte[] input)
    {
        var tokens = new List<string>();
        foreach (var token in new ByteWhitespaceSplitEnumerator(input)) tokens.Add(Encoding.Latin1.GetString(token));
        return tokens;
    }

    private static string[] Reference(byte[] input) =>
        Encoding.Latin1.GetString(input).Split([' ', '\t', '\n', '\v', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries);
}
