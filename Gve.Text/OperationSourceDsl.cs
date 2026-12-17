using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Gve.Text;

/// <summary>
/// Reader and writer for the DSL representation of
/// <see cref="OperationSource"/>'s, which are appended to the DSL of an
/// operation as space-delimited items.
/// <para>Each item has format <c>$ID:TYPE:RANK:NOTE</c>, where only
/// <c>ID</c> is required. Unspecified fields (null or empty strings, or
/// rank=0) are left empty, and trailing empty fields with their
/// <c>:</c> delimiters are omitted: e.g. <c>$goethe</c>,
/// <c>$goethe:hand</c>, <c>$goethe:hand::"a note"</c>.</para>
/// <para>A value containing whitespace, <c>:</c>, <c>"</c> or <c>\</c> is
/// wrapped in double quotes, where <c>"</c> and <c>\</c> are escaped by
/// a prefixed <c>\</c>. When parsing, <c>\</c> escapes any character both
/// inside and outside quotes, so that e.g. <c>a\:b</c> is equivalent to
/// <c>"a:b"</c>.</para>
/// </summary>
public static class OperationSourceDsl
{
    /// <summary>
    /// The prefix character starting each source item.
    /// </summary>
    public const char PREFIX = '$';

    /// <summary>
    /// The delimiter between fields of a source item.
    /// </summary>
    public const char DELIMITER = ':';

    private const int MAX_FIELDS = 4;

    private static bool NeedsQuotes(string value) =>
        value.Any(c => char.IsWhiteSpace(c) ||
            c == DELIMITER || c == '"' || c == '\\');

    private static void AppendField(StringBuilder sb, string value)
    {
        if (NeedsQuotes(value))
        {
            sb.Append('"')
              .Append(value.Replace(@"\", @"\\").Replace("\"", "\\\""))
              .Append('"');
        }
        else
        {
            sb.Append(value);
        }
    }

    /// <summary>
    /// Appends the DSL representation of <paramref name="source"/> to
    /// <paramref name="sb"/>.
    /// </summary>
    /// <param name="sb">The target string builder.</param>
    /// <param name="source">The source.</param>
    /// <exception cref="ArgumentNullException">sb or source</exception>
    public static void Append(StringBuilder sb, OperationSource source)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(source);

        string?[] fields =
        [
            source.Id,
            source.Type,
            source.Rank != 0
                ? source.Rank.ToString(CultureInfo.InvariantCulture)
                : null,
            source.Note
        ];

        // drop trailing empty fields (ID is always written)
        int last = fields.Length - 1;
        while (last > 0 && string.IsNullOrEmpty(fields[last])) last--;

