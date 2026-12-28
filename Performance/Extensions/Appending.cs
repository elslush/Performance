using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;

using Performance.Buffers;

namespace Performance.Extensions;

/// <summary>
/// Appends interpolated text (<c>$"..."</c>) to a pooled writer. Values are formatted directly into the
/// writer's buffer, without creating a string first.
/// </summary>
/// <remarks>
/// - The text is what <c>string.Create(provider, $"...")</c> gives. A byte writer receives it as UTF-8, with
///   U+FFFD for each unpaired surrogate. The one difference: a byte writer also passes the format and provider to a
///   type that implements only <see cref="IUtf8SpanFormattable"/>, for which a string ignores them.
/// - A string is still created for a type that implements neither <see cref="ISpanFormattable"/> nor
///   <see cref="IUtf8SpanFormattable"/>, and by a custom formatter.
/// - If formatting a value throws, what was appended before it stays and the writer remains usable.
/// - Each value is appended before the next expression runs. What an expression itself writes to the same
///   writer therefore comes right before its own value.
/// - A value's <c>TryFormat</c> must not write to the writer it is being formatted into. Doing so ends the
///   reservation it is filling, as any write does, and <c>Append</c> throws an <see cref="InvalidOperationException"/>.
/// </remarks>
public static class Appending
{
    /// <summary>
    /// Appends interpolated text, formatted for the current culture.
    /// </summary>
    /// <param name="writer">The writer to append to.</param>
    /// <param name="text">The interpolated text.</param>
    public static void Append(
        this ResizableSpanWriter<char> writer,
        [InterpolatedStringHandlerArgument(nameof(writer))] ref CharHandler text)
    {
        // Nothing is left to do: the compiler passes every part to the handler before it calls this method.
    }

    /// <summary>
    /// Appends interpolated text, formatted by <paramref name="provider"/>.
    /// </summary>
    /// <param name="writer">The writer to append to.</param>
    /// <param name="provider">The culture or custom formatter to use, or null for the current culture.</param>
    /// <param name="text">The interpolated text.</param>
    public static void Append(
        this ResizableSpanWriter<char> writer,
        IFormatProvider? provider,
        [InterpolatedStringHandlerArgument(nameof(writer), nameof(provider))] ref CharHandler text)
    {
    }

    /// <summary>
    /// Appends interpolated text as UTF-8, formatted for the current culture.
    /// </summary>
    /// <param name="writer">The writer to append to.</param>
    /// <param name="text">The interpolated text.</param>
    public static void Append(
        this ResizableByteWriter writer,
        [InterpolatedStringHandlerArgument(nameof(writer))] ref Utf8Handler text)
    {
    }

    /// <summary>
    /// Appends interpolated text as UTF-8, formatted by <paramref name="provider"/>.
    /// </summary>
    /// <param name="writer">The writer to append to.</param>
    /// <param name="provider">The culture or custom formatter to use, or null for the current culture.</param>
    /// <param name="text">The interpolated text.</param>
    public static void Append(
        this ResizableByteWriter writer,
        IFormatProvider? provider,
        [InterpolatedStringHandlerArgument(nameof(writer), nameof(provider))] ref Utf8Handler text)
    {
    }

