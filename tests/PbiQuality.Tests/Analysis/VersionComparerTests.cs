using System.Diagnostics;
using PbiQuality.Analysis.Versions;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.PowerQuery;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Analysis;

public class VersionComparerTests
{
    private static readonly Fingerprint Print = Fingerprint.Temporary();

    private static ColumnSnapshot Column(string table, string name, string? tag = null, string type = "Double") =>
        new() { Table = table, Name = name, DataType = type, LineageTag = tag ?? $"c-{name}" };

    private static MeasureSnapshot Measure(string table, string name, string dax, string? tag = null) =>
        new() { Table = table, Name = name, Expression = dax, LineageTag = tag ?? $"m-{name}" };

    private static TableSnapshot Table(string name, ColumnSnapshot[] columns, MeasureSnapshot[]? measures = null, string? tag = null) =>
        new() { Name = name, LineageTag = tag ?? $"t-{name}", Columns = columns, Measures = measures ?? [] };

    private static ModelSnapshot Model(params TableSnapshot[] tables) => new() { DatabaseName = "m", DatabaseId = Guid.NewGuid().ToString(), Tables = tables };

    private static VersionContent Version(ModelSnapshot model, ReportSnapshot? report = null, IReadOnlyList<QuerySnapshot>? queries = null, string? key = null) =>
        new(key ?? Print.KeyId, model, queries ?? [], report ?? new ReportSnapshot { Format = ReportFormat.PbipPbir });

    private static VersionDiff Compare(ModelSnapshot before, ModelSnapshot after) => VersionComparer.Compare(Version(before), Version(after));

    private static ModelSnapshot Sales(string dax = "SUM ( Vendas[Valor] )", string twice = "[Total] * 2") => Model(
        Table("Vendas", [Column("Vendas", "Valor"), Column("Vendas", "Produto")], [Measure("Vendas", "Total", dax), Measure("Vendas", "Dobro", twice)]),
        Table("Produto", [Column("Produto", "Id")]));

    [Fact]
    public void The_same_model_read_twice_has_no_difference() // each opening gives the model another id
    {
        var diff = Compare(Sales(), Sales());
        Assert.True(diff.IsSame);
        Assert.Empty(diff.NotCompared);
    }

    [Fact]
    public void Another_expression_may_change_numbers()
    {
        var change = Assert.Single(Compare(Sales(), Sales("SUM ( Vendas[Valor] ) * 1.1")).Differences);
        Assert.Equal((ChangeImpact.Numbers, ChangeKind.Changed, ComparedObject.Measure, "Total", "Vendas"), (change.Impact, change.Kind, change.Object, change.Name, change.Where));
        Assert.Equal(new PropertyChange("Expressão", "SUM ( Vendas[Valor] )", "SUM ( Vendas[Valor] ) * 1.1", true), Assert.Single(change.Properties));
    }

    [Theory]
    [InlineData("sum(vendas[valor])")]
    [InlineData("SUM ( 'Vendas'[Valor] )")]
    [InlineData("\nSUM (\n    Vendas[Valor] // comentário\n)")]
    public void Only_formatted_is_said_to_mean_the_same(string dax)
    {
        var change = Assert.Single(Compare(Sales(), Sales(dax)).Differences);
        Assert.Equal((ChangeImpact.Organization, ChangeKind.FormattingOnly), (change.Impact, change.Kind));
    }

    [Theory]
    [InlineData("\"a\"", "\"A\"")]
    [InlineData("1", "2")]
    [InlineData("[Total] + 1", "[Dobro] + 1")]
    [InlineData("VAR Vendas = 1 RETURN Vendas", "VAR Vendas = 2 RETURN Vendas")]
    public void What_changes_the_meaning_is_not_formatting(string before, string after) =>
        Assert.Equal(ChangeImpact.Numbers, Assert.Single(Compare(Sales(before), Sales(after)).Differences).Impact);

