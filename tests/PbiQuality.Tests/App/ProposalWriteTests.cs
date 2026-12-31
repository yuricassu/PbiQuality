using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Files.Versions;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;
using Model = Microsoft.AnalysisServices.Tabular.Model;
using TomJson = Microsoft.AnalysisServices.Tabular.JsonSerializer;

namespace PbiQuality.Tests.App;

/// <summary>
/// CA10 to CA12 of phase 18, from the confirmation to the way back, with a model in memory in the place of Power BI and real backup files: what is
/// written, what is not, and that the model comes back the same.
/// </summary>
public sealed class ProposalWriteTests : IDisposable
{
    private const string ReportPath = @"C:\x\vendas.pbix";
    private static readonly WriteConfirmation Question = new("Gravar?", "texto", "Gravar");
    private static readonly PowerBiInstance Pbi = new(1, "vendas", ReportPath);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-proposal-" + Guid.NewGuid().ToString("N"));
    private readonly Desktop _pbi;

    public ProposalWriteTests() => _pbi = new Desktop(new BackupStore(_folder));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>Power BI, with the real stagers and the real backups; each step can fail or have something happen before it.</summary>
    private sealed class Desktop(BackupStore store) : IModelService, IMeasureService, IBackupStore, IConfirmationService
    {
        public Model Model { get; } = NewModel();
        public List<string> Log { get; } = [];
        public bool Yes { get; set; } = true;
        public Exception? BackupError { get; set; }
        public Exception? SaveError { get; set; }
        public Exception? ConfirmError { get; set; }
        public Action? WhileAsking { get; set; }
        public Action? BeforeWrite { get; set; }
        public Func<Task>? Asking { get; set; }
        public IReadOnlyList<ModelError> Errors { get; set; } = [];

        private static Model NewModel()
        {
            var model = new Model { Name = "Model" };
            _ = new Database { Name = "db", ID = "id", CompatibilityLevel = 1606, CompatibilityMode = Microsoft.AnalysisServices.CompatibilityMode.PowerBI, Model = model };
            var sales = new Table { Name = "Vendas" };
            sales.Partitions.Add(new Partition { Name = "p", Source = new MPartitionSource { Expression = "let a = 1 in a" } });
            sales.Columns.Add(new DataColumn { Name = "Valor", DataType = DataType.Double, SourceColumn = "Valor" });
            sales.Measures.Add(new Measure { Name = "Total", Expression = "SUM ( Vendas[Valor] )\n", FormatString = "#,0", LineageTag = "tag-total" });
            sales.Measures.Add(new Measure { Name = "Meta", Expression = "10", LineageTag = "tag-meta" });
            model.Tables.Add(sales);
            return model;
        }

        public Table Sales => Model.Tables["Vendas"];
        public string Text => TomJson.SerializeDatabase((Database)Model.Database, new SerializeOptions { IgnoreTimestamps = true });
        public ModelSnapshot Snapshot => TomSnapshotMapper.Map(Model);

        /// <summary>As the window after it reads the model again.</summary>
        public ModelWriteFlow Flow()
        {
            var flow = new ModelWriteFlow(Snapshot, Pbi, this, this, this, measures: this);
            flow.WritingChanged += on => Writing.Add(on);
            flow.ProposalsWritten += b => Last = b;
            return flow;
        }

        public List<bool> Writing { get; } = [];
        public ProposalBatch? Last { get; private set; }

        /// <summary>Always the model that was read, in the Power BI it was read from.</summary>
        private void Reach(string step, PowerBiInstance instance, string databaseId)
        {
            Assert.Equal((Pbi, "id"), (instance, databaseId));
            Log.Add(step);
        }

        private void Save()
        {
            if (SaveError is not null) throw SaveError;
        }

        public Task<IReadOnlyList<string>> CheckAsync(PowerBiInstance instance, string databaseId, MeasureWrite write)
        {
            Reach("check", instance, databaseId);
            return Task.FromResult(MeasureStager.Check(Model, write));
        }

        public Task<IReadOnlyList<SkippedChange>> CheckTextsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes)
        {
            Reach("check", instance, databaseId);
            var copy = (Database)TomJson.DeserializeDatabase(TomJson.SerializeDatabase((Database)Model.Database), null, Microsoft.AnalysisServices.CompatibilityMode.PowerBI);
            return Task.FromResult(ModelChangeApplier.Stage(copy.Model, changes).Skipped);
        }

