using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Coflnet.Sky.Core;

/// <summary>
/// Turns flattened NBT values into text for one item. A <see cref="JContainer"/> normally prints indented
/// (<see cref="JToken.ToString()"/>), which turns a 2 byte "0," at depth 62 into 120+ characters. Each instance
/// allows <see cref="IndentedChars"/> characters of indented container text in total, further containers print compact.
/// Not thread-safe, use one per item.
/// </summary>
public sealed class FlatTextAllowance
{
    public const int IndentedChars = 2048;

    private int remaining;

    public FlatTextAllowance(int indentedChars = IndentedChars)
    {
        remaining = indentedChars;
    }

    /// <summary>Same text as <c>value.ToString()</c> for everything but containers that exceed the allowance.</summary>
    public string Text(object value)
    {
        if (value is JContainer container)
            return ContainerText(container);
        return value.ToString();
    }

    /// <summary>Same text as <c>string.Join(separator, items)</c>, containers are limited like in <see cref="Text"/>.</summary>
    public string Join(string separator, IEnumerable items)
    {
        return string.Join(separator, items.Cast<object>().Select(i => i == null ? "" : Text(i)));
    }

    private string ContainerText(JContainer container)
    {
        if (remaining > 0)
        {
            var indented = TryIndented(container, remaining);
            if (indented != null)
            {
                remaining -= indented.Length;
                return indented;
            }
            remaining = 0;
        }
        return container.ToString(Formatting.None);
    }

    /// <summary>The indented text of <see cref="JToken.ToString()"/>, null as soon as it would pass <paramref name="limit"/>.</summary>
    private static string TryIndented(JContainer container, int limit)
    {
        var writer = new LimitedWriter(limit);
        try
        {
            var json = new JsonTextWriter(writer) { Formatting = Formatting.Indented };
            container.WriteTo(json);
            json.Flush();
            return writer.ToString();
        }
        catch (LimitExceededException)
        {
            return null;
        }
    }

    private sealed class LimitExceededException : Exception
    {
    }

    private sealed class LimitedWriter : TextWriter
    {
        private readonly StringBuilder text = new();
        private readonly int limit;

        public LimitedWriter(int limit) : base(CultureInfo.InvariantCulture)
        {
            this.limit = limit;
        }

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            Reserve(1);
            text.Append(value);
        }

        public override void Write(string value)
        {
            if (value == null)
                return;
            Reserve(value.Length);
            text.Append(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            Reserve(count);
            text.Append(buffer, index, count);
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            Reserve(buffer.Length);
            text.Append(buffer);
        }

        public override string ToString() => text.ToString();

        private void Reserve(int count)
        {
            if (text.Length + count > limit)
                throw new LimitExceededException();
        }
    }
}