    /// <summary>
    /// Appends the parts of an interpolated text to a character writer. Only for the compiler to use.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [InterpolatedStringHandler]
    public readonly ref struct CharHandler
    {
        private readonly ResizableSpanWriter<char> _writer;
        private readonly IFormatProvider? _provider;
        private readonly ICustomFormatter? _customFormatter;

        /// <summary>Starts a text. The two counts are what the compiler passes to every handler.</summary>
        public CharHandler(
            int literalLength, int formattedCount, ResizableSpanWriter<char> writer, IFormatProvider? provider = null)
        {
            ArgumentNullException.ThrowIfNull(writer);
            writer.Write(ReadOnlySpan<char>.Empty); // A disposed writer throws here, before any expression runs.
            _writer = writer;
            _provider = provider;
            _customFormatter = (ICustomFormatter?)provider?.GetFormat(typeof(ICustomFormatter));
        }

        /// <summary>Appends the text between two values.</summary>
        public void AppendLiteral(string value) => _writer.Write(value.AsSpan());

        /// <summary>Appends a value of any type without an overload of its own.</summary>
        public void AppendFormatted<T>(T value, int alignment = 0, string? format = null)
        {
            if (_customFormatter is not null)
            {
                AppendFormatted(_customFormatter.Format(format, value, _provider).AsSpan(), alignment);
            }
            else if (value is ISpanFormattable)
            {
                int start = _writer.WrittenSpan.Length;
                var free = _writer.GetSpan();
                int written;
                // Cast on each call: a variable of the interface type would box a value type.
                while (!((ISpanFormattable)value).TryFormat(free, out written, format, _provider))
                    free = _writer.GetSpan(checked(free.Length * 2));
                _writer.Advance(written);
                Align(start, alignment);
            }
            else
            {
                AppendFormatted(ToText(value, format, _provider).AsSpan(), alignment);
            }
        }

        /// <summary>Appends a value that may be null, without boxing it.</summary>
        public void AppendFormatted<T>(T? value, int alignment = 0, string? format = null) where T : struct
        {
            if (!value.HasValue || _customFormatter is not null)
                AppendFormatted<object?>(value, alignment, format);
            else if (typeof(T).IsEnum)
                AppendFormatted(new EnumValue<T>(value.GetValueOrDefault()), alignment, format);
            else
                AppendFormatted<T>(value.GetValueOrDefault(), alignment, format);
        }

        /// <summary>Appends an enum value, without boxing it.</summary>
        // The optional parameters are swapped because a signature cannot differ in constraints alone. The
        // compiler passes both by name.
        [OverloadResolutionPriority(1)]
        public void AppendFormatted<T>(T value, string? format = null, int alignment = 0) where T : struct, Enum
            => AppendFormatted((T?)value, alignment, format);

        /// <summary>Appends a string.</summary>
        public void AppendFormatted(string? value, int alignment = 0, string? format = null)
        {
            if (_customFormatter is not null)
                AppendFormatted<string?>(value, alignment, format);
            else
                AppendFormatted(value.AsSpan(), alignment);
        }

        /// <summary>Appends an expression that has no type of its own, such as <c>flag ? 1 : null</c>.</summary>
        public void AppendFormatted(object? value, int alignment = 0, string? format = null)
            => AppendFormatted<object?>(value, alignment, format);

        /// <summary>Appends characters. A format does not apply to them.</summary>
        public void AppendFormatted(scoped ReadOnlySpan<char> value, int alignment = 0, string? format = null)
        {
            int start = _writer.WrittenSpan.Length;
            _writer.Write(value);
            Align(start, alignment);
        }

        private void Align(int start, int alignment)
        {
            if (alignment == 0) return;
            int length = _writer.WrittenSpan.Length - start;
            Pad(_writer, start, length, length, alignment, ' ');
        }
    }

