using PbiQuality.Analysis.Overview;

namespace PbiQuality.Analysis.Versions;

/// <summary>The pt-BR texts of a comparison, the same in the window and in the command.</summary>
public static class DifferenceTexts
{
    public const string Empty = "(vazio)";

    /// <summary>One side has no report, or none that could be read.</summary>
    public const string NoPages = "As páginas e os visuais não puderam ser lidos em uma das versões.";

    public const string UnreadableParts = "Partes do relatório não puderam ser lidas: o que está nelas pode aparecer como novo ou removido.";

    public const string NoId = "O Power BI não dá um identificador a este tipo de objeto: se ele só mudou de nome, aparece como um removido e um novo.";

    /// <summary>Title of the group a difference is in.</summary>
    public static string Group(ChangeImpact impact) => impact switch
    {
        ChangeImpact.Numbers => "Pode mudar números",
        ChangeImpact.Visuals => "Pode quebrar visuais",
        ChangeImpact.Structure => "Estrutura",
        _ => "Nomes, textos e aparência",
    };

    public static string TypeOf(ComparedObject type) => Type(type).Name;

    private static (string Name, bool IsFeminine) Type(ComparedObject type) => type switch
    {
        ComparedObject.Measure => ("Medida", true),
        ComparedObject.Column => ("Coluna", true),
        ComparedObject.Table => ("Tabela", true),
        ComparedObject.Relationship => ("Relacionamento", false),
        ComparedObject.Role => ("Função de segurança", true),
        ComparedObject.CalculationItem => ("Item de cálculo", false),
        ComparedObject.Hierarchy => ("Hierarquia", true),
        ComparedObject.Query => ("Consulta", true),
        ComparedObject.ReportFilter => ("Relatório", false),
        ComparedObject.Page => ("Página", true),
        ComparedObject.Visual => ("Visual", false),
        ComparedObject.ReportMeasure => ("Medida do relatório", true),
        ComparedObject.Bookmark => ("Indicador", false),
        ComparedObject.Report => ("Relatório", false),
        _ => ("Modelo", false),
    };

    public const string FormattingOnly = "só a formatação do DAX";

    /// <summary>"Medida alterada", "Visual novo", "Coluna: só a formatação do DAX".</summary>
    public static string Kind(Difference difference)
    {
        ArgumentNullException.ThrowIfNull(difference);
        var (type, isFeminine) = Type(difference.Object);
        var end = isFeminine ? "a" : "o";
        return difference.Kind switch
        {
            ChangeKind.New => $"{type} nov{end}",
            ChangeKind.Removed => $"{type} removid{end}",
            ChangeKind.Renamed => $"{type} renomead{end}",
            ChangeKind.FormattingOnly => $"{type}: {FormattingOnly}",
            _ => $"{type} alterad{end}",
        };
    }

    public static string? OldName(Difference difference)
    {
        ArgumentNullException.ThrowIfNull(difference);
        return difference.OldName is { } old ? $"Antes se chamava {old}" : null;
    }

    public const int MaxPlaces = 10;

    /// <summary>What still asks for something that is gone: the formulas, then the visuals.</summary>
    public static IReadOnlyList<string> StillUsed(Difference difference, int maxPlaces = MaxPlaces)
    {
        ArgumentNullException.ThrowIfNull(difference);
        var parts = new List<string>();
        if (difference.BrokenFormulas.Count > 0) parts.Add($"Ainda usada em: {List(difference.BrokenFormulas)}.");
        if (difference.BrokenVisuals.Count > 0) parts.Add($"Visuais que ainda pedem este campo: {List(difference.BrokenVisuals)}.");
        return parts;

        string List(IReadOnlyList<string> places) =>
            string.Join("; ", places.Take(maxPlaces)) + (places.Count > maxPlaces ? $" e mais {places.Count - maxPlaces}" : "");
    }

    /// <summary>A rename of what has no id cannot be told.</summary>
    public static bool MayBeRenamed(Difference difference) => difference is { HasNoId: true, Kind: ChangeKind.New or ChangeKind.Removed };

    /// <summary>One side of a property, as it is shown.</summary>
    public static string Value(PropertyChange change, string? value)
    {
        ArgumentNullException.ThrowIfNull(change);
        return value is null ? Empty : change.IsDax ? Dax(value) : change.Name == "Tipo de dados" ? DataType(value) : value;
    }

    /// <summary>DAX as stored often starts with a line break; drop leading/trailing blank lines only.</summary>
    public static string Dax(string? expression) => (expression ?? "").Trim('\r', '\n').TrimEnd();

    public static string DataType(string type) => type switch
    {
        "String" => "Texto",
        "Int64" => "Número inteiro",
        "Double" => "Número decimal",
        "Decimal" => "Decimal fixo",
        "DateTime" => "Data/hora",
        "Boolean" => "Verdadeiro/falso",
        "Binary" => "Binário",
        "Variant" => "Variante",
        _ => type,
    };

    /// <summary>"12 mudanças: 3 podem mudar números, 1 pode quebrar visuais".</summary>
    public static string Summary(VersionDiff diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        int Of(ChangeImpact impact) => diff.Differences.Count(d => d.Impact == impact);
        var (numbers, visuals) = (Of(ChangeImpact.Numbers), Of(ChangeImpact.Visuals));
        var parts = new List<string>();
        if (numbers > 0) parts.Add(Observations.Plural(numbers, "pode mudar números", "podem mudar números"));
        if (visuals > 0) parts.Add(Observations.Plural(visuals, "pode quebrar visuais", "podem quebrar visuais"));
        return Observations.Plural(diff.Differences.Count, "mudança", "mudanças") + (parts.Count == 0 ? "" : ": " + string.Join(", ", parts));
    }

    /// <summary>What was the same in all that could be compared.</summary>
    public static string Same(VersionDiff diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        return diff.NotCompared.Count > 0 ? "No que pôde ser comparado, está tudo igual. Veja acima o que ficou de fora."
            : "O modelo, as consultas e as páginas estão iguais no que a ferramenta lê.";
    }

    public static string? UpdatedByRename(VersionDiff diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        return diff.UpdatedByRename == 0 ? null
            : $"{Observations.Plural(diff.UpdatedByRename, "fórmula só trocou", "fórmulas só trocaram")} o nome de um objeto renomeado. O resultado é o mesmo, e por isso não {(diff.UpdatedByRename == 1 ? "aparece" : "aparecem")} na lista.";
    }
}
