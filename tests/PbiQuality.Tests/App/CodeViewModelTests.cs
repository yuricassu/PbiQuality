using PbiQuality.Analysis.Versions;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Files.Versions;
using PbiQuality.PowerQuery;

namespace PbiQuality.Tests.App;

public class CodeViewModelTests
{
    private static List<MaskedLine> Lines(IEnumerable<string> lines) => lines.Select(l => new MaskedLine(l, null)).ToList();

    private static CodeChange Change(string title, IReadOnlyList<string> before, IReadOnlyList<string> after, CodeGroup group = CodeGroup.Model, bool isMinor = false, string? reason = null) =>
        new(group, ChangeKind.Changed, title, "Tabela", $"{title}.tmdl", Lines(before), Lines(after), LineDiff.Of(before, after), reason) { IsMinor = isMinor };

    private static string[] Numbers(int count, params int[] changed) => Enumerable.Range(1, count).Select(i => changed.Contains(i) ? $"novo {i}" : $"{i}").ToArray();

    private static async Task<CodeViewModel> Loaded(params CodeChange[] changes)
    {
        var vm = new CodeViewModel(_ => Task.FromResult(new CodeComparison(changes, 5, 1, 2)));
        await vm.LoadAsync();
        return vm;
    }

    [Fact]
    public async Task Equal_lines_far_from_a_change_are_folded_and_can_be_seen()
    {
        var vm = await Loaded(Change("A", Numbers(100), Numbers(100, 20, 22, 60)));
        Assert.Equal(["Mostrar 16 linhas iguais", "17", "18", "19", "20", "novo 20", "21", "22", "novo 22", "23", "24", "25", "Mostrar 31 linhas iguais", "57"], vm.Rows.Take(14).Select(r => r.Text));
        Assert.Equal("Mostrar 37 linhas iguais", vm.Rows[^1].Text);
        Assert.Equal("20", vm.Row!.Text);

        vm.UnfoldCommand.Execute(vm.Rows[0]);
        Assert.Equal(Enumerable.Range(1, 20).Select(i => $"{i}"), vm.Rows.Take(20).Select(r => r.Text));
        Assert.Equal((1, 1), (vm.Row!.Before, vm.Row.After));
        vm.UnfoldCommand.Execute(vm.Rows[^1]);
        vm.UnfoldCommand.Execute(vm.Rows.Single(r => r.IsFold));
        Assert.Equal(103, vm.Rows.Count);
        vm.UnfoldCommand.Execute(vm.Rows[3]); // not a fold
        Assert.Equal(103, vm.Rows.Count);
    }

    /// <summary>Whatever changes, the folds and the lines together are the whole of the two files, once and in order.</summary>
    [Fact]
    public void No_line_is_lost()
    {
        var random = new Random(4);
        for (var i = 0; i < 300; i++)
        {
            var before = Enumerable.Range(0, random.Next(60)).Select(n => $"{n}").ToList();
            var after = before.SelectMany(l => random.Next(12) switch { 0 => new[] { l + "x" }, 1 => [], 2 => [l, l + "y"], _ => [l] }).ToList();
            var change = Change("A", before, after);
            var rows = CodeRow.Of(change, out var starts).SelectMany(r => r.IsFold ? CodeRow.Unfold(change, r) : [r]).ToList();
            Assert.Equal(before, rows.Where(r => r.Kind != CodeRowKind.Added).Select(r => r.Text));
            Assert.Equal(after, rows.Where(r => r.Kind != CodeRowKind.Removed).Select(r => r.Text));
            Assert.Equal(Enumerable.Range(1, before.Count), rows.Select(r => r.Before).OfType<int>());
            Assert.Equal(Enumerable.Range(1, after.Count), rows.Select(r => r.After).OfType<int>());
            Assert.Equal(change.Diff.Changes.Count, starts.Count);
        }
    }

    [Fact]
    public async Task Goes_from_change_to_change_and_from_file_to_file()
    {
        var vm = await Loaded(Change("A", Numbers(50), Numbers(50, 5, 40)), Change("B", [], [], reason: "Imagem."), Change("C", Numbers(9), Numbers(9, 2)));
        var wanted = new List<string>();
        vm.RowWanted += (row, takesKeyboard) => { if (takesKeyboard) wanted.Add(row.Text); };
        Assert.Equal("Mudança 1 de 2", vm.PositionText);
        Assert.False(vm.PreviousChangeCommand.CanExecute(null));

        vm.NextChangeCommand.Execute(null);
        Assert.Equal(("A", "Mudança 2 de 2"), (vm.Selected!.Title, vm.PositionText));
        vm.NextChangeCommand.Execute(null); // over the one without lines
        Assert.Equal(("C", "Mudança 1 de 1"), (vm.Selected!.Title, vm.PositionText));
        Assert.False(vm.NextChangeCommand.CanExecute(null));
        vm.PreviousChangeCommand.Execute(null);
        Assert.Equal(("A", "Mudança 2 de 2"), (vm.Selected!.Title, vm.PositionText));
        vm.PreviousChangeCommand.Execute(null);
        Assert.Equal(["40", "2", "40", "5"], wanted);

        vm.Row = vm.Rows[0]; // above the first change
        vm.NextChangeCommand.Execute(null);
        Assert.Equal("5", vm.Row!.Text);
    }

