using System.Buffers;
using System.Globalization;
using System.Net;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

using Performance.Buffers;

namespace Performance.Extensions.UnitTests;

/// <summary>
/// Tests for <see cref="Appending"/>. What string.Create gives for the same interpolation is the reference.
/// </summary>
public class AppendingTests
{
    private const char High = '\uD83D'; // Together these are U+1F600.
    private const char Low = '\uDE00';

    private static readonly int[] Alignments = [0, 1, -1, 12, -12, 300, -300];

    public static TheoryData<string> Cultures => ["", "de-DE", "tr-TR", "fr-FR", "sv-SE", "multibyte"];

    // ---------- Same text as string.Create ----------

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Numbers_MatchStringCreate(string culture)
    {
        string?[] integers = [null, "", "D8", "N0", "X", "x4", "C", "P1", "E2", "000,000", "#;(#);zero"];
        AssertSame(culture, 0, integers);
        AssertSame(culture, -1_234_567, integers);
        AssertSame(culture, int.MinValue, integers);
        AssertSame(culture, ulong.MaxValue, integers);
        AssertSame(culture, (byte)200, integers);
        AssertSame(culture, (sbyte)-100, integers);
        AssertSame(culture, (short)-30_000, integers);
        AssertSame(culture, (nint)(-5), integers);
        AssertSame(culture, Int128.MinValue, integers);
        AssertSame(culture, BigInteger.Pow(-7, 301), null, "N0", "X");

        string?[] fractions = [null, "", "F2", "N3", "C", "P1", "E2", "G17", "R", "0.0#", "#,##0.00;(#,##0.00);-"];
        AssertSame(culture, -1234.5678, fractions);
        AssertSame(culture, double.MaxValue, fractions); // 309 digits with F2, more than a new writer has room for
        AssertSame(culture, double.NaN, fractions);
        AssertSame(culture, double.NegativeInfinity, fractions);
        AssertSame(culture, -0.0, fractions);
        AssertSame(culture, 0.1f, fractions);
        AssertSame(culture, (Half)1.5, fractions);
        AssertSame(culture, -79_228_162_514.264m, [null, "N3", "C", "P1", "0.0#"]);
        AssertSame(culture, new Complex(1.5, -2.25), null, "F2");
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void DatesAndTimes_MatchStringCreate(string culture)
    {
        var moment = new DateTime(2026, 1, 9, 17, 4, 5, 678, DateTimeKind.Utc);
        string?[] formats = [null, "", "d", "D", "f", "F", "g", "M", "o", "R", "s", "t", "T", "Y", "dddd, d MMMM yyyy", "HH:mm:ss.fff", "tt"];
        AssertSame(culture, moment, formats);
        AssertSame(culture, new DateTimeOffset(moment).ToOffset(TimeSpan.FromHours(-5)), formats);
        AssertSame(culture, DateOnly.FromDateTime(moment), null, "d", "D", "o", "yyyy/MM/dd");
        AssertSame(culture, TimeOnly.FromDateTime(moment), null, "t", "T", "o", "HH:mm");
        AssertSame(culture, new TimeSpan(-3, 4, 5, 6, 789), null, "c", "g", "G", @"hh\:mm");
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void OtherTypes_MatchStringCreate(string culture)
    {
        AssertSame(culture, true, null, "X");
        AssertSame(culture, 'x', null, "X");
        AssertSame(culture, 'é');
        AssertSame(culture, '€');
        AssertSame(culture, High);
        AssertSame(culture, Low);
        AssertSame(culture, new Rune(High, Low));
        AssertSame(culture, "Käse und 日本 \U0001F600", null, "X");
        AssertSame(culture, "");
        AssertSame<string?>(culture, null);
        AssertSame<object?>(culture, null, null, "X");
        AssertSame<object>(culture, 1234.5, null, "N1");
        AssertSame<object>(culture, High);
        AssertSame<object>(culture, "text");
        AssertSame<int?>(culture, null, null, "N1");
        AssertSame<int?>(culture, 1234, null, "N1");
        AssertSame(culture, Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"), null, "N", "B", "X");
        AssertSame(culture, new Version(1, 2, 3, 4));
        AssertSame(culture, IPAddress.IPv6Loopback);
        AssertSame(culture, new Uri("https://example.com/a?b=c"));
        AssertSame(culture, Color.Red, null, "G", "D", "X", "F");
        AssertSame(culture, (Color)77, null, "G", "D", "X", "F");
        AssertSame<Color?>(culture, Color.Red, null, "D");
        AssertSame(culture, Options.First | Options.Third, null, "G", "D", "X", "F");
        AssertSame(culture, new[] { 'a', 'b' });
        AssertSame(culture, (1, 2.5));
        AssertSame(culture, new Plain("plain é"), null, "X");
        AssertSame(culture, new Formattable("formattable é"), null, "X");
        AssertSame(culture, new CharsOnly("characters é"), null, "X");
        AssertSame(culture, new BytesOnly("bytes é"));
    }

    /// <summary>
    /// Written as interpolations, because the compiler picks another overload for many of these.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cultures))]
    public void EveryKindOfExpression_MatchesStringCreate(string culture)
    {
        using var scope = new CultureScope(culture);
        foreach (var p in new IFormatProvider?[] { null, CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("de-DE") })
        {
            int n = -1234567;
            double power = -3.14159;
            int? some = 42;
            int? none = null;
            Color color = Color.Green;
            Color? someColor = Color.Blue;
            Color? noColor = null;
            string name = "Käse";
            string? noName = null;
            object boxed = 2.5;
            bool flag = p is null;

            Same(string.Create(p, $""), w => w.Append(p, $""), w => w.Append(p, $""));
            Same(
                string.Create(p, $"only é {{text}}"),
                w => w.Append(p, $"only é {{text}}"),
                w => w.Append(p, $"only é {{text}}"));
            Same(
                string.Create(p, $"port {n} rx {power:F2} dBm"),
                w => w.Append(p, $"port {n} rx {power:F2} dBm"),
                w => w.Append(p, $"port {n} rx {power:F2} dBm"));
            Same(
                string.Create(p, $"{n,15:N0}|{n,-15:N0}|{n,3}"),
                w => w.Append(p, $"{n,15:N0}|{n,-15:N0}|{n,3}"),
                w => w.Append(p, $"{n,15:N0}|{n,-15:N0}|{n,3}"));
            Same(
                string.Create(p, $"{some}{some:N1}{some,9}{some,-9:N1}"),
                w => w.Append(p, $"{some}{some:N1}{some,9}{some,-9:N1}"),
                w => w.Append(p, $"{some}{some:N1}{some,9}{some,-9:N1}"));
            Same(
                string.Create(p, $"[{none}{none:N1}{none,9}{none,-9:N1}]"),
                w => w.Append(p, $"[{none}{none:N1}{none,9}{none,-9:N1}]"),
                w => w.Append(p, $"[{none}{none:N1}{none,9}{none,-9:N1}]"));
            Same(
                string.Create(p, $"{color}{color:X}{color,9}{color,-9:D}|"),
                w => w.Append(p, $"{color}{color:X}{color,9}{color,-9:D}|"),
                w => w.Append(p, $"{color}{color:X}{color,9}{color,-9:D}|"));
            Same(
                string.Create(p, $"{someColor}{someColor:X}{someColor,9}{someColor,-9:D}|"),
                w => w.Append(p, $"{someColor}{someColor:X}{someColor,9}{someColor,-9:D}|"),
                w => w.Append(p, $"{someColor}{someColor:X}{someColor,9}{someColor,-9:D}|"));
            Same(
                string.Create(p, $"[{noColor}{noColor,5:X}]"),
                w => w.Append(p, $"[{noColor}{noColor,5:X}]"),
                w => w.Append(p, $"[{noColor}{noColor,5:X}]"));
            Same(
                string.Create(p, $"{name}{name,9}{name,-9}{name:X}{name,2:X}|"),
                w => w.Append(p, $"{name}{name,9}{name,-9}{name:X}{name,2:X}|"),
                w => w.Append(p, $"{name}{name,9}{name,-9}{name:X}{name,2:X}|"));
            Same(
                string.Create(p, $"[{noName}{noName,4}{null}{null,-4}]"),
                w => w.Append(p, $"[{noName}{noName,4}{null}{null,-4}]"),
                w => w.Append(p, $"[{noName}{noName,4}{null}{null,-4}]"));
            Same(
                string.Create(p, $"{boxed}{boxed:F2}{boxed,7:F2}"),
                w => w.Append(p, $"{boxed}{boxed:F2}{boxed,7:F2}"),
                w => w.Append(p, $"{boxed}{boxed:F2}{boxed,7:F2}"));
            Same(
                string.Create(p, $"{(flag ? 1 : null)}{(flag ? 1 : null),4:N1}"),
                w => w.Append(p, $"{(flag ? 1 : null)}{(flag ? 1 : null),4:N1}"),
                w => w.Append(p, $"{(flag ? 1 : null)}{(flag ? 1 : null),4:N1}"));
            Same(
                string.Create(p, $"{flag}{'é',3}{(flag ? "yes" : 'n')}"),
                w => w.Append(p, $"{flag}{'é',3}{(flag ? "yes" : 'n')}"),
                w => w.Append(p, $"{flag}{'é',3}{(flag ? "yes" : 'n')}"));
            Same(
                string.Create(p, $"{name.AsSpan(1)}{name.AsSpan(1),5}{name.AsSpan(1),-5:X}|"),
                w => w.Append(p, $"{name.AsSpan(1)}{name.AsSpan(1),5}{name.AsSpan(1),-5:X}|"),
                w => w.Append(p, $"{name.AsSpan(1)}{name.AsSpan(1),5}{name.AsSpan(1),-5:X}|"));
            Same(
                string.Create(p, $"{new ConvertsToString()}"),
                w => w.Append(p, $"{new ConvertsToString()}"),
                w => w.Append(p, $"{new ConvertsToString()}"));
            Same(
                string.Create(p, $"{new byte[1]}{new char[1]}"),
                w => w.Append(p, $"{new byte[1]}{new char[1]}"),
                w => w.Append(p, $"{new byte[1]}{new char[1]}"));
            Same(
                string.Create(p, $"{$"inner {n:N0}"}"),
                w => w.Append(p, $"{$"inner {n:N0}"}"),
                w => w.Append(p, $"{$"inner {n:N0}"}"));
        }
    }

    [Fact]
    public void WithoutProvider_UsesTheCurrentCulture()
    {
        using var scope = new CultureScope("de-DE");
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();

        chars.Append($"{1234.5:N2}");
        bytes.Append($"{1234.5:N2}");
        chars.Append(CultureInfo.InvariantCulture, $" {1234.5:N2}");
        bytes.Append(CultureInfo.InvariantCulture, $" {1234.5:N2}");

        AssertText("1.234,50 1,234.50", chars, bytes);
    }

    [Fact]
    public void SpansOnTheStack_AreAppended()
    {
        Span<char> characters = stackalloc char[] { 'a', 'é' };
        Span<byte> utf8 = stackalloc byte[] { (byte)'b' };
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();

        chars.Append($"{characters,3}b");
        bytes.Append($"{characters,3}{utf8}");

        AssertText(" aéb", chars, bytes);
    }

    [Fact]
    public void Utf8Bytes_AreAppendedUnchanged_AndAlignedByCharacters()
    {
        using var bytes = new ResizableByteWriter();
        ReadOnlySpan<byte> invalid = [0xFF];

        bytes.Append($"{"é€"u8}|{"é€"u8,4}|{"é€"u8,-4}|{"\U0001F600"u8,3}|{"é"u8,2:X}|");
        Assert.Equal("é€|  é€|é€  | \U0001F600| é|", Encoding.UTF8.GetString(bytes.WrittenSpan));

        bytes.Reset();
        bytes.Append($"{invalid}");
        Assert.Equal([0xFF], bytes.WrittenSpan.ToArray());
    }

    [Fact]
    public void CustomFormatter_IsUsedForEveryValue_ExceptSpans()
    {
        var p = new BracketFormatter();
        int? some = 5;
        int? none = null;
        string? noName = null;

        string expected = string.Create(p, $"a{1:N1}{some,5}{none}{Color.Red:X}{"s"}{noName,4}{'c',-5}{(object)2}{"span".AsSpan()}{BracketFormatter.ReturnsNull,3}");
        Assert.Equal("a<1|N1> <5|><|><Red|X><s|> <|><c|> <2|>span   ", expected);

        Same(
            expected,
            w => w.Append(p, $"a{1:N1}{some,5}{none}{Color.Red:X}{"s"}{noName,4}{'c',-5}{(object)2}{"span".AsSpan()}{BracketFormatter.ReturnsNull,3}"),
            w => w.Append(p, $"a{1:N1}{some,5}{none}{Color.Red:X}{"s"}{noName,4}{'c',-5}{(object)2}{"span".AsSpan()}{BracketFormatter.ReturnsNull,3}"));
    }

    // ---------- What a value can do ----------

    [Fact]
    public void ValueThatSupportsOneKind_IsFormattedWithIt()
    {
        var chars = new CharsOnly("text é");
        var bytes = new BytesOnly("text é");

        Same("text é/X", w => w.Append($"{chars:X}"), w => w.Append($"{chars:X}"));
        Assert.Equal(2, chars.Calls);

        using var charWriter = new ResizableSpanWriter<char>();
        charWriter.Append($"{bytes:X}"); // Not something C# formats, so ToString, as string.Create does.
        Assert.Equal("text é", charWriter.WrittenSpan.ToString());
        Assert.Equal(0, bytes.Calls);

        using var byteWriter = new ResizableByteWriter();
        byteWriter.Append($"{bytes:X}");
        Assert.Equal("text é/X", Encoding.UTF8.GetString(byteWriter.WrittenSpan));
        Assert.Equal(1, bytes.Calls);
    }

    // ---------- Growth ----------

    [Theory]
    [InlineData(5_000)]
    [InlineData(100_000)]
    public void LongValues_GrowAnEmptyWriter(int length)
    {
        string ascii = Letters(length);
        string wide = string.Concat(Enumerable.Repeat("é€\U0001F600", length / 4));

        Same(string.Create(null, $"<{ascii}>"), w => w.Append($"<{ascii}>"), w => w.Append($"<{ascii}>"));
        Same(string.Create(null, $"<{wide}>"), w => w.Append($"<{wide}>"), w => w.Append($"<{wide}>"));
        Same(
            string.Create(null, $"{1,20000}{2,-20000}"),
            w => w.Append($"{1,20000}{2,-20000}"),
            w => w.Append($"{1,20000}{2,-20000}"));
    }

    [Fact]
    public void LongFormattableValues_AreRetriedUntilTheyFit()
    {
        string text = Letters(5_000);
        var forChars = new CharsOnly(text);
        var viaChars = new CharsOnly(text);
        var forBytes = new BytesOnly(text);
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();
        using var transcoded = new ResizableByteWriter();

        chars.Append($"<{forChars,5001}>");
        bytes.Append($"<{forBytes,5001}>");
        transcoded.Append($"<{viaChars,5001}>");

        AssertText($"< {text}>", chars, bytes);
        AssertText($"< {text}>", chars, transcoded);
        Assert.InRange(forChars.Calls, 3, 10);
        Assert.InRange(viaChars.Calls, 3, 10);
        Assert.InRange(forBytes.Calls, 3, 10);
    }

    /// <summary>Every part meets the end of the buffer at every position.</summary>
    [Fact]
    public void AnyAmountOfFreeSpace_GivesTheSameText()
    {
        var chars = new CharsOnly("chars é");
        var bytes = new BytesOnly("bytes é");

        for (int used = 0; used <= 256; used++)
        {
            string before = Letters(used);
            string expected = string.Create(CultureInfo.InvariantCulture, $"{before}é{-1234.5,9:N2}€{Color.Green,-7}\U0001F600{chars,9}{bytes,-9}{'é'}{"日本",4}");

            using var charWriter = new ResizableSpanWriter<char>(new ExactArrayPool<char>(), 256);
            charWriter.Append(CultureInfo.InvariantCulture, $"{before}é{-1234.5,9:N2}€{Color.Green,-7}\U0001F600{chars,9}{bytes,-9}{'é'}{"日本",4}");
            using var byteWriter = new ResizableByteWriter(new ExactArrayPool<byte>(), 256);
            byteWriter.Append(CultureInfo.InvariantCulture, $"{before}é{-1234.5,9:N2}€{Color.Green,-7}\U0001F600{chars,9}{bytes,-9}{'é'}{"日本",4}");

            AssertText(expected, charWriter, byteWriter);
        }
    }

    [Fact]
    public void OwnWrittenText_CanBeAppended_WhileGrowing()
    {
        // This pool overwrites returned arrays, so reading one afterwards gives something else.
        using var chars = new ResizableSpanWriter<char>(new ExactArrayPool<char>(), 4);
        using var bytes = new ResizableByteWriter(new ExactArrayPool<byte>(), 4);
        chars.Write("abcd".AsSpan());
        bytes.Write("abcd"u8);

        chars.Append($"{chars.WrittenSpan,40}");
        bytes.Append($"{bytes.WrittenSpan,40}");

        AssertText("abcd" + "abcd".PadLeft(40), chars, bytes);
    }

    // ---------- Surrogates ----------

    /// <summary>All texts of up to two characters in three neighboring parts, so pairs are split in every way.</summary>
    [Fact]
    public void Surrogates_MatchTheEncodingOfTheWholeText()
    {
        char[] alphabet = ['a', '€', High, Low];
        string[] texts =
        [
            "",
            .. alphabet.Select(c => c.ToString()),
            .. alphabet.SelectMany(_ => alphabet, (first, second) => $"{first}{second}"),
        ];
        using var bytes = new ResizableByteWriter();

        foreach (string a in texts)
        foreach (string b in texts)
        foreach (string c in texts)
        {
            bytes.Reset();
            bytes.Append($"{a}{b}{c}");
            Assert.Equal(Encoding.UTF8.GetBytes($"{a}{b}{c}"), bytes.WrittenSpan);

            bytes.Reset();
            bytes.Append($"{a}{b,2}{c}");
            Assert.Equal(Encoding.UTF8.GetBytes($"{a}{b,2}{c}"), bytes.WrittenSpan);

            bytes.Reset();
            bytes.Append($"{a}{b,-2}{c}");
            Assert.Equal(Encoding.UTF8.GetBytes($"{a}{b,-2}{c}"), bytes.WrittenSpan);
        }
    }

    [Fact]
    public void SplitSurrogatePair_IsJoined_WhateverItsHalvesComeFrom()
    {
        var high = new CharsOnly($"x{High}");
        object low = Low;
        string? nothing = null;

        Same("x\U0001F600", w => w.Append($"{high}{low}"), w => w.Append($"{high}{low}"));
        Same("\U0001F600", w => w.Append($"{High}{nothing}{Low}"), w => w.Append($"{High}{nothing}{Low}"));
        Same($"{High}1{Low}", w => w.Append($"{High}{1}{Low}"), w => w.Append($"{High}{1}{Low}"));

        using var bytes = new ResizableByteWriter(new ExactArrayPool<byte>(), 3); // no room for the fourth byte
        bytes.Append($"{High}{Low}");
        Assert.Equal("\U0001F600"u8, bytes.WrittenSpan);
    }

    [Fact]
    public void SurrogatePairs_AreNotJoinedAcrossSeparateWrites()
    {
        using var bytes = new ResizableByteWriter();

        bytes.Append($"{High}");
        bytes.Append($"{Low}");
        bytes.Append($"{High}{Written(bytes, "-", value: "")}{Low}");

        Assert.Equal("���-�", Encoding.UTF8.GetString(bytes.WrittenSpan));
    }

    // ---------- Expressions and values that throw or write ----------

    [Fact]
    public void ThrowingValue_KeepsWhatWasAppendedBefore()
    {
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();

        Assert.Throws<FormatException>(() => chars.Append($"before {1} {new Throws()} after"));
        Assert.Throws<FormatException>(() => bytes.Append($"before {1} {new Throws()} after"));
        AssertText("before 1 ", chars, bytes);

        Assert.Throws<FormatException>(() => chars.Append($"{2} {3:Q}"));
        Assert.Throws<FormatException>(() => bytes.Append($"{2} {3:Q}"));
        AssertText("before 1 2 ", chars, bytes);

        Assert.Throws<FormatException>(() => bytes.Append($"{new ThrowsAsCharacters()}"));
        Assert.Throws<FormatException>(() => bytes.Append($"{Fail()}"));

        chars.Append($"{4}");
        bytes.Append($"{4}");
        AssertText("before 1 2 4", chars, bytes);
    }

    [Fact]
    public void ExpressionThatWritesToTheWriter_ComesBeforeItsOwnValue()
    {
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();
        string longText = Letters(1_000);

        chars.Append($"a{Written(chars, "1"),3}b{Written(chars, longText)}c");
        bytes.Append($"a{Written(bytes, "1"),3}b{Written(bytes, longText)}c");

        AssertText($"a1  =b{longText}=c", chars, bytes);
    }

    [Fact]
    public void ValueThatWritesToTheWriterItIsFormattedInto_IsRefused()
    {
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();

        Assert.Throws<InvalidOperationException>(() => chars.Append($"{new WritesWhileFormatting(() => chars.Write('x'))}"));
        Assert.Throws<InvalidOperationException>(() => bytes.Append($"{new WritesWhileFormatting(() => bytes.WriteByte(1))}"));

        chars.Reset();
        bytes.Reset();
        chars.Append($"{1}");
        bytes.Append($"{1}");
        AssertText("1", chars, bytes);
    }

    // ---------- Writer state ----------

    [Fact]
    public void Append_AddsToWhatIsWritten_AndStartsOverAfterReset()
    {
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();
        chars.Write("é ".AsSpan());
        bytes.Write("é "u8);

        chars.Append($"{1}");
        bytes.Append($"{1}");
        chars.Append($" {2,3}");
        bytes.Append($" {2,3}");
        AssertText("é 1   2", chars, bytes);

        chars.Reset();
        bytes.Reset();
        chars.Append($"{3}!");
        bytes.Append($"{3}!");
        AssertText("3!", chars, bytes);
    }

    [Fact]
    public void Append_EndsAnEarlierReservation()
    {
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();
        chars.GetSpan(4);
        bytes.GetSpan(4);

        chars.Append($"");
        bytes.Append($"");

        Assert.Throws<InvalidOperationException>(() => chars.Advance(1));
        Assert.Throws<InvalidOperationException>(() => bytes.Advance(1));
    }

    [Fact]
    public void DisposedWriter_Throws_BeforeAnyExpressionRuns()
    {
        var chars = new ResizableSpanWriter<char>();
        var bytes = new ResizableByteWriter();
        chars.Dispose();
        bytes.Dispose();
        int evaluated = 0;

        Assert.Throws<ObjectDisposedException>(() => chars.Append($""));
        Assert.Throws<ObjectDisposedException>(() => bytes.Append($""));
        Assert.Throws<ObjectDisposedException>(() => chars.Append($"{++evaluated}"));
        Assert.Throws<ObjectDisposedException>(() => bytes.Append($"{++evaluated}"));
        Assert.Equal(0, evaluated);
    }

    [Fact]
    public void NullWriter_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => ((ResizableSpanWriter<char>)null!).Append($"{1}"));
        Assert.Throws<ArgumentNullException>(() => ((ResizableByteWriter)null!).Append($"{1}"));
    }

    // ---------- Helpers ----------

    /// <summary>
    /// Compares one value in every alignment and format, with and without a provider. Calling the handlers
    /// directly is the only way to vary the format, which has to be a constant in an interpolation.
    /// </summary>
    private static void AssertSame<T>(string culture, T value, params string?[] formats)
    {
        using var scope = new CultureScope(culture);
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();

        foreach (var provider in new IFormatProvider?[] { null, CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("tr-TR") })
        foreach (string? format in formats.Length == 0 ? [null] : formats)
        foreach (int alignment in Alignments)
        {
            var expected = new DefaultInterpolatedStringHandler(2, 1, provider);
            expected.AppendLiteral("<");
            string text;
            try
            {
                expected.AppendFormatted(value, alignment, format);
                expected.AppendLiteral(">");
                text = expected.ToStringAndClear();
            }
            catch (FormatException)
            {
                // Not a format of this type. Then it is not one for the writers either.
                Assert.Throws<FormatException>(() => new Appending.CharHandler(0, 1, chars, provider).AppendFormatted(value, alignment, format));
                Assert.Throws<FormatException>(() => new Appending.Utf8Handler(0, 1, bytes, provider).AppendFormatted(value, alignment, format));
                continue;
            }

            chars.Reset();
            var charHandler = new Appending.CharHandler(2, 1, chars, provider);
            charHandler.AppendLiteral("<");
            charHandler.AppendFormatted(value, alignment, format);
            charHandler.AppendLiteral(">");

            bytes.Reset();
            var utf8Handler = new Appending.Utf8Handler(2, 1, bytes, provider);
            utf8Handler.AppendLiteral("<");
            utf8Handler.AppendFormatted(value, alignment, format);
            utf8Handler.AppendLiteral(">");

            AssertText(text, chars, bytes);
        }
    }

    private static void Same(
        string expected, Action<ResizableSpanWriter<char>> appendChars, Action<ResizableByteWriter> appendBytes)
    {
        using var chars = new ResizableSpanWriter<char>();
        using var bytes = new ResizableByteWriter();
        appendChars(chars);
        appendBytes(bytes);
        AssertText(expected, chars, bytes);
    }

    private static void AssertText(string expected, ResizableSpanWriter<char> chars, ResizableByteWriter bytes)
    {
        Assert.Equal(expected, chars.WrittenSpan.ToString());
        Assert.Equal(Encoding.UTF8.GetBytes(expected), bytes.WrittenSpan);
    }

    private static string Letters(int length)
        => string.Create(length, 0, (span, _) =>
        {
            for (int i = 0; i < span.Length; i++) span[i] = (char)('a' + i % 26);
        });

    private static string Written(ResizableSpanWriter<char> writer, string text)
    {
        writer.Write(text.AsSpan());
        return "=";
    }

    private static string Written(ResizableByteWriter writer, string text, string value = "=")
    {
        writer.Append($"{text}");
        return value;
    }

    private static string Fail() => throw new FormatException();

    private enum Color { Red, Green, Blue }

    [Flags]
    private enum Options { None = 0, First = 1, Second = 2, Third = 4 }

    private sealed record Plain(string Text)
    {
        public override string ToString() => Text;
    }

    private sealed class Formattable(string text) : IFormattable
    {
        public string ToString(string? format, IFormatProvider? provider) => $"{text}/{format}/{provider}";
        public override string ToString() => "not this";
    }

    private sealed class ConvertsToString
    {
        public static implicit operator string(ConvertsToString _) => "converted";
        public override string ToString() => "from ToString";
    }

    private sealed class CharsOnly(string text) : ISpanFormattable
    {
        public int Calls { get; private set; }

        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            Calls++;
            string all = ToString(format.ToString(), provider);
            charsWritten = all.Length;
            if (all.TryCopyTo(destination)) return true;
            destination.Fill('?'); // What does not fit may leave anything behind.
            charsWritten = 0;
            return false;
        }

        public string ToString(string? format, IFormatProvider? provider)
            => string.IsNullOrEmpty(format) ? text : $"{text}/{format}";
    }