    [Fact]
    public void Renaming_a_measure_is_one_difference()
    {
        var after = Model(
            Table("Vendas", [Column("Vendas", "Valor"), Column("Vendas", "Produto")],
                [Measure("Vendas", "Receita", "SUM ( Vendas[Valor] )", "m-Total"), Measure("Vendas", "Dobro", "[Receita] * 2")]),
            Table("Produto", [Column("Produto", "Id")]));
        var diff = Compare(Sales(), after);
        var change = Assert.Single(diff.Differences);
        Assert.Equal((ChangeKind.Renamed, "Total", "Receita"), (change.Kind, change.OldName, change.Name));
        Assert.Equal(1, diff.UpdatedByRename);
    }

    /// <summary>Columns, measures, relationships, roles, sorting and visuals follow the table: only its name changed.</summary>
    [Fact]
    public void Renaming_a_table_and_a_column_is_one_difference_each()
    {
        static (ModelSnapshot, ReportSnapshot) At(string table, string column)
        {
            var model = Sales() with
            {
                Tables = [
                    Table(table, [Column(table, column, "c-v") with { SortByColumn = "Produto" }, Column(table, "Produto")],
                        [Measure(table, "Total", $"SUM ( '{table}'[{column}] )"), Measure(table, "Linhas", $"COUNTROWS ( '{table}' )")], "t-v") with
                        { Hierarchies = [new HierarchySnapshot { Table = table, Name = "H", LevelColumns = [column, "Produto"] }] },
                    Table("Produto", [Column("Produto", "Id"), Column("Produto", "Nome") with { Kind = ColumnKind.Calculated, Expression = $"SUMX ( RELATEDTABLE ( '{table}' ), '{table}'[{column}] )" }])],
                Relationships = [new() { Name = Guid.NewGuid().ToString(), FromTable = table, FromColumn = "Produto", ToTable = "Produto", ToColumn = "Id", FromCardinality = "Many", ToCardinality = "One", CrossFilteringBehavior = "OneDirection" }],
                Roles = [new() { Name = "Filial", TablePermissions = [new(table, $"[{column}] > 0") { HiddenColumns = ["Produto"] }] }],
            };
            var field = new FieldRef(table, column, FieldKind.Column);
            return (model, new ReportSnapshot
            {
                Format = ReportFormat.PbipPbir,
                Pages = [new PageSnapshot("p", "P") { Filters = [new("seleção", [field], "x")], Visuals = [new("v", "Cartão", null) { Fields = [new("Valores", field, "Soma")] }] }],
            });
        }
        var ((m1, r1), (m2, r2)) = (At("Vendas", "Valor"), At("fato vendas", "Valor líquido"));
        var diff = VersionComparer.Compare(Version(m1, r1), Version(m2, r2));
        Assert.Equal(["Valor → Valor líquido", "Vendas → fato vendas"], diff.Differences.Select(d => $"{d.OldName} → {d.Name}"));
        Assert.All(diff.Differences, d => Assert.Equal((ChangeKind.Renamed, ChangeImpact.Organization), (d.Kind, d.Impact)));
        Assert.True(diff.UpdatedByRename >= 4);
    }

    [Fact]
    public void An_id_copied_with_its_object_falls_back_to_the_name()
    {
        var before = Model(Table("T", [], [Measure("T", "A", "1", "x"), Measure("T", "B", "2", "x")]));
        var after = Model(Table("T", [], [Measure("T", "B", "2", "x"), Measure("T", "A", "1", "x")]));
        Assert.True(Compare(before, after).IsSame);
    }

    [Fact]
    public void Taking_the_name_of_a_removed_one_is_not_a_change_of_it()
    {
        var before = Model(Table("T", [], [Measure("T", "A", "1"), Measure("T", "B", "2")]));
        var after = Model(Table("T", [], [Measure("T", "A", "2", "m-B")]));
        Assert.Equal([(ChangeKind.Removed, "A", null), (ChangeKind.Renamed, "A", "B")], Compare(before, after).Differences.Select(d => (d.Kind, d.Name, d.OldName)));
    }

