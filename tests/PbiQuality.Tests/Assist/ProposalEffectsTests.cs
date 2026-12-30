using System.Diagnostics;
using PbiQuality.Analysis.Usage;
using PbiQuality.Assist;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.Assist;

/// <summary>CA7: what a proposal reaches is what "Não usados" shows; and what the rules would say of it.</summary>
public class ProposalEffectsTests
{
    private static readonly ModelSnapshot Model = M.Model(
    [
        M.Measure("Total", "SUM ( vendas[valor] )"), M.Measure("Dobro", "[Total] * 2"), M.Measure("Fim", "[Dobro] + 1"), M.Measure("Outra", "SUM ( vendas[qtd] )"),
        M.Measure("Formato", "1") with { FormatStringExpression = "IF ( [Fim] > 1, \"0\", \"0.0\" )" },
    ], extraTables:
    [
        new() { Name = "Escolha", Kind = TableKind.FieldParameter, Description = "d", Expression = "{ ( \"Dobro\", NAMEOF ( medidas[Dobro] ), 0 ) }", Columns = [M.Col("Escolha", "Campo", "String")] },
    ]);

    private static FieldUse Shows(string field, string? page, string? visual, UsageSource source = UsageSource.Visual, FieldKind kind = FieldKind.Measure, string table = "medidas") =>
        new(new(table, field, kind), new(source, page, visual));

    private static ReportUsage Report(string path, params FieldUse[] uses) => new(path, ReportFormat.PbixLegacy, DateTime.UnixEpoch, uses) { PageCount = 1, VisualCount = uses.Length };

    private static ReportFacts Facts(ModelSnapshot model, IReadOnlyList<ReportFailure>? failed, params ReportUsage[] reports) =>
        new("Vendas.pbix", 1, model, UsageAnalyzer.Analyze(model, reports, failed ?? []), null, null);

    private static ProposedChange.Dax Dax(string name, string dax, ModelSnapshot? model = null)
    {
        var measure = (model ?? Model).AllMeasures.Single(m => m.Name == name);
        return new(new DaxEdit(measure.Table, name, null, measure.Expression, dax));
    }

    private static ProposedChange.Measure New(string name, string dax, string format = "#,0", string description = "Uma medida") =>
        new(new NewMeasure("medidas", name, dax, "t") { FormatString = format, Description = description });

    [Fact]
    public void A_DAX_reaches_every_measure_that_depends_on_it_and_where_they_are_shown()
    {
        var facts = Facts(Model, null, Report("Vendas.pbix",
            Shows("Total", "Resumo", "Cartão"), Shows("Total", "Resumo", "Cartão"), Shows("Total", "Resumo", "Cartão", UsageSource.VisualFilter), Shows("Fim", "Resumo", "Matriz"),
            Shows("Dobro", "Detalhe", "Cartão"), Shows("Campo", "Escolhas", "Gráfico", kind: FieldKind.Column, table: "Escolha"), Shows("Fim", null, "Indicador", UsageSource.Bookmark),
            Shows("Outra", "Só da outra", "Cartão")));
        var impact = new ProposalEffects(facts).ImpactOf(Dax("Total", "1"))!;
        Assert.Equal(["medidas[Dobro]", "medidas[Fim]", "medidas[Formato]"], impact.Measures);
        Assert.Equal(["Detalhe", "Escolhas", "Resumo"], impact.Pages);
        Assert.Equal((4, true), (impact.Visuals, impact.IsComplete));

        // The same as walking through the page "Não usados" by hand, one measure at a time.
        var usage = facts.Usage!;
        var reached = new HashSet<ObjectRef>();
        void Walk(ObjectRef o) { if (reached.Add(o)) foreach (var by in usage.Find(o.ObjectType, o.Table, o.Name)!.ReferencedBy) Walk(by); }
        Walk(new(ObjectTypes.Measure, "medidas", "Total"));
        Assert.Equal(reached.Where(o => o.ObjectType == ObjectTypes.Measure && o.Name != "Total").Select(o => $"{o.Table}[{o.Name}]").Order(), impact.Measures);
        Assert.Equal(reached.SelectMany(o => usage.Find(o.ObjectType, o.Table, o.Name)!.Locations).Select(l => l.Page).OfType<string>().Distinct().Order(), impact.Pages);
    }

