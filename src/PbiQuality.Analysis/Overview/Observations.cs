using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Overview;

/// <summary>Area of the app an observation points to (the page that shows the details).</summary>
public enum ObservationArea
{
    Model,
    Tables,
    Measures,
    Relationships,
    /// <summary>Objects not used by the report (phase 2).</summary>
    Usage,
}

/// <summary>
/// An objective fact read from the model, shown before the full rules exist (phase 3).
/// No score and no opinion: only things the engine or the metadata state directly.
/// </summary>
public sealed record Observation(Severity Severity, string Title, string Detail, ObservationArea Area);

public static class Observations
{
    private const int MaxNamesInDetail = 3;

    public static IReadOnlyList<Observation> From(ModelSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var list = new List<Observation>();
        var measures = snapshot.UserTables().SelectMany(t => t.Measures).ToList();
        var relationships = snapshot.UserRelationships().ToList();

        var withError = measures.Where(m => m.ErrorMessage is not null).ToList();
        if (withError.Count > 0)
            list.Add(new Observation(
                Severity.Error,
                Plural(withError.Count, "medida com erro", "medidas com erro"),
                "O Power BI não consegue calcular: " + Names(withError.Select(m => $"[{m.Name}]")),
                ObservationArea.Measures));

        var manyToMany = relationships.Where(r => r.IsManyToMany).ToList();
        if (manyToMany.Count > 0)
            list.Add(new Observation(
                Severity.Warning,
                Plural(manyToMany.Count, "relacionamento muitos-para-muitos", "relacionamentos muitos-para-muitos"),
                Names(manyToMany.Select(Describe)),
                ObservationArea.Relationships));

        var bidirectional = relationships.Where(r => r.IsBidirectional).ToList();
        if (bidirectional.Count > 0)
            list.Add(new Observation(
                Severity.Warning,
                Plural(bidirectional.Count, "relacionamento bidirecional", "relacionamentos bidirecionais"),
                Names(bidirectional.Select(Describe)),
                ObservationArea.Relationships));

        if (snapshot.AutoDateTimeEnabled)
        {
            var count = snapshot.Tables.Count(t => t.Kind == TableKind.AutoDate);
            list.Add(new Observation(
                Severity.Warning,
                "Data/hora automática ligada",
                count > 0
                    ? $"O Power BI criou {Plural(count, "tabela de data oculta", "tabelas de data ocultas")} para colunas de data."
                    : "A opção está ligada neste arquivo.",
                ObservationArea.Model));
        }

        var inactive = relationships.Where(r => !r.IsActive).ToList();
        if (inactive.Count > 0)
            list.Add(new Observation(
                Severity.Info,
                Plural(inactive.Count, "relacionamento inativo", "relacionamentos inativos"),
                Names(inactive.Select(Describe)),
                ObservationArea.Relationships));

        if (measures.Count > 0)
        {
            var noFormat = measures.Count(m => m.FormatString is null && m.FormatStringExpression is null);
            if (noFormat > 0)
                list.Add(new Observation(
                    Severity.Info,
                    $"{noFormat} de {measures.Count} medidas sem formato",
                    "Sem formato definido, o Power BI usa o padrão em cada visual.",
                    ObservationArea.Measures));

            var noDescription = measures.Count(m => m.Description is null);
            if (noDescription > 0)
                list.Add(new Observation(
                    Severity.Info,
                    $"{noDescription} de {measures.Count} medidas sem descrição",
                    "A descrição aparece como dica no painel de campos.",
                    ObservationArea.Measures));
        }

        return list;
    }

    private static string Describe(RelationshipSnapshot r) =>
        $"{r.FromTable}[{r.FromColumn}] → {r.ToTable}[{r.ToColumn}]";

    private static string Names(IEnumerable<string> names)
    {
        var all = names.ToList();
        var shown = string.Join(", ", all.Take(MaxNamesInDetail));
        return all.Count > MaxNamesInDetail ? $"{shown} e mais {all.Count - MaxNamesInDetail}" : shown;
    }

    internal static string Plural(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";
}
