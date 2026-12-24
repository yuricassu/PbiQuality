using PbiQuality.Analysis.History;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;

namespace PbiQuality.Tests.App;

/// <summary>The texts of docs/fases/fase-9.md, one by one.</summary>
public class HistoryLineTests
{
    private static readonly DateTime Now = new(2026, 12, 21, 16, 0, 0);

    private static Reading Reading(int score, DateTime? at = null) => new()
    {
        ReadAt = at ?? new DateTime(2026, 12, 12, 9, 5, 0), Session = "s", ToolVersion = "1.5.0", ScoreVersion = 3, Score = score,
    };

    private static List<FindingKey> Keys(int n) => Enumerable.Range(0, n).Select(i => new FindingKey("DOC002", new ObjectRef("Measure", "t", $"m{i}"))).ToList();

    private static HistoryLine Line(int before, int after, int resolved = 0, int @new = 0, int ignored = 0, int removed = 0, int restored = 0,
        ScoreGap gap = ScoreGap.None, DateTime? at = null, string[]? notCompared = null) =>
        HistoryLine.From(new HistoryStatus(HistoryState.Compared, new ReadingComparison(Reading(before, at), Reading(after))
        {
            New = Keys(@new), Resolved = Keys(resolved), Ignored = Keys(ignored), Removed = Keys(removed), Restored = Keys(restored),
            NotCompared = notCompared ?? [], Gap = gap,
        }), Now)!;

    private static void Says(HistoryLine line, string headline, string? detail, HistoryTrend trend = HistoryTrend.Neutral, bool canShow = false) =>
        Assert.Equal(new HistoryLine(headline, detail, trend, canShow), line with { ShowName = null });

    [Fact]
    public void Compared_readings()
    {
        Says(Line(80, 80), "Sem mudança desde 12/12/2026.", null);
        Says(Line(80, 80, at: new DateTime(2026, 12, 21, 9, 5, 0)), "Sem mudança desde hoje às 09:05.", null);
        Says(Line(80, 83, resolved: 3, @new: 1), "Subiu 3 desde 12/12/2026", "3 resolvidos · 1 novo", HistoryTrend.Up, true);
        Says(Line(80, 76, @new: 2), "Caiu 4 desde 12/12/2026", "2 novos", HistoryTrend.Down, true);
        Says(Line(80, 80, resolved: 1, @new: 1), "Mesma nota de 12/12/2026", "1 resolvido · 1 novo", canShow: true);
        Says(Line(80, 81), "Subiu 1 desde 12/12/2026", "Os achados são os mesmos: mudou o tamanho do modelo.", HistoryTrend.Up);
        Assert.Equal("Ver o que mudou desde 12/12/2026", Line(80, 83, resolved: 3).ShowName);
        Says(Line(80, 82, ignored: 2), "Subiu 2 desde 12/12/2026", "2 ignorados, nenhum resolvido", HistoryTrend.Up);
        Says(Line(80, 82, ignored: 1, removed: 1, restored: 2), "Subiu 2 desde 12/12/2026",
            "1 ignorado · 1 de objeto removido · 2 voltaram a ser avaliados", HistoryTrend.Up, true);
    }

    [Theory]
    [InlineData(ScoreGap.ReportNotReadNow, "O relatório não foi lido desta vez. Nas regras do modelo: 1 resolvido.")]
    [InlineData(ScoreGap.ReportNotReadThen, "O relatório não tinha sido lido naquela vez. Nas regras do modelo: 1 resolvido.")]
    [InlineData(ScoreGap.OtherReport, "O relatório lido naquela vez era outro. Nas regras do modelo: 1 resolvido.")]
    [InlineData(ScoreGap.ReportPartlyRead, "Nem todas as partes do relatório puderam ser lidas nas duas vezes. Nas regras do modelo: 1 resolvido.")]
    [InlineData(ScoreGap.OtherRules, "1 regra não foi avaliada do mesmo jeito nas duas vezes. Nas outras regras: 1 resolvido.")]
    public void Scores_that_cannot_be_compared_say_why(ScoreGap gap, string detail) =>
        Says(Line(80, 90, resolved: 1, gap: gap, notCompared: ["DAX001"]), "Nota não comparada com a de 12/12/2026.", detail, canShow: true);