        public Task<MeasureWriteResult> WriteAsync(PowerBiInstance instance, string databaseId, ModelWriteFlow.ApprovedProposal approved)
        {
            Reach("write", instance, databaseId);
            BeforeWrite?.Invoke();
            Save();
            return Task.FromResult(new MeasureWriteResult(MeasureStager.Stage(Model, approved.Measure!), Errors));
        }

        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes)
        {
            Reach("write", instance, databaseId);
            BeforeWrite?.Invoke();
            Save();
            return Task.FromResult(ModelChangeApplier.Stage(Model, changes));
        }

        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) => Ask("confirm");
        public Task<bool> ConfirmDeletionAsync(string title, string message, string primary, string cancel) => Ask("danger");
        private async Task<bool> Ask(string kind)
        {
            Log.Add(kind);
            if (Asking is not null) await Asking();
            if (ConfirmError is not null) throw ConfirmError;
            WhileAsking?.Invoke();
            return Yes;
        }

        public string Folder => store.Folder;
        public Task<string> SaveAsync(ModelBackup backup)
        {
            Log.Add("backup");
            return BackupError is null ? store.SaveAsync(backup) : Task.FromException<string>(BackupError);
        }
        public Task<BackupList> ListAsync(string? modelPath, string databaseId) => store.ListAsync(modelPath, databaseId);
        public void OpenFolder(string? selectFile = null) { }
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => throw new NotSupportedException();
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static readonly DaxEdit Edit = new("Vendas", "Total", "tag-total", "SUM ( Vendas[Valor] )\n", "SUMX ( Vendas, Vendas[Valor] * 2 )");
    private static readonly NewMeasure Margin = new("Vendas", "Margem", "[Total] * 0.3", "tag-margem") { FormatString = "#,0.00", DisplayFolder = "Resultado", Description = "O que sobra" };
    private static readonly ModelChange Description = new("Vendas", "Total", "", "Soma das vendas", ModelProperty.Description);
    private static readonly ModelChange Format = new("Vendas", "Meta", "", "#,0.00", ModelProperty.FormatString);

    private static Proposal Of(ProposedChange change, string id = "1", string database = "id") => new(id, 1, database, 1, change, "porque sim", new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero));
    private static readonly Proposal NewDax = Of(new ProposedChange.Dax(Edit));
    private static readonly Proposal NewMargin = Of(new ProposedChange.Measure(Margin));
    private static Proposal Text(ModelChange change, string id) => Of(new ProposedChange.Text(change), id);

    private static readonly Func<Task<WriteFailure?>> Good = () => Task.FromResult<WriteFailure?>(null);

    private static readonly Func<MeasureWrite, Task<WriteFailure?>> Fine = _ => Good();

    /// <summary>The reports of the list, read against the model as it is now.</summary>
    private Func<Task<UsageAnalysis?>> Reports(params string[] measures) => () => Task.FromResult<UsageAnalysis?>(UsageAnalyzer.Analyze(_pbi.Snapshot, Report(["Total", .. measures])));
    private static ReportUsage Report(params string[] measures) => new(ReportPath, ReportFormat.PbixLegacy, new DateTime(2026, 12, 30),
        [.. measures.Select(m => new FieldUse(new FieldRef("Vendas", m, FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Página 1", "Cartão")))]) { VisualCount = 1 };

    private string[] BackupFiles => Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*.json") : [];
    private Task<BackupList> List() => _pbi.ListAsync(ReportPath, "id");
    private async Task<BackupEntry> OnlyBackup() => Assert.Single((await List()).Measures);

    // ---- Writing one measure ----

    [Fact]
    public async Task A_new_DAX_is_checked_confirmed_backed_up_and_only_then_written()
    {
        var asked = 0;
        var result = await _pbi.Flow().WriteProposalAsync(NewDax, Question, () => { _pbi.Log.Add($"last {++asked}"); return Good(); });

        Assert.Equal([NewDax], result.Written);
        Assert.Null(result.Failure);
        Assert.Equal(["check", "last 1", "confirm", "check", "last 2", "backup", "write"], _pbi.Log);
        Assert.Equal([true, false, true, false], _pbi.Writing); // free while the question is open
        Assert.Equal(Edit.After, _pbi.Sales.Measures["Total"].Expression);
        Assert.Equal((WriteKind.Proposal, Edit, true), (_pbi.Last!.Kind, _pbi.Last.Measure!.Edit, _pbi.Last.CanUndo));

        var saved = await OnlyBackup();
        Assert.True(saved.IsTrusted);
        Assert.Equal(_pbi.Last.BackupPath, saved.Path);
        Assert.Equal((WriteKind.Proposal, Edit, 0, ReportPath, (WriteKind?)null), (saved.Backup.Kind, saved.Backup.Measure!.Edit, saved.Backup.Changes.Count, saved.Backup.FilePath, saved.Backup.TakenBackBy));
    }

    [Fact]
    public async Task A_new_measure_is_written_as_it_was_shown()
    {
        Assert.Equal([NewMargin], (await _pbi.Flow().WriteProposalAsync(NewMargin, Question, Good)).Written);
        var made = _pbi.Sales.Measures["Margem"];
        Assert.Equal((Margin.Expression, Margin.FormatString, Margin.DisplayFolder, Margin.Description, Margin.LineageTag), (made.Expression, made.FormatString, made.DisplayFolder, made.Description, made.LineageTag));
        Assert.Equal(Margin, (await OnlyBackup()).Backup.Measure!.Created);
    }

    [Fact]
    public async Task Saying_no_leaves_no_trace()
    {
        _pbi.Yes = false;
        var before = _pbi.Text;
        foreach (var proposal in new[] { NewDax, NewMargin })
        {
            var result = await _pbi.Flow().WriteProposalAsync(proposal, Question, Good);
            Assert.Equal((0, 0, null), (result.Written.Count, result.Left.Count, result.Failure));
        }
        var texts = await _pbi.Flow().WriteProposedTextsAsync([Text(Description, "1")], Question, Good);
        Assert.Equal((0, 0, null), (texts.Written.Count, texts.Left.Count, texts.Failure));
        Assert.Equal(before, _pbi.Text);
        Assert.False(Directory.Exists(_folder)); // neither a backup nor the key
        Assert.Null(_pbi.Last);
        Assert.DoesNotContain("write", _pbi.Log);
    }

    [Fact]
    public async Task What_is_not_as_it_was_read_is_not_even_asked()
    {
        var flow = _pbi.Flow();
        _pbi.Sales.Measures["Total"].Expression = "1";
        _pbi.Sales.Measures.Add(new Measure { Name = "MARGEM", Expression = "1" });
        var before = _pbi.Text;

        Assert.Equal("O DAX de [Total] mudou no Power BI desde a leitura.", (await flow.WriteProposalAsync(NewDax, Question, Good)).Failure?.Message);
        Assert.StartsWith("Já existe uma medida com o nome [MARGEM]", (await flow.WriteProposalAsync(NewMargin, Question, Good)).Failure?.Message);
        Assert.Equal(["check", "check"], _pbi.Log);
        Assert.Equal((before, 0), (_pbi.Text, BackupFiles.Length));
    }

    [Fact]
    public async Task What_changed_while_the_question_was_open_is_not_written()
    {
        _pbi.WhileAsking = () => _pbi.Sales.Measures["Total"].Expression = "1";
        var failure = (await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good)).Failure;
        Assert.Equal("O modelo mudou depois da conferência:\nO DAX de [Total] mudou no Power BI desde a leitura.", failure?.Message);
        Assert.Equal("1", _pbi.Sales.Measures["Total"].Expression);
        Assert.Null(_pbi.Last);
        Assert.Empty(BackupFiles); // a backup would tell of a write that never was
    }

    [Fact]
    public async Task What_changed_after_the_backup_is_not_written_either()
    {
        _pbi.BeforeWrite = () => _pbi.Sales.Measures["Total"].Expression = "1";
        var result = await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good);
        Assert.Equal((0, "O modelo mudou depois da conferência:\nO DAX de [Total] mudou no Power BI desde a leitura."), (result.Written.Count, result.Failure?.Message));
        Assert.Equal("1", _pbi.Sales.Measures["Total"].Expression);
        Assert.Null(_pbi.Last);
    }

    [Fact]
    public async Task A_group_that_changes_while_the_question_is_open_is_written_as_it_was_shown()
    {
        var marked = new List<Proposal> { Text(Description, "1") };
        _pbi.WhileAsking = () => { marked.Clear(); marked.Add(Text(Format, "2")); };
        Assert.Equal("1", Assert.Single((await _pbi.Flow().WriteProposedTextsAsync(marked, Question, Good)).Written).Id);
        Assert.Equal((Description.After, ""), (_pbi.Sales.Measures["Total"].Description, _pbi.Sales.Measures["Meta"].FormatString ?? ""));
    }

    [Fact]
    public async Task What_was_written_is_never_told_as_a_failure()
    {
        var flow = _pbi.Flow();
        flow.ProposalsWritten += _ => throw new InvalidOperationException("a tela");
        foreach (var write in new[] { () => flow.WriteProposalAsync(NewDax, Question, Good), () => flow.WriteProposedTextsAsync([Text(Description, "1")], Question, Good) })
        {
            var result = await write();
            Assert.Equal((1, null), (result.Written.Count, result.Failure));
        }
        Assert.Equal((Edit.After, Description.After), (_pbi.Sales.Measures["Total"].Expression, _pbi.Sales.Measures["Total"].Description));
        Assert.Equal(_pbi.Writing.Count(w => w), _pbi.Writing.Count(w => !w));
        Assert.Null((await _pbi.Flow().WriteProposalAsync(NewMargin, Question, Good)).Failure);
    }

    [Fact]
    public async Task What_has_an_error_after_the_write_is_told()
    {
        _pbi.Errors = [new("medida [Meta]", "não existe")];
        await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good);
        Assert.Equal(_pbi.Errors, _pbi.Last!.NewErrors);
        await _pbi.Flow().UndoProposalsAsync(_pbi.Last, Question, Fine, Reports());
        Assert.Equal((WriteKind.Undo, 1), (_pbi.Last.Kind, _pbi.Last.NewErrors.Count));
    }

    [Theory]
    [InlineData(1, "check")]
    [InlineData(2, "check confirm check")]
    public async Task The_last_check_stops_everything_before_the_question_and_before_the_backup(int fails, string log)
    {
        var before = _pbi.Text;
        var asked = 0;
        var result = await _pbi.Flow().WriteProposalAsync(NewDax, Question, () => Task.FromResult(++asked == fails ? new WriteFailure("Nada foi gravado", "O Claude mandou outra versão.", null) : null));
        Assert.Equal("O Claude mandou outra versão.", result.Failure?.Message);
        Assert.Equal(log.Split(' '), _pbi.Log);
        Assert.Equal((before, 0), (_pbi.Text, BackupFiles.Length));
    }

    [Theory]
    [InlineData("backup", "Nada foi gravado", "Não foi possível salvar o backup. O modelo continua como estava.", "check confirm check backup")]
    [InlineData("save", "Nada foi gravado", "O Power BI Desktop recusou.", "check confirm check backup write")]
    [InlineData("other", "Não foi possível confirmar a gravação", "Erro inesperado. Leia o modelo de novo para conferir. O backup foi salvo.", "check confirm check backup write")]
    [InlineData("confirm", "Nada foi gravado", "Não foi possível abrir a confirmação.", "check confirm")]
    public async Task A_failure_is_told_and_lets_the_next_one_go(string what, string title, string message, string log)
    {
        switch (what)
        {
            case "backup": _pbi.BackupError = new IOException("disco cheio"); break;
            case "save": _pbi.SaveError = new ModelWriteException("O Power BI Desktop recusou."); break;
            case "other": _pbi.SaveError = new InvalidOperationException("?"); break;
            case "confirm": _pbi.ConfirmError = new InvalidOperationException("?"); break;
        }
        var before = _pbi.Text;
        var flow = _pbi.Flow();
        foreach (var write in new[] { () => flow.WriteProposalAsync(NewDax, Question, Good), () => flow.WriteProposedTextsAsync([Text(Description, "1"), Text(Format, "2")], Question, Good) })
        {
            _pbi.Log.Clear();
            var result = await write();
            Assert.Equal((0, title, message), (result.Written.Count, result.Failure?.Title, result.Failure?.Message));
            // Of a group only the check before the question is one of its own: a text that changed meanwhile is left out by the write.
            Assert.Equal(log.Split(' ').Where(step => step != "check"), _pbi.Log.Where(step => step != "check"));
            Assert.Equal(before, _pbi.Text); // that the real save is all or nothing, only Power BI can show
        }
        Assert.Null(_pbi.Last);
        Assert.Equal(_pbi.Writing.Count(w => w), _pbi.Writing.Count(w => !w));
        _pbi.BackupError = _pbi.SaveError = _pbi.ConfirmError = null;
        Assert.Null((await flow.WriteProposalAsync(NewDax, Question, Good)).Failure);
    }

    [Fact]
    public async Task What_cannot_be_written_is_refused_before_looking_at_the_model()
    {
        var flow = _pbi.Flow();
        async Task<string?> Message(Proposal p) => (await flow.WriteProposalAsync(p, Question, Good)).Failure?.Message;
        Assert.Equal("A proposta é de outro modelo.", await Message(NewDax with { DatabaseId = "outro" }));
        foreach (var status in Enum.GetValues<ProposalStatus>().Where(s => s != ProposalStatus.Waiting))
            Assert.Equal("A proposta já foi decidida ou venceu.", await Message(NewDax with { Status = status }));
        foreach (var dax in new[] { "1 EVALUATE Vendas", "( 1", "-- só um comentário", "1 </Statement> \"" })
        {
            Assert.Equal("O DAX da proposta não é uma fórmula só.", await Message(Of(new ProposedChange.Dax(Edit with { After = dax }))));
            Assert.Equal("O DAX da proposta não é uma fórmula só.", await Message(Of(new ProposedChange.Measure(Margin with { Expression = dax }))));
        }
        foreach (var format in new[] { "\"aspas", "0;0;0;0;0", " #,0", " " })
            Assert.Equal("Um dos formatos não é aceito pela ferramenta.", await Message(Of(new ProposedChange.Measure(Margin with { FormatString = format }))));
        await Assert.ThrowsAsync<ArgumentException>(() => flow.WriteProposalAsync(Text(Description, "1"), Question, Good));
        Assert.Empty(_pbi.Log);
        Assert.Null(await Message(Of(new ProposedChange.Measure(Margin with { FormatString = "" })))); // without one is fine
    }

    [Fact]
    public async Task Another_write_waits_for_the_answer_of_this_one_and_a_window_without_the_service_writes_none()
    {
        ProposalWriteResult? second = null;
        WriteFailure? page = null;
        var flow = _pbi.Flow();
        _pbi.Asking = async () =>
        {
            second = await flow.WriteProposalAsync(NewMargin, Question, Good);
            page = await flow.RunAsync([Description], Question, WriteKind.Write);
        };
        Assert.Null((await flow.WriteProposalAsync(NewDax, Question, Good)).Failure);
        Assert.Equal(("Outra gravação ainda está em andamento.", "Outra gravação ainda está em andamento."), (second?.Failure?.Message, page?.Message));

        var other = new ModelWriteFlow(_pbi.Snapshot, Pbi, _pbi, _pbi, _pbi);
        Assert.Equal((false, "Esta janela não grava propostas do Claude."), (other.CanWriteProposals, (await other.WriteProposalAsync(NewMargin, Question, Good)).Failure?.Message));
    }

    [Fact]
    public void An_approval_only_comes_from_a_yes()
    {
        Assert.Empty(typeof(ModelWriteFlow.ApprovedProposal).GetConstructors());
        Assert.All(typeof(ModelWriteFlow.ApprovedProposal).GetProperties(), p => Assert.False(p.CanWrite));
        // And only the flow asks for one.
        var files = Directory.EnumerateFiles(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "..", "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("ApprovedProposal.AskAsync(", StringComparison.Ordinal)).Select(Path.GetFileName);
        Assert.Equal(["ModelWriteFlow.Proposals.cs"], files);

        static string Here([CallerFilePath] string path = "") => path;
    }

    // ---- A group of texts ----

    [Fact]
    public async Task Texts_go_together_with_one_question_and_one_backup_that_older_versions_also_read()
    {
        var marked = new[] { Text(Description, "1"), Text(Format, "2") };
        var result = await _pbi.Flow().WriteProposedTextsAsync(marked, Question, Good);
        Assert.Equal(marked, result.Written);
        Assert.Equal(["check", "confirm", "backup", "write"], _pbi.Log);
        Assert.Equal(("Soma das vendas", "#,0.00"), (_pbi.Sales.Measures["Total"].Description, _pbi.Sales.Measures["Meta"].FormatString));

        var list = await List();
        Assert.Empty(list.Measures);
        var saved = Assert.Single(list.Backups).Backup;
        Assert.Equal((WriteKind.Write, null, null), (saved.Kind, saved.Measure, saved.Seal));
        Assert.Equal([Description, Format], saved.Changes);
        Assert.Equal([Description, Format], _pbi.Last!.Texts!.Changes);
    }

    [Fact]
    public async Task A_text_whose_value_changed_stays_in_the_list_with_the_reason_and_the_others_go()
    {
        var flow = _pbi.Flow();
        _pbi.Sales.Measures["Total"].Description = "Escrita no Power BI";
        var gone = Text(new("Vendas", "Sumiu", "", "x", ModelProperty.Description), "3");
        var result = await flow.WriteProposedTextsAsync([Text(Description, "1"), Text(Format, "2"), gone], Question, Good);
        Assert.Equal("2", Assert.Single(result.Written).Id);
        Assert.Equal([("1", "O valor mudou no Power BI desde a leitura."), ("3", "Não existe mais com esse nome no modelo.")], result.Left.Select(l => (l.Proposal.Id, l.Problem)));
        Assert.Equal([Format], Assert.Single((await List()).Backups).Backup.Changes); // only what was going to be written
        Assert.Equal("Escrita no Power BI", _pbi.Sales.Measures["Total"].Description);

        // What Power BI keeps by itself, or gives a format by a DAX.
        _pbi.Sales.Measures["Meta"].FormatStringDefinition = new FormatStringDefinition { Expression = "\"0\"" };
        var groups = new Table { Name = "Grupo", CalculationGroup = new CalculationGroup() };
        _pbi.Model.Tables.Add(groups);
        var kept = await _pbi.Flow().WriteProposedTextsAsync([Text(Format with { Before = "#,0.00", After = "0" }, "4"), Text(new("Grupo", "", "", "x", ModelProperty.TableDescription), "5")], Question, Good);
        Assert.Equal(["A medida agora usa formato dinâmico, que a ferramenta não troca.", "O próprio Power BI mantém esta tabela, e a ferramenta não a altera."], kept.Left.Select(l => l.Problem));
        _pbi.Model.Tables.Remove(groups);
        _pbi.Sales.Measures["Meta"].FormatStringDefinition = null;

        // Cancelled: nothing is told, not even of the ones that would be left out.
        _pbi.Yes = false;
        var cancelled = await _pbi.Flow().WriteProposedTextsAsync([Text(Format with { Before = "#,0.00", After = "#,0" }, "2"), gone], Question, Good);
        Assert.Equal((0, 0, null), (cancelled.Written.Count, cancelled.Left.Count, cancelled.Failure));

        // With all of them left out there is nothing to ask.
        _pbi.Log.Clear();
        Assert.Equal(2, (await _pbi.Flow().WriteProposedTextsAsync([Text(Description, "1"), gone], Question, Good)).Left.Count);
        Assert.Equal(["check"], _pbi.Log);
    }

    [Fact]
    public async Task A_text_that_changed_while_the_question_was_open_is_left_too()
    {
        _pbi.WhileAsking = () => _pbi.Sales.Measures["Total"].Description = "Agora";
        var result = await _pbi.Flow().WriteProposedTextsAsync([Text(Description, "1"), Text(Format, "2")], Question, Good);
        Assert.Equal(("2", "1"), (Assert.Single(result.Written).Id, Assert.Single(result.Left).Proposal.Id));
    }

    [Fact]
    public async Task A_group_with_something_that_cannot_go_is_refused_whole()
    {
        var before = _pbi.Text;
        var flow = _pbi.Flow();
        foreach (var numbers in new[] { NewDax, NewMargin })
            await Assert.ThrowsAsync<ArgumentException>(() => flow.WriteProposedTextsAsync([Text(Description, "1"), numbers], Question, Good));
        async Task<string?> Message(params Proposal[] p) => (await flow.WriteProposedTextsAsync(p, Question, Good)).Failure?.Message;
        Assert.Equal("Um dos formatos não é aceito pela ferramenta.", await Message(Text(Description, "1"), Text(Format with { After = "\"aspas" }, "2")));
        Assert.Equal("Duas das propostas mudam a mesma coisa.", await Message(Text(Description, "1"), Text(Description with { Name = "TOTAL", After = "Outra" }, "2")));
        Assert.Equal("A proposta é de outro modelo.", await Message(Text(Description, "1"), Text(Format, "2") with { DatabaseId = "outro" }));
        Assert.Null(await Message());
        Assert.Empty(_pbi.Log);
        Assert.Equal((before, 0), (_pbi.Text, BackupFiles.Length));
    }

    // ---- Undo ----

    [Fact]
    public async Task Undo_gives_back_the_model_as_it_was()
    {
        foreach (var proposal in new[] { NewDax, NewMargin })
        {
            var before = _pbi.Text;
            await _pbi.Flow().WriteProposalAsync(proposal, Question, Good);
            Assert.NotEqual(before, _pbi.Text);
            var written = _pbi.Last!;
            _pbi.Log.Clear();

            Assert.Null(await _pbi.Flow().UndoProposalsAsync(written, Question, Fine, Reports()));

            Assert.Equal(before, _pbi.Text);
            Assert.Equal(["check", proposal == NewDax ? "confirm" : "danger", "check", "backup", "write"], _pbi.Log);
            Assert.Equal((WriteKind.Undo, false), (_pbi.Last!.Kind, _pbi.Last.CanUndo));
            Assert.Equal([proposal], _pbi.Last.Proposals);
        }
        var backups = (await List()).Measures;
        Assert.Equal(4, backups.Count);
        Assert.All(backups, b => Assert.True(b.IsTrusted));
        Assert.Equal(2, backups.Count(b => b.Backup.TakenBackBy == WriteKind.Undo));
        Assert.Equal(Margin, Assert.Single(backups, b => b.Backup.Measure!.Deleted is not null).Backup.Measure!.Deleted);
    }

    [Fact]
    public async Task Undo_of_texts_gives_back_what_nobody_changed()
    {
        var before = _pbi.Text;
        var marked = new[] { Text(Description, "1"), Text(Format, "2") };
        await _pbi.Flow().WriteProposedTextsAsync(marked, Question, Good);
        Assert.Null(await _pbi.Flow().UndoProposalsAsync(_pbi.Last!, Question, Fine, Reports()));
        Assert.Equal(before, _pbi.Text);
        Assert.Equal(marked, _pbi.Last!.Proposals);

        await _pbi.Flow().WriteProposedTextsAsync(marked, Question, Good);
        var written = _pbi.Last!;
        _pbi.Sales.Measures["Total"].Description = "Mais nova";
        Assert.Null(await _pbi.Flow().UndoProposalsAsync(written, Question, Fine, Reports()));
        Assert.Equal(("Mais nova", ""), (_pbi.Sales.Measures["Total"].Description, _pbi.Sales.Measures["Meta"].FormatString ?? ""));
        Assert.Equal("2", Assert.Single(_pbi.Last!.Proposals).Id);
        Assert.Equal((Description with { Before = Description.After, After = "" }, SkipReason.ChangedSinceRead), (Assert.Single(_pbi.Last.Texts!.Skipped).Change, _pbi.Last.Texts.Skipped[0].Reason));

        Assert.Equal("Os valores mudaram no Power BI depois da gravação.", (await _pbi.Flow().UndoProposalsAsync(written, Question, Fine, Reports()))?.Message);
    }

    [Fact]
    public async Task Undo_does_not_throw_away_what_someone_did_since()
    {
        await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good);
        var dax = _pbi.Last!;
        await _pbi.Flow().WriteProposalAsync(NewMargin, Question, Good);
        var margin = _pbi.Last!;
        _pbi.Sales.Measures["Total"].Expression = "3";
        _pbi.Sales.Measures["Margem"].Description = "Outra";
        var files = BackupFiles.Length;
        _pbi.Log.Clear();

        Assert.Equal("O DAX de [Total] mudou no Power BI depois da gravação.", (await _pbi.Flow().UndoProposalsAsync(dax, Question, Fine, Reports()))?.Message);
        Assert.StartsWith("A medida [Margem] mudou no Power BI depois de criada (", (await _pbi.Flow().UndoProposalsAsync(margin, Question, Fine, Reports()))?.Message);
        Assert.Equal(("3", "Outra"), (_pbi.Sales.Measures["Total"].Expression, _pbi.Sales.Measures["Margem"].Description));
        _pbi.Sales.Measures.Remove("Margem");
        Assert.StartsWith("A medida [Margem] não está mais", (await _pbi.Flow().UndoProposalsAsync(margin, Question, Fine, Reports()))?.Message);
        Assert.Empty(_pbi.Log);
        Assert.Equal(files, BackupFiles.Length);
    }

    [Theory]
    [InlineData(1, "check")]
    [InlineData(2, "check confirm check")]
    public async Task A_DAX_that_Power_BI_no_longer_takes_does_not_come_back(int fails, string log)
    {
        await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good);
        var (written, backup, before) = (_pbi.Last!, await OnlyBackup(), _pbi.Text);
        MeasureWrite? seen = null;
        Func<MeasureWrite, Task<WriteFailure?>> Last()
        {
            var asked = 0;
            return write => { seen = write; return Task.FromResult(++asked == fails ? new WriteFailure("Nada foi restaurado", "A coluna [Valor] não existe.", null) : null); };
        }
        foreach (var back in new[] { () => _pbi.Flow().UndoProposalsAsync(written, Question, Last(), Reports()), () => _pbi.Flow().RestoreMeasureAsync(backup, Question, Last(), Reports()) })
        {
            _pbi.Log.Clear();
            Assert.Equal("A coluna [Valor] não existe.", (await back())?.Message);
            Assert.Equal(log.Split(' '), _pbi.Log);
            Assert.Equal(Edit.Reverse(), seen?.Edit);
            Assert.Equal((before, 1), (_pbi.Text, BackupFiles.Length));
        }
    }

    [Fact]
    public async Task A_created_measure_that_is_in_use_is_not_deleted_and_says_where()
    {
        await _pbi.Flow().WriteProposalAsync(NewMargin, Question, Good);
        var written = _pbi.Last!;
        var files = BackupFiles.Length;
        async Task<string?> Undo(Func<Task<UsageAnalysis?>> reports) => (await _pbi.Flow().UndoProposalsAsync(written, Question, Fine, reports))?.Message;
        _pbi.Log.Clear();

        Assert.Equal("A medida [Margem] é usada em Página 1 › Cartão.", await Undo(Reports("Margem")));
        Assert.StartsWith("Nenhum relatório foi lido.", await Undo(() => Task.FromResult<UsageAnalysis?>(null)));
        Assert.StartsWith("O relatório b.pbix não pôde ser lido.", await Undo(() => Task.FromResult<UsageAnalysis?>(UsageAnalyzer.Analyze(_pbi.Snapshot, [Report("Total")], [new(@"C:\x\b.pbix", "sumiu")]))));
        Assert.Contains("não pôde ser lida. A medida pode estar em uso nela.", await Undo(() => Task.FromResult<UsageAnalysis?>(UsageAnalyzer.Analyze(_pbi.Snapshot, Report("Total") with { UnreadableParts = 1 }))));
        var measureOfReport = Report("Total") with { Measures = [new("Vendas", "Do relatório", "[Margem] + 1")] };
        Assert.Contains("Do relatório", await Undo(() => Task.FromResult<UsageAnalysis?>(UsageAnalyzer.Analyze(_pbi.Snapshot, measureOfReport))));

        _pbi.Sales.Measures.Add(new Measure { Name = "Usa", Expression = "[Margem] * 2" });
        Assert.Equal("Usada no DAX da medida [Usa].", await Undo(Reports()));
        Assert.All(_pbi.Log, l => Assert.Equal("check", l)); // never asked
        Assert.Equal(files, BackupFiles.Length);
        Assert.NotNull(_pbi.Sales.Measures.Find("Margem"));

        // A visual saved while the question was open.
        _pbi.Sales.Measures.Remove("Usa");
        var used = false;
        _pbi.WhileAsking = () => used = true;
        Assert.StartsWith("A medida [Margem] é usada em", await Undo(() => used ? Reports("Margem")() : Reports()()));
        Assert.Equal(files, BackupFiles.Length);
        Assert.NotNull(_pbi.Sales.Measures.Find("Margem"));
    }

    [Fact]
    public async Task A_DAX_does_not_come_back_among_the_texts()
    {
        var (before, now) = (_pbi.Text, _pbi.Sales.Measures["Meta"].Expression);
        var batch = new ProposalBatch("id", WriteKind.Proposal, "b.json") { Texts = new("id", [new("Vendas", "Meta", "[Total]", now, ModelProperty.Expression)], [], "b.json", WriteKind.Write) };
        Assert.Equal("Só descrições, formatos e pastas são gravados em grupo.", (await _pbi.Flow().UndoProposalsAsync(batch, Question, Fine, Reports()))?.Message);
        Assert.Empty(_pbi.Log);
        Assert.Equal((before, 0), (_pbi.Text, BackupFiles.Length));
    }

    [Fact]
    public async Task Undo_is_of_the_last_write_of_this_model_only()
    {
        await _pbi.Flow().WriteProposalAsync(NewMargin, Question, Good);
        var written = _pbi.Last!;
        const string nothing = "Não há uma gravação deste modelo para desfazer.";
        Assert.Equal(nothing, (await _pbi.Flow().UndoProposalsAsync(written with { DatabaseId = "outro" }, Question, Fine, Reports()))?.Message);
        await _pbi.Flow().UndoProposalsAsync(written, Question, Fine, Reports());
        Assert.Equal(nothing, (await _pbi.Flow().UndoProposalsAsync(_pbi.Last!, Question, Fine, Reports()))?.Message);
    }

    [Fact]
    public async Task A_failure_of_the_backup_also_stops_the_undo()
    {
        await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good);
        var before = _pbi.Text;
        _pbi.BackupError = new IOException("disco cheio");
        var failure = await _pbi.Flow().UndoProposalsAsync(_pbi.Last!, Question, Fine, Reports());
        Assert.Equal(("Nada foi restaurado", "Não foi possível salvar o backup. O modelo continua como estava."), (failure?.Title, failure?.Message));
        Assert.Equal(before, _pbi.Text);
    }

    // ---- Restore ----

    [Fact]
    public async Task Restore_gives_back_the_model_as_it_was_and_a_restored_DAX_can_be_undone()
    {
        var before = _pbi.Text;
        await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good);
        var after = _pbi.Text;
        var backup = await OnlyBackup();

        Assert.Null(await _pbi.Flow().RestoreMeasureAsync(backup, Question, Fine, Reports()));
        Assert.Equal(before, _pbi.Text);
        Assert.Equal((WriteKind.Restore, true), (_pbi.Last!.Kind, _pbi.Last.CanUndo));
        Assert.Equal("A medida [Total] já está como no backup.", (await _pbi.Flow().RestoreMeasureAsync(backup, Question, Fine, Reports()))?.Message);

        Assert.Null(await _pbi.Flow().UndoProposalsAsync(_pbi.Last!, Question, Fine, Reports()));
        Assert.Equal(after, _pbi.Text);
    }

    [Fact]
    public async Task Restore_of_a_new_measure_deletes_it_and_does_not_bring_it_back()
    {
        var before = _pbi.Text;
        await _pbi.Flow().WriteProposalAsync(NewMargin, Question, Good);
        var created = await OnlyBackup();
        Assert.StartsWith("A medida [Margem] é usada em", (await _pbi.Flow().RestoreMeasureAsync(created, Question, Fine, Reports("Margem")))?.Message);
        Assert.Null(await _pbi.Flow().RestoreMeasureAsync(created, Question, Fine, Reports()));
        Assert.Equal(before, _pbi.Text);
        Assert.False(_pbi.Last!.CanUndo);

        var deleted = (await List()).Measures.Single(b => b.Backup.Measure!.Deleted is not null);
        Assert.StartsWith("A medida [Margem] foi excluída, e a ferramenta não a cria de novo.", (await _pbi.Flow().RestoreMeasureAsync(deleted, Question, Fine, Reports()))?.Message);
        Assert.StartsWith("A medida [Margem] não está mais", (await _pbi.Flow().RestoreMeasureAsync(created, Question, Fine, Reports()))?.Message);
        Assert.Equal(before, _pbi.Text);
    }

    [Fact]
    public async Task Restore_over_a_newer_DAX_is_asked_for_and_the_newer_one_goes_to_the_backup()
    {
        await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good);
        var backup = await OnlyBackup();
        _pbi.Sales.Measures["Total"].Expression = "3";
        Assert.Equal(RestoreState.Changed, RestorePlanner.Plan(backup.Backup.Measure!, _pbi.Snapshot).State);
        Assert.Null(await _pbi.Flow().RestoreMeasureAsync(backup, Question, Fine, Reports()));
        Assert.Equal(Edit.Before, _pbi.Sales.Measures["Total"].Expression);
        Assert.Equal("3", (await List()).Measures.Single(b => b.Backup.TakenBackBy == WriteKind.Restore).Backup.Measure!.Edit!.Before);

        _pbi.Sales.Measures["Total"].Expression = "";
        Assert.StartsWith("A medida [Total] está sem DAX no Power BI", (await _pbi.Flow().RestoreMeasureAsync(backup, Question, Fine, Reports()))?.Message);
    }

    [Fact]
    public async Task A_backup_changed_by_hand_is_shown_and_restores_nothing()
    {
        await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good);
        var path = BackupFiles.Single();
        var text = await File.ReadAllTextAsync(path);
        var before = _pbi.Text;
        _pbi.Log.Clear();
        foreach (var (from, to) in new[]
                 {
                     ("\"Before\": \"SUM ( Vendas[Valor] )", "\"Before\": \"SUM ( Vendas[Valor] ) * 0"), ("\"Name\": \"Total\"", "\"Name\": \"Meta\""), ("\"LineageTag\": \"tag-total\"", "\"LineageTag\": \"tag-meta\""),
                     ("\"DatabaseId\": \"id\"", "\"DatabaseId\": \"id2\""), ("\"File\": \"vendas\"", "\"File\": \"outro\""), ("\"Seal\": \"", "\"Seal\": \"0"), ("\"Seal\"", "\"Selo\""),
                 })
        {
            Assert.Contains(from, text);
            await File.WriteAllTextAsync(path, text.Replace(from, to));
            var shown = await OnlyBackup();
            Assert.False(shown.IsTrusted);
            Assert.Equal("Este backup foi alterado ou é de outro computador.", (await _pbi.Flow().RestoreMeasureAsync(shown, Question, Fine, Reports()))?.Message);
        }
        // Another computer, or the key was lost.
        await File.WriteAllTextAsync(path, text);
        Assert.True((await OnlyBackup()).IsTrusted);
        Assert.False(Assert.Single((await new BackupStore(_folder, new VersionKeyStore(Path.Combine(_folder, "outro"))).ListAsync(ReportPath, "id")).Measures).IsTrusted);
        Assert.Equal(before, _pbi.Text);
        Assert.Empty(_pbi.Log);
    }

    [Fact]
    public async Task A_backup_that_is_not_of_one_measure_restores_nothing_this_way()
    {
        await _pbi.Flow().WriteProposedTextsAsync([Text(Description, "1")], Question, Good);
        var texts = Assert.Single((await List()).Backups);
        Assert.NotNull(await _pbi.Flow().RestoreMeasureAsync(texts, Question, Fine, Reports()));
        await _pbi.Flow().WriteProposalAsync(NewDax, Question, Good);
        Assert.Equal("Este backup é de outro arquivo.", (await _pbi.Flow().RestoreMeasureAsync(await OnlyBackup() with { Origin = BackupOrigin.OtherFile }, Question, Fine, Reports()))?.Message);
        // Whoever makes an entry without looking at the seal gets one that restores nothing.
        Assert.False(new BackupEntry("b.json", (await OnlyBackup()).Backup, BackupOrigin.ThisFile).IsTrusted);
        Assert.Equal(Edit.After, _pbi.Sales.Measures["Total"].Expression);
    }

    // ---- Comparing with the model ----

    [Fact]
    public void The_plan_says_what_became_of_each_measure()
    {
        RestoreState Dax(string expression, string? tag = "tag-total", string name = "Total")
        {
            _pbi.Sales.Measures.Clear();
            _pbi.Sales.Measures.Add(new Measure { Name = name, Expression = expression, LineageTag = tag });
            return RestorePlanner.Plan(new MeasureWrite { Edit = Edit }, _pbi.Snapshot).State;
        }
        Assert.Equal(RestoreState.AsWritten, Dax(Edit.After));
        Assert.Equal(RestoreState.AsWritten, Dax(Edit.After + "\r\n"));
        Assert.Equal(RestoreState.AlreadyThere, Dax(Edit.Before));
        Assert.Equal(RestoreState.Changed, Dax("3"));
        Assert.Equal(RestoreState.Missing, Dax(Edit.After, "tag-outra"));
        Assert.Equal(RestoreState.Missing, Dax(Edit.After, name: "Total 2"));

        // Another layout of the same DAX can also be taken back.
        _pbi.Sales.Measures.Clear();
        _pbi.Sales.Measures.Add(new Measure { Name = "Total", Expression = "1 ", LineageTag = "tag-total" });
        Assert.Equal("1", RestorePlanner.Plan(new MeasureWrite { Edit = new("Vendas", "Total", "tag-total", "1", "1 ") }, _pbi.Snapshot).Back!.Edit!.After);
    }

    [Fact]
    public void A_created_measure_is_the_one_with_its_tag()
    {
        RestoreMeasure Plan(Action<Measure>? change = null)
        {
            _pbi.Sales.Measures.Clear();
            Assert.Empty(MeasureStager.Stage(_pbi.Model, new() { Created = Margin }));
            change?.Invoke(_pbi.Sales.Measures["Margem"]);
            return RestorePlanner.Plan(new MeasureWrite { Created = Margin }, _pbi.Snapshot);
        }
        Assert.Equal((RestoreState.AsWritten, Margin), (Plan().State, Plan().Back?.Deleted));
        Assert.Equal((RestoreState.Missing, null), (Plan(m => m.LineageTag = "outra").State, Plan(m => m.LineageTag = "outra").Back));
        foreach (var change in new Action<Measure>[]
                 {
                     m => m.Name = "Sobra", m => m.Expression = "1", m => m.FormatString = "0", m => m.DisplayFolder = "", m => m.Description = "x", m => m.IsHidden = true,
                     m => m.FormatStringDefinition = new FormatStringDefinition { Expression = "\"0\"" }, m => m.KPI = new KPI { StatusExpression = "1" },
                 })
            Assert.Equal((RestoreState.Changed, null), (Plan(change).State, Plan(change).Back));
    }
}