    [Fact]
    public void A_format_reaches_only_where_the_measure_is_shown_and_a_text_nothing()
    {
        var effects = new ProposalEffects(Facts(Model, null, Report("Vendas.pbix", Shows("Total", "Resumo", "Cartão"), Shows("Dobro", "Detalhe", "Cartão"))));
        var total = Model.AllMeasures.First();
        var impact = effects.ImpactOf(new ProposedChange.Text(ModelChange.ForFormat(total, "0")))!;
        Assert.Equal((0, "Resumo", 1), (impact.Measures.Count, Assert.Single(impact.Pages), impact.Visuals));
        Assert.Null(effects.ImpactOf(new ProposedChange.Text(ModelChange.ForDescription(total, "Soma"))));
        Assert.Equal((0, 0, 0, true), effects.ImpactOf(New("Nova", "1")) is { } none ? (none.Measures.Count, none.Pages.Count, none.Visuals, none.IsComplete) : (-1, -1, -1, false));
    }

    /// <summary>The format is only seen where the measure itself is: not in one of the report that uses it, nor in a table calculated with it.</summary>
    [Fact]
    public void A_format_goes_with_a_field_parameter_and_not_with_a_calculation()
    {
        var model = M.Model([.. Model.AllMeasures], extraTables: [.. Model.Tables.Where(t => t.Name == "Escolha"),
            new() { Name = "Resumo", Kind = TableKind.Calculated, Expression = "ROW ( \"t\", [Dobro] )", Columns = [M.Col("Resumo", "t") with { Kind = ColumnKind.CalculatedTableColumn }] }]);
        var report = Report("Vendas.pbix", Shows("Dobro", "Resumo", "Cartão"), Shows("Campo", "Escolhas", "Gráfico", kind: FieldKind.Column, table: "Escolha"),
            Shows("t", "Tabela", "Tabela", kind: FieldKind.Column, table: "Resumo"), Shows("Do relatório", "Relatório", "Cartão")) with { Measures = [new("medidas", "Do relatório", "[Dobro] * 2")] };
        var effects = new ProposalEffects(Facts(model, null, report));
        var impact = effects.ImpactOf(new ProposedChange.Text(ModelChange.ForFormat(model.AllMeasures.Single(m => m.Name == "Dobro"), "0")))!;
        Assert.Equal(["Escolhas", "Resumo"], impact.Pages);
        Assert.Equal(2, impact.Visuals);
        Assert.Equal(["Escolhas", "Relatório", "Resumo", "Tabela"], effects.ImpactOf(Dax("Dobro", "1", model))!.Pages);
    }

    /// <summary>The visual that asks for a measure that is not there: with a new one of that name, it shows it.</summary>
    [Fact]
    public void A_new_measure_reaches_what_was_broken_without_it()
    {
        var model = M.Model([M.Measure("Total", "SUM ( vendas[valor] )"), M.Measure("Lucro", "[Total] * [Margem]")]);
        var effects = new ProposalEffects(Facts(model, null, Report("Vendas.pbix", Shows("Margem", "Resumo", "Cartão"), Shows("Lucro", "Detalhe", "Cartão"))));
        var impact = effects.ImpactOf(New("Margem", "1"))!;
        Assert.Equal(("medidas[Lucro]", 2, 2), (Assert.Single(impact.Measures), impact.Pages.Count, impact.Visuals));
    }

