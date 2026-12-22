using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

/// <summary>Folders in "Ajustar medidas": only the text of the measure changes, always from a draft.</summary>
public class MeasureFoldersTests
{
    private const ModelProperty Folder = ModelProperty.MeasureDisplayFolder;
    private static readonly PowerBiInstance Pbi = new(1, "vendas", @"C:\x\vendas.pbix");

    private sealed class Services : IModelService, IBackupStore, IConfirmationService
    {
        public List<string> Questions { get; } = [];
        public List<ModelChange> Written { get; } = [];
        public int Backups { get; private set; }
        public string Folder => @"C:\backups";
        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) { Questions.Add($"{title}\n{message}\n{primary}"); return Task.FromResult(true); }
        public Task<string> SaveAsync(ModelBackup backup) => Task.FromResult($"b{++Backups}.json");
        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) { Written.AddRange(changes); return Task.FromResult(new ApplyResult(changes, [])); }
        public Task<BackupList> ListAsync(string? modelPath, string databaseId) => throw new NotSupportedException();
        public void OpenFolder(string? selectFile = null) { }
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => throw new NotSupportedException();
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static MeasureSnapshot In(string name, string? folder) => M.Measure(name, "SUM('vendas'[valor])") with { DisplayFolder = folder };

    private static async Task<MeasureDetailsViewModel> Open(ModelSnapshot model, EditSession? edits = null, Services? services = null)
    {
        edits ??= new EditSession();
        services ??= new Services();
        edits.OpenModel(model, Pbi);
        var flow = new ModelWriteFlow(model, Pbi, services, services, services);
        flow.Written += edits.AddWrite;
        var vm = new MeasureDetailsViewModel(model, flow, edits);
        await vm.LoadAsync();
        vm.Filter = DetailsFilter.All;
        return vm;
    }

    private static Task<MeasureDetailsViewModel> Open(params MeasureSnapshot[] measures) => Open(M.Model(measures));
    private static void Select(MeasureDetailsViewModel vm, params string[] names) => vm.SetSelection(vm.Visible.Where(i => names.Contains(i.Name)));
    private static DetailsItem Item(MeasureDetailsViewModel vm, string name) => vm.Visible.Single(i => i.Name == name);

    private static void Move(MeasureDetailsViewModel vm, string folder)
    {
        vm.FolderInput = folder;
        vm.MoveToFolderCommand.Execute(null);
    }

    [Fact]
    public async Task Several_measures_move_in_one_write_with_a_preview_and_the_names_stay()
    {
        var s = new Services();
        var vm = await Open(M.Model([In("a", null), In("b", "Antiga"), In("c", null)]), services: s);
        Select(vm, "a", "b");
        Assert.Equal("1 sem pasta · 1 em Antiga", vm.CurrentFoldersText);
        Move(vm, @" Vendas \ Mensal ");
        Assert.Equal(@"2 medidas vão para Vendas\Mensal", vm.NextFoldersText);
        Assert.Equal("A gravar: 2 mudanças de pasta", vm.CardTitle);
        Assert.Empty(s.Written); // only a draft

        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.StartsWith("Mudar a pasta de 2 medidas?", s.Questions[0]);
        Assert.Contains(@"[a] (medidas): Sem pasta → Vendas\Mensal", s.Questions[0]);
        Assert.Contains(@"[b] (medidas): Antiga → Vendas\Mensal", s.Questions[0]);
        Assert.Equal([new("medidas", "a", "", @"Vendas\Mensal", Folder), new("medidas", "b", "Antiga", @"Vendas\Mensal", Folder)], s.Written);
        Assert.Equal(1, s.Backups);
    }

    [Theory]
    [InlineData("Vendas;Margem", true)]
    [InlineData("Ven\tdas", true)]
    [InlineData("  ", false)]
    [InlineData(@"\", true)]
    public async Task A_text_that_is_not_one_folder_is_not_accepted(string text, bool saysWhy)
    {
        var vm = await Open(In("a", null));
        Select(vm, "a");
        vm.FolderInput = text;
        Assert.False(vm.MoveToFolderCommand.CanExecute(null));
        Assert.Equal(saysWhy, vm.FolderProblem is not null);
    }

    [Fact]
    public async Task The_folder_that_exists_keeps_its_spelling_and_the_one_it_already_has_is_no_change()
    {
        var vm = await Open(In("a", null), In("b", @"Vendas\YTD"));
        Assert.Equal([], vm.FolderOptions);
        Select(vm, "a");
        Assert.Equal(["Vendas", @"Vendas\YTD"], vm.FolderOptions);
        Move(vm, @"vendas\novo");
        Assert.Equal(@"Vendas\novo", Item(vm, "a").Folder);

        Select(vm, "b");
        Move(vm, @"VENDAS\ytd");
        Assert.Null(Item(vm, "b").Folder);
        Assert.Equal(1, vm.ToWriteCount);
    }

    [Fact]
    public async Task Leaving_a_folder_is_a_draft_that_survives_a_new_reading()
    {
        var (s, edits) = (new Services(), new EditSession());
        var model = M.Model([In("a", "Vendas")]);
        var vm = await Open(model, edits, s);
        Select(vm, "a");
        vm.LeaveFolderCommand.Execute(null);
        Assert.Equal("Sai da pasta", Item(vm, "a").StatusText);
        Assert.False(vm.CanLeaveFolder);
        Assert.NotNull(edits.CloseQuestion);

        vm = await Open(model, edits, s);
        Assert.Equal("", Item(vm, "a").Folder);
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal([new("medidas", "a", "Vendas", "", Folder)], s.Written);
        Assert.Null(edits.CloseQuestion);
    }

    [Fact]
    public async Task Another_name_for_a_folder_reaches_subfolders_and_other_measures_but_not_what_only_looks_alike()
    {
        var hidden = In("oculta", "Vendas") with { IsHidden = true };
        var model = M.Model([In("a", "Vendas"), In("b", @"Vendas\YTD"), In("c", "Vendas Online"), In("d", "Margem;Vendas"), In("e", "Receita"), hidden]);
        model = model with { Tables = [.. model.Tables.Select(t => t.Name == "medidas" ? t with { Columns = [M.Col("medidas", "x") with { DisplayFolder = "Vendas" }] } : t)] };
        var vm = await Open(model);
        Select(vm, "b");
        Assert.Equal(["Vendas", @"Vendas\YTD"], vm.RenameLevels);
        vm.RenameFrom = "Vendas";
        Assert.False(vm.RenameFolderCommand.CanExecute(null)); // the same name
        vm.RenameTo = " Receita ";
        Assert.Contains("Muda a pasta de 3 medidas da tabela medidas", vm.RenameInfo);
        Assert.Contains("1 coluna e 1 medida oculta", vm.RenameInfo);
        Assert.Contains("Já existe uma pasta Receita", vm.RenameInfo);
        vm.RenameFolderCommand.Execute(null);

        Assert.Equal(["Receita", @"Receita\YTD", null, "Margem;Receita", null], vm.Visible.Select(i => i.Folder));
        Assert.Equal(3, vm.ToWriteCount);
        vm.ClearFolderCommand.Execute(null); // only of the selection
        Assert.Equal(2, vm.ToWriteCount);
    }

    [Fact]
    public async Task A_folder_of_the_same_name_in_another_table_is_another_folder()
    {
        var model = M.Model([In("a", "Vendas")]);
        model = model with { Tables = [.. model.Tables.Select(t => t.Name == "vendas" ? t with { Measures = [In("z", "Vendas") with { Table = "vendas" }] } : t)] };
        var vm = await Open(model);
        Select(vm, "a");
        vm.RenameTo = "Receita";
        Assert.Contains("em outras tabelas não muda", vm.RenameInfo);
        vm.RenameFolderCommand.Execute(null);
        Assert.Equal(1, vm.ToWriteCount);
    }

    [Fact]
    public async Task A_folder_changed_in_power_bi_waits_for_the_user_to_decide()
    {
        var (s, edits) = (new Services(), new EditSession());
        var vm = await Open(M.Model([In("a", "Vendas")]), edits, s);
        Select(vm, "a");
        Move(vm, "Margem");

        vm = await Open(M.Model([In("a", "Outra")]), edits, s);
        Assert.False(vm.HasToWrite);
        Select(vm, "a");
        Assert.Equal("A pasta não será gravada", vm.BlockedTitle);
        Assert.Contains("Agora: Outra", vm.BlockedMessage);
        vm.KeepMineCommand.Execute(null);
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal([new("medidas", "a", "Outra", "Margem", Folder)], s.Written);
    }

    [Fact]
    public async Task Folder_format_and_description_go_in_one_write_with_a_result_each()
    {
        var (s, edits) = (new Services(), new EditSession());
        var vm = await Open(M.Model([In("a", null) with { FormatString = "0.00" }]), edits, s);
        Select(vm, "a");
        Move(vm, "Vendas");
        vm.StartFormatCommand.Execute(null);
        var group = Assert.Single(vm.Groups);
        group.Selected = group.Options.Single(o => o.Name == "Número inteiro");
        Item(vm, "a").Description = "Soma do valor vendido no período";
        Assert.StartsWith("A gravar: 1 formato, 1 descrição e 1 mudança de pasta", vm.CardTitle);
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal((3, 1), (s.Written.Count, s.Backups));

        var after = In("a", "Vendas") with { FormatString = s.Written.Single(c => c.Property == ModelProperty.FormatString).After, Description = "Soma do valor vendido no período" };
        vm = await Open(M.Model([after]), edits, s);
        Assert.Equal(3, vm.LastWrites.Count);
        Assert.Equal("Mais 2 resultados desta gravação", vm.MoreWritesText);
        await vm.LastWrites.Single(w => w.Property == Folder).UndoCommand.ExecuteAsync(null);
        Assert.Contains("sem pasta", s.Questions[^1], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new ModelChange("medidas", "a", "Vendas", "", Folder), s.Written[^1]);
    }

    [Fact]
    public async Task A_measure_hidden_after_the_choice_is_not_moved()
    {
        var edits = new EditSession();
        var vm = await Open(M.Model([In("a", null)]), edits);
        Select(vm, "a");
        Move(vm, "Vendas");
        vm = await Open(M.Model([In("a", null) with { IsHidden = true }]), edits);
        Assert.False(vm.HasToWrite);
        vm.Filter = DetailsFilter.Blocked;
        Select(vm, "a");
        Assert.Equal(("A pasta não será gravada", false), (vm.BlockedTitle, vm.CanKeepMine));
        Assert.Contains("está oculta", vm.BlockedMessage);
    }

    [Fact]
    public async Task Another_name_changes_only_the_last_level()
    {
        var vm = await Open(In("a", @"Vendas\Mensal"), In("b", @"Vendas\Mensal\Meta"), In("c", "Vendas"));
        Select(vm, "a");
        Assert.Equal((@"Vendas\Mensal", "Mensal"), (vm.RenameFrom, vm.RenameTo));
        Assert.False(vm.RenameFolderCommand.CanExecute(null));
        vm.RenameTo = @"Outra\Receita";
        Assert.Contains("use Mover", vm.RenameInfo);
        Assert.False(vm.RenameFolderCommand.CanExecute(null));
        vm.RenameTo = " ";
        Assert.Equal("Escreva o novo nome.", vm.RenameInfo);

        vm.RenameTo = "Receita";
        Assert.StartsWith(@"Vendas\Mensal passa a ser Vendas\Receita. Muda a pasta de 2 medidas", vm.RenameInfo);
        vm.RenameFolderCommand.Execute(null);
        Assert.Equal([@"Vendas\Receita", @"Vendas\Receita\Meta", null], vm.Visible.Select(i => i.Folder));
    }

    [Fact]
    public async Task Another_name_for_the_folder_does_not_decide_for_a_measure_that_waits()
    {
        var edits = new EditSession();
        var vm = await Open(M.Model([In("a", "Vendas"), In("b", "Margem")]), edits);
        Select(vm, "a");
        Move(vm, "Margem");

        vm = await Open(M.Model([In("a", "Outra"), In("b", "Margem")]), edits);
        Select(vm, "a");
        Assert.False(vm.CanRenameFolder);
        Select(vm, "b");
        vm.RenameTo = "Metas";
        Assert.Contains("Muda a pasta de 1 medida ", vm.RenameInfo);
        Assert.Contains("1 medida fica de fora", vm.RenameInfo);
        vm.RenameFolderCommand.Execute(null);

        Assert.Equal(1, vm.ToWriteCount);
        Select(vm, "a");
        Assert.Equal("A pasta não será gravada", vm.BlockedTitle);
    }

    [Fact]
    public async Task The_filter_finds_what_is_loose_and_the_search_finds_the_folder()
    {
        var vm = await Open(In("a", null), In("b", "Vendas"));
        vm.Filter = DetailsFilter.WithoutFolder;
        Assert.Equal(("a", "Sem pasta 1"), (Assert.Single(vm.Visible).Name, vm.WithoutFolderChip));
        vm.Filter = DetailsFilter.All;
        vm.SearchText = "vend";
        Assert.Equal("b", Assert.Single(vm.Visible).Name);
    }

    [Fact]
    public async Task A_measure_in_two_folders_says_so_before_it_moves_to_one()
    {
        var vm = await Open(In("a", "Margem;Vendas"));
        Select(vm, "a");
        Assert.Contains("Margem e Vendas", vm.CurrentFoldersText);
        Assert.Contains("deixa só na nova", vm.CurrentFoldersText);
        Move(vm, "Vendas");
        Assert.Equal("Vendas", Item(vm, "a").Folder);
    }
}