    /// <summary>The files of a project do not say the type of what is calculated.</summary>
    [Fact]
    public void An_unknown_type_is_not_a_change()
    {
        ModelSnapshot At(string type) => Model(Table("T", [Column("T", "c", type: type) with { Kind = ColumnKind.Calculated, Expression = "1" }], [Measure("T", "m", "1") with { DataType = type }]));
        Assert.True(Compare(At("Double"), At("Unknown")).IsSame);
        Assert.True(Compare(At("Unknown"), At("Double")).IsSame);
        Assert.Equal(ChangeImpact.Numbers, Assert.Single(Compare(At("Double"), At("Int64")).Differences).Impact);
    }

    [Fact]
    public void Relationships_are_known_by_their_columns()
    {
        RelationshipSnapshot R(bool active = true, string direction = "OneDirection") => new()
        {
            Name = Guid.NewGuid().ToString(), FromTable = "Vendas", FromColumn = "Produto", ToTable = "Produto", ToColumn = "Id",
            FromCardinality = "Many", ToCardinality = "One", CrossFilteringBehavior = direction, IsActive = active,
        };
        Assert.True(Compare(Sales() with { Relationships = [R()] }, Sales() with { Relationships = [R()] }).IsSame);
        var change = Assert.Single(Compare(Sales() with { Relationships = [R()] }, Sales() with { Relationships = [R(false, "BothDirections")] }).Differences);
        Assert.Equal((ChangeImpact.Numbers, "Vendas[Produto] → Produto[Id]"), (change.Impact, change.Name));
        Assert.Equal(["Ativo", "Direção do filtro"], change.Properties.Select(p => p.Name));
        Assert.Equal(ChangeKind.Removed, Assert.Single(Compare(Sales() with { Relationships = [R()] }, Sales()).Differences).Kind);
    }

    [Fact]
    public void A_role_filter_may_change_numbers()
    {
        ModelSnapshot At(string? dax) => Sales() with { Roles = [new RoleSnapshot { Name = "Filial", TablePermissions = dax is null ? [] : [new("Vendas", dax)] }] };
        Assert.Equal(ChangeImpact.Numbers, Assert.Single(Compare(At("[Valor] > 0"), At("[Valor] > 1")).Differences).Impact);
        Assert.Equal(ChangeImpact.Numbers, Assert.Single(Compare(At("[Valor] > 0"), At(null)).Differences).Impact);
        Assert.Equal(ChangeKind.FormattingOnly, Assert.Single(Compare(At("[Valor] > 0"), At("[Valor]>0")).Differences).Kind);
    }

    [Fact]
    public void Description_format_and_folder_are_organization()
    {
        var after = Model(Table("Vendas", [Column("Vendas", "Valor") with { IsHidden = true }, Column("Vendas", "Produto")],
            [Measure("Vendas", "Total", "SUM ( Vendas[Valor] )") with { Description = "Soma", FormatString = "#,0", DisplayFolder = "Base" }, Measure("Vendas", "Dobro", "[Total] * 2")]),
            Table("Produto", [Column("Produto", "Id")]));
        var changes = Compare(Sales(), after).Differences;
        Assert.Equal(2, changes.Count);
        Assert.All(changes, c => Assert.Equal((ChangeImpact.Organization, ChangeKind.Changed), (c.Impact, c.Kind)));
        Assert.Equal(["Formato", "Pasta", "Descrição"], changes[0].Properties.Select(p => p.Name));
    }

    [Fact]
    public void The_hidden_date_tables_are_one_option_of_the_model()
    {
        var date = Table("LocalDateTable_1", [Column("LocalDateTable_1", "Date")]) with { Kind = TableKind.AutoDate };
        var change = Assert.Single(Compare(Sales(), Sales() with { AutoDateTimeEnabled = true, Tables = [.. Sales().Tables, date] }).Differences);
        Assert.Equal(ComparedObject.Model, change.Object);
    }

    private static ReportSnapshot Report(params VisualSnapshot[] visuals) => new() { Format = ReportFormat.PbipPbir, Pages = [new PageSnapshot("p1", "Resumo") { Visuals = visuals }] };
    private static VisualSnapshot Card(string measure = "Total") => new("v1", "Cartão", "Receita") { Fields = [new("Valores", new FieldRef("Vendas", measure, FieldKind.Measure))], Position = "0,0,0,1,1", Look = "a" };

