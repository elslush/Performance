using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

using Performance.Enumerators;

namespace Performance.Tests;

public sealed class CsvFieldEnumeratorTests
{
    private readonly record struct Field(string Value, string Unescaped, bool HasEscapedQuotes, bool IsLastInRecord, bool IsUnclosed);

    /// <summary>Expected fields end with | or, for the last one of a record, with /.</summary>
    [Theory]
    [InlineData("a,b,c", "a|b|c/")]
    [InlineData("a,b\nc,d", "a|b/c|d/")]
    [InlineData("a,b\r\nc,d", "a|b/c|d/")]
    [InlineData("a,b\r\n", "a|b/")]
    [InlineData("a\n", "a/")]
    [InlineData("a\n\n", "a//")]
    [InlineData("a\r\n\r\nb", "a//b/")]
    [InlineData("\n", "/")]
    [InlineData("\r\n", "/")]
    [InlineData("\n\n", "//")]
    [InlineData(",", "|/")]
    [InlineData(",,", "||/")]
    [InlineData("a,,b,", "a||b|/")]
    [InlineData("a,\nb", "a|/b/")]
    [InlineData("a,\r\n", "a|/")]
    [InlineData(" a , b ", " a | b /")]
    [InlineData("a\rb\r,c\r", "a\rb\r|c\r/")]
    [InlineData("a\r\r\nb", "a\r/b/")]
    [InlineData("\"a\",\"b\"\r\n\"c\"\n", "a|b/c/")]
    [InlineData("\"\",\"\"", "|/")]
    [InlineData("\"\"\n", "/")]
    [InlineData("\"a,b\",c", "a,b|c/")]
    [InlineData("\"a\r\nb\nc\",d\n", "a\r\nb\nc|d/")]
    [InlineData("\"a\r\"\n", "a\r/")]
    [InlineData("\"a\"\"b\",c", "a\"\"b|c/")]
    [InlineData("\"\"\"\",\"\"\",\"\"\"", "\"\"|\"\",\"\"/")]
    [InlineData("café,\"日,本\",😀", "café|日,本|😀/")]
    public void Fields_End_At_Separators_And_Line_Breaks_Outside_Quotes(string text, string expected)
    {
        var fields = Check(text);

        Assert.Equal(expected, Show(fields));
        Assert.DoesNotContain(fields, field => field.IsUnclosed);
    }

    [Theory]
    [InlineData("\"", "/")]
    [InlineData("\"a,b\nc", "a,b\nc/")]
    [InlineData("a,\"b\r\n", "a|b\r\n/")]
    [InlineData("\"a\"\"", "a\"\"/")]
    [InlineData("\"\"\"", "\"\"/")]
    [InlineData("\"a\"b\"c", "a\"b\"c/")]
    [InlineData("a\"b,c", "a\"b,c/")]
    [InlineData("a\n5\"", "a/5\"/")]
    public void An_Unclosed_Quote_Runs_To_The_End_Of_The_Text(string text, string expected)
    {
        var fields = Check(text);

        Assert.Equal(expected, Show(fields));
        Assert.True(fields[^1].IsUnclosed);
        Assert.DoesNotContain(fields[..^1], field => field.IsUnclosed);
    }

    [Theory]
    [InlineData("a\"b\",c", "a\"b\"|c/")]
    [InlineData("a\"b,c\"d,e", "a\"b,c\"d|e/")]
    [InlineData("a\"b\nc\"\nd", "a\"b\nc\"/d/")]
    [InlineData("a\"\"b,c", "a\"\"b|c/")]
    [InlineData(" \"a\",b", " \"a\"|b/")]
    [InlineData("\"a\"b,c", "\"a\"b|c/")]
    [InlineData("\"a\"\r", "\"a\"\r/")]
    [InlineData("\"a\"b\"c\",d", "a\"b\"c|d/")]
    public void Misplaced_Quotes_Stay_In_The_Field(string text, string expected)
    {
        var fields = Check(text);

        Assert.Equal(expected, Show(fields));
        Assert.All(fields, field => Assert.Equal((field.Value, false), (field.Unescaped, field.HasEscapedQuotes)));
        Assert.DoesNotContain(fields, field => field.IsUnclosed);
    }

