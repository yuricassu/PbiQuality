using PbiQuality.App.ViewModels;

namespace PbiQuality.Tests.App;

public class DaxLinesTests
{
    [Theory]
    [InlineData("a\nb\nc", "a\nX\nc", "Muda a linha 2, de 3.")]
    [InlineData("a\nb\nc\nd", "a\nX\nc\nY", "Mudam as linhas 2 e 4, de 4.")]
    [InlineData("a\nb", "a\nX\nY\nb", "Mudam as linhas 2 e 3, de 4.")]
    [InlineData("a\nb\nc", "a\nc", "Sai a linha 2 do DAX de antes.")]
    [InlineData("a\nb\nc\nd\ne", "X\nb\nc", "Muda a linha 1, de 3. Saem as linhas 4 e 5 do DAX de antes.")]
    [InlineData("a", "b\nc", "Muda o DAX inteiro: 1 linha antes, 2 depois.")]
    [InlineData("a\r\nb", "a\nX", "Muda a linha 2, de 2.")]
    [InlineData("\na", "a\n", "Só mudam linhas em branco no começo ou no fim.")]
    [InlineData(null, "a\nb", "2 linhas.")]
    public void Says_which_lines_change(string? before, string after, string summary) => Assert.Equal(summary, new DaxLines(before, after).Summary);

    [Fact]
    public void Every_line_has_its_number_and_the_ones_that_change_a_mark()
    {
        var lines = new DaxLines("a\nb\nc", "a\nX\nY\nc");
        Assert.Equal("1\n− 2\n3", lines.BeforeMarks);
        Assert.Equal("1\n+ 2\n+ 3\n4", lines.AfterMarks);
    }

    [Fact]
    public void Many_places_are_counted_and_not_listed()
    {
        var before = string.Join("\n", Enumerable.Range(1, 40).Select(n => $"x{n}"));
        var after = string.Join("\n", Enumerable.Range(1, 40).Select(n => n % 2 == 0 ? $"y{n}" : $"x{n}"));
        Assert.Equal("Mudam as linhas 2, 4, 6, 8, 10, 12 e mais 14, de 40.", new DaxLines(before, after).Summary);
    }

    [Fact]
    public void A_huge_DAX_only_says_where_the_changes_start_and_end()
    {
        string Big(char c) => "start\n" + string.Join("\n", Enumerable.Range(1, 6000).Select(n => n % 3 == 0 ? $"same{n}" : $"{c}{n}")) + "\nend";
        var lines = new DaxLines(Big('a'), Big('b'));
        Assert.Equal("Há mudanças entre a linha 2 e a 6000, de 6002.", lines.Summary);
        Assert.DoesNotContain("+", lines.AfterMarks); // some of them are the same
        Assert.DoesNotContain("−", lines.BeforeMarks);
    }

    [Fact]
    public void A_huge_DAX_that_changes_at_both_ends_is_not_said_to_be_all_new()
    {
        string Big(char c) => $"{c}\n" + string.Join("\n", Enumerable.Range(1, 3000)) + $"\n{c}";
        Assert.Equal("Há mudanças entre a linha 1 e a 3002, de 3002.", new DaxLines(Big('a'), Big('b')).Summary);
    }

    [Theory]
    [InlineData("a\nb\nc", "a\nX\nc", "No DAX, muda a linha 2, de 3.")]
    [InlineData("a\nb\nc", "a\nc", "No DAX, sai a linha 2 que havia antes.")]
    [InlineData("a", "b\nc", "Muda o DAX inteiro: 1 linha antes, 2 depois.")]
    public void Says_that_the_lines_are_of_the_DAX(string before, string after, string text) => Assert.Equal(text, new DaxLines(before, after).InDax);

    [Fact]
    public void Nothing_is_marked_as_changed_in_a_new_measure() => Assert.Equal("1\n2", new DaxLines(null, "a\nb").AfterMarks);
}
