using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class EditSessionTests
{
    private const ModelProperty Format = ModelProperty.FormatString;
    private const ModelProperty Description = ModelProperty.Description;

    private static readonly PowerBiInstance File = new(1, "vendas", @"C:\x\vendas.pbix");

    private static readonly MeasureSnapshot A = M.Measure("a", "1", format: null, description: null);
    private static readonly MeasureSnapshot B = M.Measure("b", "2", format: null, description: null);

    private static EditSession Open(params MeasureSnapshot[] measures)
    {
        var session = new EditSession();
        session.OpenModel(M.Model(measures), File);
        return session;
    }

    private static WriteBatch Batch(params ModelChange[] changes) => new("id", changes, [], "b.json", Kind: WriteKind.Write);

    [Fact]
    public void Draft_keeps_the_value_seen_when_it_was_chosen()
    {
        var session = new EditSession();
        var before = M.Measure("m", "1", format: "0");
        session.SetDraft(before, Format, "#,0");

        var draft = session.Draft(M.Measure("m", "1", format: "0.0"), Format); // changed in Power BI since then

        Assert.Equal(new ValueDraft("#,0", "0"), draft);
    }

    [Fact]
    public void Drafts_of_a_column_a_measure_and_a_table_with_the_same_name_do_not_mix()
    {
        const ModelProperty hidden = ModelProperty.ColumnIsHidden, column = ModelProperty.ColumnDescription, table = ModelProperty.TableDescription;
        static ModelSnapshot Model(string columnName, string description) =>
            M.Model([M.Measure("ano", "1", description: null) with { Table = "vendas" }], extraVendas: [M.Col("vendas", columnName, description: description)]);
        var session = new EditSession();
        session.OpenModel(Model("ano", ""), File);
        session.SetDraft("vendas", "ano", hidden, ModelChange.True, ModelChange.False);
        session.SetDraft("vendas", "ano", column, "Ano da venda", "");
        session.SetDraft("vendas", "", table, "Uma linha por venda", "");
        Assert.Equal("Há alterações ainda não gravadas em 1 coluna e 1 tabela. Fechar agora descarta o que você preencheu.\n\nFechar mesmo assim?", session.CloseQuestion);

        session.OpenModel(Model("ano", "Ano da venda"), File); // somebody wrote the same text in Power BI
        Assert.Null(session.Draft("vendas", "ano", column));
        Assert.Equal(new ValueDraft("true", "false"), session.Draft("vendas", "ano", hidden));

        session.OpenModel(Model("Ano", ""), File); // renamed: the measure [ano] does not take its place
        Assert.Equal(new LostDraft("vendas", "ano", hidden, "true"), Assert.Single(session.LostDrafts));
        session.DismissLostDrafts([ModelObjectKind.Measure]);
        Assert.Contains("1 escolha de item que não existe mais", session.CloseQuestion);
        session.DismissLostDrafts([ModelObjectKind.Column]);
        Assert.Empty(session.LostDrafts);
        Assert.NotNull(session.Draft("vendas", "", table));
    }

    [Fact]
    public void Typing_on_keeps_the_description_it_started_from_and_a_new_format_choice_does_not()
    {
        var session = new EditSession();
        var seen = M.Measure("m", "1", format: "0", description: "antiga");
        session.SetDraft(seen, Description, "nova");
        session.SetDraft(seen, Format, "#,0");

        var changed = seen with { Description = "outra", FormatString = "0.0" }; // in Power BI
        session.SetDraft(changed, Description, "nova!");
        session.SetDraft(changed, Format, "#,0.00");

        Assert.Equal(new ValueDraft("nova!", "antiga"), session.Draft(changed, Description));
        Assert.Equal(new ValueDraft("#,0.00", "0.0"), session.Draft(changed, Format));

        session.SetDraft(changed, Description, "outra"); // what the measure has
        Assert.Null(session.Draft(changed, Description));
        session.SetDraft(changed, Description, "de novo");
        Assert.Equal("outra", session.Draft(changed, Description)!.Before);
    }

    [Fact]
    public void Formats_can_still_be_undone_after_descriptions_are_written()
    {
        var session = Open(A);
        session.AddWrite(Batch(ModelChange.ForFormat(A, "#,0")));
        session.AddWrite(Batch(ModelChange.ForDescription(A, "texto")));
        var after = A with { FormatString = "#,0", Description = "texto" };
        var model = M.Model([after]);
        session.OpenModel(model, File);

        var services = new ModelWriteFlow(model, new PowerBiInstance(1, "p", null), null!, null!, null!);
        var undo = services.UndoChanges(session.LastWrite(Format)!);

        Assert.Equal([new ModelChange("medidas", "a", "#,0", "", Format)], undo); // the description is not touched
        Assert.Null(session.LastWrite(ModelProperty.Expression)); // Formatar DAX shows nothing about it
    }

    [Fact]
    public void A_mixed_batch_is_split_by_property()
    {
        var session = Open(A, B);
        var format = ModelChange.ForFormat(A, "#,0");
        var skipped = new SkippedChange(ModelChange.ForDescription(B, "x"), SkipReason.ChangedSinceRead);

        session.AddWrite(new WriteBatch("id", [format], [skipped], "b.json", Kind: WriteKind.Write));

        Assert.Equal([format], session.LastWrite(Format)!.Changes);
        Assert.Empty(session.LastWrite(Format)!.Skipped);
        Assert.Empty(session.LastWrite(Description)!.Changes);
        Assert.Equal([skipped], session.LastWrite(Description)!.Skipped);
    }

    [Fact]
    public void Drafts_survive_a_reread_and_stop_being_drafts_once_written()
    {
        var session = Open(A, B);
        session.SetDraft(A, Format, "#,0");
        session.SetDraft(A, Description, "linha 1\nlinha 2");
        session.SetDraft(B, Format, "0%");

        session.AddWrite(Batch(ModelChange.ForFormat(A, "#,0")));
        Assert.Null(session.Draft(A, Format)); // even if reading the model again fails
        session.OpenModel(M.Model([A with { FormatString = "#,0", Description = "linha 1\r\nlinha 2" }, B]), File);

        Assert.Null(session.Draft(A, Description)); // the model already has it
        Assert.Equal("0%", session.Draft(B, Format)?.Value);
    }

    [Fact]
    public void A_skipped_measure_keeps_its_draft_and_a_deleted_one_loses_it()
    {
        var session = Open(A, B);
        session.SetDraft(A, Format, "#,0");
        session.SetDraft(B, Format, "#,0");
        session.AddWrite(new WriteBatch("id", [], [new SkippedChange(ModelChange.ForFormat(A, "#,0"), SkipReason.ChangedSinceRead)], "b.json", Kind: WriteKind.Write));
        session.OpenModel(M.Model([A with { FormatString = "0" }]), File);

        Assert.Equal("#,0", session.Draft(A, Format)?.Value);
        session.OpenModel(M.Model([A with { FormatString = "0" }]), File); // still there after another read
        Assert.Equal([new LostDraft("medidas", "b", Format, "#,0")], session.LostDrafts);
        session.DismissLostDrafts([ModelObjectKind.Measure]);
        Assert.Empty(session.LostDrafts);
        Assert.Contains("1 medida.", session.CloseQuestion);
    }

    [Fact]
    public void Drafts_of_another_model_wait_for_it()
    {
        var session = Open(A);
        session.SetDraft(A, Format, "#,0");

        session.OpenModel(M.Model([A]) with { DatabaseId = "outro" }, new PowerBiInstance(2, "outro", @"C:\x\outro.pbix"));
        Assert.Null(session.Draft(A, Format));
        Assert.Contains("em 1 medida (1 em outro arquivo lido nesta sessão).", session.CloseQuestion); // still lost if the window closes

        session.OpenModel(M.Model([A]), File);
        Assert.Equal("#,0", session.Draft(A, Format)?.Value);
    }

    [Fact]
    public void Reopening_the_same_file_keeps_drafts_and_report_but_not_the_undo()
    {
        var session = Open(A, B);
        session.SetDraft(A, Format, "#,0");
        session.AddWrite(Batch(ModelChange.ForFormat(B, "0%")));
        session.KeepReports(M.Model([A]), File, new(["r.pbix"]));

        session.OpenModel(M.Model([A, B]) with { DatabaseId = "novo" }, File with { Port = 9, FilePath = @"c:\X\vendas.pbix" });

        Assert.Equal("#,0", session.Draft(A, Format)?.Value);
        Assert.Equal(["r.pbix"], session.SessionReports!.Added);
        Assert.Null(session.LastWrite(Format));
    }

    [Fact]
    public void Saving_with_another_name_keeps_drafts_report_and_ignored_findings()
    {
        var session = Open(A);
        session.SetDraft(A, Format, "#,0");
        session.KeepReports(M.Model([A]), File, new(["r.pbix"]));
        session.KeepIgnores([new("DOC002", new ObjectRef("Measure", "medidas", "a"), "motivo", DateTime.Now)]);

        session.OpenModel(M.Model([A]), File with { FileName = "vendas 2026" }); // same model, the path is of the old file

        Assert.Equal("#,0", session.Draft(A, Format)?.Value);
        Assert.Equal(["r.pbix"], session.SessionReports!.Added);
        Assert.Single(session.SessionIgnores);
    }

    [Fact]
    public void Without_a_file_path_models_are_told_apart_by_database()
    {
        var unsaved = new PowerBiInstance(1, null, null);
        var session = new EditSession();
        session.OpenModel(M.Model([A]), unsaved);
        session.SetDraft(A, Format, "#,0");

        session.OpenModel(M.Model([A]) with { DatabaseId = "outro" }, unsaved);

        Assert.Null(session.Draft(A, Format));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("#,0")] // what the measure already has
    public void Nothing_to_write_is_not_a_draft(string? value)
    {
        var m = A with { FormatString = "#,0" };
        var session = Open(m);
        session.SetDraft(m, Format, "0%");
        Assert.NotNull(session.CloseQuestion);

        session.SetDraft(m, Format, value);

        Assert.Null(session.Draft(m, Format));
        Assert.Null(session.CloseQuestion);
    }

    [Fact]
    public void The_close_question_counts_measures_not_properties()
    {
        var session = Open(A, B);
        session.SetDraft(A, Format, "#,0");
        session.SetDraft(A, Description, "texto");
        Assert.Contains("em 1 medida.", session.CloseQuestion);
        session.SetDraft(B, Format, "#,0");
        Assert.Contains("em 2 medidas.", session.CloseQuestion);
    }
}
