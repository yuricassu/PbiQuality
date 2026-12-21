using System.IO;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.Tests.Rules;
using PbiQuality.Tom;

namespace PbiQuality.Tests.App;

public class FormatViewModelTests
{
    private static readonly PowerBiInstance Desktop = new(5000, "projeto", null);

    private sealed class FakeConfirm(bool answer) : IConfirmationService
    {
        public List<string> Titles { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel)
        {
            Titles.Add(title);
            return Task.FromResult(answer);
        }
    }

    private sealed class FakeBackups(bool fail = false) : IBackupStore
    {
        public List<MeasureBackup> Saved { get; } = [];
        public string Folder => @"C:\backups";

        public Task<string> SaveAsync(MeasureBackup backup)
        {
            if (fail) throw new IOException("disco cheio");
            Saved.Add(backup);
            return Task.FromResult($@"C:\backups\b{Saved.Count}.json");
        }

        public Task<PbiQuality.App.Services.BackupList> ListAsync(string? modelPath, string databaseId) => Task.FromResult(new PbiQuality.App.Services.BackupList([], 0));
        public void OpenFolder(string? selectFile = null) { }
    }

    private sealed class FakeWriter(Func<IReadOnlyList<MeasureChange>, ApplyResult>? apply = null) : IModelService
    {
        public List<IReadOnlyList<MeasureChange>> Applied { get; } = [];
        public string? DatabaseId { get; private set; }

        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => throw new NotSupportedException();
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<MeasureChange> changes)
        {
            DatabaseId = databaseId;
            Applied.Add(changes);
            return Task.FromResult(apply?.Invoke(changes) ?? new ApplyResult(changes, []));
        }
    }

    private static ModelSnapshot Model() => M.Model(
    [
        M.Measure("feia", "sum(vendas[valor])"),
        M.Measure("outra feia", "max(vendas[valor])"),
        M.Measure("ok", "SUM ( vendas[valor] )"),
        M.Measure("quebrada", "SUM ( vendas[valor]"),
        M.Measure("com erro", "sum(vendas[nao existe])") with { ErrorMessage = "coluna não encontrada" },
    ]);

    private static async Task<FormatViewModel> Loaded(
        IModelService? writer = null, IBackupStore? backups = null, IConfirmationService? confirm = null, WriteBatch? last = null) =>
        (await LoadedWithFlow(writer, backups, confirm, last)).Page;

    private static async Task<(FormatViewModel Page, MeasureWriteFlow Writes)> LoadedWithFlow(
        IModelService? writer = null, IBackupStore? backups = null, IConfirmationService? confirm = null, WriteBatch? last = null, ModelSnapshot? model = null)
    {
        model ??= Model();
        var writes = new MeasureWriteFlow(model, Desktop, writer ?? new FakeWriter(), backups ?? new FakeBackups(), confirm ?? new FakeConfirm(true));
        var vm = new FormatViewModel(model, writes, last);
        await vm.LoadAsync();
        return (vm, writes);
    }

    [Fact]
    public async Task Load_sorts_measures_into_to_format_already_formatted_and_cannot_format()
    {
        var vm = await Loaded();

        Assert.Equal((2, 1, 2), (vm.ToFormatCount, vm.UnchangedCount, vm.RejectedCount));
        Assert.Equal(2, vm.SelectedCount);
        Assert.Equal(["feia", "outra feia"], vm.Visible.Select(i => i.Name).Order());
        Assert.Equal("feia", vm.SelectedItem!.Name);
        Assert.Equal("SUM ( vendas[valor] )", vm.SelectedItem.Preview);
        Assert.Equal("5 medidas · 2 a formatar · 1 já formatada · 2 não formatáveis", vm.Subtitle);

        vm.Filter = FormatFilter.Rejected;
        Assert.Equal(["Não formatável: a medida tem erro no Power BI", "Não formatável: erro de sintaxe"], vm.Visible.Select(i => i.StateText).Order());
        Assert.All(vm.Visible, i => Assert.False(i.IsSelected));
    }

    [Fact]
    public async Task Selection_drives_the_apply_button()
    {
        var vm = await Loaded();
        Assert.Equal("Gravar formatação (2)", vm.ApplyText);
        Assert.True(vm.ApplyCommand.CanExecute(null));

        vm.AllVisibleSelected = false;

        Assert.Equal(0, vm.SelectedCount);
        Assert.Equal("Gravar formatação", vm.ApplyText);
        Assert.False(vm.ApplyCommand.CanExecute(null));

        vm.Visible[0].IsSelected = true;
        Assert.Null(vm.AllVisibleSelected);
    }

    [Fact]
    public async Task Cancelled_confirmation_writes_nothing_and_saves_no_backup()
    {
        var writer = new FakeWriter();
        var backups = new FakeBackups();
        var vm = await Loaded(writer, backups, new FakeConfirm(false));

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.Empty(backups.Saved);
        Assert.Empty(writer.Applied);
    }

    [Fact]
    public async Task Failed_backup_writes_nothing()
    {
        var writer = new FakeWriter();
        var vm = await Loaded(writer, new FakeBackups(fail: true));

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.Empty(writer.Applied);
        Assert.Equal("Nada foi gravado", vm.ErrorTitle);
        Assert.Contains("disco cheio", vm.ErrorMessage);
        Assert.False(vm.IsWriting);
    }

    [Fact]
    public async Task Apply_saves_the_backup_first_then_writes_the_selected_measures()
    {
        var writer = new FakeWriter();
        var backups = new FakeBackups();
        var confirm = new FakeConfirm(true);
        var (vm, writes) = await LoadedWithFlow(writer, backups, confirm);
        vm.Visible.Single(i => i.Name == "outra feia").IsSelected = false;
        WriteBatch? written = null;
        var writing = new List<bool>();
        writes.Written += b => written = b;
        writes.WritingChanged += writing.Add;

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(["Gravar a formatação de 1 medida?"], confirm.Titles);
        var change = Assert.Single(Assert.Single(backups.Saved).Changes);
        Assert.Equal(new MeasureChange("medidas", "feia", "sum(vendas[valor])", "SUM ( vendas[valor] )"), change);
        Assert.Equal([change], Assert.Single(writer.Applied));
        Assert.Equal("id", writer.DatabaseId);
        Assert.Equal(new WriteBatch("id", [change], [], @"C:\backups\b1.json", Kind: WriteKind.Write), written! with { Changes = [.. written.Changes], Skipped = [.. written.Skipped] }, WriteBatchComparer.Instance);
        Assert.Equal([true, false], writing);
        Assert.Null(vm.ErrorTitle);
    }

    [Fact]
    public async Task Rejected_write_shows_the_error_and_raises_nothing()
    {
        var writer = new FakeWriter(_ => throw new ModelWriteException("O Power BI Desktop recusou a alteração. Nada foi gravado."));
        var (vm, writes) = await LoadedWithFlow(writer);
        var raised = false;
        writes.Written += _ => raised = true;

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.False(raised);
        Assert.Equal(("Nada foi gravado", "O Power BI Desktop recusou a alteração. Nada foi gravado."), (vm.ErrorTitle, vm.ErrorMessage));
    }

    [Fact]
    public async Task Last_write_offers_undo_which_restores_the_originals()
    {
        var change = new MeasureChange("medidas", "ok", "sum(vendas[valor])", "SUM ( vendas[valor] )");
        var skipped = new SkippedChange(new MeasureChange("medidas", "x", "a", "b"), SkipReason.ChangedSinceRead);
        var writer = new FakeWriter();
        var backups = new FakeBackups();
        var (vm, writes) = await LoadedWithFlow(writer, backups, last: new WriteBatch("id", [change], [skipped], "b.json", Kind: WriteKind.Write));
        WriteBatch? written = null;
        writes.Written += b => written = b;

        Assert.Equal("1 medida formatada", vm.LastWriteTitle);
        Assert.Contains("1 medida foi pulada porque mudou no Power BI desde a leitura.", vm.LastWriteMessage);
        Assert.True(vm.UndoCommand.CanExecute(null));

        await vm.UndoCommand.ExecuteAsync(null);

        var undo = Assert.Single(Assert.Single(writer.Applied));
        Assert.Equal(change.Reverse(), undo);
        Assert.Equal([undo], Assert.Single(backups.Saved).Changes);
        Assert.True(written!.IsUndo);
    }

    [Fact]
    public async Task After_an_undo_there_is_nothing_more_to_undo()
    {
        var vm = await Loaded(last: new WriteBatch("id", [new MeasureChange("medidas", "ok", "a", "b")], [], "b.json", Kind: WriteKind.Undo));

        Assert.False(vm.UndoCommand.CanExecute(null));
        Assert.Equal("1 medida restaurada", vm.LastWriteTitle);
    }

    [Fact]
    public async Task A_failure_while_loading_stays_on_this_page()
    {
        var (vm, writes) = await LoadedWithFlow(model: M.Model([null!]), confirm: new FakeConfirm(true));

        Assert.False(vm.IsLoading);
        Assert.Equal("Não foi possível preparar a formatação", vm.ErrorTitle);
        Assert.False(vm.NoMeasures); // not "this model has no measures"
        await writes.RunAsync([new MeasureChange("t", "m", "a", "b")], new("x", "x", "x"), WriteKind.Write); // another page writes
        Assert.NotNull(vm.ErrorTitle);
        Assert.False(vm.HasList);
        Assert.False(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Select_opens_the_measure_in_its_filter()
    {
        var vm = await Loaded();

        vm.Select("medidas", "quebrada");

        Assert.Equal(FormatFilter.Rejected, vm.Filter);
        Assert.Equal("quebrada", vm.SelectedItem!.Name);
        Assert.Equal(DaxFormatStatus.Rejected, vm.SelectedItem.Status);
    }

    [Fact]
    public async Task A_write_to_another_model_is_not_offered()
    {
        var vm = await Loaded(last: new WriteBatch("outro", [new MeasureChange("medidas", "ok", "sum(vendas[valor])", "SUM ( vendas[valor] )")], [], "b.json", Kind: WriteKind.Write));

        Assert.False(vm.HasLastWrite);
        Assert.False(vm.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Undo_skips_measures_edited_after_the_write_and_uses_the_text_as_read()
    {
        var writer = new FakeWriter();
        // "ok" is read back with CRLF: still the formatted text. "feia" no longer holds what was written.
        var (vm, _) = await LoadedWithFlow(writer, model: M.Model([M.Measure("ok", "\r\nSUM ( vendas[valor] )  "), M.Measure("feia", "1 + 1")]),
            last: new WriteBatch("id", [new MeasureChange("medidas", "ok", "sum(vendas[valor])", "SUM ( vendas[valor] )"), new MeasureChange("medidas", "feia", "x", "X")], [], "b.json", Kind: WriteKind.Write));

        await vm.UndoCommand.ExecuteAsync(null);

        Assert.Equal([new MeasureChange("medidas", "ok", "\r\nSUM ( vendas[valor] )  ", "sum(vendas[valor])")], Assert.Single(writer.Applied));
    }

    [Fact]
    public async Task Undo_with_nothing_left_explains_instead_of_writing()
    {
        var writer = new FakeWriter();
        var vm = await Loaded(writer, last: new WriteBatch("id", [new MeasureChange("medidas", "feia", "a", "A ( )")], [], "b.json", Kind: WriteKind.Write));

        await vm.UndoCommand.ExecuteAsync(null);

        Assert.Empty(writer.Applied);
        Assert.Equal("Nada a desfazer", vm.ErrorTitle);
    }

    private sealed class WriteBatchComparer : IEqualityComparer<WriteBatch>
    {
        public static readonly WriteBatchComparer Instance = new();

        public bool Equals(WriteBatch? x, WriteBatch? y) =>
            x is not null && y is not null && x.DatabaseId == y.DatabaseId && x.Changes.SequenceEqual(y.Changes) && x.Skipped.SequenceEqual(y.Skipped)
            && x.BackupPath == y.BackupPath && x.Kind == y.Kind;

        public int GetHashCode(WriteBatch obj) => obj.BackupPath.GetHashCode();
    }
}

public class FormatViewModelSelectionTests
{
    [Fact]
    public async Task Clicking_the_mixed_header_checks_all_and_space_toggles_the_row()
    {
        var model = M.Model([M.Measure("a", "sum(vendas[valor])"), M.Measure("b", "max(vendas[valor])")]);
        var vm = new FormatViewModel(model, new PbiQuality.App.Services.MeasureWriteFlow(model, new PbiQuality.Core.PowerBiInstance(1, "p", null), new NoWrite(), new NoBackup(), new NoConfirm()));
        await vm.LoadAsync();
        vm.Visible[0].IsSelected = false;
        Assert.Null(vm.AllVisibleSelected);

        vm.AllVisibleSelected = false; // what WPF sends when a two-state box in the mixed state is clicked

        Assert.True(vm.AllVisibleSelected);

        vm.SelectedItem = vm.Visible[1];
        vm.ToggleSelectedCommand.Execute(null);
        Assert.False(vm.Visible[1].IsSelected);
    }

    private sealed class NoWrite : PbiQuality.App.Services.IModelService
    {
        public Task<IReadOnlyList<PbiQuality.Core.PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PbiQuality.Core.PowerBiInstance> DescribeAsync(PbiQuality.Core.ToolArguments args) => throw new NotSupportedException();
        public Task<PbiQuality.Core.Model.ModelSnapshot> ReadAsync(PbiQuality.Core.PowerBiInstance instance, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PbiQuality.Core.ApplyResult> ApplyAsync(PbiQuality.Core.PowerBiInstance instance, string databaseId, IReadOnlyList<PbiQuality.Core.MeasureChange> changes) => throw new NotSupportedException();
    }

    private sealed class NoBackup : PbiQuality.App.Services.IBackupStore
    {
        public string Folder => "x";
        public Task<string> SaveAsync(PbiQuality.App.Services.MeasureBackup backup) => throw new NotSupportedException();
        public Task<PbiQuality.App.Services.BackupList> ListAsync(string? modelPath, string databaseId) => Task.FromResult(new PbiQuality.App.Services.BackupList([], 0));
        public void OpenFolder(string? selectFile = null) { }
    }

    private sealed class NoConfirm : PbiQuality.App.Services.IConfirmationService
    {
        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) => Task.FromResult(false);
    }
}
