using System;
using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gve.Text.DTO;

/// <summary>
/// Helpers for JSON strings which can include lone UTF-16 surrogates.
/// Text is modeled as a sequence of UTF-16 code units (<see cref="char"/>),
/// so a character outside the Basic Multilingual Plane (e.g. U+1D504) is
/// split into two nodes, each with a lone surrogate. JSON represents them
/// as <c>\uXXXX</c> escapes, but <see cref="Utf8JsonReader"/> refuses to
/// read invalid UTF-16 text, and <see cref="Utf8JsonWriter"/> to write it.
/// </summary>
internal static class Utf16JsonHelper
{
    /// <summary>
    /// Reads the current string token, even when including lone surrogates.
    /// </summary>
    /// <param name="reader">The reader, positioned on a string token.</param>
    /// <returns>The string.</returns>
    /// <exception cref="JsonException">Not a string, or invalid escape.
    /// </exception>
    public static string ReadString(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException(
                $"Expected a string, found {reader.TokenType}");
        }
        if (!reader.ValueIsEscaped) return reader.GetString()!;

        // unescape the raw token: escapes are ASCII, so the rest of it is
        // valid UTF-8
        string raw = Encoding.UTF8.GetString(reader.HasValueSequence
            ? reader.ValueSequence.ToArray()
            : reader.ValueSpan);
        StringBuilder sb = new(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c != '\\' || i + 1 >= raw.Length)
            {
                sb.Append(c);
                continue;
            }
            char e = raw[++i];
            switch (e)
            {
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case 'u':
                    if (i + 4 >= raw.Length || !int.TryParse(
                        raw.AsSpan(i + 1, 4), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out int code))
                    {
                        throw new JsonException("Invalid \\u escape");
                    }
                    sb.Append((char)code);
                    i += 4;
                    break;
                default:
                    // \" \\ \/
                    sb.Append(e);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// True if the specified text includes a lone surrogate.
    /// </summary>
    public static bool HasLoneSurrogate(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length &&
                char.IsLowSurrogate(text[i + 1]))
            {
                i++;
                continue;
            }
            if (char.IsSurrogate(text[i])) return true;
        }
        return false;
    }

    /// <summary>
    /// Writes the specified string, even when including lone surrogates,
    /// which are escaped as <c>\uXXXX</c>.
    /// </summary>
    public static void WriteString(Utf8JsonWriter writer, string value)
    {
        if (!HasLoneSurrogate(value))
        {
            writer.WriteStringValue(value);
            return;
        }
        StringBuilder sb = new(value.Length + 8);
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                default:
                    if (c < 0x20 || c > 0x7E)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("X4",
                            CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }
        sb.Append('"');
        writer.WriteRawValue(sb.ToString(), skipInputValidation: true);
    }
}

/// <summary>
/// JSON converter for a <see cref="char"/>, which can be a lone UTF-16
/// surrogate (see <see cref="Utf16JsonHelper"/>).
/// </summary>
public sealed class Utf16CharJsonConverter : JsonConverter<char>
{
    /// <summary>
    /// Reads a character from a single-character string.
    /// </summary>
    public override char Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options)
    {
        string s = Utf16JsonHelper.ReadString(ref reader);
        if (s.Length != 1)
        {
            throw new JsonException(
                $"Expected a single character, found {s.Length}");
        }
        return s[0];
    }

    /// <summary>
    /// Writes a character as a single-character string.
    /// </summary>
    public override void Write(Utf8JsonWriter writer, char value,
        JsonSerializerOptions options)
    {
        Utf16JsonHelper.WriteString(writer, value.ToString());
    }
}

/// <summary>
/// JSON converter for a <see cref="string"/> which can include lone UTF-16
/// surrogates (see <see cref="Utf16JsonHelper"/>).
/// </summary>
public sealed class Utf16StringJsonConverter : JsonConverter<string>
{
    /// <summary>
    /// Reads the string.
    /// </summary>
    public override string? Read(ref Utf8JsonReader reader,
        Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType == JsonTokenType.Null
            ? null
            : Utf16JsonHelper.ReadString(ref reader);
    }

    /// <summary>
    /// Writes the string.
    /// </summary>
    public override void Write(Utf8JsonWriter writer, string value,
        JsonSerializerOptions options)
    {
        Utf16JsonHelper.WriteString(writer, value);
    }
}
