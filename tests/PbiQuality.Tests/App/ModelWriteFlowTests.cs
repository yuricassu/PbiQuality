using System.IO;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class ModelWriteFlowTests
{
    private static readonly WriteConfirmation Question = new("Gravar?", "texto", "Gravar");
    private static readonly ModelChange Change = new("medidas", "m", "", "#,0", ModelProperty.FormatString);

    /// <summary>Records the order of the steps; each one can be held or made to fail.</summary>
    private sealed class Steps : IModelService, IBackupStore, IConfirmationService
    {
        public List<string> Log { get; } = [];
        public TaskCompletionSource<bool> Answer { get; } = new();
        public Exception? ConfirmError { get; init; }
        public Exception? BackupError { get; init; }
        public Exception? WriteError { get; init; }
        public string Folder => "x";

        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel)
        {
            Log.Add("confirm");
            return ConfirmError is null ? Answer.Task : throw ConfirmError;
        }

        public Task<string> SaveAsync(ModelBackup backup)
        {
            Log.Add("backup");
            return BackupError is null ? Task.FromResult("b.json") : throw BackupError;
        }

        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes)
        {
            Log.Add("write");
            return WriteError is null ? Task.FromResult(new ApplyResult(changes, [])) : throw WriteError;
        }

        public Task<BackupList> ListAsync(string? modelPath, string databaseId) => Task.FromResult(new BackupList([], 0));
        public void OpenFolder(string? selectFile = null) { }
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => throw new NotSupportedException();
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static ModelWriteFlow Flow(Steps s, params MeasureSnapshot[] measures) =>
        new(M.Model(measures), new PowerBiInstance(5000, "projeto", null), s, s, s);

    [Fact]
    public async Task Confirms_then_saves_the_backup_then_writes()
    {
        var s = new Steps();
        var flow = Flow(s);
        flow.Written += _ => s.Log.Add("written");
        var run = flow.RunAsync([Change], Question, WriteKind.Write);
        Assert.Equal(["confirm"], s.Log);

        s.Answer.SetResult(true);

        Assert.Null(await run);
        Assert.Equal(["confirm", "backup", "write", "written"], s.Log);
    }

    [Theory]
    [InlineData(ModelProperty.ColumnIsHidden, "false", "true", true)]
    [InlineData(ModelProperty.ColumnIsHidden, "true", "false", false)]
    [InlineData(ModelProperty.ColumnSummarizeBy, "Sum", "None", true)]
    [InlineData(ModelProperty.ColumnSummarizeBy, "None", "Sum", false)]
    [InlineData(ModelProperty.MeasureDisplayFolder, "", "Vendas", true)]
    [InlineData(ModelProperty.MeasureDisplayFolder, "Vendas", "", true)]
    [InlineData(ModelProperty.MeasureDisplayFolder, "Vendas", "Vendas;Margem", false)]
    [InlineData(ModelProperty.ColumnFormatString, "", "#,0", true)]
    [InlineData(ModelProperty.ColumnFormatString, "#,0", "", false)]
    [InlineData(ModelProperty.ColumnFormatString, "#,0", "0;0;0;0;0", false)]
    [InlineData(ModelProperty.FormatString, "#,0", "\"aspas", false)]
    public async Task Pages_only_hide_and_stop_summarizing_but_undo_and_restore_bring_back(ModelProperty property, string before, string after, bool offered)
    {
        foreach (var kind in Enum.GetValues<WriteKind>().Where(k => k != WriteKind.Proposal)) // that one never goes this way
        {
            var s = new Steps();
            s.Answer.SetResult(true);
            var failure = await Flow(s).RunAsync([new("vendas", "ano", before, after, property)], Question, kind);
            Assert.Equal(offered || kind != WriteKind.Write, failure is null);
            Assert.Equal(failure is null ? ["confirm", "backup", "write"] : [], s.Log);
        }
    }

    [Theory]
    [InlineData("1", "2")]
    [InlineData("1", "1 ")]
    public async Task What_Claude_proposed_never_goes_this_way(string before, string after)
    {
        var s = new Steps();
        s.Answer.SetResult(true);
        Assert.Equal("Uma proposta do Claude não é gravada por aqui.", (await Flow(s).RunAsync([new("medidas", "m", before, after)], Question, WriteKind.Proposal))?.Message);
        Assert.Empty(s.Log);
    }

    [Theory]
    [InlineData(WriteKind.Write)]
    [InlineData(WriteKind.Undo)]
    [InlineData(WriteKind.Restore)]
    public async Task Another_formula_is_still_refused_whoever_asks(WriteKind kind)
    {
        var s = new Steps();
        s.Answer.SetResult(true);
        Assert.StartsWith("O DAX novo não é a mesma fórmula", (await Flow(s).RunAsync([new("medidas", "m", "1", "2")], Question, kind))?.Message);
        Assert.Empty(s.Log);
    }

    [Fact]
    public void Undo_takes_folders_and_column_formats_back_to_empty()
    {
        var model = M.Model([M.Measure("Total", "1") with { DisplayFolder = @"Vendas\YTD" }, M.Measure("Meta", "2") with { DisplayFolder = "vendas" }],
            extraVendas: [M.Col("vendas", "ano") with { FormatString = "0" }]);
        ModelChange Total(string before, string after) => new("medidas", "Total", before, after, ModelProperty.MeasureDisplayFolder);
        ModelChange Year(string before, string after) => new("vendas", "ano", before, after, ModelProperty.ColumnFormatString);
        var batch = new WriteBatch("id", [Total("", @"Vendas\YTD"), new("medidas", "Meta", "", "Vendas", ModelProperty.MeasureDisplayFolder), Year("", "0")], [], "b.json", WriteKind.Write);

        var s = new Steps();
        Assert.Equal([Total(@"Vendas\YTD", ""), Year("0", "")], new ModelWriteFlow(model, new PowerBiInstance(1, "p", null), s, s, s).UndoChanges(batch)); // Meta changed since, even if only the case
    }

    [Fact]
    public void Undo_covers_columns_and_tables_that_still_have_what_was_written()
    {
        var model = M.Model(extraVendas: [M.Col("vendas", "ano", hidden: true, summarize: "Count", description: "Ano\r\nda venda")]);
        var s = new Steps();
        ModelChange Of(ModelProperty p, string before, string after, string name = "ano") => new("vendas", name, before, after, p);
        var batch = new WriteBatch("id",
        [
            Of(ModelProperty.ColumnIsHidden, "false", "true"), Of(ModelProperty.ColumnSummarizeBy, "Sum", "None"),
            Of(ModelProperty.ColumnDescription, "", "Ano\nda venda"), Of(ModelProperty.ColumnIsHidden, "false", "true", "sumiu"),
        ], [], "b.json", WriteKind.Write);

        Assert.Equal([Of(ModelProperty.ColumnIsHidden, "true", "false"), Of(ModelProperty.ColumnDescription, "Ano\r\nda venda", "")],
            new ModelWriteFlow(model, new PowerBiInstance(1, "p", null), s, s, s).UndoChanges(batch));
    }

    [Fact]
    public async Task A_second_write_is_refused_while_the_first_waits_for_the_answer()
    {
        var s = new Steps();
        var flow = Flow(s);
        var first = flow.RunAsync([Change], Question, WriteKind.Write);

        var second = await flow.RunAsync([Change], Question, WriteKind.Write);

        Assert.Equal("Outra gravação ainda está em andamento.", second?.Message);
        Assert.Equal(["confirm"], s.Log);

        s.Answer.SetResult(false); // cancelled: the lock is released and nothing was written
        Assert.Null(await first);
        Assert.Null(await flow.RunAsync([Change], Question, WriteKind.Write));
        Assert.Equal(["confirm", "confirm"], s.Log);
    }

    [Fact]
    public async Task A_failure_releases_the_lock_and_the_window()
    {
        var s = new Steps { BackupError = new IOException("disco cheio") };
        s.Answer.SetResult(true);
        var flow = Flow(s);
        var writing = new List<bool>();
        flow.WritingChanged += writing.Add;

        Assert.Contains("disco cheio", (await flow.RunAsync([Change], Question, WriteKind.Write))?.Detail?.Message);
        Assert.Contains("disco cheio", (await flow.RunAsync([Change], Question, WriteKind.Write))?.Detail?.Message);

        Assert.Equal(["confirm", "backup", "confirm", "backup"], s.Log);
        Assert.Equal([true, false, true, false], writing);
    }

    [Fact]
    public async Task An_unexpected_error_while_writing_is_reported_and_not_announced_as_written()
    {
        var s = new Steps { WriteError = new InvalidOperationException("x") };
        s.Answer.SetResult(true);
        var flow = Flow(s);
        flow.Written += _ => s.Log.Add("written");

        Assert.Equal("Erro inesperado ao gravar. O modelo continua como estava.", (await flow.RunAsync([Change], Question, WriteKind.Write))?.Message);
        Assert.NotNull(await flow.RunAsync([Change], Question, WriteKind.Write)); // the lock was released
        Assert.Equal(["confirm", "backup", "write", "confirm", "backup", "write"], s.Log);
    }

    [Theory]
    [InlineData(WriteKind.Write, "Nada foi gravado")]
    [InlineData(WriteKind.Undo, "Nada foi restaurado")]
    [InlineData(WriteKind.Restore, "Nada foi restaurado")]
    public async Task A_confirmation_that_cannot_open_writes_nothing(WriteKind kind, string title)
    {
        var s = new Steps { ConfirmError = new InvalidOperationException("x") };
        Assert.Equal(title, (await Flow(s).RunAsync([Change], Question, kind))?.Title);
        Assert.Equal(["confirm"], s.Log);
    }

    [Theory]
    [InlineData("sum(vendas[valor])", "SUM ( vendas[valor] )", true)]
    [InlineData("SUM ( vendas[valor] )", "SUM ( vendas[qtd] )", false)]
    [InlineData("1", "", false)]
    public async Task Another_formula_is_never_written(string before, string after, bool written)
    {
        var s = new Steps();
        s.Answer.SetResult(true);

        var failure = await Flow(s).RunAsync([Change, new("medidas", "m", before, after)], Question, WriteKind.Restore);

        Assert.Equal(written, failure is null);
        Assert.Equal(written ? ["confirm", "backup", "write"] : [], s.Log); // refused before anything is asked or saved
    }

    [Fact]
    public async Task A_write_started_by_another_page_blocks_the_format_page()
    {
        var s = new Steps();
        s.Answer.SetResult(true);
        var model = M.Model([M.Measure("m", "sum(vendas[valor])")]);
        var flow = new ModelWriteFlow(model, new PowerBiInstance(1, "p", null), s, s, s);
        var page = new FormatViewModel(model, flow);
        await page.LoadAsync();
        Assert.True(page.ApplyCommand.CanExecute(null));
        bool? during = null;
        flow.Written += _ => during = page.ApplyCommand.CanExecute(null);

        await flow.RunAsync([Change], Question, WriteKind.Write);

        Assert.False(during);
        Assert.True(page.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void Undo_reads_each_property_and_starts_from_the_value_read_again()
    {
        var flow = Flow(new Steps(),
            M.Measure("m", "1", format: "#,0", description: "linha 1\r\nlinha 2"),
            M.Measure("editada", "1", format: "0%", description: "outra"));
        var batch = new WriteBatch("id",
        [
            new("medidas", "m", "", "#,0", ModelProperty.FormatString),
            new("medidas", "m", "antiga", "linha 1\nlinha 2", ModelProperty.Description),
            new("medidas", "editada", "", "#,0", ModelProperty.FormatString),
            new("medidas", "editada", "", "minha", ModelProperty.Description),
            new("medidas", "apagada", "", "#,0", ModelProperty.FormatString),
        ], [], "b.json", Kind: WriteKind.Write);

        Assert.Equal(
        [
            new("medidas", "m", "#,0", "", ModelProperty.FormatString),
            new("medidas", "m", "linha 1\r\nlinha 2", "antiga", ModelProperty.Description),
        ], flow.UndoChanges(batch));
    }
}
