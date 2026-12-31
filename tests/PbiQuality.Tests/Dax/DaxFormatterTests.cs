using System.IO;
using System.Text;
using PbiQuality.Dax;

namespace PbiQuality.Tests.Dax;

public class DaxFormatterTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "dax");

    private static string ReadText(string path) => File.ReadAllText(path).Replace("\r\n", "\n");

    public static TheoryData<string> Pairs()
    {
        var data = new TheoryData<string>();
        foreach (var f in Directory.GetFiles(Folder, "*.expected.dax").Order())
            data.Add(Path.GetFileName(f)[..^".expected.dax".Length]);
        return data;
    }

    /// <summary>Every input: the pairs, their expected outputs, the edge cases and the sample measures.</summary>
    public static TheoryData<string, string> Corpus()
    {
        var data = new TheoryData<string, string>();
        foreach (var f in Directory.GetFiles(Folder, "*.dax", SearchOption.AllDirectories).Order())
            data.Add(Path.GetRelativePath(Folder, f), ReadText(f));
        foreach (var (name, dax) in SampleDax.All)
            data.Add(name, dax);
        return data;
    }

    /// <summary>What the formatter writes, also when the input was already in style (Unchanged keeps the original).</summary>
    private static string Output(string dax) => DaxFormatter.FormatCore(dax, DaxFormatOptions.Default)!;

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Formats_as_expected_and_the_expected_is_a_fixed_point(string name)
    {
        var input = ReadText(Path.Combine(Folder, name + ".dax"));
        var expected = ReadText(Path.Combine(Folder, name + ".expected.dax"));

        var result = DaxFormatter.Format(input);

        Assert.NotEqual(DaxFormatStatus.Rejected, result.Status);
        Assert.Equal(expected, Output(input));
        Assert.Equal(DaxFormatStatus.Unchanged, DaxFormatter.Format(expected).Status);
    }

    [Theory]
    [MemberData(nameof(Corpus))]
    public void Never_changes_meaning_and_is_idempotent(string name, string dax)
    {
        var result = DaxFormatter.Format(dax);

        if (result.Status == DaxFormatStatus.Rejected)
        {
            Assert.Equal(dax, result.Text);
            Assert.False(string.IsNullOrEmpty(result.Reason), name);
            return;
        }

        // Unchanged keeps the original; check what the formatter would write in both cases.
        var output = result.Status == DaxFormatStatus.Formatted ? result.Text : Output(dax);
        Assert.Null(DaxFormatter.Verify(dax, output));
        Assert.Equal(DaxFormatStatus.Unchanged, DaxFormatter.Format(output).Status);
        Assert.DoesNotContain(" \n", output);
    }

    [Theory]
    [InlineData("edge/h-open-string.dax")]
    [InlineData("edge/i-extra-paren.dax")]
    [InlineData("edge/p-unclosed-comment.dax")]
    public void Invalid_dax_comes_back_untouched(string file)
    {
        var dax = ReadText(Path.Combine(Folder, file));
        var result = DaxFormatter.Format(dax);
        Assert.Equal((DaxFormatStatus.Rejected, dax), (result.Status, result.Text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("// nada")]
    public void Nothing_to_format(string? dax) =>
        Assert.Equal(DaxFormatStatus.Unchanged, DaxFormatter.Format(dax).Status);

    [Fact]
    public void Line_endings_and_trailing_spaces_alone_are_not_a_change() =>
        Assert.Equal(DaxFormatStatus.Unchanged, DaxFormatter.Format("\r\nVAR x = 1   \r\nRETURN\r\n    x + 1  ").Status);

    [Fact]
    public void Verification_catches_a_changed_token_a_lost_comment_and_a_non_fixed_point()
    {
        Assert.NotNull(DaxFormatter.Verify("SUM ( a[b] )", "SUM ( a[c] )"));
        Assert.NotNull(DaxFormatter.Verify("[a] -- nota\n+ [b]", "[a] + [b]"));
        Assert.NotNull(DaxFormatter.Verify("SUM(a[b])", "SUM(a[b])"));
        Assert.NotNull(DaxFormatter.Verify("\"x\"", "\"X\""));
        Assert.Null(DaxFormatter.Verify("sum(a[b])", "SUM ( a[b] )"));
    }

    [Fact]
    public void Whitespace_shuffles_give_the_same_output()
    {
        var random = new Random(42);
        var inputs = Directory.GetFiles(Folder, "*.dax", SearchOption.AllDirectories).Order().Select(ReadText)
            .Concat(SampleDax.All.Select(s => s.Dax));

        foreach (var dax in inputs)
        {
            var tokens = DaxTokenizer.Tokenize(dax);
            if (tokens.All(t => t.IsTrivia) || tokens.Any(t => t.Kind is DaxTokenKind.Unknown or DaxTokenKind.LineComment or DaxTokenKind.BlockComment)) continue;
            if (DaxFormatter.Format(dax).Status == DaxFormatStatus.Rejected) continue;
            var expected = Output(dax);

            var parts = tokens.Where(t => t.Kind != DaxTokenKind.Whitespace).ToList();
            for (var round = 0; round < 5; round++)
            {
                var text = new StringBuilder();
                for (var i = 0; i < parts.Count; i++)
                {
                    // Tokens glued in the original may stay glued; separated ones get random whitespace.
                    var glued = i > 0 && parts[i].Start == parts[i - 1].Start + parts[i - 1].Text.Length;
                    if (i > 0) text.Append(glued && random.Next(2) == 0 ? "" : random.Next(3) switch { 0 => " ", 1 => "\n  ", _ => "\t" });
                    text.Append(parts[i].Text);
                }
                Assert.Equal(expected, Output(text.ToString()));
            }
        }
    }
}

public class DaxFormatterReviewTests
{
    [Fact]
    public void Date_literal_is_one_token_and_stays_glued()
    {
        var tokens = DaxTokenizer.Tokenize("dt\"2024-01-01\" + DT\"2024-02-01\"").Where(t => !t.IsTrivia).ToList();
        Assert.Equal([DaxTokenKind.String, DaxTokenKind.Symbol, DaxTokenKind.String], tokens.Select(t => t.Kind));

        var result = DaxFormatter.Format("if([d]>dt\"2024-01-01\",1,0)");
        Assert.Equal("IF ( [d] > dt\"2024-01-01\", 1, 0 )", result.Text);
        Assert.Equal(DaxFormatStatus.Rejected, DaxFormatter.Format("[d] > dt\"2024-01-01").Status);
    }

    [Theory]
    [InlineData("[a] - -- nota\n[b]")]
    [InlineData("- -1")]
    [InlineData("x[c] + 'T'[c]")]
    public void Signs_before_comments_and_names_keep_meaning(string dax)
    {
        var result = DaxFormatter.Format(dax);
        Assert.NotEqual(DaxFormatStatus.Rejected, result.Status);
        Assert.Null(DaxFormatter.Verify(dax, DaxFormatter.FormatCore(dax, DaxFormatOptions.Default)!));
    }

    [Fact]
    public void Keyword_before_a_column_keeps_a_space() =>
        Assert.Equal("[x] IN [c]", DaxFormatter.FormatCore("[x] in[c]", DaxFormatOptions.Default));

    [Fact]
    public void A_return_alone_in_a_comment_stays_as_it_is() // a new line there would bring "+ 2" to life
    {
        var result = DaxFormatter.Format("SUM(Vendas[Valor]) // a\r + 2");
        Assert.Equal((DaxFormatStatus.Rejected, "SUM(Vendas[Valor]) // a\r + 2"), (result.Status, result.Text));
    }

    [Fact]
    public void Verify_rejects_an_output_that_does_not_tokenize() =>
        Assert.NotNull(DaxFormatter.Verify("\"abc\"", "\"abc"));

    [Fact]
    public void Multi_line_string_keeps_its_text_when_the_layout_changes()
    {
        var dax = "concatenate(\"linha 1\nlinha 2\",[x])";
        var result = DaxFormatter.Format(dax);
        Assert.Equal(DaxFormatStatus.Formatted, result.Status);
        Assert.Contains("\"linha 1\nlinha 2\"", result.Text);
    }
}
