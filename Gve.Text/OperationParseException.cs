using System;

namespace Gve.Text;

/// <summary>
/// Exception thrown when parsing the DSL text representing an operation
/// fails. Besides the message, it carries the location of the error in the
/// parsed text, so that a frontend can highlight it.
/// </summary>
/// <seealso cref="FormatException" />
public class OperationParseException : FormatException
{
    /// <summary>
    /// Gets the text being parsed.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Gets the 0-based position of the error in <see cref="Text"/>.
    /// </summary>
    public int Position { get; }

    /// <summary>
    /// Gets the 1-based column of the error in <see cref="Text"/>, i.e.
    /// <see cref="Position"/> + 1.
    /// </summary>
    public int Column => Position + 1;

    /// <summary>
    /// Gets the length of the text span the error refers to (at least 1,
    /// unless the error refers to the end of the text).
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// Gets the error description without location information.
    /// </summary>
    public string Reason { get; }

    /// <summary>
    /// Gets the 1-based number of the line containing <see cref="Text"/>,
    /// when parsing a multi-line text; 0 when not applicable.
    /// </summary>
    public int Line { get; }

    /// <summary>
    /// Gets the error message, including its location.
    /// </summary>
    public override string Message => Line > 0
        ? $"{Reason} at line {Line}, column {Column}: {Text}"
        : $"{Reason} at column {Column}: {Text}";

    /// <summary>
    /// Initializes a new instance of the <see cref="OperationParseException"/>
    /// class.
    /// </summary>
    /// <param name="reason">The error description.</param>
    /// <param name="text">The text being parsed.</param>
    /// <param name="position">The 0-based position of the error in
    /// <paramref name="text"/>. This is clamped to the text's bounds.</param>
    /// <param name="length">The length of the erroneous span.</param>
    /// <param name="line">The 1-based line number of <paramref name="text"/>
    /// in a multi-line text, or 0 if not applicable.</param>
    /// <exception cref="ArgumentNullException">reason or text</exception>
    public OperationParseException(string reason, string text, int position,
        int length = 1, int line = 0)
        : base(reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(text);

        Reason = reason;
        Text = text;
        Position = ClampPosition(position, text);
        Length = Math.Max(0, Math.Min(length, text.Length - Position));
        Line = Math.Max(0, line);
    }

    private static int ClampPosition(int position, string? text) =>
        Math.Max(0, Math.Min(position, text?.Length ?? 0));
}
