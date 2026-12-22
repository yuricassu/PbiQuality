using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.App;

/// <summary>Sizes on the "Não usados" and "Tabelas" pages: shown when they arrive, never waited for.</summary>
public class ModelSizesTests
{
    private const long Mb = 1024 * 1024;

    private static ColumnSnapshot Column(string table, string name) => new() { Table = table, Name = name, DataType = "String" };

    private static readonly ModelSnapshot Model = new()
    {
        DatabaseName = "db", DatabaseId = "id",
        Tables =
        [
            new() { Name = "vendas", StorageMode = "Import", Columns = [Column("vendas", "pequena"), Column("vendas", "grande")], Measures = [new() { Table = "vendas", Name = "Total", Expression = "1" }] },
            new() { Name = "vazia", StorageMode = "Import", Columns = [Column("vazia", "x")] },
            new() { Name = "só medidas", StorageMode = "Import" },
            new() { Name = "ao vivo", StorageMode = "DirectQuery", Columns = [Column("ao vivo", "y")] },
        ],
    };

    private static readonly StorageSnapshot Storage = new(
        [new("vendas", 1000, 20 * Mb), new("só medidas", 0, 472), new("vazia", 0, 500), new("ao vivo", 0, 100)],
        [new("vendas", "pequena", 100, 200, 0), new("VENDAS", "Grande", 10 * Mb, 2 * Mb, Mb / 2), new("vazia", "x", 100, 0, 0), new("ao vivo", "y", 50, 0, 0)]);

    private static readonly ModelSizes Sizes = new(Model, Storage);

    [Theory]
    [InlineData(0, "< 0,1 MB")]
    [InlineData(104857, "< 0,1 MB")]
    [InlineData(104858, "0,1 MB")]
    [InlineData(13 * Mb, "13,0 MB")]
    [InlineData(1023 * Mb, "1023,0 MB")]
    [InlineData(1024 * Mb - 1, "1,0 GB")] // never "1024,0 MB"
    [InlineData(2560 * Mb, "2,5 GB")]
    public void A_size_has_one_decimal_place(long bytes, string text) => Assert.Equal(text, ModelSizes.Format(bytes));

    [Fact]
    public void Each_object_has_its_size_or_the_reason_for_none()
    {
        Assert.Equal("12,5 MB na memória do Power BI Desktop, 62,5% do modelo", Sizes.OfColumn("vendas", "grande").Detail);
        Assert.Equal("< 0,1 MB na memória do Power BI Desktop, menos de 0,1% do modelo", Sizes.OfColumn("vendas", "pequena").Detail);
        Assert.Equal("Tamanho: sem dados carregados", Sizes.OfTable("vazia").Detail);
        Assert.Equal(((long?)null, "Tamanho: não se aplica"), (Sizes.OfColumn("ao vivo", "y").Bytes, Sizes.OfColumn("ao vivo", "y").Detail));
        Assert.Equal(("—", ""), (Sizes.OfTable("só medidas").Text, Sizes.OfTable("só medidas").Detail)); // "no data loaded" would worry for nothing
        Assert.Equal(("—", ""), (Sizes.OfTable("nova").Text, Sizes.OfTable("nova").Detail)); // created after the sizes were read
    }