    [Fact]
    public async Task The_files_are_in_groups_and_what_has_no_effect_is_counted_and_only_shown_when_asked()
    {
        var vm = await Loaded(Change("ordem", ["a"], ["b"], CodeGroup.Pages, isMinor: true), Change("Página", ["a"], ["b", "c"], CodeGroup.Pages), Change("Vendas", ["a"], ["b"]));
        Assert.Equal(["Vendas", "Página"], vm.Files.Select(f => f.Title));
        Assert.StartsWith("2 arquivos mudaram: ", vm.Summary);
        Assert.StartsWith("Mostrar também 1 arquivo", vm.MinorText);
        Assert.Contains("5 arquivos são iguais", vm.CountsText);
        Assert.Contains("1 arquivo de Antes e 2 de Depois", vm.CountsText);
        vm.ShowsMinor = true;
        Assert.Equal("Sem efeito no relatório", vm.Files[^1].Group);

        vm.SearchText = "pagina";
        Assert.Equal("Página", Assert.Single(vm.Files).Title);
        vm.SearchText = "nada";
        Assert.True(vm.IsEmpty);
        Assert.Empty(vm.Rows);
        Assert.Null(vm.PositionText);
    }

    [Fact]
    public async Task Nothing_changed_is_said()
    {
        var vm = await Loaded();
        Assert.Equal("O código é igual nas duas versões", vm.EmptyTitle);
        Assert.False(vm.HasFiles || vm.IsEmpty);
    }

    [Fact]
    public async Task A_failure_never_shows_what_was_being_read()
    {
        Exception error = new InvalidOperationException("pwd=S3gredo");
        var again = new CommunityToolkit.Mvvm.Input.RelayCommand(() => { });
        var vm = new CodeViewModel(_ => error is null ? Task.FromResult(new CodeComparison([], 0, 0, 0)) : Task.FromException<CodeComparison>(error), compareAgain: again);
        await vm.LoadAsync();
        Assert.StartsWith("O código não pôde ser lido", vm.Problem);
        Assert.True(vm.CanTryAgain);

        error = new VersionException("Danificado.");
        await vm.LoadAsync();
        Assert.Equal("Danificado.", vm.Problem);

        error = new FilesChangedException();
        await vm.LoadAsync();
        Assert.Contains("Compare de novo", vm.Problem);
        Assert.True(vm.IsOutdated);

        error = null!;
        await vm.LoadAsync();
        Assert.Null(vm.Problem);
        Assert.NotNull(vm.EmptyTitle);
    }

    [Fact]
    public async Task Can_be_canceled()
    {
        var vm = new CodeViewModel(async token => { await Task.Delay(Timeout.Infinite, token); throw new InvalidOperationException(); });
        var loading = vm.LoadAsync();
        Assert.True(vm.IsLoading);
        vm.CancelCommand.Execute(null);
        await loading;
        Assert.Equal((false, "Leitura do código cancelada."), (vm.IsLoading, vm.Problem));
        vm.Cancel(); // nothing to cancel
    }

    [Fact]
    public async Task Of_a_very_long_line_only_the_part_that_changes_is_shown()
    {
        var start = new string('a', 5000);
        var vm = await Loaded(Change("A", [start + "1" + start], [start + "2" + start]));
        Assert.All(vm.Rows, r =>
        {
            Assert.True(r.Text.Length <= CodeRow.MaxLength + 2);
            Assert.Contains("10.001", r.Note!.Replace(",", ".", StringComparison.Ordinal));
        });
        Assert.Contains("a1a", vm.Rows[0].Text);
        Assert.Contains("a2a", vm.Rows[1].Text);
    }

    [Fact]
    public async Task Too_different_is_said_and_not_counted_as_exact()
    {
        var vm = await Loaded(Change("A", Numbers(3000), Enumerable.Range(1, 3000).Select(i => $"x{i}").ToArray()));
        Assert.NotNull(vm.TooDifferentText);
        Assert.Equal("", vm.Selected!.AddedText);
        Assert.EndsWith("no máximo", vm.Summary);
    }
}