    private static ModelSnapshot WithoutTotal() =>
        Model(Table("Vendas", [Column("Vendas", "Valor"), Column("Vendas", "Produto")], [Measure("Vendas", "Dobro", "2")]), Table("Produto", [Column("Produto", "Id")]));

    [Fact]
    public void Removing_what_a_visual_still_uses_breaks_it()
    {
        var change = Assert.Single(VersionComparer.Compare(Version(Sales(twice: "2"), Report(Card())), Version(WithoutTotal(), Report(Card()))).Differences);
        Assert.Equal((ChangeImpact.Visuals, ChangeKind.Removed, "Total"), (change.Impact, change.Kind, change.Name));
        Assert.Equal(["Resumo › Receita (Cartão)"], change.BrokenVisuals);

        // Removed from the visual too: nothing breaks.
        var clean = VersionComparer.Compare(Version(Sales(twice: "2"), Report(Card())), Version(WithoutTotal(), Report(Card("Dobro")))).Differences;
        Assert.DoesNotContain(clean, d => d.BrokenVisuals.Count > 0);
    }

    [Fact]
    public void Removing_what_a_formula_still_uses_may_change_numbers()
    {
        var after = Model(Table("Vendas", [Column("Vendas", "Produto")], [Measure("Vendas", "Total", "SUM ( Vendas[Valor] )"), Measure("Vendas", "Dobro", "[Total] * 2")]));
        var changes = Compare(Sales(), after).Differences;
        Assert.Equal([("Valor", ChangeImpact.Numbers), ("Produto", ChangeImpact.Structure)], changes.Select(c => (c.Name, c.Impact)));
        Assert.Equal(["medida Total"], changes[0].BrokenFormulas);
    }

    /// <summary>The text is the same, and each name in it is now of the other measure.</summary>
    [Fact]
    public void Two_names_that_change_places_change_the_formulas_that_use_them()
    {
        ModelSnapshot At(string a, string b) => Model(Table("T", [], [Measure("T", a, "1", "1"), Measure("T", b, "2", "2"), Measure("T", "C", "[A] - [B]")]));
        var changes = Compare(At("A", "B"), At("B", "A")).Differences;
        Assert.Equal((ChangeImpact.Numbers, "C"), (changes[0].Impact, changes[0].Name));
        Assert.Contains("outros objetos", changes[0].Properties[0].Name);
        Assert.Equal(3, changes.Count);
    }

    [Fact]
    public void A_name_given_to_a_new_measure_changes_who_uses_it()
    {
        var before = Model(Table("T", [], [Measure("T", "A", "1", "1"), Measure("T", "X", "[A]")]));
        var after = Model(Table("T", [], [Measure("T", "Antiga", "1", "1"), Measure("T", "A", "5", "3"), Measure("T", "X", "[A]")]));
        Assert.Contains(Compare(before, after).Differences, d => d.Name == "X" && d.Impact == ChangeImpact.Numbers);
    }

    [Fact]
    public void A_measure_that_starts_to_fail_is_told_only_between_readings_of_the_Desktop()
    {
        ModelSnapshot At(string? error, ModelSource source) => Model(Table("T", [], [Measure("T", "A", "1") with { ErrorMessage = error }])) with { Source = source };
        Assert.Equal(ChangeImpact.Numbers, Assert.Single(Compare(At(null, ModelSource.Desktop), At("erro", ModelSource.Desktop)).Differences).Impact);
        Assert.True(Compare(At(null, ModelSource.ProjectFiles), At("erro", ModelSource.Desktop)).IsSame);
    }

    [Fact]
    public void Sorting_by_another_field_and_another_label_are_told()
    {
        var other = Card() with { SortFields = [new FieldRef("Vendas", "Valor", FieldKind.Column)], Fields = [Card().Fields[0] with { Label = "Faturamento" }] };
        var change = Assert.Single(VersionComparer.Compare(Version(Sales(), Report(Card())), Version(Sales(), Report(other))).Differences);
        Assert.Equal(["Nome exibido dos campos", "Ordenação dos dados"], change.Properties.Select(p => p.Name));
    }

