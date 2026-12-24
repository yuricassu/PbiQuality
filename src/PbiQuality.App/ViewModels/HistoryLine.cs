using System.Globalization;
using PbiQuality.Analysis.History;

namespace PbiQuality.App.ViewModels;

public enum HistoryTrend
{
    Neutral,
    Up,
    Down,
}

/// <summary>What the quality card says about the earlier readings of the file. The words carry the meaning, the icon repeats it.</summary>
/// <param name="CanShow">There is something new, resolved or removed to see on the rules page.</param>
public sealed record HistoryLine(string Headline, string? Detail = null, HistoryTrend Trend = HistoryTrend.Neutral, bool CanShow = false)
{
    /// <summary>What the "Ver o que mudou" link says to a screen reader: out of context, the date tells where it leads.</summary>
    public string? ShowName { get; init; }

    /// <summary>Both lines, for screen readers.</summary>
    public string Spoken => Detail is null ? Headline : $"{Headline.TrimEnd('.')}. {Detail}";

    public override string ToString() => Spoken;

    /// <summary>Null when there is nothing to say yet.</summary>
    public static HistoryLine? From(HistoryStatus status, DateTime now)
    {
        var line = status.State switch
        {
            HistoryState.UnknownPath => new HistoryLine("Sem comparação: o caminho deste arquivo não é conhecido.", "Abra o arquivo do Power BI com dois cliques para comparar as leituras."),
            HistoryState.IgnoresNotApplied => new HistoryLine("Sem comparação com as leituras anteriores.", "A lista de achados ignorados não pôde ser lida. Veja o motivo em Regras."),
            HistoryState.First => new HistoryLine("Primeira leitura deste arquivo.", status.SaveProblem is null ? "Na próxima, você verá aqui o que mudou." : null),
            HistoryState.Unreadable => new HistoryLine("Não foi possível ler as leituras anteriores.",
                $"Motivo: {status.Problem}.{(status.StartsAgain ? " A comparação recomeça a partir desta leitura." : "")}"),
            HistoryState.Compared => Compared(status.Comparison!, now) with { ShowName = $"Ver o que mudou desde {DateText(status.Comparison!.Previous.ReadAt, now)}" },
            _ => null,
        };
        // A newer history is not written over: the reason was already said.
        if (line is null || status.SaveProblem is not { } problem || problem == status.Problem) return line;
        var note = $"Esta leitura não pôde ser guardada ({problem}).";
        return line with { Detail = line.Detail is null ? note : $"{line.Detail.TrimEnd('.')}. {note}" };
    }

    /// <summary>"12/12/2026", or "hoje às 14:32" for a reading of the same day.</summary>
    public static string DateText(DateTime at, DateTime now) => at.Date == now.Date
        ? $"hoje às {at.ToString("HH:mm", CultureInfo.InvariantCulture)}"
        : at.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static HistoryLine Compared(ReadingComparison c, DateTime now)
    {
        var date = DateText(c.Previous.ReadAt, now);
        var canShow = c.New.Count + c.Resolved.Count + c.Removed.Count > 0;
        var changes = Changes(c);

        if (c.Gap == ScoreGap.CalculationChanged)
        {
            var descriptions = c.Previous.ScoreVersion < 3; // new findings that are not in the comparison: "the same" would sound wrong
            var findings = changes is not null ? $"Achados: {changes}." : c.Previous.ScoreVersion < 4 ? "Nas outras regras, nada mudou." : "Os achados são os mesmos."; // 4: MOD004 and MOD007 not compared
            return new("Cálculo da nota mudou nesta versão.",
                $"{(descriptions ? "A falta de descrição passou a contar. " : "")}Não compare com a nota de {date}. {findings}", CanShow: canShow);
        }

        if (c.ScoreChange is not { } change)
        {
            var rest = c.Gap is ScoreGap.OtherRules or ScoreGap.NoScore ? "Nas outras regras" : "Nas regras do modelo";
            return new($"Nota não comparada com a de {date}.", $"{Reason(c)} {rest}: {changes ?? "nenhuma mudança"}.", CanShow: canShow);
        }

        if (c.IsSame) return new($"Sem mudança desde {date}.");

        var headline = change switch
        {
            0 => $"Mesma nota de {date}",
            > 0 => $"Subiu {change} desde {date}",
            _ => $"Caiu {-change} desde {date}",
        };
        return new(headline, changes ?? "Os achados são os mesmos: mudou o tamanho do modelo.",
            change == 0 ? HistoryTrend.Neutral : change > 0 ? HistoryTrend.Up : HistoryTrend.Down, canShow);
    }

    /// <summary>"3 resolvidos · 1 novo"; null when the findings are the same.</summary>
    private static string? Changes(ReadingComparison c)
    {
        if (c.SameFindings) return null;
        // The score can go up without any work on the model: said in so many words.
        if (c.Ignored.Count > 0 && c.Ignored.Count == c.New.Count + c.Resolved.Count + c.Removed.Count + c.Ignored.Count + c.Restored.Count)
            return $"{TableItem.Plural(c.Ignored.Count, "ignorado", "ignorados")}, nenhum resolvido";
        return string.Join(" · ", new[]
        {
            (c.Resolved.Count, "resolvido", "resolvidos"),
            (c.New.Count, "novo", "novos"),
            (c.Ignored.Count, "ignorado", "ignorados"),
            (c.Removed.Count, "de objeto removido", "de objetos removidos"),
            (c.Restored.Count, "voltou a ser avaliado", "voltaram a ser avaliados"),
        }.Where(p => p.Item1 > 0).Select(p => TableItem.Plural(p.Item1, p.Item2, p.Item3)));
    }

    private static string Reason(ReadingComparison c) => c.Gap switch
    {
        ScoreGap.ReportNotReadNow when ReportSet.IsSeveral(c.Previous.ReportPath) => "Os relatórios não foram lidos desta vez.",
        ScoreGap.ReportNotReadNow => "O relatório não foi lido desta vez.",
        ScoreGap.ReportNotReadThen when ReportSet.IsSeveral(c.Current.ReportPath) => "Os relatórios não tinham sido lidos naquela vez.",
        ScoreGap.ReportNotReadThen => "O relatório não tinha sido lido naquela vez.",
        ScoreGap.OtherReport when ReportSet.IsSameList(c.Previous.ReportPath, c.Current.ReportPath) =>
            "Nem todos os relatórios da lista puderam ser lidos nas duas vezes.",
        ScoreGap.OtherReport when ReportSet.IsSeveral(c.Previous.ReportPath) || ReportSet.IsSeveral(c.Current.ReportPath) =>
            "Os relatórios lidos naquela vez não eram os mesmos.",
        ScoreGap.OtherReport => "O relatório lido naquela vez era outro.",
        ScoreGap.ReportPartlyRead => "Nem todas as partes do relatório puderam ser lidas nas duas vezes.",
        ScoreGap.NoScore => "Uma das leituras não teve nota.",
        _ => $"{TableItem.Plural(c.NotCompared.Count, "regra não foi avaliada", "regras não foram avaliadas")} do mesmo jeito nas duas vezes.",
    };
}
