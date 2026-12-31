using System.IO;
using System.Text.Json;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files;
using PbiQuality.Files.Versions;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;

namespace PbiQuality.Tests.App;

/// <summary>The exception of CLAUDE.md rule 2, from the list to the result: check, confirmation, backup, delete, undo and restore.</summary>
public class DeleteColumnsTests
{
    private const string Path = @"C:\x\vendas.pbix";
    private static readonly PowerBiInstance Pbi = new(1, "vendas", Path);

    private static ColumnSnapshot Column(string name, string? dax = null, bool query = false) =>
        new() { Table = "vendas", Name = name, DataType = "Double", Kind = query ? ColumnKind.Data : ColumnKind.Calculated, Expression = dax, SourceColumn = query ? name + "_origem" : null };

    private static readonly QueryFacts Query = new(QueryKind.Table, "vendas") { Mode = "Import", End = QueryEnd.Step, ResultStep = "Tipos", Steps = [new(1, "Fonte"), new(2, "Tipos")] };

    private static readonly ModelSnapshot Model = new()
    {
        DatabaseName = "db", DatabaseId = "id", Queries = [Query],
        Tables =
        [
            new()
            {
                Name = "vendas",
                Columns = [Column("valor", query: true), Column("obs", query: true), Column("cor \"x\"", query: true), Column("faixa", query: true), Column("peso", query: true), Column("Dobro", "vendas[valor] * 2"), Column("Triplo", "vendas[valor] * 3"),
                    Column("Base", "1"), Column("Usa base", "vendas[Base] + 1"), Column("Nível", "2")],
                Hierarchies = [new() { Table = "vendas", Name = "H", LevelColumns = ["Nível", "faixa"] }],
            },
            new() { Name = "medidas", Measures = [new() { Table = "medidas", Name = "Total", Expression = "SUM ( vendas[valor] )" }, new() { Table = "medidas", Name = "Velha", Expression = "SUM ( vendas[peso] )" }] },
        ],
    };

    /// <summary>A query that only the user can change.</summary>
    private static readonly ModelSnapshot ByHand = Model with { Queries = [Query with { Mode = "DirectQuery" }] };

    private static ReportUsage Report(params string[] columns) => new(Path, ReportFormat.PbixLegacy, new DateTime(2026, 12, 28, 9, 5, 0),
        [Use(new FieldRef("medidas", "Total", FieldKind.Measure)), .. columns.Select(c => Use(new FieldRef("vendas", c, FieldKind.Column)))]) { VisualCount = 1 };
    private static FieldUse Use(FieldRef field) => new(field, new UsageLocation(UsageSource.Visual, "Página 1", "Cartão"));

    private sealed class Services : IModelService, IColumnService, IBackupStore, IConfirmationService, IReportService, IUserFiles, ISnapshotStore
    {
        public List<string> Log { get; } = [];
        private static readonly Fingerprint Key = Fingerprint.Temporary();
        public Func<ReportUsage> Report { get; set; } = () => DeleteColumnsTests.Report();
        public Func<ColumnToRemove, IReadOnlyList<string>> Blocks { get; set; } = _ => [];
        public RemovalResult? Result { get; set; }
        public RecreationResult? Recreation { get; set; }
        public ModelSnapshot Model { get; set; } = DeleteColumnsTests.Model;
        public bool Yes { get; set; } = true;
        public Exception? BackupError { get; set; }
        public Exception? RemoveError { get; set; }
        public string? Question { get; private set; }
        public ModelBackup? Backup { get; private set; }
        public Task Checking { get; set; } = Task.CompletedTask;
        public string Folder => "x";

        public async Task<IReadOnlyList<ColumnCheck>> CheckAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ColumnToRemove> columns)
        {
            Log.Add("check");
            await Checking;
            return columns.Select(c => Blocks(c) is { Count: > 0 } blocks ? new ColumnCheck(c, null, blocks) : new ColumnCheck(c, new RemovedColumn(c.Table, c.Name, c.Expression, "{}") { SourceColumn = c.SourceColumn }, [])).ToList();
        }

        /// <summary>False: Power BI answers the opposite of what was written.</summary>
        public bool HasSteps { get; set; } = true;
        private bool _written;
        public IReadOnlyList<AddedStep>? Steps { get; private set; }
        public Fingerprint GetKey() => Key;

