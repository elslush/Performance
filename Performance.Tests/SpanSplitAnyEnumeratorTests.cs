using Performance.Enumerators;

namespace Performance.Tests;

public sealed class SpanSplitAnyEnumeratorTests
{
    [Fact]
    public void Splits_On_Each_Separator()
    {
        Assert.Equal(["a", "b", "", "c", "d", ""], Segments("a,b;,c|d;", ",;|"));
    }

    [Fact]
    public void Empty_Input_Is_One_Empty_Segment()
    {
        Assert.Equal([""], Segments("", ",;"));

        int count = 0;
        foreach (var segment in default(SpanSplitAnyEnumerator<char>))
        {
            Assert.True(segment.IsEmpty);
            count++;
        }
        Assert.Equal(1, count);
    }

    [Fact]
    public void Without_Separators_The_Input_Is_One_Segment()
    {
        var text = new string('a', 100) + " ,;" + new string('b', 100);
        Assert.Equal([text], Segments(text, ""));
        Assert.Equal(["a b"], Segments("a b", ""));
    }

    [Fact]
    public void MoveNext_After_The_End_Stays_False()
    {
        var enumerator = new SpanSplitAnyEnumerator<char>("a,b", ",;");
        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
    }

    /// <summary>
    /// Sets of every size, from separators in ASCII, which are read in blocks, and outside it, which are not.
    /// </summary>
    [Theory]
    [InlineData(0x80)]
    [InlineData(0x100)]
    [InlineData(0x10000)]
    public void Fuzz_Equals_String_Split(int separatorLimit)
    {
        var random = new Random(separatorLimit);
        for (int round = 0; round < 2_000; round++)
        {
            var separators = new char[1 + random.Next(20)];
            for (int i = 0; i < separators.Length; i++) separators[i] = (char)random.Next(separatorLimit);

            int typicalSegment = 1 + random.Next(100);
            var characters = new char[random.Next(400)];
            for (int i = 0; i < characters.Length; i++)
            {
                characters[i] = random.Next(typicalSegment) == 0 ? separators[random.Next(separators.Length)] : (char)random.Next(0x180);
            }

            var input = new string(characters);
            Assert.Equal(input.Split(separators), Segments(input, separators));
        }
    }

    /// <summary>
    /// Separators are looked up by the two halves of their code, so each one must match only itself. Every
    /// character is tried in text long enough to be read as vectors, right after two close separators.
    /// </summary>
    [Fact]
    public void Every_Ascii_Separator_Matches_Only_Itself()
    {
        var everyCharacter = new char[char.MaxValue + 1];
        for (int i = 0; i < everyCharacter.Length; i++) everyCharacter[i] = (char)i;

        for (char separator = (char)0; separator < 0x80; separator++)
        {
            var enumerator = new SpanSplitAnyEnumerator<char>(everyCharacter, [separator]);
            Assert.True(enumerator.MoveNext());
            Assert.Equal(separator, enumerator.Current.Length);
            Assert.True(enumerator.MoveNext());
            Assert.Equal(char.MaxValue - separator, enumerator.Current.Length);
            Assert.False(enumerator.MoveNext());

            // The same, but with every character in the part that is read in blocks.
            for (int start = 0; start < everyCharacter.Length; start += 4096)
            {
                var input = $"{separator}{separator}{new string(everyCharacter, start, 4096)}";
                int expected = 3 + (separator >= start && separator < start + 4096 ? 1 : 0);
                int count = 0;
                foreach (var _ in new SpanSplitAnyEnumerator<char>(input, [separator])) count++;
                Assert.Equal(expected, count);
            }
        }
    }

    [Fact]
    public void Every_Length_And_Position_Around_Block_Edges()
    {
        for (int length = 1; length <= 150; length++)
        {
            for (int position = 0; position < length; position++)
            {
                var characters = new char[length];
                Array.Fill(characters, 'x');
                characters[0] = ','; // starts reading in blocks
                characters[position] = ';';
                var input = new string(characters);
                Assert.Equal(input.Split(',', ';'), Segments(input, ",;"));
            }
        }
    }

    [Fact]
    public void Every_Element_Type_Gives_The_Same_Segments()
    {
        var random = new Random(1);
        for (int round = 0; round < 200; round++)
        {
            var values = new byte[random.Next(300)];
            for (int i = 0; i < values.Length; i++) values[i] = (byte)random.Next(10);
            var expected = Lengths<int>(Array.ConvertAll(values, value => (int)value), [3, 7]);

            Assert.Equal(expected, Lengths<byte>(values, [3, 7]));
            Assert.Equal(expected, Lengths<sbyte>(Array.ConvertAll(values, value => (sbyte)value), [3, 7]));
            Assert.Equal(expected, Lengths<short>(Array.ConvertAll(values, value => (short)value), [3, 7]));
            Assert.Equal(expected, Lengths<ushort>(Array.ConvertAll(values, value => (ushort)value), [3, 7]));
            Assert.Equal(expected, Lengths<char>(Array.ConvertAll(values, value => (char)value), [(char)3, (char)7]));
            Assert.Equal(expected, Lengths<string>(Array.ConvertAll(values, value => value.ToString()), ["3", "7"]));
        }
    }

    [Fact]
    public void Allocates_Nothing()
    {
        var input = string.Concat(Enumerable.Repeat("some,words;here|", 50));

        int count = 0;
        AllocationAssert.AllocatesNothing(() => count = Count(input));

        Assert.Equal(151, count);
    }

    private static int Count(string input)
    {
        int count = 0;
        foreach (var _ in new SpanSplitAnyEnumerator<char>(input, ",;|")) count++;
        return count;
    }

    private static List<string> Segments(ReadOnlySpan<char> input, ReadOnlySpan<char> separators)
    {
        var segments = new List<string>();
        foreach (var segment in new SpanSplitAnyEnumerator<char>(input, separators)) segments.Add(segment.ToString());
        return segments;
    }

    private static List<int> Lengths<T>(ReadOnlySpan<T> input, ReadOnlySpan<T> separators) where T : IEquatable<T>
    {
        var lengths = new List<int>();
        foreach (var segment in new SpanSplitAnyEnumerator<T>(input, separators)) lengths.Add(segment.Length);
        return lengths;
    }
}