    /// <summary>A filter of security and a calculation item have no place in "Não usados" but a reason: the window says it, and Claude only that there may be more.</summary>
    [Fact]
    public async Task What_uses_it_outside_of_the_reports_is_said_only_to_the_window()
    {
        var model = M.Model([M.Measure("Acesso", "1"), M.Measure("Pode", "[Acesso] + 1"), M.Measure("Meta", "1"), M.Measure("Livre", "1"), M.Measure("Solta", "3"), M.Measure("Direta", "3"), M.Measure("qtd", "1"), M.Measure("valor", "1")], extraTables:
        [
            new() { Name = "Tempo", Kind = TableKind.CalculationGroup, Columns = [M.Col("Tempo", "Calculo", "String")],
                CalculationItems = [new() { Table = "Tempo", Name = "Vs meta", Expression = "SELECTEDMEASURE () - [Meta] + SUM ( vendas[qtd] )" }] },
        ]) with { Roles = [new() { Name = "Vendedores", TablePermissions = [new("vendas", "[Pode] = [Direta] && [valor] > 0")] }] };
        var facts = Facts(model, null, Report("Vendas.pbix", Shows("Livre", "Resumo", "Cartão")));
        var effects = new ProposalEffects(facts);

        Assert.Equal(["Filtro de segurança da tabela vendas"], effects.OutsideReportsOf(Dax("Acesso", "2", model)));
        Assert.Equal(["Item de cálculo Tempo[Vs meta]"], effects.OutsideReportsOf(Dax("Meta", "2", model)));
        Assert.Empty(effects.OutsideReportsOf(Dax("Livre", "2", model)));
        Assert.Empty(effects.OutsideReportsOf(Dax("qtd", "2", model))); // the column with this name is what they use
        Assert.Empty(effects.OutsideReportsOf(Dax("valor", "2", model)));
        Assert.True(effects.ImpactOf(new ProposedChange.Text(ModelChange.ForFormat(model.AllMeasures.Single(m => m.Name == "Meta"), "0")))!.IsComplete); // a format does not go into it
        Assert.Equal([true, false, true], new[] { "Acesso", "Meta", "Livre" }.Select(n => effects.ImpactOf(Dax(n, "2", model))!.IsComplete));

        var window = new AssistWindow(facts);
        // With the same words for the one of the filter and for the one that nobody uses: a difference would say which filter uses it (CLAUDE.md rule 1).
        async Task<string> Said(string name) => (await window.ProposeAsync(AssistWindow.NewDax(name, "2")))["changes"]![0]!.ToJsonString().Replace(name, "x");
        var (filtered, free) = (await Said("Direta"), await Said("Solta"));
        Assert.Contains("\"usage_is_complete\":true", filtered);
        Assert.Equal(free.Replace("p2", "p1"), filtered);
        Assert.Contains("\"usage_is_complete\":false", await Said("Meta"));
        Assert.DoesNotContain("egurança", (await window.AskAsync(AssistTools.ReadProposals)).Text);
    }

    [Fact]
    public void Without_every_report_it_is_said_that_there_may_be_more()
    {
        bool IsComplete(ReportFacts facts)
        {
            var impact = new ProposalEffects(facts).ImpactOf(Dax("Total", "1"))!;
            Assert.Equal(3, impact.Measures.Count); // who depends on whom does not need a report
            return impact.IsComplete;
        }
        var report = Report("Vendas.pbix", Shows("Total", "Resumo", "Cartão"));
        Assert.True(IsComplete(Facts(Model, null, report)));
        Assert.False(IsComplete(Facts(Model, [new("Outro.pbix", "Não abriu")], report)));
        Assert.False(IsComplete(Facts(Model, null, report with { UnreadableParts = 1 })));
        Assert.False(IsComplete(Facts(Model, null, report with { MeasuresUnreadable = true })));
        Assert.False(IsComplete(Facts(Model, null)));
        Assert.False(IsComplete(new("Vendas.pbix", 1, Model, null, null, null)));
    }

    /// <summary>A report over this model may have measures of its own: what they show changes too.</summary>
    [Fact]
    public void A_measure_created_in_a_report_takes_the_change_to_its_visuals()
    {
        var other = Report(@"C:\b\Diretoria.pbix", Shows("Do relatório 2", "Metas", "Cartão"), Shows("Solta", "Nada disto", "Cartão")) with
        {
            Measures = [new("medidas", "Do relatório 2", "[Do relatório] * 2"), new("medidas", "Do relatório", "[Fim] * 2"), new("medidas", "Solta", "1")],
        };
        var impact = new ProposalEffects(Facts(Model, null, Report(@"C:\a\Diretoria.pbix", Shows("Total", "Metas", "Cartão")), other)).ImpactOf(Dax("Total", "1"))!;
        Assert.Equal(["Diretoria.pbix #1: Metas", "Diretoria.pbix #2: Metas"], impact.Pages); // never the folder
        Assert.Equal(2, impact.Visuals);
    }