    /// <summary>
    /// Appends the parts of an interpolated text to a byte writer as UTF-8. Only for the compiler to use.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [InterpolatedStringHandler]
    public ref struct Utf8Handler
    {
        private readonly ResizableByteWriter _writer;
        private readonly IFormatProvider? _provider;
        private readonly ICustomFormatter? _customFormatter;

        /// <summary>
        /// The latest high surrogate that ended a part. It was written as U+FFFD, up to
        /// <see cref="_highSurrogateEnd"/>, and is corrected if the text goes on with the other half.
        /// </summary>
        private char _highSurrogate;
        private int _highSurrogateEnd;

        /// <summary>Starts a text. The two counts are what the compiler passes to every handler.</summary>
        public Utf8Handler(
            int literalLength, int formattedCount, ResizableByteWriter writer, IFormatProvider? provider = null)
        {
            ArgumentNullException.ThrowIfNull(writer);
            writer.Write(ReadOnlySpan<byte>.Empty); // A disposed writer throws here, before any expression runs.
            _writer = writer;
            _provider = provider;
            _customFormatter = (ICustomFormatter?)provider?.GetFormat(typeof(ICustomFormatter));
        }

        /// <summary>Appends the text between two values.</summary>
        public void AppendLiteral(string value) => Transcode(value);

        /// <summary>Appends a value of any type without an overload of its own.</summary>
        public void AppendFormatted<T>(T value, int alignment = 0, string? format = null)
        {
            if (_customFormatter is not null)
            {
                AppendFormatted(_customFormatter.Format(format, value, _provider).AsSpan(), alignment);
            }
            else if (value is char character)
            {
                // Its own TryFormat for UTF-8 throws for half of a surrogate pair.
                AppendFormatted(new ReadOnlySpan<char>(in character), alignment);
            }
            else if (value is IUtf8SpanFormattable)
            {
                int start = _writer.WrittenSpan.Length;
                var free = _writer.GetSpan();
                int written;
                // Cast on each call: a variable of the interface type would box a value type.
                while (!((IUtf8SpanFormattable)value).TryFormat(free, out written, format, _provider))
                    free = _writer.GetSpan(checked(free.Length * 2));
                _writer.Advance(written);
                Align(start, alignment);
            }
            else if (value is ISpanFormattable)
            {
                AppendCharacters(value, alignment, format);
            }
            else
            {
                AppendFormatted(ToText(value, format, _provider).AsSpan(), alignment);
            }
        }

        /// <summary>Appends a value that may be null, without boxing it.</summary>
        public void AppendFormatted<T>(T? value, int alignment = 0, string? format = null) where T : struct
        {
            if (!value.HasValue || _customFormatter is not null)
                AppendFormatted<object?>(value, alignment, format);
            else if (typeof(T).IsEnum)
                AppendFormatted(new EnumValue<T>(value.GetValueOrDefault()), alignment, format);
            else
                AppendFormatted<T>(value.GetValueOrDefault(), alignment, format);
        }

        /// <summary>Appends an enum value, without boxing it.</summary>
        // The optional parameters are swapped because a signature cannot differ in constraints alone. The
        // compiler passes both by name.
        [OverloadResolutionPriority(1)]
        public void AppendFormatted<T>(T value, string? format = null, int alignment = 0) where T : struct, Enum
            => AppendFormatted((T?)value, alignment, format);

        /// <summary>Appends a string.</summary>
        public void AppendFormatted(string? value, int alignment = 0, string? format = null)
        {
            if (_customFormatter is not null)
                AppendFormatted<string?>(value, alignment, format);
            else
                AppendFormatted(value.AsSpan(), alignment);
        }

        /// <summary>Appends an expression that has no type of its own, such as <c>flag ? 1 : null</c>.</summary>
        public void AppendFormatted(object? value, int alignment = 0, string? format = null)
            => AppendFormatted<object?>(value, alignment, format);

        /// <summary>Appends characters. A format does not apply to them.</summary>
        public void AppendFormatted(scoped ReadOnlySpan<char> value, int alignment = 0, string? format = null)
        {
            int padding = alignment == 0 ? 0 : Math.Abs(alignment) - value.Length;
            if (padding > 0 && alignment > 0) WriteSpaces(padding);
            Transcode(value);
            if (padding > 0 && alignment < 0) WriteSpaces(padding);
        }

        /// <summary>
        /// Appends bytes that already are UTF-8, unchanged. The alignment counts characters, as for every other
        /// value, and a format does not apply.
        /// </summary>
        [OverloadResolutionPriority(-1)] // Otherwise null would fit this one as well as a string.
        public void AppendFormatted(scoped ReadOnlySpan<byte> value, int alignment = 0, string? format = null)
        {
            int start = _writer.WrittenSpan.Length;
            _writer.Write(value);
            Align(start, alignment);
        }

        /// <summary>
        /// Appends a value that can only format itself as characters, by way of a buffer of its own.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void AppendCharacters<T>(T value, int alignment, string? format)
        {
            char[]? rented = null;
            Span<char> characters = stackalloc char[128];
            try
            {
                int written;
                while (!((ISpanFormattable)value!).TryFormat(characters, out written, format, _provider))
                {
                    var larger = ArrayPool<char>.Shared.Rent(checked(characters.Length * 2));
                    if (rented is not null) ArrayPool<char>.Shared.Return(rented);
                    characters = rented = larger;
                }

                AppendFormatted(characters[..written], alignment);
            }
            finally
            {
                if (rented is not null) ArrayPool<char>.Shared.Return(rented);
            }
        }

        private void Transcode(scoped ReadOnlySpan<char> text)
        {
            if (text.IsEmpty) return;
            if (char.IsLowSurrogate(text[0]) && _highSurrogate != 0 && _highSurrogateEnd == _writer.WrittenSpan.Length)
            {
                JoinSurrogates(text[0]);
                text = text[1..];
                if (text.IsEmpty) return;
            }

            // One byte per character is enough for ASCII, and three always are.
            var status = Utf8.FromUtf16(text, _writer.GetSpan(text.Length), out int read, out int written);
            _writer.Advance(written);
            if (status == OperationStatus.DestinationTooSmall)
            {
                var rest = text[read..];
                Utf8.FromUtf16(rest, _writer.GetSpan(checked(rest.Length * 3)), out _, out written);
                _writer.Advance(written);
            }

            if (char.IsHighSurrogate(text[^1]))
            {
                _highSurrogate = text[^1];
                _highSurrogateEnd = _writer.WrittenSpan.Length;
            }
        }

        /// <summary>
        /// Turns the U+FFFD at the end of the written data into the character whose second half has now arrived.
        /// </summary>
        private readonly void JoinSurrogates(char lowSurrogate)
        {
            Span<byte> character = stackalloc byte[4];
            new Rune(_highSurrogate, lowSurrogate).EncodeToUtf8(character);
            _writer.WriteByte(character[3]);
            character[..3].CopyTo(((IMemoryOwner<byte>)_writer).Memory.Span[(_highSurrogateEnd - 3)..]);
        }

        private readonly void WriteSpaces(int count)
        {
            _writer.GetSpan(count).Fill((byte)' ');
            _writer.Advance(count);
        }

        private readonly void Align(int start, int alignment)
        {
            if (alignment == 0) return;
            var value = _writer.WrittenSpan[start..];
            Pad(_writer, start, value.Length, Encoding.UTF8.GetCharCount(value), alignment, (byte)' ');
        }
    }