        public Task<IReadOnlyList<AddedStep>> PlanStepsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns, Fingerprint print)
        {
            Log.Add("plan");
            Assert.Same(Key, print);
            return Task.FromResult<IReadOnlyList<AddedStep>>(columns.Where(c => c.IsFromQuery).GroupBy(c => c.Table).Select(t => new AddedStep(t.Key, AddedStep.BaseName, t.Select(c => c.SourceColumn!).ToList(), "p", "b")).ToList());
        }

        public Task<bool> HasStepsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<AddedStep> steps, Fingerprint print)
        {
            Log.Add("look");
            return Task.FromResult(HasSteps == _written);
        }

        public Task<RemovalResult> RemoveAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep> steps, Fingerprint? print)
        {
            Steps = steps;
            _written = true;
            Log.Add("remove " + string.Join(", ", columns.Select(c => c.Name)));
            if (RemoveError is not null) return Task.FromException<RemovalResult>(RemoveError);
            return Task.FromResult(Result ?? new RemovalResult(columns, [], []));
        }

        public Task<RecreationResult> RecreateAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep> steps, Fingerprint? print)
        {
            Steps = steps;
            _written = false;
            Log.Add("recreate " + string.Join(", ", columns.Select(c => c.Name)));
            return Task.FromResult(Recreation ?? new RecreationResult(columns, [], []));
        }

        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) { Log.Add("ask"); Question = $"{title}|{message}|{primary}|{cancel}"; return Task.FromResult(Yes); }
        public Task<bool> ConfirmDeletionAsync(string title, string message, string primary, string cancel) { Log.Add("danger"); Question = $"{title}|{message}|{primary}|{cancel}"; return Task.FromResult(Yes); }

        public Task<string> SaveAsync(ModelBackup backup)
        {
            Log.Add("backup");
            Backup = backup;
            return BackupError is null ? Task.FromResult("b.json") : Task.FromException<string>(BackupError);
        }

        public Task<BackupList> ListAsync(string? modelPath, string databaseId) =>
            Task.FromResult(new BackupList(Backup is null ? [] : [new BackupEntry("b.json", Backup, BackupOrigin.ThisFile)], 0));

        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => Task.FromResult<IReadOnlyList<PowerBiInstance>>([Pbi]);
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => Task.FromResult(Pbi);
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => Task.FromResult(Model);
        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) => throw new NotSupportedException();
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public string? Locate(PowerBiInstance instance) => Path;
        public Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default) { Log.Add("report"); return Task.FromResult(Report()); }
        public string? Pick { get; set; }
        public string? PickReport() => Pick;
        public string? PickCsvDestination(string suggestedName) => null;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content) => Task.CompletedTask;
        public Task<string> SaveAsync(ModelSnapshot snapshot, string? fileName) => Task.FromResult("");
        public void OpenFolder(string? selectFile = null) { }
        public void OpenFolder() { }
    }

    private static async Task<DeleteColumnsViewModel> Page(Services s, Func<string, Task<string?>>? keep = null, Action<string>? copy = null, ModelSnapshot? model = null, ModelWriteFlow? flow = null)
    {
        model ??= Model;
        var usage = new UsageViewModel(model, s, s, _ => { });
        await usage.LoadAsync(Path);
        var vm = new DeleteColumnsViewModel(model, flow ?? new ModelWriteFlow(model, Pbi, s, s, s, s), new EditSession(), usage, s, copy ?? (_ => { }), keep);
        s.Log.Clear();
        return vm;
    }

    private static ColumnRow Row(DeleteColumnsViewModel vm, string name) => vm.Items.Single(r => r.Name == name);

    private static async Task<DeleteColumnsViewModel> Checked(Services s, Func<string, Task<string?>>? keep = null, params string[] names)
    {
        var vm = await Page(s, keep);
        foreach (var name in names.Length == 0 ? ["Dobro"] : names) Row(vm, name).IsSelected = true;
        await vm.CheckCommand.ExecuteAsync(null);
        return vm;
    }

    // ---- Which ones ----

    [Fact]
    public async Task Only_a_column_without_use_can_be_marked()
    {
        var vm = await Page(new Services());

        Assert.Equal(["cor \"x\"", "Dobro", "obs", "Triplo", "Usa base"], vm.Items.Where(r => r.CanSelect).Select(r => r.Name).Order());
        Assert.All(vm.Items, r => Assert.False(r.IsSelected));
        Assert.StartsWith("É usada por ", Row(vm, "Base").Reason);
        Assert.Contains("Tire primeiro quem usa", Row(vm, "Base").Reason);
        Assert.Contains("a consulta vendas ganha no fim uma etapa que tira a coluna, que lá se chama obs_origem", Row(vm, "obs").Note);
        Assert.Contains("a consulta muda ao excluir", Row(vm, "obs").AccessibleName);
        Assert.Null(Row(vm, "Dobro").Note);
        // The calculated ones first, each kind in one piece.
        Assert.Equal(2, vm.Items.Select(r => r.Group).Distinct().Count());
        Assert.Equal(vm.Items.Select(r => r.IsFromQuery), vm.Items.Select(r => r.IsFromQuery).Order());
        Assert.DoesNotContain(vm.Items, r => r.Name == "valor");
        Assert.DoesNotContain(vm.Items, r => r.CanSelect && r.Name == "Nível");
    }

    [Theory]
    [InlineData(TableKind.FieldParameter, ColumnKind.Calculated)]
    [InlineData(TableKind.CalculationGroup, ColumnKind.Calculated)]
    [InlineData(TableKind.AutoDate, ColumnKind.Calculated)]
    [InlineData(TableKind.Calculated, ColumnKind.CalculatedTableColumn)]
    public void What_Power_BI_or_a_calculated_table_keeps_is_blocked(TableKind table, ColumnKind kind)
    {
        var model = Model with { Tables = [Model.Tables[0] with { Kind = table, Columns = [Column("Dobro", "1") with { Kind = kind }] }, Model.Tables[1]] };
        var usage = UsageAnalyzer.Analyze(model, [Report()], []);
        Assert.DoesNotContain(RemovalCandidates.Of(model, usage), c => c.Status != RemovalStatus.Blocked);
    }

    [Fact]
    public void An_ignored_finding_is_blocked_with_its_reason()
    {
        var usage = UsageAnalyzer.Analyze(Model, [Report()], []);
        var candidate = RemovalCandidates.Of(Model, usage, c => c.Name == "Dobro" ? "vou usar" : null).Single(c => c.Column.Name == "Dobro");
        Assert.Equal((RemovalStatus.Blocked, "Você ignorou este achado: vou usar"), (candidate.Status, candidate.Reason));
    }

    [Fact]
    public void Nothing_can_be_deleted_when_a_report_was_not_read_whole()
    {
        string? Problem(params ReportUsage[] reports) => RemovalCandidates.ProblemOf(UsageAnalyzer.Analyze(Model, reports, []));
        Assert.Null(Problem(Report()));
        Assert.StartsWith("Nenhum relatório foi lido", RemovalCandidates.ProblemOf(null));
        Assert.StartsWith("Nenhum relatório foi lido", Problem());
        Assert.Contains("não pôde ser lida", Problem(Report() with { UnreadableParts = 1 }));
        Assert.Contains("não pôde ser lida", Problem(Report() with { MeasuresUnreadable = true }));
        Assert.Contains("não pôde ser lido", RemovalCandidates.ProblemOf(UsageAnalyzer.Analyze(Model, [Report()], [new ReportFailure("b.pbix", "sumiu")])));
        var other = new ReportUsage("o.pbix", ReportFormat.PbixLegacy, DateTime.Now, [Use(new FieldRef("x", "a", FieldKind.Column)), Use(new FieldRef("x", "b", FieldKind.Column)), Use(new FieldRef("x", "c", FieldKind.Column))]) { VisualCount = 1 };
        Assert.Contains("de outro modelo", Problem(other));
    }

    [Fact]
    public async Task The_step_for_a_query_has_all_the_unused_columns_of_the_table()
    {
        string? copied = null;
        var vm = await Page(new Services(), copy: t => copied = t, model: ByHand);
        vm.SelectedItem = Row(vm, "obs");
        Assert.Equal((false, "Só dá para tirar no Power Query"), (vm.SelectedItem.CanSelect, vm.SelectedItem.StatusText));
        Assert.Contains("\"obs_origem\"", vm.QueryStep);
        Assert.Contains("\"cor \"\"x\"\"_origem\"", vm.QueryStep);
        Assert.StartsWith("= Table.RemoveColumns(#\"Tipos\", {", vm.QueryStep);
        Assert.StartsWith("Tira as 2 colunas", vm.QueryStepNote); // not the one in a hierarchy, nor the one a measure uses
        Assert.All(new[] { "faixa", "peso" }, name => Assert.DoesNotContain(vm.Items, r => r.IsByHand && r.Name == name));
        Assert.DoesNotContain("faixa", vm.QueryStep);
        Assert.DoesNotContain("peso", vm.QueryStep);
        vm.CopyQueryStepCommand.Execute(null);
        Assert.Equal((vm.QueryStep, "Etapa copiada."), (copied, vm.CopyMessage));
        vm.SelectedItem = Row(vm, "Dobro");
        Assert.Null(vm.QueryStep);
        Assert.Null(vm.CopyMessage);
    }

    [Fact]
    public async Task Only_what_a_search_found_can_be_marked_at_once()
    {
        var vm = await Page(new Services());
        Assert.False(vm.CanMarkFound);
        vm.SearchText = "tripl";
        Assert.Equal((true, "Marcar a encontrada"), (vm.CanMarkFound, vm.MarkFoundText));
        vm.MarkFoundCommand.Execute(null);
        vm.SearchText = "";
        Assert.Equal(["Triplo"], vm.Items.Where(r => r.IsSelected).Select(r => r.Name));
        Assert.Equal(("1 coluna marcada", "Conferir 1 coluna"), (vm.MarkedText, vm.CheckText));
    }

    // ---- The check ----

    [Fact]
    public async Task Deleting_needs_the_check_and_the_acknowledgement()
    {
        var s = new Services();
        var vm = await Page(s);
        Assert.False(vm.CheckCommand.CanExecute(null));
        Row(vm, "Dobro").IsSelected = true;
        vm.IsUnderstood = true;
        Assert.False(vm.DeleteCommand.CanExecute(null));

        vm.IsUnderstood = false;
        await vm.CheckCommand.ExecuteAsync(null);
        Assert.Equal(["report", "check"], s.Log);
        Assert.True(vm.IsChecked);
        Assert.Equal("Nenhum uso encontrado", Row(vm, "Dobro").StatusText);
        Assert.Equal("Conferência pronta: nenhum uso encontrado da coluna marcada.", vm.CheckResult);
        Assert.Contains("salvo em 28/12/2026 às 09:05", vm.CheckedWhat);
        Assert.False(vm.DeleteCommand.CanExecute(null));
        vm.IsUnderstood = true;
        Assert.True(vm.DeleteCommand.CanExecute(null));

        // Another mark asks for another check, and for the acknowledgement again.
        Row(vm, "Triplo").IsSelected = true;
        Assert.Equal((false, false, false), (vm.IsChecked, vm.IsUnderstood, vm.DeleteCommand.CanExecute(null)));
    }

    [Fact]
    public async Task What_the_open_model_or_a_report_uses_is_blocked_and_unmarked()
    {
        var s = new Services { Blocks = c => c.Name == "Triplo" ? ["Ordena a coluna vendas[valor]."] : [] };
        var vm = await Page(s);
        foreach (var name in new[] { "Dobro", "Triplo", "Usa base" }) Row(vm, name).IsSelected = true;
        s.Report = () => Report("Usa base"); // saved since the page read it
        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal((false, "Ordena a coluna vendas[valor]."), (Row(vm, "Triplo").CanSelect, Row(vm, "Triplo").Reason));
        Assert.False(Row(vm, "Usa base").CanSelect);
        Assert.Contains("Página 1", Row(vm, "Usa base").Reason);
        Assert.Equal(["Dobro"], vm.Items.Where(r => r.IsSelected).Select(r => r.Name));
        Assert.True(vm.IsChecked);
        Assert.Equal("Conferência pronta: 1 sem uso encontrado, 2 bloqueadas.", vm.CheckResult);
    }

    [Fact]
    public async Task A_check_of_other_marks_is_not_used_and_says_so()
    {
        var gate = new TaskCompletionSource();
        var s = new Services { Checking = gate.Task };
        var vm = await Page(s);
        Row(vm, "Dobro").IsSelected = true;
        var check = vm.CheckCommand.ExecuteAsync(null);
        Row(vm, "Triplo").IsSelected = true;
        gate.SetResult();
        await check;
        Assert.Equal((false, "A lista mudou durante a conferência. Confira de novo."), (vm.IsChecked, vm.CheckResult));
    }

    [Fact]
    public async Task A_report_that_cannot_be_read_now_stops_the_check()
    {
        var s = new Services();
        var vm = await Page(s);
        Row(vm, "Dobro").IsSelected = true;
        s.Report = () => throw new ReportFileException("sumiu", isMissing: true);
        await vm.CheckCommand.ExecuteAsync(null);
        Assert.Equal("Não dá para conferir", vm.ErrorTitle);
        Assert.False(vm.IsChecked);
        Assert.DoesNotContain("check", s.Log);
    }

    // ---- Deleting ----

    [Fact]
    public async Task The_order_is_confirmation_reports_version_backup_and_model()
    {
        var s = new Services();
        var kept = "";
        var vm = await Checked(s, c => { s.Log.Add("version"); kept = c; return Task.FromResult<string?>(null); }, "Dobro", "Triplo");
        s.Log.Clear();
        vm.IsUnderstood = true;
        Assert.True(vm.KeepsVersion);
        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(["danger", "report", "version", "backup", "remove Dobro, Triplo"], s.Log);
        Assert.Equal("Antes de excluir 2 colunas", kept);
        Assert.StartsWith("Excluir 2 colunas do modelo?|vendas[Dobro]\nvendas[Triplo]", s.Question);
        Assert.Contains(vm.NotChecked, s.Question);
        Assert.EndsWith("|Excluir 2 colunas|Cancelar", s.Question);
        Assert.Equal((WriteKind.Remove, 2, 0), (s.Backup!.Kind, s.Backup.Removals!.Count, s.Backup.Changes.Count));
        Assert.Null(vm.ErrorTitle);
    }

    [Fact]
    public async Task Nothing_is_deleted_without_the_yes_or_without_the_backup()
    {
        var s = new Services { Yes = false };
        var vm = await Checked(s);
        vm.IsUnderstood = true;
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal("danger", s.Log[^1]);
        Assert.Null(vm.ErrorTitle);

        s.Yes = true;
        s.BackupError = new IOException("disco cheio");
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal("Nada foi excluído", vm.ErrorTitle);
        Assert.Equal("Não foi possível salvar o backup. O modelo continua como estava.", vm.ErrorMessage);
        Assert.Contains("disco cheio", vm.ErrorDetail);
        Assert.DoesNotContain(s.Log, l => l.StartsWith("remove"));
    }

    [Fact]
    public async Task A_report_that_comes_while_the_version_is_kept_counts_too()
    {
        var s = new Services { Pick = "outro.pbix" };
        var usage = new UsageViewModel(Model, s, s, _ => { });
        await usage.LoadAsync(Path);
        var vm = new DeleteColumnsViewModel(Model, new ModelWriteFlow(Model, Pbi, s, s, s, s), new EditSession(), usage, s, _ => { }, async _ =>
        {
            s.Report = () => Report("Dobro");
            await usage.Reports.AddCommand.ExecuteAsync(null);
            return null;
        });
        Row(vm, "Dobro").IsSelected = true;
        await vm.CheckCommand.ExecuteAsync(null);
        vm.IsUnderstood = true;
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(2, usage.Reports.Items.Count);
        Assert.StartsWith("O relatório mudou depois da conferência:\nvendas[Dobro]: ", vm.ErrorMessage);
        Assert.DoesNotContain("backup", s.Log);
    }

    [Fact]
    public async Task A_use_saved_after_the_check_or_a_version_that_fails_stops_it()
    {
        var s = new Services();
        var vm = await Checked(s, _ => Task.FromResult<string?>("disco cheio."));
        vm.IsUnderstood = true;
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Contains("Não foi possível guardar a versão antes: disco cheio.", vm.ErrorMessage);

        s.Report = () => Report("Dobro");
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.StartsWith("O relatório mudou depois da conferência:\nvendas[Dobro]: ", vm.ErrorMessage);
        Assert.DoesNotContain("backup", s.Log);
    }

    [Fact]
    public async Task What_changed_in_the_model_meanwhile_stops_it()
    {
        var s = new Services { Result = new RemovalResult([], [new ColumnCheck(new("vendas", "Dobro", "x"), null, ["Usada no DAX da medida [Nova]."])], []) };
        var vm = await Checked(s);
        vm.IsUnderstood = true;
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(("Nada foi excluído", "O modelo mudou depois da conferência:\nvendas[Dobro]: Usada no DAX da medida [Nova]."), (vm.ErrorTitle, vm.ErrorMessage));

        s.RemoveError = new ModelWriteException("O Power BI recusou.", new InvalidOperationException());
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal("O Power BI recusou.", vm.ErrorMessage);
        Assert.False(vm.IsWriting);
    }

    // ---- Columns from a query ----

    [Fact]
    public void Without_the_facts_of_the_query_or_with_another_one_that_uses_it_nothing_is_offered()
    {
        RemovalCandidate Obs(params QueryFacts[]? queries)
        {
            var model = Model with { Queries = queries };
            return RemovalCandidates.Of(model, UsageAnalyzer.Analyze(model, [Report()], [])).Single(c => c.Column.Name == "obs");
        }
        Assert.Equal(RemovalStatus.Candidate, Obs(Query, new(QueryKind.Table, "outra")).Status);
        Assert.Equal((RemovalStatus.Blocked, "A consulta desta tabela não pôde ser lida."), (Obs(null).Status, Obs(null).Reason));
        var used = Obs(Query, new(QueryKind.Unloaded, "base") { Uses = ["vendas"] }, new(QueryKind.Table, "resumo") { Uses = ["vendas"] });
        Assert.Equal((RemovalStatus.Blocked, "As consultas base, resumo usam esta consulta. Se precisar da coluna, a atualização do relatório inteiro falha sem ela."), (used.Status, used.Reason));
        Assert.Equal(RemovalStatus.Blocked, Obs(Query with { MayUseAny = true }).Status);
        var alone = Model with { Tables = [Model.Tables[0] with { Columns = Model.Tables[0].Columns.Where(c => c.Kind != ColumnKind.Data || c.Name == "obs").ToList() }, .. Model.Tables.Skip(1)] };
        Assert.Equal(QueryBlock.LastColumn, RemovalCandidates.Of(alone, UsageAnalyzer.Analyze(alone, [Report()], [])).Single(c => c.Column.Name == "obs").Reason);
        Assert.Equal(RemovalStatus.Blocked, Obs(Query, new(QueryKind.Unloaded, "base") { IsReadable = false }).Status);
        Assert.Equal(RemovalStatus.ByHand, Obs(Query with { IsReadable = false }).Status);
        Assert.Equal(RemovalStatus.ByHand, Obs(Query with { IsIncremental = true }).Status);
        Assert.Equal(RemovalStatus.ByHand, Obs(Query with { Partitions = 2 }).Status);
        Assert.Equal(RemovalStatus.ByHand, Obs(Query with { End = QueryEnd.Expression }).Status);
    }

    private static ModelWriteFlow Flow(Services s, bool? pending = false, ModelSnapshot? model = null) => new(model ?? Model, Pbi, s, s, s, s)
    {
        Settle = () => { s.Log.Add("wait"); return Task.CompletedTask; }, HasPendingQueries = () => pending,
    };

    [Fact]
    public async Task A_column_from_a_query_goes_with_its_step_and_the_tool_waits_for_Power_BI()
    {
        var s = new Services();
        var flow = Flow(s);
        ColumnBatch? written = null;
        flow.ColumnsWritten += b => { s.Log.Add("done"); written = b; };
        var vm = await Page(s, flow: flow);
        foreach (var name in new[] { "Dobro", "obs", "cor \"x\"" }) Row(vm, name).IsSelected = true;
        Assert.Equal("3 colunas marcadas: 1 calculada e 2 da consulta vendas", vm.MarkedText);
        await vm.CheckCommand.ExecuteAsync(null);
        Assert.Contains("Consultas do Power Query", vm.CheckedWhat);
        vm.IsUnderstood = true;
        s.Log.Clear();
        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(["danger", "report", "plan", "backup", "remove Dobro, cor \"x\", obs", "wait", "look", "done"], s.Log);
        Assert.Contains("Coluna calculada:\nvendas[Dobro]\n\nDo Power Query. A consulta ganha uma etapa no fim, \"Colunas Removidas (PbiQuality)\", e o resto dela não muda:\nvendas: cor \"x\", obs", s.Question);
        Assert.Contains("Feche antes o editor do Power Query", s.Question);
        Assert.Equal(["cor \"x\"_origem", "obs_origem"], Assert.Single(s.Backup!.Steps!).Columns);
        Assert.Same(s.Backup.Steps, s.Steps);
        Assert.Empty(written!.Notes);
        var after = new DeleteColumnsViewModel(Model, flow, new EditSession { LastColumns = written }, new UsageViewModel(Model, s, s, _ => { }), s, _ => { });
        Assert.Contains("A consulta vendas ganhou uma etapa no fim. Agora salve no Power BI Desktop (Ctrl+S) e só depois use Atualizar", after.LastMessage);
        s.Log.Clear();
        s.Recreation = new RecreationResult(written.Columns, [], []) { RemovedSteps = written.Steps };
        await after.UndoCommand.ExecuteAsync(null);
        Assert.Equal(["ask", "recreate Dobro, cor \"x\", obs", "wait", "look", "done"], s.Log);
        Assert.Empty(written.Notes);
        Assert.Contains("vendas[obs], da consulta vendas", s.Question);
        Assert.Same(written.Steps, s.Steps);
    }

    [Fact]
    public async Task A_step_that_cannot_be_seen_afterwards_is_a_warning_and_not_a_failure()
    {
        var s = new Services { HasSteps = false };
        var flow = Flow(s);
        ColumnBatch? written = null;
        flow.ColumnsWritten += b => written = b;
        var vm = await Page(s, flow: flow);
        Row(vm, "obs").IsSelected = true;
        await vm.CheckCommand.ExecuteAsync(null);
        vm.IsUnderstood = true;
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Null(vm.ErrorTitle);
        Assert.Contains("Não deu para confirmar a etapa na consulta vendas.", Assert.Single(written!.Notes));

        s.Recreation = new RecreationResult(written.Columns, [], []) { RemovedSteps = written.Steps };
        await flow.UndoDeletionAsync(written, new("t", "m", "p"));
        Assert.Equal(WriteKind.Undo, written.Kind);
        Assert.Contains("Não deu para confirmar que a etapa saiu da consulta.", Assert.Single(written.Notes));
    }

    [Fact]
    public async Task What_Power_BI_says_about_a_query_is_not_shown()
    {
        const string quote = "Sql.Database(\"servidor-secreto\")";
        foreach (var error in new Exception[] { new ModelWriteException("O Power BI Desktop recusou a alteração. Nada foi gravado.", new InvalidOperationException(quote)), new InvalidOperationException(quote) })
        {
            var s = new Services { RemoveError = error };
            var vm = await Page(s, flow: Flow(s));
            Row(vm, "obs").IsSelected = true;
            await vm.CheckCommand.ExecuteAsync(null);
            vm.IsUnderstood = true;
            await vm.DeleteCommand.ExecuteAsync(null);
            Assert.Equal("Nada foi excluído", vm.ErrorTitle);
            Assert.Contains("InvalidOperationException, código 0x", vm.ErrorDetail);
            Assert.DoesNotContain("servidor-secreto", vm.ErrorDetail + vm.ErrorMessage);
        }
    }

    [Fact]
    public async Task Changes_of_the_editor_that_were_not_applied_block_only_the_columns_from_queries()
    {
        var s = new Services();
        var vm = await Page(s, flow: Flow(s, pending: true));
        foreach (var name in new[] { "Dobro", "obs" }) Row(vm, name).IsSelected = true;
        await vm.CheckCommand.ExecuteAsync(null);
        Assert.Equal((true, false), (Row(vm, "Dobro").IsFree, Row(vm, "obs").CanSelect));
        Assert.Contains("ainda não foram aplicadas", Row(vm, "obs").Reason);

        // A project that could not be looked at blocks too.
        Assert.Contains("Não foi possível conferir na pasta do projeto", await Flow(s, pending: null).ProblemOfQueriesAsync());

        // Saved after the check: the gate looks again.
        var column = new RemovedColumn("vendas", "obs", "", "{}") { SourceColumn = "obs" };
        var failure = await Flow(s, pending: true).DeleteColumnsAsync([column], new("t", "m", "p"), _ => Task.FromResult<WriteFailure?>(null));
        Assert.Contains("ainda não foram aplicadas", failure!.Message);
        Assert.DoesNotContain("backup", s.Log);
    }

    // ---- The result, in the whole window ----

    private static ModelSnapshot Without(string name) => Model with { Tables = [Model.Tables[0] with { Columns = Model.Tables[0].Columns.Where(c => c.Name != name).ToList() }, Model.Tables[1]] };

    [Fact]
    public Task The_result_stays_after_the_model_is_read_again_and_can_be_undone() => UiThread.Run(async () =>
    {
        var s = new Services();
        var main = new MainViewModel(s, s, _ => { }, s, s, s, s, columns: s);
        await main.StartAsync(null);
        await UiThread.Until(() => main.Model?.Deletion is { ShowList: true });
        var opened = 0;
        main.DeletionPageRequested += () => opened++;
        main.OpenDeletionCommand.Execute(null);
        Assert.Equal(1, opened);

        var before = main.Model!.Deletion!;
        Row(before, "Dobro").IsSelected = true;
        await before.CheckCommand.ExecuteAsync(null);
        before.IsUnderstood = true;
        s.Model = Without("Dobro");
        await before.DeleteCommand.ExecuteAsync(null);
        await UiThread.Until(() => main.Model?.Deletion is { HasLast: true, ShowList: true });
        var after = main.Model!.Deletion!;
        Assert.True(main.ModelChanged);
        Assert.Equal(("1 coluna excluída", true, Wpf.Ui.Controls.InfoBarSeverity.Success), (after.LastTitle, after.CanUndoLast, after.LastSeverity));
        Assert.Contains("vendas[Dobro]. Nada passou a ter erro", after.LastMessage);
        Assert.DoesNotContain(after.Items, r => r.Name == "Dobro");

        s.Model = Model;
        await after.UndoCommand.ExecuteAsync(null);
        await UiThread.Until(() => main.Model?.Deletion is { CanUndoLast: false, HasLast: true });
        Assert.Equal(["ask", "recreate Dobro"], s.Log.Where(l => l is not "report").TakeLast(2));
        Assert.Equal("1 coluna voltou", main.Model!.Deletion!.LastTitle);
        Assert.Contains("só depois use Atualizar", main.Model.Deletion.LastMessage);
    });

    [Fact]
    public void New_errors_are_the_first_thing_said()
    {
        var edits = new EditSession { LastColumns = new ColumnBatch("id", WriteKind.Remove, [new("vendas", "Dobro", "1", "{}")], "b.json") { NewErrors = [new ModelError("medida [M]", "não existe")] } };
        var s = new Services();
        var vm = new DeleteColumnsViewModel(Model, new ModelWriteFlow(Model, Pbi, s, s, s, s), edits, new UsageViewModel(Model, s, s, _ => { }), s, _ => { });
        Assert.Equal((Wpf.Ui.Controls.InfoBarSeverity.Error, "Depois de excluir, 1 item passou a ter erro"), (vm.LastSeverity, vm.LastTitle));
        Assert.StartsWith("Medida [M]: não existe", vm.LastMessage);

        edits.LastColumns = edits.LastColumns with { NewErrors = [], Bytes = 5 * 1024 * 1024 };
        vm = new DeleteColumnsViewModel(Model, new ModelWriteFlow(Model, Pbi, s, s, s, s), edits, new UsageViewModel(Model, s, s, _ => { }), s, _ => { });
        Assert.StartsWith("vendas[Dobro]. Ocupava 5,0 MB. Nada passou", vm.LastMessage);

        edits.LastColumns = edits.LastColumns with { Kind = WriteKind.Undo, NewErrors = [new ModelError("medida [M]", "não existe")] };
        vm = new DeleteColumnsViewModel(Model, new ModelWriteFlow(Model, Pbi, s, s, s, s), edits, new UsageViewModel(Model, s, s, _ => { }), s, _ => { });
        Assert.Equal((Wpf.Ui.Controls.InfoBarSeverity.Error, "Depois de recriar, 1 item passou a ter erro", false), (vm.LastSeverity, vm.LastTitle, vm.CanUndoLast));
    }

    // ---- Backup and restore ----

    private static ModelBackup Removal(params RemovedColumn[] columns) =>
        new("vendas", "s", "id", new DateTime(2026, 12, 28, 10, 0, 0), "2.2.0", []) { Kind = WriteKind.Remove, FilePath = Path, Removals = columns };

    [Fact]
    public void A_backup_of_columns_is_read_back_and_a_strange_one_is_refused()
    {
        var column = new RemovedColumn("vendas", "Dobro", "1", "{\"name\":\"Dobro\"}");
        string Json(ModelBackup b) => JsonSerializer.Serialize(b, JsonFiles.Options);
        Assert.Equal([column], BackupReader.Parse(Json(Removal(column))).Removals);
        Assert.DoesNotContain("Removals", Json(new ModelBackup("v", "s", "id", DateTime.Now, "1", [new("t", "m", "a", "b")])));

        foreach (var wrong in new[]
                 {
                     Removal(), Removal(column, column with { Name = "DOBRO" }), Removal(column with { Definition = "" }), Removal(column) with { Kind = WriteKind.Restore },
                     Removal(column) with { Removals = null }, Removal(column) with { Changes = [new("t", "m", "a", "b")] },
                 })
            Assert.Throws<BackupFileException>(() => BackupReader.Parse(Json(wrong)));
        Assert.Throws<BackupFileException>(() => BackupReader.Parse(Json(Removal(column)).Replace("\"Expression\":", "\"Outra\": 1, \"Expression\":")));
    }

    /// <summary>Rule 2: only what the tool deleted may be created.</summary>
    [Fact]
    public async Task A_backup_changed_by_hand_or_from_another_computer_is_shown_but_not_brought_back()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pbiq-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new BackupStore(folder);
            var path = await store.SaveAsync(Removal(new RemovedColumn("vendas", "Dobro", "vendas[valor] * 2", "{\"name\":\"Dobro\"}")));
            async Task<BackupEntry> Read(BackupStore from) => Assert.Single((await from.ListAsync(Path, "id")).Backups);
            Assert.True((await Read(store)).IsTrusted);
            Assert.False((await Read(new BackupStore(folder, new VersionKeyStore(System.IO.Path.Combine(folder, "outra"), "backups.key")))).IsTrusted);

            var original = await System.IO.File.ReadAllTextAsync(path);
            foreach (var (from, to) in new[] { ("valor] * 2", "valor] * 9"), ("\"Dobro\"", "\"Nova\""), ("\"vendas\"", "\"medidas\""), ("\"Seal\"", "\"Selo\""),
                ("\"DatabaseId\"", "\"Outro\""), ("\"FilePath\"", "\"Outro\"") })
            {
                Assert.Contains(from, original);
                await System.IO.File.WriteAllTextAsync(path, original.Replace(from, to));
                Assert.False((await Read(store)).IsTrusted);
            }
        }
        finally { Directory.Delete(folder, recursive: true); }

        // The gate refuses it too, whatever the page does; and what is not in the backup.
        var s = new Services();
        var flow = new ModelWriteFlow(Model, Pbi, s, s, s, s);
        var column = new RemovedColumn("vendas", "Nova", "1", "{}");
        var question = new WriteConfirmation("t", "m", "p");
        var entry = new BackupEntry("b.json", Removal(column), BackupOrigin.ThisFile);
        Assert.NotNull(await flow.RestoreColumnsAsync(entry with { IsTrusted = false }, [column], question));
        Assert.NotNull(await flow.RestoreColumnsAsync(entry, [column with { Expression = "2" }], question));
        Assert.NotNull(await flow.UndoDeletionAsync(new ColumnBatch("outro", WriteKind.Remove, [column], "b.json"), question));
        Assert.Empty(s.Log);
        Assert.Null(await flow.RestoreColumnsAsync(entry, [column], question));

        var row = new RemovedColumnRow(new("vendas", "Nova", "1", "{}"), Model, () => { }, isTrusted: false);
        Assert.Equal((false, false), (row.CanSelect, row.IsSelected));
        Assert.Contains("não recria", row.StateText);
    }

    private static readonly RemovedColumn FromQuery = new("vendas", "obs", "", "{\"name\":\"obs\"}") { SourceColumn = "obs_origem" };
    private static readonly AddedStep Step = new("vendas", AddedStep.BaseName, ["obs_origem"], "p", "b");

    [Fact]
    public async Task The_steps_are_in_the_backup_under_the_same_seal_and_the_old_backups_are_still_good()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pbiq-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new BackupStore(folder);
            var path = await store.SaveAsync(Removal(FromQuery) with { Steps = [Step] });
            async Task<BackupEntry> Read() => Assert.Single((await store.ListAsync(Path, "id")).Backups);
            var entry = await Read();
            Assert.True(entry.IsTrusted);
            Assert.True(Step.IsSame(Assert.Single(entry.Backup.Steps!)));
            var original = await System.IO.File.ReadAllTextAsync(path);
            await System.IO.File.WriteAllTextAsync(path, original.Replace("\"Print\": \"p\"", "\"Print\": \"q\""));
            Assert.False((await Read()).IsTrusted);
        }
        finally { Directory.Delete(folder, recursive: true); }

        // The seal of 2.2.0, as it was made there.
        var key = Fingerprint.Temporary();
        var old = Removal(new RemovedColumn("vendas", "Dobro", "1", "{}"));
        Assert.Equal(key.Of("""{"Use":"backup-removals","FilePath":"C:\\x\\vendas.pbix","DatabaseId":"id","CreatedAt":"2026-12-28T10:00:00","Removals":[{"Table":"vendas","Name":"Dobro","Expression":"1","Definition":"{}"}]}"""), old.SealWith(key));
    }

    [Fact]
    public void Steps_that_do_not_match_the_columns_refuse_the_backup()
    {
        string Json(ModelBackup b) => JsonSerializer.Serialize(b, JsonFiles.Options);
        var good = Removal(FromQuery) with { Steps = [Step] };
        Assert.NotNull(BackupReader.Parse(Json(good)).Steps);
        var calculated = new RemovedColumn("vendas", "Dobro", "1", "{}");
        foreach (var wrong in new[]
                 {
                     good with { Steps = null }, good with { Steps = [] }, good with { Steps = [Step, Step] }, good with { Steps = [Step with { Columns = ["obs_origem", "id"] }] },
                     good with { Steps = [Step with { Table = "outra" }] }, good with { Steps = [Step with { Name = "Tipos" }] }, good with { Steps = [Step with { Print = "" }] },
                     Removal(calculated) with { Steps = [Step] }, Removal(FromQuery with { Expression = "1" }) with { Steps = [Step] },
                 })
            Assert.Throws<BackupFileException>(() => BackupReader.Parse(Json(wrong)));
    }

    [Fact]
    public async Task Columns_of_one_step_are_marked_together_in_the_restore_page()
    {
        var s = new Services();
        var step = Step with { Columns = ["obs_origem", "cor \"x\"_origem"] };
        await s.SaveAsync(Removal(FromQuery, FromQuery with { Name = "cor \"x\"", SourceColumn = "cor \"x\"_origem" }, new("vendas", "Dobro", "vendas[valor] * 2", "{}")) with { Steps = [step] });
        async Task<RestoreViewModel> Page(params QueryStep[] steps)
        {
            var model = Model with
            {
                Tables = [Model.Tables[0] with { Columns = Model.Tables[0].Columns.Where(c => c.Name is not ("obs" or "cor \"x\"" or "Dobro")).ToList() }, Model.Tables[1]],
                Queries = [Query with { Steps = steps, ResultStep = steps[^1].Name }],
            };
            var vm = new RestoreViewModel(model, Pbi, Flow(s, model: model), s);
            await vm.LoadAsync();
            return vm;
        }
        var vm = await Page(new(1, "Tipos"), new(2, step.Name));
        Assert.Equal("3 de 3 colunas marcadas", vm.MarkedText);
        vm.Rows[0].IsSelected = false;
        Assert.Equal([false, false, true], vm.Rows.Select(r => r.IsSelected));
        Assert.Equal("2 colunas de vendas desmarcadas juntas: saíram pela mesma etapa.", vm.Hint);
        Assert.Contains("e vendas[cor \"x\"] volta junto", vm.Rows[0].StateText);
        vm.Rows[1].IsSelected = true;
        Assert.Equal([true, true, true], vm.Rows.Select(r => r.IsSelected));
        Assert.Equal(("Origem", "obs_origem, da consulta vendas"), (vm.Rows[0].NewLabel, vm.Rows[0].NewText));
        Assert.StartsWith("A etapa sai do fim da consulta", vm.Rows[0].StateText);
        await vm.RestoreCommand.ExecuteAsync(null);
        Assert.True(step.IsSame(Assert.Single(s.Steps!)));

        vm = await Page(new QueryStep(1, "Tipos"));
        Assert.StartsWith("A etapa já não está na consulta", vm.Rows[0].StateText);
        vm = await Page(new(1, step.Name), new(2, "Minha"));
        Assert.Equal((false, true), (vm.Rows.Single(r => r.Reference == "vendas[obs]").CanSelect, vm.Rows.Single(r => r.Reference == "vendas[Dobro]").CanSelect));
        Assert.Contains("Há outra etapa depois", vm.Rows.Single(r => r.Reference == "vendas[obs]").StateText);
        vm = await Page(new(1, step.Name), new(2, step.Name + " 2"));
        Assert.StartsWith("Outra exclusão desta tabela veio depois", vm.Rows.Single(r => r.Reference == "vendas[obs]").StateText);
    }

    [Fact]
    public async Task A_backup_of_columns_is_restored_by_recreating_only_what_is_missing()
    {
        var s = new Services();
        var model = Without("Dobro");
        var flow = new ModelWriteFlow(model, Pbi, s, s, s, s);
        ColumnBatch? written = null;
        flow.ColumnsWritten += b => written = b;
        await s.SaveAsync(Removal(new("vendas", "Dobro", "vendas[valor] * 2", "{}"), new("vendas", "Triplo", "vendas[valor] * 3", "{}"),
            new("vendas", "obs", "1", "{}"), new("sumiu", "X", "1", "{}")));
        var vm = new RestoreViewModel(model, Pbi, flow, s);
        await vm.LoadAsync();

        Assert.Equal("4 colunas excluídas", vm.Selected!.What);
        Assert.Equal(["vendas[Dobro]", "vendas[obs]", "sumiu[X]"], vm.Rows.Select(r => r.Reference));
        Assert.Equal([true, false, false], vm.Rows.Select(r => r.IsSelected));
        Assert.Equal(("1 de 1 coluna marcada", "Recriar 1 coluna…", "1 coluna já está no modelo."), (vm.MarkedText, vm.RestoreText, vm.AlreadyThereText));
        s.Log.Clear();
        await vm.RestoreCommand.ExecuteAsync(null);
        Assert.Equal(["ask", "recreate Dobro"], s.Log); // nothing is replaced: no new backup
        Assert.Contains("sem valores", s.Question);
        Assert.Contains("vendas[Dobro] = vendas[valor] * 2", s.Question);
        Assert.Equal((WriteKind.Restore, 1), (written!.Kind, written.Columns.Count));
    }
}