    [Theory]
    [InlineData("a", "a", false)]
    [InlineData("\"a\"", "a", false)]
    [InlineData("\"\"", "", false)]
    [InlineData("\"\"\"\"", "\"", true)]
    [InlineData("\"\"\"\"\"\"", "\"\"", true)]
    [InlineData("\"a\"\"b\"", "a\"b", true)]
    [InlineData("\"\"\"a\"\" and \"\"b\"\"\"", "\"a\" and \"b\"", true)]
    [InlineData("\"a\"\"b", "a\"b", true)]
    [InlineData("a\"\"b", "a\"\"b", false)]
    public void Unescaping_Makes_Doubled_Quotes_Single(string text, string unescaped, bool hasEscapedQuotes)
    {
        var field = Assert.Single(Check(text));

        Assert.Equal(unescaped, field.Unescaped);
        Assert.Equal(hasEscapedQuotes, field.HasEscapedQuotes);
    }

    [Fact]
    public void Unescaping_Needs_Only_The_Unescaped_Length()
    {
        var fields = new CsvFieldEnumerator<char>("\"a\"\"b\"");
        Assert.True(fields.MoveNext());

        var destination = new char[3];
        Assert.Equal(3, fields.CopyUnescapedTo(destination));
        Assert.Equal("a\"b", new string(destination));

        Assert.Throws<ArgumentException>(() =>
        {
            var fields = new CsvFieldEnumerator<char>("\"a\"\"b\"");
            fields.MoveNext();
            fields.CopyUnescapedTo(new char[2]);
        });
    }

    [Fact]
    public void Empty_Text_Has_No_Fields()
    {
        Assert.Empty(Check(""));

        var fields = default(CsvFieldEnumerator<byte>);
        Assert.False(fields.MoveNext());
        Assert.False(fields.MoveNext());
        Assert.True(fields.Current.IsEmpty);
        Assert.False(fields.HasEscapedQuotes);
        Assert.False(fields.IsUnclosed);
        Assert.Equal(0, fields.CopyUnescapedTo([]));
        foreach (var _ in default(CsvFieldEnumerator<char>)) Assert.Fail("A default enumerator has no text.");
    }

    [Theory]
    [InlineData("a", 1)]
    [InlineData("a\n", 1)]
    [InlineData("a,", 2)]
    [InlineData("\"a", 1)]
    [InlineData("\"a\"", 1)]
    public void MoveNext_After_The_End_Stays_False(string text, int count)
    {
        var fields = new CsvFieldEnumerator<char>(text);
        for (int i = 0; i < count; i++) Assert.True(fields.MoveNext());
        for (int i = 0; i < 3; i++) Assert.False(fields.MoveNext());
    }

    [Fact]
    public void Works_In_Foreach()
    {
        var fields = new List<string>();
        foreach (var field in new CsvFieldEnumerator<byte>("a;\"b;c\"\nd"u8, (byte)';')) fields.Add(Encoding.UTF8.GetString(field));
        Assert.Equal(["a", "b;c", "d"], fields);
    }

    /// <summary>What surrounds the text would change the fields if it were read.</summary>
    [Fact]
    public void Reads_Only_The_Slice_It_Was_Given()
    {
        var random = new Random(3);
        for (int length = 0; length <= 150; length++)
        {
            string text = RandomText(random, length);
            foreach (char around in "\",\n\r")
            {
                string buffer = $"{new string(around, 21)}{text}{new string(around, 70)}";
                Assert.Equal(Reference(text, ','), Read(buffer.AsSpan(21, length), ','));
            }
        }
    }

    [Fact]
    public void Fields_Are_Slices_Of_The_Input()
    {
        byte[] input = "ab,\"cd\""u8.ToArray();
        var fields = new CsvFieldEnumerator<byte>(input);
        Assert.True(fields.MoveNext());
        Assert.True(fields.MoveNext());
        Assert.True(fields.Current.Overlaps(input, out int offset));
        Assert.Equal(-4, offset);
    }