    [Fact]
    public void Filters_of_the_same_field_may_change_places()
    {
        FilterSnapshot F(string values) => new("seleção", [new FieldRef("Vendas", "Produto", FieldKind.Column)], values);
        ReportSnapshot At(params FilterSnapshot[] filters) => new() { Format = ReportFormat.PbipPbir, Filters = filters };
        Assert.True(VersionComparer.Compare(Version(Sales(), At(F("1"), F("2"))), Version(Sales(), At(F("2"), F("1")))).IsSame);
        Assert.Equal(["Filtro alterado: Vendas[Produto] (seleção)"], Assert.Single(VersionComparer.Compare(Version(Sales(), At(F("1"), F("2"))), Version(Sales(), At(F("2"), F("3")))).Differences).Properties.Select(p => p.Name));
    }

    [Fact]
    public void A_renamed_step_is_not_removed_and_new()
    {
        var before = Version(Sales(), queries: Queries("let Fonte = Csv.Document(\"x\"), Filtro = Table.SelectRows(Fonte, each [a] = 1) in Filtro"));
        var after = Version(Sales(), queries: Queries("let Fonte = Csv.Document(\"x\"), #\"Só o ano\" = Table.SelectRows(#\"Fonte\", each [a] = 1) in #\"Só o ano\""));
        Assert.Equal(["Etapa renomeada: Filtro → Só o ano"], Assert.Single(VersionComparer.Compare(before, after).Differences).Properties.Select(p => p.Name));
    }

    [Fact]
    public void Removing_a_table_tells_the_visuals_that_use_its_columns()
    {
        var card = Card() with { Fields = [new("Valores", new FieldRef("Produto", "Id", FieldKind.Column))] };
        var change = Assert.Single(VersionComparer.Compare(Version(Sales(), Report(card)), Version(Model(Sales().Tables[0]), Report(card))).Differences);
        Assert.Equal((ChangeImpact.Visuals, ComparedObject.Table), (change.Impact, change.Object));
        Assert.Single(change.BrokenVisuals);
    }

    [Fact]
    public void Moved_and_painted_visuals_are_one_line_of_the_page()
    {
        VisualSnapshot[] At(string position, string look) => Enumerable.Range(0, 3).Select(i => Card() with { Id = $"v{i}", Position = position, Look = look }).ToArray();
        var change = Assert.Single(VersionComparer.Compare(Version(Sales(), Report(At("0,0,0,1,1", "a"))), Version(Sales(), Report(At("5,0,0,1,1", "b")))).Differences);
        Assert.Equal((ChangeImpact.Organization, ComparedObject.Page), (change.Impact, change.Object));
        Assert.Equal(["Posição ou tamanho de 3 visuais", "Formatação de 3 visuais"], change.Properties.Select(p => p.Name));
    }

    [Fact]
    public void Filters_may_change_numbers_and_their_values_are_not_told()
    {
        FilterSnapshot F(string values, string column = "Produto") => new("seleção", [new FieldRef("Vendas", column, FieldKind.Column)], values);
        ReportSnapshot At(params FilterSnapshot[] filters) => new() { Format = ReportFormat.PbipPbir, Filters = filters, Pages = [new PageSnapshot("p1", "Resumo") { Filters = filters }] };
        var changes = VersionComparer.Compare(Version(Sales(), At(F("1"))), Version(Sales(), At(F("2"), F("3", "Valor")))).Differences;
        Assert.Equal([ComparedObject.ReportFilter, ComparedObject.Page], changes.Select(c => c.Object));
        Assert.All(changes, c =>
        {
            Assert.Equal(ChangeImpact.Numbers, c.Impact);
            Assert.Equal(["Filtro alterado: Vendas[Produto] (seleção)", "Filtro novo: Vendas[Valor] (seleção)"], c.Properties.Select(p => p.Name));
        });
    }