    [Fact]
    public void Only_what_the_rules_do_not_say_now_is_a_warning()
    {
        var model = M.Model([M.Measure("Total", "SUM ( vendas[valor] )"), M.Measure("Divide", "[Total] / [Total]"), M.Measure("Variavel", "VAR a = 1 RETURN 2")]);
        var effects = new ProposalEffects(new("Vendas.pbix", 1, model, null, null, null));
        Assert.Empty(effects.WarningsOf(Dax("Total", "SUM ( vendas[qtd] )", model)));
        Assert.Empty(effects.WarningsOf(Dax("Divide", "[Total] / [Total] + 1", model))); // it already divides by it
        Assert.Contains("[Outro]", Assert.Single(effects.WarningsOf(Dax("Divide", "[Total] / [Outro]", model))));
        Assert.Equal("Objeto com variável não usada: Variável sem uso: b.", Assert.Single(effects.WarningsOf(Dax("Variavel", "VAR b = 1 RETURN 2", model))));
        Assert.Equal("Grupo de medidas com o mesmo DAX: [Nova], [Total].", Assert.Single(effects.WarningsOf(New("Nova", "SUM ( vendas[valor] )"))));
        Assert.Contains(effects.WarningsOf(New("Nova", "[Total] + 1", format: "", description: "")), w => w == "Medida sem formato: só importa se ela for um número ou uma data.");
    }

    [Fact]
    public void A_warning_about_another_object_says_which()
    {
        var model = M.Model([M.Measure("Total", "SUM ( vendas[valor] )")]);
        var facts = Facts(model, null, Report("Vendas.pbix", Shows("Total", "Resumo", "Cartão")));
        var effects = new ProposalEffects(facts);
        Assert.Equal("Coluna não usada nos relatórios lidos (vendas[valor]): Não aparece em visuais, filtros, DAX, relacionamentos, RLS nem ordenação.",
            Assert.Single(effects.WarningsOf(Dax("Total", "SUM ( vendas[qtd] )", model))));
        Assert.Empty(effects.WarningsOf(New("Nova", "SUM ( vendas[qtd] )"))); // nobody uses a new measure, and that is not news
    }

    /// <summary>A group is about its first measure: when that one leaves, the others are not a new group. One more in it is news.</summary>
    [Fact]
    public void A_group_that_only_lost_a_measure_is_not_a_warning()
    {
        var model = M.Model([.. "ABC".Select(n => M.Measure($"{n}", "SUM ( vendas[valor] )")), M.Measure("D", "SUM ( vendas[qtd] )")]);
        var effects = new ProposalEffects(new("Vendas.pbix", 1, model, null, null, null));
        Assert.Empty(effects.WarningsOf(Dax("A", "MIN ( vendas[valor] )", model)));
        Assert.Equal(["Grupo de medidas com o mesmo DAX: [A], [B], [C], [D]."], effects.WarningsOf(Dax("D", "SUM ( vendas[valor] )", model)));
        Assert.Equal(["Grupo de medidas com o mesmo DAX: [A], [D]."], effects.WarningsOf(Dax("A", "SUM ( vendas[qtd] )", model)));
    }

    /// <summary>The window does it again for every proposal after each reading.</summary>
    [Fact]
    public void A_big_model_does_not_take_long()
    {
        var model = M.Model([.. Enumerable.Range(0, 6000).Select(i => M.Measure($"m{i}", $"CALCULATE ( SUM ( vendas[valor] ), FILTER ( vendas, vendas[qtd] > {i} ) ) / [m{Math.Max(0, i - 1)}]"))]);
        var effects = new ProposalEffects(Facts(model, null, Report("Vendas.pbix", [.. Enumerable.Range(0, 300).Select(i => Shows($"m{i}", $"Página {i % 20}", $"Cartão {i}"))])));
        effects.WarningsOf(Dax("m1", "1", model));
        var clock = Stopwatch.StartNew();
        for (var i = 1; i <= 5; i++) { effects.ImpactOf(Dax($"m{i}", "1", model)); effects.WarningsOf(Dax($"m{i}", "1", model)); }
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"{clock.Elapsed}"); // about 2 s; comparing every finding with all the others took more than 40
    }
}