    private sealed class NothingUsed : IReportService, IUserFiles
    {
        public string? Locate(PowerBiInstance instance) => "x.pbix";
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default) =>
            Task.FromResult(new ReportUsage(path, ReportFormat.PbixLegacy, DateTime.Now, []) { VisualCount = 1 });
        public string? PickReport() => null;
        public string? PickCsvDestination(string suggestedName) => null;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content) => Task.CompletedTask;
    }

    private static async Task<UsageViewModel> Page(Action<string>? copy = null)
    {
        var files = new NothingUsed();
        var vm = new UsageViewModel(Model, files, files, copy ?? (_ => { }));
        await vm.LoadAsync("x.pbix");
        return vm;
    }

    [Fact]
    public async Task The_largest_come_first_and_what_has_no_size_last_in_both_directions()
    {
        string? copied = null;
        var vm = await Page(t => copied = t);
        Assert.False(vm.HasSizes);
        Assert.DoesNotContain(vm.Orders, o => o.Order == UnusedOrder.Size);

        vm.ApplySizes(Sizes);

        Assert.Equal((UnusedOrder.Size, true, true), (vm.Order, vm.IsDescending, vm.HasSizes));
        Assert.Equal(["vendas", "grande"], [vm.Items[0].Name, vm.Items[1].Name]);
        Assert.Same(vm.Items[0], vm.SelectedItem);
        string[] withoutSize = ["ao vivo", "y", "Total", "só medidas"];
        Assert.Equal(withoutSize.Order(), vm.Items.TakeLast(4).Select(i => i.Name).Order());
        Assert.Equal(("Coluna · vendas", "grande, Coluna da tabela vendas, Sem uso, 12,5 MB"), (vm.Items[1].SecondLine, vm.Items[1].ToString()));

        vm.CopyListCommand.Execute(null);
        Assert.StartsWith("'vendas'", copied);
        var csv = UsageViewModel.ToCsv(vm.Items).Split(Environment.NewLine);
        Assert.EndsWith(";Usado por;Tamanho (KB)", csv[0]);
        Assert.EndsWith(";12800", csv[2]);
        Assert.EndsWith(";", csv.Single(l => l.StartsWith("Medida;")));
        Assert.EndsWith(";", csv.Single(l => l.StartsWith("Tabela;vazia;"))); // as on screen: no data, no number

        vm.ReverseOrderCommand.Execute(null);
        Assert.Equal("vendas", vm.Items[^5].Name);
        Assert.Equal(withoutSize.Order(), vm.Items.TakeLast(4).Select(i => i.Name).Order());
    }

    [Fact]
    public async Task Sizes_keep_the_search_and_the_filters_and_may_come_before_the_reports()
    {
        var vm = await Page();
        vm.OnlyColumns = true;
        vm.SearchText = "vendas";
        vm.ApplySizes(Sizes);
        Assert.Equal(["grande", "pequena"], vm.Items.Select(i => i.Name));

        var files = new NothingUsed();
        var early = new UsageViewModel(Model, files, files, _ => { });
        early.ApplySizes(Sizes);
        await early.LoadAsync("x.pbix");
        Assert.Equal("vendas", early.Items[0].Name);
        Assert.Same(early.Items[0], early.SelectedItem);
    }

    [Fact]
    public async Task An_order_and_an_object_already_chosen_stay()
    {
        var vm = await Page();
        vm.OrderBy(UnusedOrder.Name);
        vm.SelectedItem = vm.Items.Single(i => i.Name == "x");

        vm.ApplySizes(Sizes);

        Assert.Equal((UnusedOrder.Name, false, "x"), (vm.Order, vm.IsDescending, vm.SelectedItem?.Name));
        Assert.Equal("sem dados carregados", vm.SelectedItem!.Size.Text);
        vm.OrderBy(UnusedOrder.Size);
        Assert.True(vm.IsDescending); // the largest first, also on a click on the header
    }

    [Fact]
    public void Tables_show_the_size_in_the_list_in_the_title_and_by_column()
    {
        var vm = new TablesViewModel(Model);
        var sales = vm.Tables.Single(t => t.Name == "vendas");
        Assert.Equal((false, "2 colunas · 1 medida", "Consulta · Importação"), (vm.HasSizes, sales.Summary, sales.Subtitle));

        vm.ApplySizes(Sizes);

        Assert.True(vm.HasSizes);
        Assert.Equal("2 colunas · 1 medida · 20,0 MB", sales.Summary);
        Assert.StartsWith("Consulta · Importação · 20,0 MB na memória do Power BI Desktop, ", sales.Subtitle);
        Assert.Equal(["< 0,1 MB", "12,5 MB"], sales.Columns.Select(c => c.Size.Text));
        Assert.Equal("1 coluna", vm.Tables.Single(t => t.Name == "ao vivo").Summary);
    }
}
