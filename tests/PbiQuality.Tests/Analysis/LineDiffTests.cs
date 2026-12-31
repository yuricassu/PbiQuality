using PbiQuality.Analysis.Versions;

namespace PbiQuality.Tests.Analysis;

public class LineDiffTests
{
    private static LineDiff Of(string before, string after) => LineDiff.Of(before.Split(' ', StringSplitOptions.RemoveEmptyEntries), after.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [Theory]
    [InlineData("", "")]
    [InlineData("a b c", "a b c")]
    [InlineData("a b c", "a x c", "1,1,1,1")]
    [InlineData("a b c", "a c", "1,1,1,0")]
    [InlineData("a c", "a b c", "1,0,1,1")]
    [InlineData("", "a b", "0,0,0,2")]
    [InlineData("a b", "", "0,2,0,0")]
    [InlineData("a b c d e", "x b c d y", "0,1,0,1", "4,1,4,1")]
    [InlineData("a b", "b a", "0,1,0,0", "2,0,1,1")]
    public void Tells_the_lines_that_go_and_come(string before, string after, params string[] expected)
    {
        var diff = Of(before, after);
        Assert.False(diff.IsWhole);
        Assert.Equal(expected, diff.Changes.Select(c => $"{c.BeforeStart},{c.BeforeCount},{c.AfterStart},{c.AfterCount}"));
    }

    [Fact]
    public void The_same_text_in_another_place_is_not_a_change_where_it_stays()
    {
        var diff = Of("m1 } m2 } m3 }", "m1 } m3 }");
        Assert.Equal((2, 0), (diff.Removed, diff.Added));
    }

    /// <summary>Against the table of all the ways: the fewest lines, in order, and what is not marked is equal.</summary>
    [Fact]
    public void Is_always_right_and_the_shortest()
    {
        var random = new Random(19);
        for (var i = 0; i < 3000; i++)
        {
            string[] Lines() => Enumerable.Range(0, random.Next(14)).Select(_ => $"{random.Next(4)}").ToArray();
            var (a, b) = (Lines(), Lines());
            var diff = LineDiff.Of(a, b);
            Assert.False(diff.IsWhole);

            var (x, y) = (0, 0);
            foreach (var c in diff.Changes)
            {
                Assert.True(c.BeforeCount + c.AfterCount > 0);
                Assert.Equal(c.BeforeStart - x, c.AfterStart - y);
                if (c != diff.Changes[0]) Assert.True(c.BeforeStart > x);
                Assert.Equal(a[x..c.BeforeStart], b[y..c.AfterStart]);
                (x, y) = (c.BeforeStart + c.BeforeCount, c.AfterStart + c.AfterCount);
            }
            Assert.Equal(a[x..], b[y..]);

            var common = new int[a.Length + 1, b.Length + 1];
            for (var r = 1; r <= a.Length; r++)
                for (var s = 1; s <= b.Length; s++)
                    common[r, s] = a[r - 1] == b[s - 1] ? common[r - 1, s - 1] + 1 : Math.Max(common[r - 1, s], common[r, s - 1]);
            Assert.Equal(a.Length + b.Length - 2 * common[a.Length, b.Length], diff.Removed + diff.Added);
        }
    }

    [Theory]
    [InlineData(1000, false)]
    [InlineData(1001, true)]
    public void Past_the_limit_it_is_one_change(int changed, bool isWhole)
    {
        // Every other line changes: each counts twice.
        var before = Enumerable.Range(0, 3000).Select(i => $"{i}").ToArray();
        var after = before.Select((l, i) => i % 2 == 1 && i / 2 < changed ? l + "x" : l).ToArray();
        var diff = LineDiff.Of(before, after);
        Assert.Equal(isWhole, diff.IsWhole);
        if (isWhole) Assert.Equal(new LineChange(1, 2 * changed - 1, 1, 2 * changed - 1), Assert.Single(diff.Changes));
        else Assert.Equal(changed, diff.Changes.Count);
    }

    [Fact]
    public void A_file_that_comes_or_goes_whole_has_no_limit() => Assert.False(LineDiff.Of([], Enumerable.Range(0, 50_000).Select(i => $"{i}").ToArray()).IsWhole);

    [Fact]
    public void A_large_file_is_told_line_by_line()
    {
        var before = Enumerable.Range(0, 100_000).Select(i => i % 5 == 0 ? "}" : i % 7 == 0 ? "" : $"{i}").ToArray();
        var after = before.Select((l, i) => i % 101 == 1 ? "novo" : l).ToArray();
        var diff = LineDiff.Of(before, after);
        Assert.False(diff.IsWhole);
        Assert.Equal((991, 991), (diff.Removed, diff.Added));
        Assert.True(LineDiff.Of(["a", "meio"], [.. Enumerable.Repeat("x", 1500), "meio", .. Enumerable.Repeat("y", 1500)]).IsWhole);
    }

    [Fact]
    public void Can_be_canceled() =>
        Assert.Throws<OperationCanceledException>(() => LineDiff.Of(["a", "b"], ["c", "d"], new CancellationToken(canceled: true)));
}