    [Theory]
    [InlineData("A.pbix", "A.pbix|B.pbix", "Os relatórios lidos naquela vez não eram os mesmos.")]
    [InlineData("A.pbix|B.pbix", "?B.pbix|A.pbix", "Nem todos os relatórios da lista puderam ser lidos nas duas vezes.")]
    [InlineData("A.pbix", "B.pbix", "O relatório lido naquela vez era outro.")]
    public void Another_list_of_reports_is_said_as_such(string then, string now, string expected)
    {
        var before = new Reading { ReadAt = new DateTime(2026, 12, 12), Session = "s", ToolVersion = "1.4.0", ScoreVersion = 2, Score = 80, ReportPath = then };
        var c = new ReadingComparison(before, before with { ReportPath = now })
        {
            Gap = ScoreGap.OtherReport, New = [], Resolved = [], Removed = [], Ignored = [], Restored = [], NotCompared = ["USO001"],
        };

        Assert.StartsWith(expected, HistoryLine.From(new(HistoryState.Compared, c), Now)!.Detail);
    }

    [Fact]
    public void Another_calculation()
    {
        Says(Line(80, 90, resolved: 3, @new: 1, gap: ScoreGap.CalculationChanged), "Cálculo da nota mudou nesta versão.",
            "Não compare com a nota de 12/12/2026. Achados: 3 resolvidos · 1 novo.", canShow: true);
        Says(Line(80, 90, gap: ScoreGap.CalculationChanged), "Cálculo da nota mudou nesta versão.",
            "Não compare com a nota de 12/12/2026. Os achados são os mesmos.");
        Says(Line(80, 90, gap: ScoreGap.CalculationChanged, notCompared: ["MOD004", "MOD007"]), "Cálculo da nota mudou nesta versão.",
            "Não compare com a nota de 12/12/2026. Nas outras regras, nada mudou.");

        // Coming from 1.4.0 or earlier, the score drops for one reason: say it.
        var line = HistoryLine.From(new(HistoryState.Compared, new ReadingComparison(Reading(97) with { ScoreVersion = 2 }, Reading(94))
        {
            Gap = ScoreGap.CalculationChanged, New = [], Resolved = [], Removed = [], Ignored = [], Restored = [], NotCompared = ["DOC005"],
        }), Now)!;
        Says(line, "Cálculo da nota mudou nesta versão.",
            "A falta de descrição passou a contar. Não compare com a nota de 12/12/2026. Nas outras regras, nada mudou.");
    }

    [Fact]
    public void Without_a_comparison()
    {
        Assert.Null(HistoryLine.From(HistoryStatus.Pending, Now));
        Says(HistoryLine.From(new(HistoryState.First), Now)!, "Primeira leitura deste arquivo.", "Na próxima, você verá aqui o que mudou.");
        Says(HistoryLine.From(new(HistoryState.First, SaveProblem: "Disco cheio"), Now)!, "Primeira leitura deste arquivo.", "Esta leitura não pôde ser guardada (Disco cheio).");
        Says(HistoryLine.From(new(HistoryState.Unreadable, Problem: "as leituras guardadas estão danificadas", StartsAgain: true), Now)!,
            "Não foi possível ler as leituras anteriores.", "Motivo: as leituras guardadas estão danificadas. A comparação recomeça a partir desta leitura.");
        Says(HistoryLine.From(new(HistoryState.Unreadable, Problem: "x", SaveProblem: "x"), Now)!, "Não foi possível ler as leituras anteriores.", "Motivo: x.");
        Assert.StartsWith("Sem comparação", HistoryLine.From(new(HistoryState.UnknownPath), Now)!.Headline);
        Assert.Contains("ignorados não pôde ser lida", HistoryLine.From(new(HistoryState.IgnoresNotApplied), Now)!.Detail);
        Assert.Equal("Subiu 3 desde 12/12/2026. 3 resolvidos", Line(80, 83, resolved: 3).Spoken);
    }
}
