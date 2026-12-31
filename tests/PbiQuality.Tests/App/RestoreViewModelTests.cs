using System.IO;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.Tests.Rules;
using PbiQuality.Tom;

namespace PbiQuality.Tests.App;

public class RestoreViewModelTests
{
    private const string Open = @"C:\x\vendas.pbix";
    private static readonly PowerBiInstance Pbi = new(1, "vendas", Open);

    private sealed class Services : IModelService, IBackupStore, IConfirmationService
    {
        public List<ModelBackup> Stored { get; } = [];
        public BackupList? List { get; set; }
        public Exception? ListError { get; set; }
        public int Lists { get; private set; }
        public List<string> Questions { get; } = [];
        public bool Yes { get; init; } = true;
        public List<ModelChange> Written { get; } = [];
        public ModelSnapshot? Model { get; set; }
        public Func<Task> BeforeApply { get; init; } = () => Task.CompletedTask;
        public Func<PowerBiInstance> Describe { get; init; } = () => Pbi;
        public string Folder => @"C:\backups";

        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel)
        {
            Questions.Add($"{title}\n{message}\n{primary}");
            return Task.FromResult(Yes);
        }

        public Task<string> SaveAsync(ModelBackup backup) { Stored.Add(backup); return Task.FromResult("novo.json"); }
        public async Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes)
        {
            await BeforeApply();
            Written.AddRange(changes);
            return new ApplyResult(changes, []);
        }

        public Task<BackupList> ListAsync(string? modelPath, string databaseId)
        {
            Lists++;
            return ListError is null ? Task.FromResult(List ?? new BackupList([], 0)) : Task.FromException<BackupList>(ListError);
        }

        public void OpenFolder(string? selectFile = null) => throw new IOException("sem explorer");
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => Task.FromResult<IReadOnlyList<PowerBiInstance>>([Describe()]);
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => Task.FromResult(Describe());
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => Task.FromResult(Model!);
    }

    private static ModelChange Format(string name, string before, string after) => new("medidas", name, before, after, ModelProperty.FormatString);

    private static BackupEntry Entry(int day, BackupOrigin origin, params ModelChange[] changes) => new($"b{day}.json",
        new ModelBackup("vendas", "s", "antes", new DateTime(2026, 12, day, 18, 40, 0), "1.4.0", changes) { FilePath = origin == BackupOrigin.ThisFile ? Open : null }, origin);

    private static readonly ModelSnapshot Model = M.Model(
        [M.Measure("a", "1", format: "#,0"), M.Measure("b", "1", format: "0%"), M.Measure("c", "-- nota\nSUM(vendas[valor])", description: "Nova")]);

    private static async Task<RestoreViewModel> Load(Services s, params BackupEntry[] backups)
    {
        s.List ??= new BackupList(backups, 0);
        var vm = new RestoreViewModel(Model, Pbi, new ModelWriteFlow(Model, Pbi, s, s, s), s);
        await vm.LoadAsync();
        return vm;
    }

    // ---- One measure, of a proposal of Claude ----

    private static BackupEntry MeasureEntry(int day, BackupOrigin origin, MeasureWrite write, bool isTrusted = true) =>
        new($"m{day}.json", Entry(day, origin).Backup with { Kind = WriteKind.Proposal, Measure = write }, origin) { IsTrusted = isTrusted };

    private static MeasureWrite Wrote(string name, string before, string after) => new() { Edit = new("medidas", name, null, before, after) };

    [Fact]
    public async Task A_backup_of_a_measure_without_its_file_is_only_restored_after_the_user_says_it_is_of_this_model()
    {
        var s = new Services { List = new BackupList([Entry(20, BackupOrigin.ThisFile, Format("a", "", "#,0"))], 0)
        {
            Measures = [MeasureEntry(22, BackupOrigin.Unknown, Wrote("a", "2", "1")), MeasureEntry(21, BackupOrigin.ThisFile, Wrote("b", "2", "1")), MeasureEntry(19, BackupOrigin.Unknown, Wrote("de outro", "2", "1"))],
        } };
        var asked = new List<(string Path, WriteConfirmation Question)>();
        var vm = new RestoreViewModel(Model, Pbi, new ModelWriteFlow(Model, Pbi, s, s, s), s, (from, question) => { asked.Add((from.Path, question)); return Task.FromResult<WriteFailure?>(new("Nada foi restaurado", "porque sim", null)); });
        await vm.LoadAsync();
        Assert.Equal(["DAX de [b]", "Formato de [a]", "DAX de [a]"], vm.Items.Select(i => i.What)); // newest first, and the ones of this file before
        Assert.Contains("1 backup é de outro arquivo", vm.LeftOutText);

        vm.Selected = vm.Items[2];
        Assert.Equal((true, "Confirme que o backup é deste modelo."), (vm.NeedsConfirmation, vm.Hint));
        Assert.StartsWith("A medida existe neste modelo.", vm.Selected.OriginHelp);
        Assert.False(vm.RestoreCommand.CanExecute(null));
        vm.IsOriginConfirmed = true;
        await vm.RestoreCommand.ExecuteAsync(null);
        var (path, question) = Assert.Single(asked);
        Assert.Equal(("m22.json", "Restaurar o DAX de a?"), (path, question.Title));
        Assert.Contains("Você confirmou que é deste modelo.", question.Message);
        Assert.Equal(("Nada foi restaurado", "porque sim"), (vm.ErrorTitle, vm.ErrorMessage));
        Assert.Empty(s.Written);
    }

    [Fact]
    public async Task What_helps_to_know_the_origin_does_not_say_that_a_file_is_gone_when_nobody_looked()
    {
        var backup = Entry(20, BackupOrigin.Unknown, Format("a", "", "#,0"));
        var s = new Services { List = new BackupList([backup with { Backup = backup.Backup with { FilePath = @"C:\y\vendas.pbix" } }], 0) };
        foreach (var (path, says) in new[] { (Open, "que não existe mais no mesmo lugar."), (null, "Não deu para saber onde está o arquivo aberto, para comparar.") })
        {
            var vm = new RestoreViewModel(Model, Pbi with { FilePath = path }, new ModelWriteFlow(Model, Pbi, s, s, s), s);
            await vm.LoadAsync();
            Assert.EndsWith(says, vm.Selected!.OriginHelp);
        }
    }

    [Fact]
    public async Task A_backup_of_a_measure_without_the_seal_is_shown_and_not_restored()
    {
        var s = new Services { List = new BackupList([], 0) { Measures = [MeasureEntry(22, BackupOrigin.ThisFile, Wrote("a", "2", "1"), isTrusted: false)] } };
        var vm = new RestoreViewModel(Model, Pbi, new ModelWriteFlow(Model, Pbi, s, s, s), s, (_, _) => throw new InvalidOperationException());
        await vm.LoadAsync();
        var row = Assert.Single(vm.Rows);
        Assert.Equal((false, "2", "1"), (row.CanSelect, row.NewText, row.CurrentText));
        Assert.StartsWith("Este backup foi alterado ou é de outro computador", row.StateText);
        row.IsSelected = true;
        Assert.Equal((0, false), (vm.MarkedCount, vm.RestoreCommand.CanExecute(null)));
    }

    [Fact]
    public async Task The_newest_backup_of_this_file_is_open_with_only_the_safe_values_marked()
    {
        var s = new Services();
        var vm = await Load(s,
            Entry(21, BackupOrigin.Unknown, Format("a", "", "#,0")),
            Entry(20, BackupOrigin.ThisFile, Format("sumiu", "0", "1"), Format("b", "0.0", "#,0"), Format("a", "", "#,0")),
            Entry(19, BackupOrigin.ThisFile, Format("a", "#,0", "0")));

        Assert.Equal(["20/12/2026 às 18:40", "19/12/2026 às 18:40", "21/12/2026 às 18:40"], vm.Items.Select(i => i.When));
        Assert.Equal(["Deste arquivo", "Deste arquivo", "Origem não confirmada"], vm.Items.Select(i => i.Group));
        Assert.Equal(["Formato de 3 medidas", "Formato de [a]", "Formato de [a]"], vm.Items.Select(i => i.What));
        Assert.Same(vm.Items[0], vm.Selected);
        Assert.Equal(["[b]", "[a]", "[sumiu]"], vm.Rows.Select(r => r.Reference)); // what cannot be restored goes last
        Assert.Equal([false, true, false], vm.Rows.Select(r => r.IsSelected));
        Assert.Equal([true, true, false], vm.Rows.Select(r => r.CanSelect));
        Assert.Equal(("1 de 2 valores marcados", "Restaurar 1 valor…", "O que mudou depois do backup vem desmarcado."), (vm.MarkedText, vm.RestoreText, vm.Hint));
        Assert.False(vm.NeedsConfirmation);

        vm.Selected = vm.Items[1]; // already there
        Assert.Empty(vm.Rows);
        Assert.Equal("O modelo já está igual a este backup.", vm.Hint);
        Assert.False(vm.RestoreCommand.CanExecute(null));
    }

    [Fact]
    public async Task Restoring_asks_says_what_is_newer_and_goes_through_backup()
    {
        var s = new Services();
        var vm = await Load(s, Entry(20, BackupOrigin.ThisFile, Format("a", "", "#,0"), Format("b", "0.0", "#,0")));

        await vm.RestoreCommand.ExecuteAsync(null);
        Assert.Contains("Restaurar 1 valor?\nBackup de 20/12/2026 às 18:40.\n\n[a] (medidas): Número inteiro → (sem formato)", s.Questions[0]);
        Assert.DoesNotContain("Atenção", s.Questions[0]);
        Assert.Equal([Format("a", "#,0", "")], s.Written);
        Assert.Equal(WriteKind.Restore, Assert.Single(s.Stored).Kind);

        vm.SelectedRow = vm.Rows.Single(r => r.Reference == "[b]");
        vm.ToggleRowCommand.Execute(null);
        await vm.RestoreCommand.ExecuteAsync(null);
        Assert.Contains("Atenção: 1 valor mudou depois deste backup e será substituído.", s.Questions[1]);
        Assert.Contains(Format("b", "0%", "0.0"), s.Written); // from what the model has now
    }

    [Fact]
    public async Task Without_an_origin_the_user_has_to_confirm_it_for_each_backup()
    {
        var s = new Services { Yes = false };
        var vm = await Load(s,
            Entry(21, BackupOrigin.Unknown, Format("a", "", "#,0"), Format("fora", "", "0")),
            Entry(20, BackupOrigin.Unknown, Format("a", "", "#,0")),
            Entry(19, BackupOrigin.Unknown, Format("nada", "", "0")));

        Assert.Equal(2, vm.Items.Count); // the one without any measure of this model is of another one
        Assert.Equal("Não aparecem aqui: 1 backup é de outro arquivo.", vm.LeftOutText);
        Assert.Equal("Confirmo que este backup é deste modelo", vm.ConfirmText);
        Assert.Equal("1 de 2 medidas existe neste modelo. Guarda só o nome vendas, sem o caminho do arquivo.", vm.Selected!.OriginHelp);
        Assert.False(vm.RestoreCommand.CanExecute(null));
        Assert.Equal("Confirme que o backup é deste modelo.", vm.Hint);

        vm.IsOriginConfirmed = true;
        await vm.RestoreCommand.ExecuteAsync(null);
        Assert.Contains("Você confirmou que é deste modelo: 1 de 2 medidas existe neste modelo.", Assert.Single(s.Questions));
        Assert.Empty(s.Written); // answered Cancelar
        Assert.Empty(s.Stored);

        vm.Selected = vm.Items[1];
        Assert.False(vm.IsOriginConfirmed);
    }

    [Fact]
    public async Task Dax_tells_about_comments_and_another_formula_can_only_be_copied()
    {
        var s = new Services();
        var vm = await Load(s, Entry(20, BackupOrigin.ThisFile,
            new("medidas", "c", "sum ( vendas[valor] )", "SUM ( vendas[valor] )"), new("medidas", "a", "2", "2"), new("medidas", "c", "Antiga", "Nova", ModelProperty.Description)));

        var dax = vm.Rows.Cast<RestoreRow>().Single(r => r is { Reference: "[c]", IsDax: true });
        Assert.Contains("apaga comentários", dax.StateText);
        Assert.True(dax.CanCompare);
        Assert.Equal("-- nota SUM(vendas[valor])", dax.CurrentLine);

        var other = vm.Rows.Single(r => r.Reference == "[a]");
        Assert.Equal((false, true, "2"), (other.CanSelect, other.CanCompare, other.NewText));
        Assert.Contains("não troca fórmulas", other.StateText);

        var text = vm.Rows.Cast<RestoreRow>().Single(r => r is { Reference: "[c]", IsDax: false });
        Assert.Equal("[c], medidas, Descrição, atual Nova, no backup Antiga. Ainda está como a ferramenta gravou. Marcada.", text.AccessibleName);
        Assert.Equal("DAX de 2 e descrição de 1 medida", vm.Items[0].What);

        dax.IsSelected = true;
        await vm.RestoreCommand.ExecuteAsync(null);
        Assert.Contains("Comentários do DAX atual que não estão no backup vão se perder: [c].", Assert.Single(s.Questions));
    }

    [Fact]
    public void Only_a_comment_that_disappears_is_a_loss()
    {
        Assert.True(DaxFormatter.LosesComments("-- a\n1", "1"));
        Assert.False(DaxFormatter.LosesComments("1", "-- a\n1"));
        Assert.False(DaxFormatter.LosesComments("-- a  \n1", "1 -- a"));
        Assert.True(DaxFormatter.LosesComments("/* a */ 1", "-- a\n1"));
        Assert.True(DaxFormatter.LosesComments("-- a\n1 -- a", "1 -- a")); // one of the two is gone
    }

    [Fact]
    public async Task An_empty_folder_an_error_and_damaged_files_are_told()
    {
        var empty = await Load(new Services());
        Assert.True(empty.IsEmpty);
        Assert.False(empty.HasList);

        var s = new Services { ListError = new UnauthorizedAccessException("denied") };
        var failed = await Load(s);
        Assert.Equal("Não foi possível ler a pasta de backups", failed.ErrorTitle);
        Assert.False(failed.IsEmpty); // an error is not "no backups"
        s.ListError = null;
        await failed.ReloadCommand.ExecuteAsync(null);
        Assert.Null(failed.ErrorTitle);
        Assert.True(failed.IsEmpty);

        var damaged = await Load(new Services { List = new BackupList([], 2) { OfOtherFiles = 3 } });
        Assert.Equal("Não aparecem aqui: 3 backups são de outros arquivos; 2 arquivos da pasta estão danificados ou não são backups.", damaged.LeftOutText);

        failed.OpenFolderCommand.Execute(null);
        Assert.Equal("Não foi possível abrir a pasta", failed.ErrorTitle);
    }

    [Fact]
    public async Task An_unexpected_error_is_not_told_as_no_backups()
    {
        var vm = await Load(new Services { ListError = new InvalidOperationException("bug") });
        Assert.False(vm.IsEmpty);
        Assert.Equal("InvalidOperationException: bug", vm.ErrorDetail);
        Assert.True(vm.ReloadCommand.CanExecute(null));
    }

    [Fact]
    public async Task Reading_again_keeps_the_chosen_backup_and_nothing_starts_while_writing()
    {
        var hold = new TaskCompletionSource();
        var s = new Services { BeforeApply = () => hold.Task };
        var vm = await Load(s, Entry(20, BackupOrigin.ThisFile, Format("a", "", "#,0")), Entry(19, BackupOrigin.ThisFile, Format("b", "", "0%")));
        vm.Selected = vm.Items[1];
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Same(vm.Items[1], vm.Selected);
        Assert.Equal("[b]", Assert.Single(vm.Rows).Reference);

        var write = vm.RestoreCommand.ExecuteAsync(null);
        Assert.Equal((true, false, false, false), (vm.IsWriting, vm.CanEdit, vm.RestoreCommand.CanExecute(null), vm.ReloadCommand.CanExecute(null)));
        vm.ToggleRowCommand.Execute(null);
        Assert.True(vm.Rows[0].IsSelected);
        hold.SetResult();
        await write;
        Assert.False(vm.IsWriting);
        Assert.Single(s.Written);
    }

    [Fact]
    public async Task Opening_the_page_twice_reads_the_folder_once()
    {
        var s = new Services();
        var vm = await Load(s, Entry(20, BackupOrigin.ThisFile, Format("a", "", "#,0")));
        await vm.LoadAsync();
        Assert.Equal(1, s.Lists);
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal(2, s.Lists);
    }

    [Theory]
    [InlineData(WriteKind.Undo, "Feito antes de um Desfazer")]
    [InlineData(WriteKind.Restore, "Feito antes de restaurar outro backup")]
    [InlineData(WriteKind.Write, null)]
    public void A_backup_of_an_undo_says_so(WriteKind kind, string? expected)
    {
        var entry = Entry(20, BackupOrigin.ThisFile, Format("a", "", "#,0"));
        Assert.Equal(expected, new BackupRow(entry with { Backup = entry.Backup with { Kind = kind } }, 1, 1).KindText);
    }
}
