using Fusi.Tools.Data;
using Proteus.Rendering;
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Gve.Migration;

/// <summary>
/// Mermaid diagram helper.
/// </summary>
public static class MermaidHelper
{
    private static byte[] ZlibCompress(byte[] data)
    {
        using MemoryStream output = new();
        using (var compressor = new ZLibStream(output, CompressionLevel.Optimal,
            leaveOpen: true))
        {
            compressor.Write(data, 0, data.Length);
        }
        return output.ToArray();
    }

    /// <summary>
    /// Build a Mermaid Live Editor URL from the specified Mermaid code.
    /// </summary>
    /// <param name="mermaidCode">The Mermaid code.</param>
    /// <returns>The URL to the Mermaid Live Editor.</returns>
    /// <exception cref="ArgumentNullException">Thrown if
    /// <paramref name="mermaidCode"/> is null.</exception>
    public static string BuildMermaidLiveUrl(string mermaidCode)
    {
        ArgumentNullException.ThrowIfNull(mermaidCode);

        // build the JSON payload expected by mermaid.live. Note that
        // "mermaid" must be a string containing the JSON configuration,
        // rather than an object: the editor parses it with JSON.parse
        var payload = new
        {
            code = mermaidCode,
            mermaid = JsonSerializer.Serialize(new { theme = "default" })
        };

        string json = JsonSerializer.Serialize(payload);

        // compress with zlib and encode as URL-safe Base64 without padding,
        // which is the encoding used by the editor itself
        byte[] raw = Encoding.UTF8.GetBytes(json);
        byte[] compressed = ZlibCompress(raw);
        string encoded = Convert.ToBase64String(compressed)
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return "https://mermaid.live/edit#pako:" + encoded;
    }

    /// <summary>
    /// Escape a label so that it can be safely placed inside a double-quoted
    /// Mermaid node text. Newlines and tabs are made visible, and characters
    /// with a special meaning are replaced by Mermaid entity codes.
    /// </summary>
    /// <param name="label">The label.</param>
    /// <returns>The escaped label.</returns>
    private static string EscapeLabel(string label)
    {
        // Mermaid does not accept an empty quoted text
        if (label.Length == 0) return " ";

        StringBuilder sb = new(label.Length);
        foreach (char c in label)
        {
            switch (c)
            {
                case '\n':
                    sb.Append('\u240A');
                    break;
                case '\r':
                    sb.Append('\u240D');
                    break;
                case '\t':
                    sb.Append('\u2409');
                    break;
                case '"' or '#' or '&' or '<' or '>' or '`' or '\\'
                    or '*' or '_' or '~' or '$' or ';' or '%':
                    sb.Append('#').Append((int)c).Append(';');
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Converts a tree of <see cref="ExportedSegment"/> to a Mermaid diagram.
    /// </summary>
    /// <param name="tree">The tree to convert.</param>
    /// <param name="horizontal">Whether the diagram should be horizontal.</param>
    /// <param name="yx">Whether to include YX coordinates in the labels.</param>
    /// <param name="defaultLabel">The default label to use if a node has no label.
    /// </param>
    /// <returns>The Mermaid diagram as a string.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="tree"/>
    /// is null.</exception>
    public static string TreeToMermaid(TreeNode<ExportedSegment> tree,
        bool horizontal = false, bool yx = false, string? defaultLabel = null)
    {
        ArgumentNullException.ThrowIfNull(tree);

        // convert the tree to a Mermaid diagram (flowchart TD)
        StringBuilder sb = new("flowchart");
        sb.Append(horizontal ? " LR" : " TD").AppendLine();

        TreeNode<ExportedSegment> clone = tree.Clone();
        clone.SetAutoIds();
        clone.Traverse(node =>
        {
            if (node.Parent != null)
                sb.Append(node.Parent.Id ?? "root").Append(" --> ");

            (int y, int x) = node.GetYX();
            sb.Append(node.Id ?? "root");

            string? label = yx
                ? $"{y}.{x} {node.Label ?? defaultLabel}"
                : node.Label ?? defaultLabel;
            if (label != null)
                sb.Append("[\"").Append(EscapeLabel(label)).Append("\"]");

            sb.AppendLine();

            return true;
        });

        return sb.ToString();
    }
}
