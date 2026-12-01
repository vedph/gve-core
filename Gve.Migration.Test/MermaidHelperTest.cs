using Fusi.Tools.Data;
using Proteus.Rendering;
using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Xunit;

namespace Gve.Migration.Test;

public sealed class MermaidHelperTest
{
    private const string URL_PREFIX = "https://mermaid.live/edit#pako:";

    [Fact]
    public void BuildMermaidLiveUrl_HasStringConfigAndSafeEncoding()
    {
        const string code = "flowchart TD\n1[\"1.1 è ?>~\"]\n1 --> 2\n";

        string url = MermaidHelper.BuildMermaidLiveUrl(code);

        Assert.StartsWith(URL_PREFIX, url);
        string encoded = url[URL_PREFIX.Length..];
        Assert.Matches("^[A-Za-z0-9_-]+$", encoded);

        string base64 = encoded.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
        using ZLibStream zlib = new(
            new MemoryStream(Convert.FromBase64String(base64)),
            CompressionMode.Decompress);
        using JsonDocument state = JsonDocument.Parse(zlib);

        Assert.Equal(code, state.RootElement.GetProperty("code").GetString());

        // the configuration must be a string with JSON code
        JsonElement config = state.RootElement.GetProperty("mermaid");
        Assert.Equal(JsonValueKind.String, config.ValueKind);
        using JsonDocument inner = JsonDocument.Parse(config.GetString()!);
        Assert.Equal("default",
            inner.RootElement.GetProperty("theme").GetString());
    }

    [Theory]
    [InlineData("A", "A")]
    [InlineData("(", "(")]
    [InlineData("]", "]")]
    [InlineData("\"", "#34;")]
    [InlineData("#", "#35;")]
    [InlineData("<", "#60;")]
    [InlineData("\n", "\u240A")]
    [InlineData("", " ")]
    public void TreeToMermaid_EscapesLabel(string label, string expected)
    {
        TreeNode<ExportedSegment> root = new() { Label = label };

        string code = MermaidHelper.TreeToMermaid(root);

        Assert.Contains($"1[\"{expected}\"]", code);
    }
}