        sb.Append(PREFIX);
        for (int i = 0; i <= last; i++)
        {
            if (i > 0) sb.Append(DELIMITER);
            string value = fields[i] ?? "";
            // an empty ID is invalid, but write it as "" to keep it visible
            if (i == 0 && value.Length == 0) sb.Append("\"\"");
            else AppendField(sb, value);
        }
    }

    /// <summary>
    /// Gets the DSL representation of <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <returns>DSL text.</returns>
    /// <exception cref="ArgumentNullException">source</exception>
    public static string ToDsl(OperationSource source)
    {
        StringBuilder sb = new();
        Append(sb, source);
        return sb.ToString();
    }

    /// <summary>
    /// Parses all the space-delimited source items found in
    /// <paramref name="text"/> from <paramref name="start"/> to its end.
    /// </summary>
    /// <param name="text">The full text being parsed. Error positions
    /// refer to this text.</param>
    /// <param name="start">The 0-based index in <paramref name="text"/>
    /// to start parsing from.</param>
    /// <returns>The parsed sources (empty if no item is present).</returns>
    /// <exception cref="ArgumentNullException">text</exception>
    /// <exception cref="ArgumentOutOfRangeException">start</exception>
    /// <exception cref="OperationParseException">Parsing error.</exception>
    public static IList<OperationSource> ParseAll(string text, int start = 0)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start, text.Length);

        List<OperationSource> sources = [];
        int i = start;
        while (true)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length) break;

            if (text[i] != PREFIX)
            {
                throw new OperationParseException(
                    $"Expected a source starting with '{PREFIX}'",
                    text, i, GetTokenLength(text, i));
            }
            sources.Add(ParseItem(text, ref i));
        }
        return sources;
    }

    /// <summary>
    /// Parses a single source item from the specified text.
    /// </summary>
    /// <param name="text">The text, like <c>$ID:TYPE:RANK:NOTE</c>.
    /// Leading and trailing whitespace is ignored.</param>
    /// <returns>The source.</returns>
    /// <exception cref="ArgumentNullException">text</exception>
    /// <exception cref="OperationParseException">Parsing error.</exception>
    public static OperationSource Parse(string text)
    {
        IList<OperationSource> sources = ParseAll(text);
        if (sources.Count != 1)
        {
            throw new OperationParseException(
                $"Expected exactly 1 source, found {sources.Count}",
                text, 0, text.Length);
        }
        return sources[0];
    }

    private static int GetTokenLength(string text, int start)
    {
        int i = start;
        while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
        return Math.Max(1, i - start);
    }

    private static OperationSource ParseItem(string text, ref int i)
    {
        int itemStart = i;
        i++; // skip prefix

        string[] fields = new string[MAX_FIELDS];
        int[] starts = new int[MAX_FIELDS];
        int[] ends = new int[MAX_FIELDS];
        int count = 0;

        while (true)
        {
            starts[count] = i;
            fields[count] = ReadField(text, ref i);
            ends[count] = i;
            count++;

            if (i >= text.Length || char.IsWhiteSpace(text[i])) break;

            if (text[i] != DELIMITER)
            {
                throw new OperationParseException(
                    $"Unexpected character '{text[i]}' in source " +
                    "(expected ':' or a space)", text, i);
            }
            if (count == MAX_FIELDS)
            {
                throw new OperationParseException(
                    "Too many fields in source " +
                    "(expected at most $ID:TYPE:RANK:NOTE)", text, i);
            }
            i++; // skip delimiter
        }

        // ID (required)
        if (fields[0].Length == 0)
        {
            throw new OperationParseException("Missing source ID",
                text, itemStart, Math.Max(1, i - itemStart));
        }

        OperationSource source = new()
        {
            Id = fields[0],
            Type = count > 1 && fields[1].Length > 0 ? fields[1] : null,
            Note = count > 3 && fields[3].Length > 0 ? fields[3] : null,
        };

        // RANK
        if (count > 2 && fields[2].Length > 0)
        {
            if (!fields[2].All(char.IsAsciiDigit) ||
                !short.TryParse(fields[2], NumberStyles.None,
                    CultureInfo.InvariantCulture, out short rank))
            {
                throw new OperationParseException(
                    $"Invalid source rank \"{fields[2]}\" (expected an " +
                    $"integer between 0 and {short.MaxValue})",
                    text, starts[2], ends[2] - starts[2]);
            }
            source.Rank = rank;
        }

        return source;
    }

    private static string ReadField(string text, ref int i)
    {
        StringBuilder sb = new();

        // quoted
        if (i < text.Length && text[i] == '"')
        {
            int open = i++;
            while (true)
            {
                if (i >= text.Length)
                {
                    throw new OperationParseException(
                        "Unterminated quoted value in source",
                        text, open, text.Length - open);
                }
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length)
                {
                    sb.Append(text[i + 1]);
                    i += 2;
                    continue;
                }
                i++;
                if (c == '"') break;
                sb.Append(c);
            }
            return sb.ToString();
        }

        // unquoted
        while (i < text.Length)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c) || c == DELIMITER) break;
            if (c == '"')
            {
                throw new OperationParseException(
                    "Unexpected '\"' in source value: wrap the whole " +
                    "value in quotes, or escape it as \\\"", text, i);
            }
            if (c == '\\')
            {
                if (i + 1 >= text.Length)
                {
                    throw new OperationParseException(
                        "Dangling escape '\\' at end of source", text, i);
                }
                sb.Append(text[i + 1]);
                i += 2;
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }
}
