using System.Collections.Generic;
using Xunit;

namespace Gve.Text.Test;

public sealed class OperationSourceDslTest
{
    #region ToDsl
    [Fact]
    public void ToDsl_IdOnly_Ok()
    {
        Assert.Equal("$riemer",
            OperationSourceDsl.ToDsl(new OperationSource { Id = "riemer" }));
    }

    [Fact]
    public void ToDsl_IdType_Ok()
    {
        Assert.Equal("$goethe:hand", OperationSourceDsl.ToDsl(
            new OperationSource { Id = "goethe", Type = "hand" }));
    }

    [Fact]
    public void ToDsl_NoRank_OmitsRankButKeepsDelimiter()
    {
        Assert.Equal("$goethe_1:hand::\"A note here\"",
            OperationSourceDsl.ToDsl(new OperationSource
            {
                Id = "goethe_1",
                Type = "hand",
                Note = "A note here"
            }));
    }

    [Fact]
    public void ToDsl_IdRank_Ok()
    {
        Assert.Equal("$a::2", OperationSourceDsl.ToDsl(
            new OperationSource { Id = "a", Rank = 2 }));
    }

    [Fact]
    public void ToDsl_NoteOnly_Ok()
    {
        Assert.Equal("$a:::n", OperationSourceDsl.ToDsl(
            new OperationSource { Id = "a", Note = "n" }));
    }

    [Fact]
    public void ToDsl_ColonInValue_Quoted()
    {
        Assert.Equal("$\"a:b\":\"x:y\"", OperationSourceDsl.ToDsl(
            new OperationSource { Id = "a:b", Type = "x:y" }));
    }

    [Fact]
    public void ToDsl_QuoteAndBackslash_Escaped()
    {
        Assert.Equal("""$a:::"say \"hi\" \\ x" """.TrimEnd(),
            OperationSourceDsl.ToDsl(new OperationSource
            {
                Id = "a",
                Note = "say \"hi\" \\ x"
            }));
    }

    [Fact]
    public void ToDsl_EmptyId_WrittenAsEmptyQuotes()
    {
        Assert.Equal("$\"\"",
            OperationSourceDsl.ToDsl(new OperationSource { Id = "" }));
    }
    #endregion

    #region Parse
    [Fact]
    public void Parse_IdOnly_Ok()
    {
        OperationSource source = OperationSourceDsl.Parse("$riemer");

        Assert.Equal("riemer", source.Id);
        Assert.Null(source.Type);
        Assert.Equal(0, source.Rank);
        Assert.Null(source.Note);
    }

    [Fact]
    public void Parse_AllFields_ExplicitZeroRank_Ok()
    {
        OperationSource source = OperationSourceDsl.Parse(
            "$goethe_1:hand:0:\"A note here\"");

        Assert.Equal("goethe_1", source.Id);
        Assert.Equal("hand", source.Type);
        Assert.Equal(0, source.Rank);
        Assert.Equal("A note here", source.Note);
    }

    [Fact]
    public void Parse_EmptyFields_Null()
    {
        OperationSource source = OperationSourceDsl.Parse("$a:\"\"::n");

        Assert.Equal("a", source.Id);
        Assert.Null(source.Type);
        Assert.Equal(0, source.Rank);
        Assert.Equal("n", source.Note);
    }

    [Fact]
    public void Parse_TrailingDelimiters_Ok()
    {
        OperationSource source = OperationSourceDsl.Parse("$a:t::");

        Assert.Equal("a", source.Id);
        Assert.Equal("t", source.Type);
        Assert.Null(source.Note);
    }

    [Fact]
    public void Parse_EscapedColonUnquoted_Ok()
    {
        OperationSource source = OperationSourceDsl.Parse(@"$a\:b:t");

        Assert.Equal("a:b", source.Id);
        Assert.Equal("t", source.Type);
    }

    [Fact]
    public void Parse_EscapedColonQuoted_Ok()
    {
        OperationSource source = OperationSourceDsl.Parse(@"$""a\:b""");
        Assert.Equal("a:b", source.Id);
    }

    [Fact]
    public void ParseAll_Many_Ok()
    {
        IList<OperationSource> sources = OperationSourceDsl.ParseAll(
            "  $a:t:1  $b   $c:::\"x y\" ");

        Assert.Equal(3, sources.Count);
        Assert.Equal("a", sources[0].Id);
        Assert.Equal(1, sources[0].Rank);
        Assert.Equal("b", sources[1].Id);
        Assert.Equal("c", sources[2].Id);
        Assert.Equal("x y", sources[2].Note);
    }

    [Fact]
    public void ParseAll_FromStart_Ok()
    {
        IList<OperationSource> sources =
            OperationSourceDsl.ParseAll("xyz $a", 4);

        Assert.Single(sources);
        Assert.Equal("a", sources[0].Id);
    }

    [Fact]
    public void ParseAll_Empty_Empty()
    {
        Assert.Empty(OperationSourceDsl.ParseAll("   "));
    }

    [Theory]
    [InlineData("a", null, 0, null)]
    [InlineData("a", "t", 0, null)]
    [InlineData("a", null, 3, null)]
    [InlineData("a", null, 0, "n")]
    [InlineData("a b", "t: u", 12, "say \"hi\"\\ $x: [y]")]
    [InlineData("$a", "\"", 1, "\\")]
    public void RoundTrip_Ok(string id, string? type, short rank, string? note)
    {
        OperationSource source = new()
        {
            Id = id,
            Type = type,
            Rank = rank,
            Note = note
        };

        OperationSource source2 = OperationSourceDsl.Parse(
            OperationSourceDsl.ToDsl(source));

        Assert.Equal(id, source2.Id);
        Assert.Equal(type, source2.Type);
        Assert.Equal(rank, source2.Rank);
        Assert.Equal(note, source2.Note);
    }
    #endregion

    #region Errors
    [Theory]
    // missing ID
    [InlineData("$:t", 0)]
    [InlineData("$", 0)]
    [InlineData("$\"\"", 0)]
    // invalid rank
    [InlineData("$a:t:x", 5)]
    [InlineData("$a:t:-1", 5)]
    [InlineData("$a::99999", 4)]
    // too many fields: error at 4th delimiter
    [InlineData("$a:b:1:n:x", 8)]
    // unterminated quote
    [InlineData("$a:\"abc", 3)]
    // unexpected char after quoted value
    [InlineData("$\"a\"b", 4)]
    // quote inside unquoted value
    [InlineData("$a\"b", 2)]
    // dangling escape
    [InlineData("$a\\", 2)]
    // item not starting with $
    [InlineData("$a b", 3)]
    public void ParseAll_Invalid_ThrowsWithPosition(string text, int position)
    {
        OperationParseException ex = Assert.Throws<OperationParseException>(
            () => OperationSourceDsl.ParseAll(text));

        Assert.Equal(position, ex.Position);
        Assert.Equal(position + 1, ex.Column);
        Assert.Equal(text, ex.Text);
        Assert.Contains($"column {position + 1}", ex.Message);
    }

    [Fact]
    public void Parse_Many_Throws()
    {
        Assert.Throws<OperationParseException>(
            () => OperationSourceDsl.Parse("$a $b"));
    }
    #endregion
}