    /// <summary>
    /// Formats a value that cannot format itself into a buffer, the way string interpolation does.
    /// </summary>
    private static string? ToText<T>(T value, string? format, IFormatProvider? provider)
        => value is IFormattable ? ((IFormattable)value).ToString(format, provider) : value?.ToString();

    /// <summary>
    /// Pads the value that ends the written data with spaces: before it for a positive alignment, after it for a
    /// negative one.
    /// </summary>
    /// <param name="writer">The writer. As an owner of memory it gives access to what is already written.</param>
    /// <param name="start">Where the value starts in the written data.</param>
    /// <param name="length">The length of the value in the written data.</param>
    /// <param name="characters">The length of the value as a string, which the alignment refers to.</param>
    /// <param name="alignment">The alignment given in the interpolation.</param>
    /// <param name="space">A space.</param>
    private static void Pad<TWriter, T>(
        TWriter writer, int start, int length, int characters, int alignment, T space)
        where TWriter : IBufferWriter<T>, IMemoryOwner<T>
    {
        int padding = Math.Abs(alignment) - characters;
        if (padding <= 0) return;

        writer.GetSpan(padding).Fill(space);
        writer.Advance(padding);
        if (alignment < 0) return;

        var padded = writer.Memory.Span.Slice(start, length + padding);
        padded[..length].CopyTo(padded[padding..]);
        padded[..padding].Fill(space);
    }

    /// <summary>
    /// Lets an enum value format itself without being boxed, which its own <see cref="ISpanFormattable"/> needs.
    /// </summary>
    private readonly struct EnumValue<T>(T value) : ISpanFormattable where T : struct
    {
        public bool TryFormat(
            Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
            => Enum.TryFormat(value, destination, out charsWritten, format);

        string IFormattable.ToString(string? format, IFormatProvider? provider) => throw new UnreachableException();
    }
}