    /// <summary>
    /// Characters are compared as 16 bits and the results are narrowed to 8, so a character must not match
    /// another one that only shares its low or its high byte.
    /// </summary>
    [Theory]
    [InlineData(',')]
    [InlineData(';')]
    [InlineData('\t')]
    [InlineData('\0')]
    [InlineData('ÿ')]
    [InlineData('Ĭ')]
    [InlineData('Ⰰ')]
    [InlineData('￿')]
    public void Only_Whole_Characters_Match(char separator)
    {
        const string lookalikes = "Ģ∀ĬⰀĊ਀čഀÿ￿\u0000;\t,";
        string text = string.Concat(Enumerable.Repeat($"{lookalikes}{separator}\"{lookalikes}\"\r\n", 12));

        Assert.Equal(Reference(text, separator), Read<char>(text, separator));
    }

    [Fact]
    public void Every_Byte_Can_Be_A_Separator_Except_Quotes_And_Line_Breaks()
    {
        for (int value = 0; value <= byte.MaxValue; value++)
        {
            byte separator = (byte)value;
            if (value is '"' or '\r' or '\n')
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => { _ = new CsvFieldEnumerator<byte>([], separator); });
                Assert.Throws<ArgumentOutOfRangeException>(() => { _ = new CsvFieldEnumerator<char>([], (char)separator); });
                continue;
            }

