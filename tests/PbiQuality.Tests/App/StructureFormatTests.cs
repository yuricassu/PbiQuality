using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

/// <summary>The format of a column: only numbers and dates, never suggested, always from the list or a text that passed the check.</summary>
public class StructureFormatTests
{
    private const ModelProperty Format = ModelProperty.ColumnFormatString;
    private static readonly PowerBiInstance Pbi = new(1, "vendas", @"C:\x\vendas.pbix");

    private sealed class Services : IModelService, IBackupStore, IConfirmationService
    {
        public List<string> Questions { get; } = [];
        public List<ModelChange> Written { get; } = [];
        public string Folder => @"C:\backups";
        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) { Questions.Add($"{title}\n{message}\n{primary}"); return Task.FromResult(true); }
        public Task<string> SaveAsync(ModelBackup backup) => Task.FromResult("b.json");
        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) { Written.AddRange(changes); return Task.FromResult(new ApplyResult(changes, [])); }
        public Task<BackupList> ListAsync(string? modelPath, string databaseId) => throw new NotSupportedException();
        public void OpenFolder(string? selectFile = null) { }
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => throw new NotSupportedException();
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static ColumnSnapshot Col(string name, string type, string? format = null) => M.Col("vendas", name, type) with { FormatString = format };
    private static ModelSnapshot Model(params ColumnSnapshot[] columns) =>
        new() { DatabaseName = "db", DatabaseId = "id", Tables = [new() { Name = "vendas", Description = "Vendas do mês", Columns = columns }] };

    private static readonly ModelSnapshot Sample = Model(Col("valor", "Double", "0.00"), Col("qtd", "Int64"), Col("data", "DateTime", "Long Date"), Col("obs", "String"));

    private static StructureViewModel Open(ModelSnapshot model, EditSession? edits = null, Services? services = null)
    {
        services ??= new Services();
        edits ??= new EditSession();
        edits.OpenModel(model, Pbi);
        var writes = new ModelWriteFlow(model, Pbi, services, services, services);
        writes.Written += edits.AddWrite;
        var vm = new StructureViewModel(model, writes, edits);
        vm.Load();
        vm.ApplyRules([]);
        vm.IsAllFilter = true;
        return vm;
    }

    private static void Select(StructureViewModel vm, params string[] names) => vm.SetSelection(vm.Visible.Where(i => names.Contains(i.Name)));
    private static StructureItem Item(StructureViewModel vm, string name) => vm.Visible.Single(i => i.Name == name);

    private static void Choose(FormatGroup group, string name) => group.Selected = group.Options.Single(o => o.Name == name);

    [Fact]
    public void Going_back_to_the_current_format_keeps_the_field_on_screen()
    {
        var vm = Open(Model(Col("valor", "Double", "#,0.00"), Col("qtd", "Int64")));
        Select(vm, "valor", "qtd");
        vm.StartFormatCommand.Execute(null);
        Choose(Assert.Single(vm.Groups), "Número inteiro");
        vm.Filter = StructureFilter.ToWrite;
        Select(vm, "valor");
        var group = Assert.Single(vm.Groups);
        Choose(group, "Número com 2 casas"); // what it has: nothing to write any more

        Assert.False(Item(vm, "valor").WillWriteFormat);
        Assert.Same(group, Assert.Single(vm.Groups));
        vm.DropStaleRows();
        Assert.Equal("qtd", Assert.Single(vm.Visible).Name);
    }

    [Fact]
    public async Task The_page_shows_the_result_and_undoes_back_to_no_format()
    {
        var (s, edits) = (new Services(), new EditSession());
        var vm = Open(Model(Col("valor", "Double"), Col("data", "DateTime", "Long Date")), edits, s);
        Select(vm, "valor", "data");
        vm.StartFormatCommand.Execute(null);
        foreach (var g in vm.Groups.ToList()) g.Selected = g.Options.First(o => o.Name is "Número inteiro" or "Data");
        await vm.ApplyCommand.ExecuteAsync(null);
        var written = s.Written.ToList();
        Assert.Equal(2, written.Count);

        vm = Open(Model([.. written.Select(c => Col(c.Name, c.Name == "data" ? "DateTime" : "Double", c.After))]), edits, s);
        var notice = Assert.Single(vm.FirstWrites);
        Assert.Contains("ormato", notice.Title);
        Assert.Contains("2 colunas", notice.Title);
        s.Written.Clear();
        await notice.UndoCommand.ExecuteAsync(null);
        Assert.Equal([("data", "Long Date"), ("valor", "")], s.Written.Select(c => (c.Name, c.After)).Order());
    }

    [Fact]
    public void The_restore_page_calls_a_format_by_the_same_name() =>
        Assert.Equal("Data por extenso", ChangeText.Value(Format, "Long Date"));

    [Fact]
    public async Task One_column_changes_after_a_preview_and_nothing_else_does()
    {
        var s = new Services();
        var vm = Open(Sample, services: s);
        Select(vm, "valor");
        Assert.StartsWith("0.00 · ex.: ", vm.CurrentFormatsText);
        Assert.Equal("Trocar formato", vm.StartFormatText);
        Assert.Empty(vm.Groups); // closed until asked for
        vm.StartFormatCommand.Execute(null);
        var group = Assert.Single(vm.Groups);
        Assert.False(group.HasSuggestion);
        Choose(group, "Número com 2 casas");
        Assert.Equal(("A gravar: 1 formato", "Formato"), (vm.CardTitle, Item(vm, "valor").StatusText));
        Assert.Empty(s.Written);

        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.StartsWith("Mudar o formato de 1 coluna?", s.Questions[0]);
        Assert.Contains("vendas[valor]: 0.00 → Número com 2 casas. Exemplo: 1.234,50", s.Questions[0]);
        Assert.Equal([new("vendas", "valor", "0.00", "#,0.00", Format)], s.Written);
    }

    [Fact]
    public void Numbers_and_dates_have_a_field_each_and_text_has_none()
    {
        var vm = Open(Sample);
        Select(vm, "obs");
        Assert.False(vm.ShowsFormat);
        Select(vm, "valor", "qtd", "data", "obs");
        vm.StartFormatCommand.Execute(null);
        Assert.Equal([false, true], vm.Groups.Select(g => g.Options.All(o => o.IsDate)));
        Assert.Equal(["Formato dos números (2 colunas)", "Formato das datas (1 coluna)"], vm.Groups.Select(g => g.Label));

        Choose(vm.Groups[0], "Número inteiro");
        Assert.Equal(["#,0", "#,0"], new[] { "valor", "qtd" }.Select(n => Item(vm, n).Choice!.FormatString));
        Assert.Null(Item(vm, "data").Choice);
        Assert.Null(Item(vm, "obs").Choice);

        Choose(vm.Groups[1], "Data e hora");
        Assert.Contains("00:00", vm.Groups[1].Warning);
        Choose(vm.Groups[1], "Data");
        Assert.Null(vm.Groups[1].Warning);
    }

    [Fact]
    public void A_typed_format_is_kept_only_while_it_is_accepted()
    {
        var vm = Open(Sample);
        Select(vm, "qtd");
        vm.StartFormatCommand.Execute(null);
        var group = vm.Groups[0];
        group.Selected = FormatGroup.Own;
        group.OwnText = "#,0\" un\"";
        Assert.Equal("#,0\" un\"", Item(vm, "qtd").Choice!.FormatString);
        group.OwnText = "#,0\" un";
        Assert.NotNull(group.OwnProblem);
        Assert.False(vm.HasToWrite);
    }

    [Fact]
    public void What_it_already_has_is_no_change_and_clearing_takes_the_choice_back()
    {
        var edits = new EditSession();
        var vm = Open(Model(Col("valor", "Double", "#,0")), edits);
        Select(vm, "valor");
        vm.StartFormatCommand.Execute(null);
        Choose(vm.Groups[0], "Número com 2 casas");
        Assert.NotNull(edits.CloseQuestion);
        Choose(vm.Groups[0], "Número inteiro");
        Assert.False(vm.HasToWrite);
        Choose(vm.Groups[0], "Número com 2 casas");
        vm.ClearFormatCommand.Execute(null);
        Assert.Equal((false, 0, true), (vm.HasToWrite, vm.Groups.Count, vm.CanStartFormat));
        Assert.Null(edits.CloseQuestion);
    }

    [Theory]
    [InlineData("Double", "0.00", true)] // as it was
    [InlineData("Double", "0", false)] // another format since
    [InlineData("String", "0.00", false)] // not a number any more
    [InlineData("DateTime", "0.00", false)]
    public void A_choice_survives_a_new_reading_only_when_it_still_fits(string type, string format, bool stays)
    {
        var edits = new EditSession();
        var vm = Open(Sample, edits);
        Select(vm, "valor");
        vm.StartFormatCommand.Execute(null);
        Choose(vm.Groups[0], "Número inteiro");

        vm = Open(Model(Col("valor", type, format)), edits);
        Assert.Equal(stays, vm.HasToWrite);
        Assert.Equal(stays, vm.Announcement is null);
        Assert.Equal(stays, edits.CloseQuestion is not null);
        Select(vm, "valor");
        Assert.Equal(stays ? 1 : 0, vm.Groups.Count);
    }

    [Theory]
    [InlineData("valor", "#,0", true)]
    [InlineData("valor", "Short Date", false)]
    [InlineData("data", "Short Date", true)]
    [InlineData("data", "#,0", false)]
    [InlineData("obs", "#,0", false)]
    public async Task The_write_itself_refuses_a_format_of_another_type(string column, string format, bool written)
    {
        var s = new Services();
        var flow = new ModelWriteFlow(Sample, Pbi, s, s, s);
        var change = ModelChange.ForFormat(Sample.Tables[0].Columns.Single(c => c.Name == column), format);
        var failure = await flow.RunAsync([change], new("t", "m", "p"), WriteKind.Write);
        Assert.Equal((written, written ? 1 : 0, written ? 1 : 0), (failure is null, s.Questions.Count, s.Written.Count));
    }

    [Fact]
    public void A_field_left_without_a_choice_closes()
    {
        var vm = Open(Sample);
        Select(vm, "valor");
        vm.StartFormatCommand.Execute(null);
        Select(vm, "qtd");
        Assert.Empty(vm.Groups);
        Select(vm, "valor");
        Assert.Empty(vm.Groups);
    }
}
