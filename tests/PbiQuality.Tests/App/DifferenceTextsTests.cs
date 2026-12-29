using System.IO;
using System.Text;
using PbiQuality.Analysis.Versions;
using PbiQuality.App.ViewModels;

namespace PbiQuality.Tests.App;

/// <summary>Every text the window has for a comparison, against a file written before the texts were shared with the command.</summary>
public class DifferenceTextsTests
{
    private static Difference D(ChangeImpact impact, ChangeKind kind, ComparedObject type, string? where = null) => new(impact, kind, type, "Nome", where);

    private static string Describe()
    {
        var text = new StringBuilder();
        void Item(Difference difference)
        {
            var item = new DifferenceItem(difference);
            text.AppendLine(item.AccessibleName);
            foreach (var line in new[] { item.OldNameText, item.BrokenText, item.NoIdText, item.NothingMoreText }.OfType<string>()) text.AppendLine("  " + line);
            foreach (var p in item.Properties) text.AppendLine($"  {p} | {p.BeforeName} | {p.AfterName} | {p.HasBefore} {p.HasAfter} {p.HasValues} {p.IsPlain} {p.IsDax}");
        }
        void Comparison(VersionDiff diff)
        {
            var vm = new VersionComparisonViewModel(diff, new("a", default, null, 0), new("b", default, null, 0));
            text.AppendLine(vm.Summary).AppendLine("  " + vm.SameTitle).AppendLine("  " + vm.SameText).AppendLine("  " + vm.UpdatedText).AppendLine("  " + vm.NotComparedText);
        }

        foreach (var type in Enum.GetValues<ComparedObject>())
            foreach (var kind in Enum.GetValues<ChangeKind>()) Item(D(ChangeImpact.Structure, kind, type, kind == ChangeKind.New ? null : "Lugar"));
        foreach (var impact in Enum.GetValues<ChangeImpact>()) Item(D(impact, ChangeKind.Changed, ComparedObject.Measure));

        string[] places = [.. Enumerable.Range(1, 12).Select(i => $"Página › Visual {i}")];
        Item(D(ChangeImpact.Numbers, ChangeKind.Renamed, ComparedObject.Column, "Vendas") with { OldName = "Antigo" });
        Item(D(ChangeImpact.Numbers, ChangeKind.Removed, ComparedObject.Measure) with { BrokenVisuals = places, BrokenFormulas = ["medida Total"] });
        Item(D(ChangeImpact.Visuals, ChangeKind.Removed, ComparedObject.Hierarchy) with { BrokenVisuals = places[..10] });
        Item(D(ChangeImpact.Numbers, ChangeKind.Changed, ComparedObject.Measure) with
        {
            Properties =
            [
                new("Expressão", "\r\n\n  SUM ( v[x] )\n\n", "CALCULATE (\n    1\n)  ", IsDax: true), new("Expressão", null, "1", true), new("Formato", "0", null), new("Pasta", null, "a\n b "),
                .. new[] { "String", "Int64", "Double", "Decimal", "DateTime", "Boolean", "Binary", "Variant", "Outro" }.Select(t => new PropertyChange("Tipo de dados", t, null)),
                new("Filtro alterado: Vendas[Ano]", null, null),
            ],
        });

        Comparison(new VersionDiff([]));
        Comparison(new VersionDiff([]) { NotCompared = ["Uma coisa.", "Outra."], UpdatedByRename = 1 });
        foreach (var (numbers, visuals, others) in new[] { (1, 0, 0), (2, 2, 0), (0, 1, 1), (0, 0, 1), (1000, 0, 1) })
        {
            Comparison(new VersionDiff([.. Enumerable.Repeat(D(ChangeImpact.Numbers, ChangeKind.Changed, ComparedObject.Measure), numbers),
                .. Enumerable.Repeat(D(ChangeImpact.Visuals, ChangeKind.Removed, ComparedObject.Column), visuals), .. Enumerable.Repeat(D(ChangeImpact.Structure, ChangeKind.New, ComparedObject.Page), others)])
                { UpdatedByRename = numbers });
        }
        return text.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void The_texts_of_the_window_are_the_same_as_before() =>
        Assert.Equal(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "versions", "textos-da-janela.txt")).ReplaceLineEndings("\n"), Describe());
}