    private sealed class BytesOnly(string text) : IUtf8SpanFormattable
    {
        public int Calls { get; private set; }

        public bool TryFormat(Span<byte> destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            Calls++;
            if (Encoding.UTF8.TryGetBytes(format.IsEmpty ? text : $"{text}/{format}", destination, out bytesWritten)) return true;
            destination.Fill((byte)'?');
            bytesWritten = 0;
            return false;
        }

        public override string ToString() => text;
    }

    /// <summary>Throws after it has written to the destination.</summary>
    private sealed class Throws : ISpanFormattable, IUtf8SpanFormattable
    {
        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            destination.Fill('?');
            throw new FormatException();
        }

        public bool TryFormat(Span<byte> destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            destination.Fill((byte)'?');
            throw new FormatException();
        }

        public string ToString(string? format, IFormatProvider? provider) => "not this";
    }

    private sealed class ThrowsAsCharacters : ISpanFormattable
    {
        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            charsWritten = 0;
            return destination.Length > 1_000 ? throw new FormatException() : false;
        }

        public string ToString(string? format, IFormatProvider? provider) => "not this";
    }

    private sealed class WritesWhileFormatting(Action write) : ISpanFormattable, IUtf8SpanFormattable
    {
        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            write();
            charsWritten = 1;
            return true;
        }

        public bool TryFormat(Span<byte> destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            write();
            bytesWritten = 1;
            return true;
        }

        public string ToString(string? format, IFormatProvider? provider) => "not this";
    }

    private sealed class BracketFormatter : IFormatProvider, ICustomFormatter
    {
        public static readonly object ReturnsNull = new();

        public object? GetFormat(Type? formatType) => formatType == typeof(ICustomFormatter) ? this : null;

        public string Format(string? format, object? arg, IFormatProvider? formatProvider)
            => ReferenceEquals(arg, ReturnsNull) ? null! : $"<{arg}|{format}>";
    }

    /// <summary>Rents arrays of exactly the requested length and overwrites the ones it gets back.</summary>
    private sealed class ExactArrayPool<T> : ArrayPool<T>
    {
        public override T[] Rent(int minimumLength) => new T[minimumLength];

        public override void Return(T[] array, bool clearArray = false) => Array.Clear(array);
    }

    /// <summary>Changes the current culture until disposed.</summary>
    private readonly struct CultureScope : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public CultureScope(string name) => CultureInfo.CurrentCulture = name == "multibyte" ? Multibyte() : CultureInfo.GetCultureInfo(name);

        public void Dispose() => CultureInfo.CurrentCulture = _previous;

        /// <summary>A culture whose signs, separators and names take several bytes each in UTF-8.</summary>
        private static CultureInfo Multibyte()
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "−";
            culture.NumberFormat.NumberGroupSeparator = " ";
            culture.NumberFormat.NumberDecimalSeparator = "٫";
            culture.NumberFormat.CurrencySymbol = "€";
            culture.NumberFormat.PercentSymbol = "\U0001F600";
            culture.NumberFormat.NaNSymbol = "非数";
            culture.NumberFormat.NegativeInfinitySymbol = "−∞";
            culture.DateTimeFormat.DateSeparator = "年";
            culture.DateTimeFormat.TimeSeparator = "時";
            culture.DateTimeFormat.AMDesignator = "午前";
            culture.DateTimeFormat.PMDesignator = "午後";
            return culture;
        }
    }
}
