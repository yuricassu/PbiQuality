using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.PowerQuery;

namespace PbiQuality.Tests.PowerQuery;

/// <summary>The only M this tool writes: one step at the end, that can be taken out leaving the text as it was.</summary>
public class QueryStepEditorTests
{
    private static readonly Fingerprint Print = Fingerprint.Temporary();

    public static TheoryData<string> Editable => new()
    {
        "let\n    Fonte = Excel.Workbook(File.Contents(\"C:\\\\x.xlsx\")),\n    Tipos = Table.TransformColumnTypes(Fonte, {{\"a\", type text}})\nin\n    Tipos",
        "let\r\n\tFonte = X,\r\n\t#\"Nome \"\"com\"\" aspas\" = Table.Skip(Fonte, 1)\r\nin\r\n\t#\"Nome \"\"com\"\" aspas\"\r\n",
        "let Fonte = X in Fonte",
        "// começo\nlet\n  Fonte = X, // origem\n  Fim = Fonte /* a */ // última\n  // solta\nin\n  // resultado\n  Fonte // fim",
        "let\n    Fonte = X,\n    Filtro = Table.SelectRows(Fonte, each let v = [a], w = 2 in v > w)\nin\n    Filtro",
        "let\n    Fonte = let a = 1, b = 2 in {a, b},\n    F = (x) => let y = x in y,\n    T = Table.FromList(Fonte)\nin\n    T",
        "let\n    Fonte = Sql.Database(\"s\", \"d\", [Query=\"select a, b#(lf)from t\"]),\n    R = [in = 1, let = 2]\nin\n    Fonte",
        "let\n    Fonte = #\"Transformar Arquivo\"(X),\n    #\"Colunas Removidas (PbiQuality)\" = Table.RemoveColumns(Fonte, {\"z\"}, MissingField.Ignore)\nin\n    #\"Colunas Removidas (PbiQuality)\"",
        "let Fonte=X,A=Fonte in A",
        "let\r\n    A = X,\n    B = A\nin B",
        "let\n    A = \"let\n  b in c\",\n    #\"in\" = A,\n    B.C = #\"in\"\nin\n    /* aqui */ B.C",
    };

    [Theory, MemberData(nameof(Editable))]
    public void The_step_goes_in_at_the_end_and_out_again_leaving_the_same_text(string m)
    {
        string[] columns = ["obs", "cor \"x\"", "a #(lf) b", "linha\r\nnova\t", "ação"];
        var (text, step) = QueryStepEditor.Append("T", m, columns, Print)!.Value;

        var (before, after) = (MQuery.Parse(m)!, MQuery.Parse(text)!);
        Assert.Equal([.. before.Steps.Select(s => s.Name), step.Name], after.Steps.Select(s => s.Name));
        Assert.Equal(step.Name, after.Items[^1].Value);
        Assert.Equal(columns, after.Items.Skip(after.Steps[^1].Start).Where(i => i.Kind == MTokenKind.Text).Select(i => i.Value));
        Assert.Equal(before.Comments.Select(c => c.Text), after.Comments.Select(c => c.Text));
        Assert.True(step.IsValid);
        Assert.True(QueryStepEditor.Has(text, step, Print));
        Assert.Equal((StepRemoval.Removed, m), QueryStepEditor.Remove(text, step, Print));
        Assert.Equal(step.Before, QueryStepEditor.PrintOf(m, Print));
    }

    [Fact]
    public void It_looks_like_a_step_of_the_editor()
    {
        var (text, _) = QueryStepEditor.Append("T", "let\n    Fonte = X\nin\n    Fonte", ["a", "b"], Print)!.Value;
        Assert.Equal("let\n    Fonte = X,\n    #\"Colunas Removidas (PbiQuality)\" = Table.RemoveColumns(Fonte, {\"a\", \"b\"}, MissingField.Ignore)\nin\n    #\"Colunas Removidas (PbiQuality)\"", text);
    }

    [Theory]
    [InlineData("Vendas", QueryEnd.NoSteps)]
    [InlineData("Sql.Database(\"s\", \"d\")", QueryEnd.NoSteps)]
    [InlineData("(x) => let a = x in a", QueryEnd.NoSteps)]
    [InlineData("let a = X in Table.Buffer(a)", QueryEnd.Expression)]
    [InlineData("let a = X in a meta [b = 1]", QueryEnd.Expression)]
    [InlineData("let a = X in OutraConsulta", QueryEnd.Expression)]
    [InlineData("let a = X, a = Y in a", QueryEnd.Expression)]
    public void Any_other_end_is_left_alone(string m, QueryEnd end)
    {
        Assert.Equal(end, QueryStepEditor.EndOf(MQuery.Parse(m)!));
        Assert.Null(QueryStepEditor.Append("T", m, ["a"], Print));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("let a = \"sem fim in a")]
    [InlineData("let a = (X in a")]
    public void What_cannot_be_read_is_left_alone(string? m)
    {
        Assert.Null(QueryStepEditor.Append("T", m, ["a"], Print));
        Assert.Equal(StepRemoval.Unreadable, QueryStepEditor.Remove(m, new("T", AddedStep.BaseName, ["a"], "p", "b"), Print).Outcome);
    }

    [Fact]
    public void A_step_that_the_person_put_before_ours_without_using_it_stays()
    {
        var (text, step) = QueryStepEditor.Append("T", "let\n    A = X\nin\n    A", ["a"], Print)!.Value;
        var changed = text.Replace("    #\"Colunas Removidas (PbiQuality)\" =", "    B = Table.Skip(A),\n    #\"Colunas Removidas (PbiQuality)\" =");
        // The result was A before and is A again.
        Assert.Equal((StepRemoval.Removed, "let\n    A = X,\n    B = Table.Skip(A)\nin\n    A"), QueryStepEditor.Remove(changed, step, Print));
    }

