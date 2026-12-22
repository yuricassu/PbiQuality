using System.Text;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;
using PbiQuality.Tom;

namespace PbiQuality.Tests.App;

/// <summary>"Descrever por planilha": what starts marked, what can never be, and one write for everything.</summary>
public class SheetViewModelTests
{
    private sealed class Services : IModelService, IBackupStore, IConfirmationService, IUserFiles
    {
        public byte[] File { get; set; } = [];
        public string? Pick { get; set; } = @"C:\x\planilha.csv";
        public string? Exported { get; private set; }
        public List<string> Asked { get; } = [];
        public List<IReadOnlyList<ModelChange>> Written { get; } = [];
        public int Backups { get; private set; }

        public string? PickReport() => null;
        public string? PickCsvDestination(string suggestedName) => suggestedName;
        public string? PickCsv() => Pick;
        public bool Yes { get; set; } = true;
        public Exception? BackupError { get; set; }
        public Exception? ReadError { get; set; }
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => ReadError is null ? Task.FromResult(File) : throw ReadError;
        public Task WriteTextAsync(string path, string content) { Exported = content; return Task.CompletedTask; }

        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) { Asked.Add($"{title}\n{message}\n{primary}"); return Task.FromResult(Yes); }
        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) { Written.Add(changes); return Task.FromResult(new ApplyResult(changes, [])); }
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => throw new NotSupportedException();
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken ct = default) => throw new NotSupportedException();
        public string Folder => @"C:\b";
        public Task<string> SaveAsync(ModelBackup backup) { if (BackupError is not null) throw BackupError; Backups++; return Task.FromResult(@"C:\b\1.json"); }
        public Task<BackupList> ListAsync(string? filePath, string databaseId) => throw new NotSupportedException();
        public void OpenFolder(string? selectFile = null) { }
    }

    private static readonly ModelSnapshot Model = M.Model([M.Measure("Total", "1", description: null), M.Measure("Meta", "2", description: "Meta do mês")],
        extraVendas: [M.Col("vendas", "ano", description: null)]);

    private static (SheetViewModel Vm, Services Services) Open(string csv, ModelSnapshot? model = null, string file = "vendas.pbix")
    {
        var services = new Services { File = Encoding.UTF8.GetBytes(csv) };
        var instance = new PowerBiInstance(1, file, null);
        var flow = new ModelWriteFlow(model ?? Model, instance, services, services, services);
        return (new SheetViewModel(model ?? Model, instance, flow, services, all => all
            ? DescriptionSheet.Objects(model ?? Model).Select(o => new SheetTarget(o, "", null)).ToList()
            : [new SheetTarget(new ObjectRef(ObjectTypes.Measure, "medidas", "Total"), "Sem descrição.", null)]), services);
    }

    private const string Header = "Tabela;Nome;Tipo;Descrição atual;Nova descrição;Arquivo\n";
    private const string Rows = Header + "medidas;Total;Medida;;Soma das vendas;vendas.pbix\nmedidas;Meta;Medida;Meta do mês;Alvo mensal;vendas.pbix\nvendas;ano;Coluna;;Ano da venda;vendas.pbix\nvendas;sumiu;Coluna;;Texto;vendas.pbix\nvendas;x;Coluna;;;\n";

    [Theory]
    [InlineData(false)] // the user said no
    [InlineData(true)] // the backup could not be saved
    public async Task Without_a_yes_and_a_backup_nothing_is_written_and_the_marks_stay(bool backupFails)
    {
        var (vm, services) = Open(Rows);
        await vm.ChooseCommand.ExecuteAsync(null);
        (services.Yes, services.BackupError) = (backupFails, backupFails ? new System.IO.IOException("disco cheio") : null);
        var marked = vm.MarkedCount;
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Empty(services.Written);
        Assert.Equal((marked, backupFails, true), (vm.MarkedCount, vm.ErrorTitle is not null, vm.ApplyCommand.CanExecute(null)));
    }

    [Fact]
    public async Task A_file_that_does_not_open_is_told_and_giving_up_on_another_one_keeps_the_sheet()
    {
        var (vm, services) = Open(Rows);
        await vm.ChooseCommand.ExecuteAsync(null);
        services.Pick = null;
        await vm.ChooseCommand.ExecuteAsync(null);
        Assert.True(vm.HasRows);

        (services.Pick, services.ReadError) = (@"C:\x\outra.csv", new System.IO.IOException("em uso"));
        await vm.ChooseCommand.ExecuteAsync(null);
        Assert.Equal(("Não foi possível ler outra.csv", false, true), (vm.ErrorTitle, vm.HasSheet, vm.ShowsSteps));
        Assert.Empty(services.Written);
    }

    [Fact]
    public async Task A_row_not_found_still_says_what_it_would_be()
    {
        var (vm, _) = Open(Rows);
        await vm.ChooseCommand.ExecuteAsync(null);
        vm.Filter = SheetFilter.LeftOut;
        var row = Assert.Single(vm.Visible);
        Assert.Equal(("vendas[sumiu]", "Coluna · linha 5", false), (row.Reference, row.Caption, row.CanSelect));
        Assert.StartsWith("Coluna sumiu, da tabela vendas, linha 5, nova: Texto. Não existe no modelo", row.AccessibleName);
    }

    [Fact]
    public async Task Only_what_loses_nothing_starts_marked_and_everything_goes_in_one_write()
    {
        var (vm, services) = Open(Rows);
        Assert.True(vm.ShowsSteps);
        await vm.ChooseCommand.ExecuteAsync(null);

        Assert.True(vm is { HasSheet: true, ShowsSteps: false, IsNewFilter: true, SheetName: "planilha.csv", NeedsConfirmation: false });
        Assert.Equal(["Novas 2", "Já têm descrição 1", "Não entram 1", "Todas 4"], [vm.NewChip, vm.DescribedChip, vm.LeftOutChip, vm.AllChip]);
        Assert.Equal("A gravar: 2 descrições", vm.MarkedText);
        Assert.Equal("1 linha está sem descrição nova e não muda nada.", vm.QuietText);

        vm.IsLeftOutFilter = true;
        var missing = Assert.Single(vm.Visible);
        Assert.False(missing.CanSelect);
        vm.ToggleRowCommand.Execute(null); // the selected one: it cannot be marked
        Assert.False(vm.CanMarkVisible);
        Assert.Equal(2, vm.MarkedCount);

        vm.IsDescribedFilter = true;
        vm.AreVisibleMarked = true;
        Assert.Equal(3, vm.MarkedCount);
        await vm.ApplyCommand.ExecuteAsync(null);

        var question = Assert.Single(services.Asked);
        Assert.StartsWith("Gravar 3 descrições?", question);
        Assert.Contains("De planilha.csv, para 2 medidas e 1 coluna.", question);
        Assert.Contains("1 descrição já existe e será substituída.", question);
        Assert.Contains("[Meta] (medidas): \"Meta do mês\" → \"Alvo mensal\"", question);
        Assert.Equal(1, services.Backups);
        Assert.Equal(
            [new("medidas", "Total", "", "Soma das vendas", ModelProperty.Description), new("medidas", "Meta", "Meta do mês", "Alvo mensal", ModelProperty.Description), new("vendas", "ano", "", "Ano da venda", ModelProperty.ColumnDescription)],
            Assert.Single(services.Written));
        Assert.False(vm.IsImporting);
    }

    [Fact]
    public async Task A_sheet_of_another_file_must_be_confirmed()
    {
        var (vm, services) = Open(Rows, file: "copia.pbix");
        await vm.ChooseCommand.ExecuteAsync(null);
        Assert.True(vm.NeedsConfirmation);
        Assert.Equal("Ela foi exportada de \"vendas.pbix\", e o arquivo aberto é \"copia.pbix\".", vm.OriginHelp);
        Assert.False(vm.ApplyCommand.CanExecute(null));

        vm.IsOriginConfirmed = true;
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("A planilha foi exportada de vendas.pbix. Você confirmou", services.Asked[0]);

        await vm.ChooseCommand.ExecuteAsync(null); // another choice asks again
        Assert.False(vm.IsOriginConfirmed);
    }

    [Theory]
    [InlineData(Header, "A coluna Nova descrição está vazia")]
    [InlineData(Header + "medidas;Total;Medida;;;\n", "A coluna Nova descrição está vazia")]
    [InlineData(Header + "medidas;Meta;Medida;;Meta do mês;\n", "O modelo já tem todas")]
    public async Task A_sheet_with_nothing_to_write_says_so(string csv, string expected)
    {
        var (vm, _) = Open(csv);
        await vm.ChooseCommand.ExecuteAsync(null);
        Assert.StartsWith(expected, vm.NothingText);
        Assert.False(vm.HasRows);
        Assert.False(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_file_that_is_not_a_sheet_is_explained_and_replaces_the_one_before()
    {
        var (vm, services) = Open(Rows);
        await vm.ChooseCommand.ExecuteAsync(null);
        services.File = Encoding.UTF8.GetBytes("a;b\n1;2");
        await vm.ChooseCommand.ExecuteAsync(null);
        Assert.Equal("Não foi possível usar planilha.csv", vm.ErrorTitle);
        Assert.True(vm is { HasSheet: false, HasRows: false, ShowsSteps: true, MarkedCount: 0 });

        services.Pick = null; // cancelled: nothing changes
        await vm.ChooseCommand.ExecuteAsync(null);
        Assert.NotNull(vm.ErrorTitle);
    }

    [Fact]
    public async Task Exports_what_is_missing_or_everything()
    {
        var (vm, services) = Open("");
        Assert.False(vm.ExportMissingCommand.CanExecute(null)); // the rules did not end
        vm.UpdateMissing();
        Assert.Equal("Exportar o que falta (1)…", vm.ExportMissingText);
        await vm.ExportMissingCommand.ExecuteAsync(null);
        Assert.Contains("medidas;Total;Medida;Sem descrição.;", services.Exported);
        Assert.Equal("1 item exportado para descricoes-que-faltam.csv.", vm.ExportMessage);

        await vm.ExportAllCommand.ExecuteAsync(null);
        Assert.Contains("medidas;Meta;Medida;;Meta do mês;", services.Exported);
        Assert.Contains("vendas;vendas;Tabela;", services.Exported);
        Assert.Contains("vendas;ano;Coluna;", services.Exported);
    }

    [Fact]
    public async Task Marking_five_hundred_rows_is_quick()
    {
        var columns = Enumerable.Range(0, 500).Select(i => M.Col("grande", $"c{i}", description: null)).ToList();
        var model = M.Model(extraTables: [new() { Name = "grande", Columns = columns }]);
        var (vm, _) = Open(Header + string.Concat(columns.Select((c, i) => $"grande;{c.Name};Coluna;;Descrição número {i} da coluna;\n")), model);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await vm.ChooseCommand.ExecuteAsync(null);
        vm.AreVisibleMarked = false;
        Assert.Equal(0, vm.MarkedCount);
        vm.AreVisibleMarked = true;
        Assert.Equal(500, vm.MarkedCount);
        Assert.InRange(watch.ElapsedMilliseconds, 0, 2000);
    }
}