    [Fact]
    public void A_new_page_in_the_middle_does_not_move_the_others()
    {
        ReportSnapshot At(params string[] ids) => new() { Format = ReportFormat.PbipPbir, Pages = ids.Select(i => new PageSnapshot(i, i)).ToList() };
        Assert.Equal(ChangeKind.New, Assert.Single(VersionComparer.Compare(Version(Sales(), At("a", "b")), Version(Sales(), At("a", "c", "b"))).Differences).Kind);
        Assert.Equal("Ordem das páginas", Assert.Single(VersionComparer.Compare(Version(Sales(), At("a", "b")), Version(Sales(), At("b", "a"))).Differences).Properties[0].Name);
    }

    private static List<QuerySnapshot> Queries(string m, Fingerprint? print = null) =>
        QuerySetReader.Read([new QueryText("Vendas", m) { IsLoaded = true, LineageTag = "t-Vendas" }, new QueryText("pasta", "\"C:\\dados\" meta [IsParameterQuery=true]")], print ?? Print).Select(QuerySnapshot.Of).ToList();

    [Fact]
    public void A_query_tells_which_steps_changed()
    {
        var before = Version(Sales(), queries: Queries("let Fonte = Csv.Document(\"x\"), Filtro = Table.SelectRows(Fonte, each [a] = 1) in Filtro"));
        var after = Version(Sales(), queries: Queries("let Fonte = Csv.Document(\"x\"), Filtro = Table.SelectRows(Fonte, each [a] = 2), Fim = Filtro in Fim"));
        var change = Assert.Single(VersionComparer.Compare(before, after).Differences);
        Assert.Equal((ChangeImpact.Numbers, ComparedObject.Query, "Vendas"), (change.Impact, change.Object, change.Name));
        Assert.Equal(["Etapa alterada: Filtro", "Etapa nova: Fim"], change.Properties.Select(p => p.Name));
    }

    [Fact]
    public void Fingerprints_of_another_computer_are_not_compared()
    {
        var other = Fingerprint.Temporary();
        var before = Version(Sales(), Report(Card()), Queries("let a = 1 in a"));
        var after = Version(Sales(), Report(Card() with { Look = "b" }), Queries("let a = 2 in a", other), other.KeyId);
        var diff = VersionComparer.Compare(before, after);
        Assert.True(diff.IsSame);
        Assert.Equal(2, diff.NotCompared.Count);
    }

    [Fact]
    public void What_was_not_read_is_said_and_not_shown_as_removed()
    {
        var diff = VersionComparer.Compare(Version(Sales(), Report(Card()), Queries("1")), new VersionContent(Print.KeyId, Sales(), null, null));
        Assert.True(diff.IsSame);
        Assert.Equal(2, diff.NotCompared.Count);
    }

    [Fact]
    public void Worst_first()
    {
        var after = Model(
            Table("Vendas", [Column("Vendas", "Valor") with { Description = "d" }, Column("Vendas", "Produto"), Column("Vendas", "Nova")], [Measure("Vendas", "Dobro", "3")]),
            Table("Produto", [Column("Produto", "Id")]));
        Assert.Equal([ChangeImpact.Numbers, ChangeImpact.Visuals, ChangeImpact.Structure, ChangeImpact.Organization],
            VersionComparer.Compare(Version(Sales(), Report(Card())), Version(after, Report(Card()))).Differences.Select(d => d.Impact));
    }

    [Fact]
    public void A_large_model_is_compared_in_little_time() // well under a second; the limit has room for a busy computer
    {
        static ModelSnapshot Large(string suffix) => Model(Enumerable.Range(0, 100).Select(t => Table($"T{t}",
            Enumerable.Range(0, 50).Select(c => Column($"T{t}", $"C{t}_{c}")).ToArray(),
            Enumerable.Range(0, 20).Select(m => Measure($"T{t}", $"M{t}_{m}", $"CALCULATE ( SUM ( T{t}[C{t}_{m}] ), T{t}[C{t}_1] = 1 ) {suffix}")).ToArray())).ToArray());
        VersionComparer.Compare(Version(Large("")), Version(Large("")));
        var (a, b) = (Version(Large("")), Version(Large("+ 1")));
        var clock = Stopwatch.StartNew();
        Assert.Equal(2000, VersionComparer.Compare(a, b).Differences.Count);
        Assert.True(clock.ElapsedMilliseconds < 5000, $"{clock.ElapsedMilliseconds} ms");
    }
}
