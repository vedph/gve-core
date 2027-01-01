using System.Text;

namespace Gve.Demo.Client.Services;

/// <summary>
/// Helper to get visible labels for characters.
/// </summary>
public static class CharLabel
{
    /// <summary>
    /// Gets a visible label for the specified character: whitespaces are
    /// represented by symbols, and other non printable characters (including
    /// lone surrogates) by their hexadecimal code.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns>Label.</returns>
    public static string Get(char c) => c switch
    {
        ' ' => "\u2423",
        '\n' => "\u21B5",
        '\r' => "\u240D",
        '\t' => "\u21E5",
        _ when char.IsControl(c) || char.IsSurrogate(c) ||
            char.IsWhiteSpace(c) => ((int)c).ToString("X4"),
        _ => c.ToString()
    };

    /// <summary>
    /// Gets the displayable text for the specified characters, keeping
    /// whitespaces but replacing lone surrogates, which cannot be rendered.
    /// Line breaks are kept and optionally preceded by a visible symbol.
    /// </summary>
    /// <param name="chars">The characters.</param>
    /// <param name="markBreaks">True to add a symbol to line breaks.</param>
    /// <returns>Text.</returns>
    /// <exception cref="ArgumentNullException">chars</exception>
    public static string GetText(IReadOnlyList<char> chars,
        bool markBreaks = false)
    {
        ArgumentNullException.ThrowIfNull(chars);

        StringBuilder sb = new();
        for (int i = 0; i < chars.Count; i++)
        {
            char c = chars[i];
            if (char.IsHighSurrogate(c) && i + 1 < chars.Count &&
                char.IsLowSurrogate(chars[i + 1]))
            {
                sb.Append(c).Append(chars[++i]);
            }
            else if (char.IsSurrogate(c))
            {
                sb.Append('\uFFFD');
            }
            else
            {
                if (markBreaks && c == '\n') sb.Append('\u21B5');
                sb.Append(c);
            }
        }
        return sb.ToString();
    }
}