    [Fact]
    public void A_name_with_a_strange_line_break_is_written_right_or_not_at_all()
    {
        const string m = "let A = X in A";
        foreach (var name in new[] { AddedStep.BaseName, "a\u2028b", "a\u2029b", "a\u0085b", "a\0b", "\uD83D\uDE00" })
            if (QueryStepEditor.Append("T", m, [name], Print) is { } done)
            {
                Assert.Contains(MQuery.Parse(done.Text)!.Items, i => i.Kind == MTokenKind.Text && i.Value == name);
                Assert.Equal((StepRemoval.Removed, m), QueryStepEditor.Remove(done.Text, done.Step, Print));
            }
    }

    [Fact]
    public void The_way_Power_BI_saves_the_text_does_not_count_as_a_change()
    {
        var (text, step) = QueryStepEditor.Append("T", "let\r\n    A = X\r\nin\r\n    A  ", ["a"], Print)!.Value;
        var (outcome, back) = QueryStepEditor.Remove(text.Replace("\r\n", "\n").Trim(), step, Print);
        Assert.Equal((StepRemoval.Removed, "let\n    A = X\nin\n    A"), (outcome, back));
        Assert.Equal(step.Before, QueryStepEditor.PrintOf(back, Print));
    }

    [Fact]
    public void Only_the_step_as_it_was_written_and_still_the_last_comes_out()
    {
        const string own = "#\"Colunas Removidas (PbiQuality)\"";
        var (text, step) = QueryStepEditor.Append("T", "let\n    A = X,\n    B = A\nin\n    B", ["a", "b"], Print)!.Value;
        StepRemoval After(string changed) => QueryStepEditor.Remove(changed, step, Print).Outcome;

        Assert.Equal(StepRemoval.Changed, After(text.Replace("{\"a\", \"b\"}", "{\"a\"}")));
        Assert.Equal(StepRemoval.Changed, After(text.Replace("(B, {", "(A, {")));
        Assert.Equal(StepRemoval.Changed, After(text.Replace(own, "Minha")));
        Assert.Equal(StepRemoval.Changed, After(text.Replace("MissingField.Ignore)", $"MissingField.Ignore),\n    C = Table.Skip({own})").Replace($"in\n    {own}", "in\n    C")));
        Assert.Equal(StepRemoval.Changed, After(text.Replace($"in\n    {own}", "in\n    B")));
        Assert.Equal(StepRemoval.Changed, After(text.Replace($"    {own} =", $"    // minha nota\n    {own} =")));
        Assert.Equal(StepRemoval.Gone, After("let\n    A = X,\n    B = A\nin\n    B"));
        Assert.Equal(StepRemoval.Gone, After("Vendas"));

        // A change before the step is of the person, and stays.
        var (outcome, back) = QueryStepEditor.Remove(text.Replace("A = X", "A = Y"), step, Print);
        Assert.Equal((StepRemoval.Removed, "let\n    A = Y,\n    B = A\nin\n    B"), (outcome, back));
        Assert.NotEqual(step.Before, QueryStepEditor.PrintOf(back, Print));
    }

    [Fact]
    public void Two_steps_come_out_from_the_last_to_the_first()
    {
        const string m = "let\n    A = X\nin\n    A";
        var (one, first) = QueryStepEditor.Append("T", m, ["a"], Print)!.Value;
        var (two, second) = QueryStepEditor.Append("T", one, ["b"], Print)!.Value;
        Assert.Equal("Colunas Removidas (PbiQuality) 2", second.Name);
        Assert.Equal(StepRemoval.Covered, QueryStepEditor.Remove(two, first, Print).Outcome);
        Assert.Equal((StepRemoval.Removed, one), QueryStepEditor.Remove(two, second, Print));
    }

    [Fact]
    public void A_step_with_the_name_of_a_query_may_use_that_query()
    {
        IReadOnlyList<string> Uses(string m) => QuerySetReader.Read([new QueryText("Vendas", "let a = 1 in a"), new QueryText("Outra", m)])[1].Uses;
        Assert.Equal(["Vendas"], Uses("let Vendas = Table.Skip(Vendas) in Vendas"));
        Assert.Empty(Uses("let Vendas = Table.Skip(X), B = Vendas in B"));
        Assert.Empty(Uses("let Vendas = (n) => @Vendas(n - 1) in Vendas"));
    }

    [Fact]
    public void The_facts_say_how_a_query_ends_without_its_text()
    {
        QueryFacts Of(string m) => QuerySetReader.Read([new QueryText("T", m) { IsLoaded = true, Partitions = 2, IsIncremental = true }])[0];
        Assert.Equal((QueryEnd.Step, "Tipos alterados", 2, true), (Of("let #\"Tipos alterados\" = X in #\"Tipos alterados\"").End, Of("let #\"Tipos alterados\" = X in #\"Tipos alterados\"").ResultStep, Of("X").Partitions, Of("X").IsIncremental));
        Assert.Equal((QueryEnd.Step, null), (Of("let #\"C:\\dados\\a\" = X in #\"C:\\dados\\a\"").End, Of("let #\"C:\\dados\\a\" = X in #\"C:\\dados\\a\"").ResultStep));
        Assert.Equal(QueryEnd.Unknown, Of("let").End);
    }
}
