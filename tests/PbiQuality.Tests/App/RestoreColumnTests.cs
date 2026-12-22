using System.Text.Json;
using System.Text.Json.Serialization;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class RestoreColumnTests
{
    private static readonly ModelChange Hidden = new("vendas", "ano", "false", "true", ModelProperty.ColumnIsHidden);
    private static readonly ModelChange Summary = new("vendas", "ano", "Sum", "None", ModelProperty.ColumnSummarizeBy);
    private static readonly ModelChange Text = new("vendas", "ano", "", "Ano", ModelProperty.ColumnDescription);
    private static readonly ModelChange Folder = new("vendas", "Total", "", @"Vendas\YTD", ModelProperty.MeasureDisplayFolder);
    private static readonly ModelChange ColumnFormat = new("vendas", "ano", "", "0", ModelProperty.ColumnFormatString);
    private static readonly ModelChange TableText = new("vendas", "", "", "Vendas do mês", ModelProperty.TableDescription);

    private static ModelBackup Backup(params ModelChange[] changes) => new("v", "s", "id", new DateTime(2026, 12, 22), "1.6.0", changes);

    private static ModelSnapshot Model(ColumnSnapshot column, string? description = "Vendas do mês", TableKind kind = TableKind.Query) => new()
    {
        DatabaseName = "db", DatabaseId = "id",
        Tables = [new TableSnapshot { Name = "vendas", Kind = kind, Description = description, Columns = [column] }],
    };

    private static ColumnSnapshot Written => M.Col("vendas", "ano", hidden: true, summarize: "None", description: "Ano");

    [Fact]
    public void A_backup_with_columns_and_tables_reads_back()
    {
        var json = JsonSerializer.Serialize(Backup(Hidden, Summary, Text, TableText, Folder, ColumnFormat), JsonFiles.Options);
        Assert.Equal([Hidden, Summary, Text, TableText, Folder, ColumnFormat], BackupReader.Parse(json).Changes);
    }

    // As version 1.5.1 read them.
    private enum OldProperty { Expression, FormatString, Description }
    private sealed record OldChange(string Table, string Name, string Before, string After, OldProperty Property = OldProperty.Expression);
    private sealed record OldBackup(string File, IReadOnlyList<OldChange> Changes);
    private static readonly JsonSerializerOptions OldOptions = new() { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public void Version_1_5_1_refuses_a_backup_with_columns_and_still_reads_one_of_measures()
    {
        var measure = new ModelChange("vendas", "ano", "", "x", ModelProperty.Description);
        Assert.Equal(new OldChange("vendas", "ano", "", "x", OldProperty.Description),
            Assert.Single(JsonSerializer.Deserialize<OldBackup>(JsonSerializer.Serialize(Backup(measure), JsonFiles.Options), OldOptions)!.Changes));
        foreach (var change in new[] { Hidden, Summary, Text, TableText }) // one is enough to refuse the file whole
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<OldBackup>(JsonSerializer.Serialize(Backup(measure, change), JsonFiles.Options), OldOptions));
    }

    // As version 1.6.0 read them.
    private enum Property160 { Expression, FormatString, Description, ColumnIsHidden, ColumnSummarizeBy, ColumnDescription, TableDescription }
    private sealed record Change160(string Table, string Name, string Before, string After, Property160 Property = Property160.Expression);
    private sealed record Backup160(string File, IReadOnlyList<Change160> Changes);

    [Fact]
    public void Version_1_6_0_refuses_a_backup_with_folders_or_column_formats_and_still_reads_the_others()
    {
        Assert.Equal(4, JsonSerializer.Deserialize<Backup160>(JsonSerializer.Serialize(Backup(Hidden, Summary, Text, TableText), JsonFiles.Options), OldOptions)!.Changes.Count);
        foreach (var change in new[] { Folder, ColumnFormat })
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Backup160>(JsonSerializer.Serialize(Backup(Hidden, change), JsonFiles.Options), OldOptions));
    }

    [Theory]
    [InlineData(ModelProperty.MeasureDisplayFolder, "", "A", "Pasta gravada em 1 medida", "Pasta desfeita em 1 medida", "Desfazer pastas")]
    [InlineData(ModelProperty.MeasureDisplayFolder, "A", "B", "Pasta trocada em 1 medida", "Pasta desfeita em 1 medida", "Desfazer pastas")]
    [InlineData(ModelProperty.MeasureDisplayFolder, "A", "", "1 medida fora de pasta", "Pasta desfeita em 1 medida", "Desfazer pastas")]
    [InlineData(ModelProperty.ColumnFormatString, "", "0", "Formato gravado em 1 coluna", "Formato removido de 1 coluna", "Desfazer formatos das colunas")]
    [InlineData(ModelProperty.ColumnFormatString, "0", "#,0", "Formato trocado em 1 coluna", "Formato desfeito em 1 coluna", "Desfazer formatos das colunas")]
    public void Folders_and_column_formats_have_their_own_notice(ModelProperty property, string before, string after, string written, string undone, string undo)
    {
        var change = new ModelChange("t", "x", before, after, property);
        var notice = Notice(WriteKind.Write, property, [change]);
        Assert.Equal((written, undo), (notice.Title, notice.UndoText));
        Assert.Equal(undone, Notice(WriteKind.Undo, property, [change.Reverse()]).Title);
    }

    [Fact]
    public void Every_property_that_is_written_has_its_name_and_its_page()
    {
        foreach (var property in Enum.GetValues<ModelProperty>().Where(p => p != ModelProperty.Expression))
        {
            Assert.Equal(ChangeText.IsDescription(property), ChangeText.Property(property) == "Descrição");
            Assert.NotEmpty(Notice(WriteKind.Write, property, [new("t", "x", "", "y", property)]).UndoText);
            Assert.Equal(ModelChange.KindOf(property) == ModelObjectKind.Measure ? WritePage.Measures : WritePage.Structure, WritePages.Of(property));
        }
        Assert.Equal("(sem pasta)", ChangeText.Value(ModelProperty.MeasureDisplayFolder, ""));
    }

    [Theory]
    [InlineData("ano", "false", "talvez", "ColumnIsHidden")]
    [InlineData("ano", "Soma", "None", "ColumnSummarizeBy")]
    [InlineData("ano", "", "x", "TableDescription")]
    [InlineData("", "", "x", "ColumnDescription")]
    public void A_value_or_object_out_of_place_refuses_the_file(string name, string before, string after, string property) =>
        Assert.Throws<BackupFileException>(() => BackupReader.Parse($$"""
            { "CreatedAt": "2026-12-22T01:00:00", "Changes": [ { "Table": "vendas", "Name": "{{name}}", "Before": "{{before}}", "After": "{{after}}", "Property": "{{property}}" } ] }
            """));

    [Fact]
    public void A_field_of_a_later_version_refuses_the_file()
    {
        var json = JsonSerializer.Serialize(Backup(Hidden), JsonFiles.Options);
        Assert.Throws<BackupFileException>(() => BackupReader.Parse(json.Replace("\"Table\":", "\"Operation\": \"Delete\", \"Table\":")));
        // Only what the change is made of goes to the file.
        using var saved = JsonDocument.Parse(json);
        Assert.Equal(["Table", "Name", "Before", "After", "Property"], saved.RootElement.GetProperty("Changes")[0].EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(WriteKind.Write, false)]
    [InlineData(WriteKind.Undo, true)]
    [InlineData(WriteKind.Restore, true)]
    public void Only_the_backup_of_an_undo_or_a_restore_holds_the_way_back(WriteKind? kind, bool opens)
    {
        foreach (var change in new[] { Hidden, Summary })
        {
            var json = JsonSerializer.Serialize(Backup(change.Reverse()) with { Kind = kind }, JsonFiles.Options);
            if (opens) Assert.Equal(change.Reverse(), Assert.Single(BackupReader.Parse(json).Changes));
            else Assert.Throws<BackupFileException>(() => BackupReader.Parse(json));
        }
    }

    private static RestoreState[] States(ModelSnapshot model) => RestorePlanner.Plan(Backup(Hidden, Summary, Text, TableText), model).Select(i => i.State).ToArray();

    [Fact]
    public void Columns_and_tables_are_compared_with_the_open_model()
    {
        var plan = RestorePlanner.Plan(Backup(Hidden, Summary, Text, TableText), Model(Written));
        Assert.All(plan, i => Assert.Equal(RestoreState.AsWritten, i.State));
        Assert.Equal([Hidden.Reverse(), Summary.Reverse(), Text.Reverse(), TableText.Reverse()], plan.Select(i => i.ToChange()));

        Assert.Equal([RestoreState.AlreadyThere, RestoreState.Changed, RestoreState.Changed, RestoreState.AlreadyThere],
            States(Model(M.Col("vendas", "ano", summarize: "Count", description: "Outra"), description: null)));
        Assert.Equal([RestoreState.Missing, RestoreState.Missing, RestoreState.Missing, RestoreState.AsWritten],
            States(Model(M.Col("vendas", "ano da venda"))));
        Assert.All(States(Model(Written, kind: TableKind.FieldParameter)), s => Assert.Equal(RestoreState.Protected, s));
    }

    [Fact]
    public void The_page_says_the_object_the_property_and_readable_values()
    {
        var rows = RestorePlanner.Plan(Backup(Hidden, Summary, Text, TableText), Model(Written)).Select(i => new RestoreRow(i, () => { })).ToList();
        Assert.Equal(["vendas[ano]", "vendas[ano]", "vendas[ano]", "vendas"], rows.Select(r => r.Reference));
        Assert.Equal(["Coluna · Visibilidade", "Coluna · Resumo", "Coluna · Descrição", "Tabela · Descrição"], rows.Select(r => r.Caption));
        Assert.Equal([("Oculta", "Visível"), ("Não resumir", "Soma"), ("Ano", "(sem descrição)"), ("Vendas do mês", "(sem descrição)")],
            rows.Select(r => (r.CurrentText, r.NewText)));
        Assert.StartsWith("vendas[ano], coluna, Visibilidade, atual Oculta, no backup Visível.", rows[0].AccessibleName);
        Assert.StartsWith("vendas, tabela, Descrição, ", rows[3].AccessibleName);
    }

    [Fact]
    public void A_protected_table_is_told_apart_from_a_column_in_it()
    {
        var rows = RestorePlanner.Plan(Backup(Hidden, TableText), Model(Written, kind: TableKind.CalculationGroup)).Select(i => new RestoreRow(i, () => { })).ToList();
        Assert.Equal(["Agora é de uma tabela que o próprio Power BI mantém, e a ferramenta não a altera.", "Agora o próprio Power BI mantém esta tabela, e a ferramenta não a altera."],
            rows.Select(r => r.StateText));
        Assert.All(rows, r => Assert.False(r.CanSelect));
    }

    private static WriteNotice Notice(WriteKind kind, ModelProperty property, IReadOnlyList<ModelChange> changes, params SkippedChange[] skipped) =>
        new(new WriteBatch("id", changes, skipped, "b.json", kind), property, () => true, _ => Task.CompletedTask);

    [Fact]
    public void Each_result_names_the_property_and_the_object()
    {
        string Title(WriteKind kind, params ModelChange[] c) => Notice(kind, c[0].Property, c).Title;
        Assert.Equal(["1 coluna ocultada", "2 colunas ocultadas", "Não resumir gravado em 1 coluna", "Descrição gravada em 1 coluna", "Descrição gravada em 1 tabela"],
            new[] { Title(WriteKind.Write, Hidden), Title(WriteKind.Write, Hidden, Hidden with { Name = "mes" }), Title(WriteKind.Write, Summary), Title(WriteKind.Write, Text), Title(WriteKind.Write, TableText) });
        Assert.Equal(["Visibilidade desfeita em 1 coluna", "Resumo desfeito em 1 coluna", "Descrição desfeita em 1 tabela"],
            new[] { Title(WriteKind.Undo, Hidden.Reverse()), Title(WriteKind.Undo, Summary.Reverse()), Title(WriteKind.Undo, TableText.Reverse()) });
        Assert.Equal(["Visibilidade restaurada do backup em 1 coluna", "Resumo restaurado do backup em 1 coluna"], new[] { Title(WriteKind.Restore, Hidden.Reverse()), Title(WriteKind.Restore, Summary.Reverse()) });

        var none = Notice(WriteKind.Write, ModelProperty.ColumnIsHidden, [], new SkippedChange(Hidden, SkipReason.Protected), new SkippedChange(Hidden, SkipReason.ChangedSinceRead));
        Assert.Equal("Nenhuma coluna foi ocultada", none.Title);
        Assert.StartsWith("1 coluna foi pulada porque a visibilidade dela mudou no Power BI desde a leitura. 1 coluna foi pulada porque o próprio Power BI mantém a tabela.", none.Message);
        Assert.Equal("Nenhum resumo foi restaurado", Notice(WriteKind.Restore, ModelProperty.ColumnSummarizeBy, []).Title);
    }

    [Fact]
    public void The_question_before_undoing_says_the_value_that_comes_back()
    {
        var hidden = DetailsConfirmation.ForUndo([Hidden.Reverse()], ModelProperty.ColumnIsHidden, kept: 2, "b");
        Assert.Equal(("Desfazer a visibilidade gravada em 1 coluna?", "Desfazer em 1 coluna"), (hidden.Title, hidden.Primary));
        Assert.Equal("vendas[ano]: volta a ficar visível\n\nNada mais muda no modelo.\n\n2 colunas ficam como estão porque mudaram no Power BI depois da gravação.\n\nAntes, a visibilidade atual é salva em:\nb", hidden.Message);
        Assert.Contains("vendas[ano]: volta para Soma", DetailsConfirmation.ForUndo([Summary.Reverse()], ModelProperty.ColumnSummarizeBy, 0, "b").Message);
        Assert.Contains("vendas (tabela): volta a ficar sem descrição", DetailsConfirmation.ForUndo([TableText.Reverse()], ModelProperty.TableDescription, 0, "b").Message);
    }

    [Fact]
    public void The_list_says_what_the_backup_holds()
    {
        static ModelChange Format(string name) => new("t", name, "", "0", ModelProperty.FormatString);
        Assert.Equal("Visibilidade de vendas[ano]", ChangeText.Summarize([Hidden]));
        Assert.Equal("Descrição de vendas", ChangeText.Summarize([TableText]));
        Assert.Equal("Formato de 2 medidas", ChangeText.Summarize([Format("a"), Format("b")]));
        Assert.Equal("Formato de 1 medida; visibilidade de 1 e resumo de 1 coluna; descrição de 1 tabela", ChangeText.Summarize([TableText, Summary, Hidden, Format("a")]));
        Assert.Equal("Visibilidade de 1, resumo de 1 e descrição de 1 coluna", ChangeText.Summarize([Summary, new("vendas", "ano", "", "x", ModelProperty.ColumnDescription), Hidden]));

        static BackupRow Row(int matches, int objects, params ModelChange[] changes) => new(new BackupEntry("p", Backup(changes), BackupOrigin.Unknown), matches, objects);
        Assert.Equal("a coluna existe neste modelo", Row(1, 1, Hidden, Summary).MatchText);
        Assert.Equal("as 2 medidas existem neste modelo", Row(2, 2, Format("a"), Format("b")).MatchText);
        Assert.Equal("os 2 itens existem neste modelo", Row(2, 2, Hidden, TableText).MatchText);
        Assert.Equal("1 de 2 itens existe neste modelo", Row(1, 2, Hidden, TableText).MatchText);
    }
}
