using System.Text.Json;
using Gve.Text.DTO;
using Xunit;

namespace Gve.Text.Test;

public sealed class Utf16JsonConvertersTest
{
    // U+1D504 (MATHEMATICAL FRAKTUR CAPITAL A) = D835 DD04
    private const string HIGH = "\uD835";
    private const string LOW = "\uDD04";

    [Fact]
    public void Deserialize_NodeWithLoneSurrogate_Ok()
    {
        const string json =
            "{\"id\":2,\"label\":\"\\ud835\",\"data\":\"\\ud835\"}";

        CharChainNode? node = JsonSerializer.Deserialize<CharChainNode>(json,
            JsonSerializerOptions.Web);

        Assert.NotNull(node);
        Assert.Equal(2, node.Id);
        Assert.Equal(HIGH, node.Label);
        Assert.Equal(HIGH[0], node.Data);
    }

    [Fact]
    public void Deserialize_NodeWithEscapes_Ok()
    {
        const string json =
            "{\"label\":\"a\\\"\\\\\\/\\n\\u00e9\",\"data\":\"\\n\"}";

        CharChainNode? node = JsonSerializer.Deserialize<CharChainNode>(json,
            JsonSerializerOptions.Web);

        Assert.Equal("a\"\\/\n\u00e9", node!.Label);
        Assert.Equal('\n', node.Data);
    }

    [Fact]
    public void Deserialize_NodeWithPlainText_Ok()
    {
        const string json = "{\"label\":\"\u00e9\",\"data\":\"\u00e9\"}";

        CharChainNode? node = JsonSerializer.Deserialize<CharChainNode>(json,
            JsonSerializerOptions.Web);

        Assert.Equal("\u00e9", node!.Label);
        Assert.Equal('\u00e9', node.Data);
    }

    [Fact]
    public void Deserialize_DataWithMoreCharacters_Throws()
    {
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<CharChainNode>(
                "{\"data\":\"ab\"}", JsonSerializerOptions.Web));
    }

    [Fact]
    public void RoundTrip_NodeWithLoneSurrogates_Ok()
    {
        CharChainNode node = new() { Id = 3, Label = LOW, Data = LOW[0] };

        string json = JsonSerializer.Serialize(node, JsonSerializerOptions.Web);
        CharChainNode? back = JsonSerializer.Deserialize<CharChainNode>(json,
            JsonSerializerOptions.Web);

        Assert.Contains("\\uDD04", json);
        Assert.Equal(LOW, back!.Label);
        Assert.Equal(LOW[0], back.Data);
    }

    [Fact]
    public void RoundTrip_NodeWithSurrogatePairLabel_Ok()
    {
        CharChainNode node = new() { Label = HIGH + LOW, Data = 'x' };

        string json = JsonSerializer.Serialize(node, JsonSerializerOptions.Web);
        CharChainNode? back = JsonSerializer.Deserialize<CharChainNode>(json,
            JsonSerializerOptions.Web);

        Assert.Equal(HIGH + LOW, back!.Label);
    }
}