            byte other = (byte)(value == 'x' ? 'y' : 'x');
            byte[] text = [other, separator, (byte)'"', separator, (byte)'"', .. Enumerable.Repeat(other, 20), separator];
            var lengths = new List<int>();
            foreach (var field in new CsvFieldEnumerator<byte>(text, separator)) lengths.Add(field.Length);
            Assert.Equal([1, 23, 0], lengths);
        }
    }

    [Fact]
    public void Other_Element_Types_Are_Rejected()
    {
        Assert.Throws<NotSupportedException>(() => { _ = new CsvFieldEnumerator<int>([]); });
        Assert.Throws<NotSupportedException>(() => { _ = new CsvFieldEnumerator<ushort>([], ','); });
    }

    [Theory]
    [InlineData('a', ',')]
    [InlineData('a', '\n')]
    [InlineData('a', '\r')]
    [InlineData('a', '"')]
    [InlineData(',', '"')]
    [InlineData(',', '\r')]
    [InlineData('\n', '"')]
    [InlineData('\n', '\r')]
    [InlineData('\r', '\n')]
    [InlineData('"', ',')]
    [InlineData('"', '\n')]
    [InlineData('Ĭ', ',')]
    public void Every_Length_And_Position_Around_Block_Edges(char fill, char odd)
    {
        for (int length = 0; length <= 150; length++)
        {
            Check(new string(fill, length));
            for (int position = 0; position < length; position++)
            {
                var text = new char[length];
                Array.Fill(text, fill);
                text[position] = odd;
                Check(new string(text));
            }
        }
    }

    [Theory]
    [InlineData(",")]
    [InlineData("\r\n")]
    [InlineData("\"\"")]
    public void Quoted_Field_Of_Every_Start_And_Length_Around_Block_Edges(string content)
    {
        for (int start = 0; start <= 130; start++)
        {
            for (int length = 0; length <= 140; length += content.Length)
            {
                string value = string.Concat(Enumerable.Repeat(content, length / content.Length));
                var fields = Check($"{new string('a', start)},\"{value}\"\r\nb,c");

                Assert.Equal(4, fields.Count);
                Assert.Equal(value, fields[1].Value);
            }
        }
    }

    /// <summary>
    /// From texts that are nearly all quotes and separators to ones where a quoted part spans several blocks.
    /// </summary>
    [Fact]
    public void Random_Texts_Match_The_Reference()
    {
        var random = new Random(20261225);
        for (int round = 0; round < 100_000; round++) Check(RandomText(random, random.Next(301)));
    }

    [Fact]
    public void Allocates_Nothing()
    {
        string text = string.Concat(Enumerable.Repeat("some,\"quoted, \"\"twice\"\"\",fields\r\n", 100));
        byte[] bytes = Encoding.UTF8.GetBytes(text);

        int characters = 0;
        int utf8 = 0;
        AllocationAssert.AllocatesNothing(() =>
        {
            characters = UnescapedLength<char>(text);
            utf8 = UnescapedLength<byte>(bytes);
        });

        Assert.Equal(100 * "somequoted, \"twice\"fields".Length, characters);
        Assert.Equal(characters, utf8);
    }

    private static int UnescapedLength<T>(ReadOnlySpan<T> text) where T : unmanaged, IBinaryInteger<T>
    {
        Span<T> buffer = stackalloc T[64];
        int length = 0;
        var fields = new CsvFieldEnumerator<T>(text);
        while (fields.MoveNext()) length += fields.HasEscapedQuotes ? fields.CopyUnescapedTo(buffer) : fields.Current.Length;
        return length;
    }

    private static string RandomText(Random random, int length)
    {
        const string special = ",\"\r\nĬ"; // the last one is a comma in its low byte
        int letters = random.Next(1, 40);
        var text = new char[length];
        for (int i = 0; i < length; i++)
        {
            int kind = random.Next(special.Length + letters);
            text[i] = kind < special.Length ? special[kind] : kind % 2 == 0 ? 'a' : 'b';
        }
        return new string(text);
    }

    private static string Show(List<Field> fields) =>
        string.Concat(fields.Select(field => field.Value + (field.IsLastInRecord ? '/' : '|')));

    /// <summary>Reads the text as characters and as UTF-8, and compares both with the reference.</summary>
    private static List<Field> Check(string text)
    {
        var expected = Reference(text, ',');
        AssertSame(expected, Read<char>(text, ','), text);
        AssertSame(expected, Read<byte>(Encoding.UTF8.GetBytes(text), (byte)','), text);
        return expected;
    }

    private static void AssertSame(List<Field> expected, List<Field> actual, string text)
    {
        if (CollectionsMarshal.AsSpan(expected).SequenceEqual(CollectionsMarshal.AsSpan(actual))) return;

        Assert.Fail($"Text: {text}\nExpected: {string.Join("\n", expected)}\nActual: {string.Join("\n", actual)}");
    }

    private static List<Field> Read<T>(ReadOnlySpan<T> text, T separator) where T : unmanaged, IBinaryInteger<T>
    {
        var result = new List<Field>();
        var fields = new CsvFieldEnumerator<T>(text, separator);
        while (fields.MoveNext())
        {
            var unescaped = new T[fields.Current.Length];
            int length = fields.CopyUnescapedTo(unescaped);
            result.Add(new Field(
                Decode(fields.Current), Decode<T>(unescaped.AsSpan(0, length)),
                fields.HasEscapedQuotes, fields.IsLastInRecord, fields.IsUnclosed));
        }
        return result;
    }

    private static string Decode<T>(ReadOnlySpan<T> text) where T : unmanaged =>
        typeof(T) == typeof(char) ? new string(MemoryMarshal.Cast<T, char>(text)) : Encoding.UTF8.GetString(MemoryMarshal.AsBytes(text));

    /// <summary>Reads one character at a time.</summary>
    private static List<Field> Reference(string text, char separator)
    {
        var fields = new List<Field>();
        bool isAfterSeparator = false;
        for (int i = 0; i < text.Length || isAfterSeparator; i++)
        {
            int start = i;
            bool inQuotes = false;
            while (i < text.Length && (inQuotes || (text[i] != separator && text[i] != '\n')))
            {
                if (text[i] == '"') inQuotes = !inQuotes;
                i++;
            }

            string value = text[start..i];
            isAfterSeparator = i < text.Length && text[i] == separator;
            bool isAtLineBreak = i < text.Length && text[i] == '\n';
            if (isAtLineBreak && value.EndsWith('\r')) value = value[..^1];

            bool isQuoted = value.StartsWith('"') && (inQuotes || value.EndsWith('"'));
            if (isQuoted) value = inQuotes ? value[1..] : value[1..^1];
            string unescaped = isQuoted ? value.Replace("\"\"", "\"") : value;

            fields.Add(new Field(value, unescaped, unescaped != value, !isAfterSeparator, inQuotes));
        }
        return fields;
    }
}
