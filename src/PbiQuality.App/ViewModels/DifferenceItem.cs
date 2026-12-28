using PbiQuality.Analysis.Versions;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>One property of a difference: a value before and after, or only what changed when there is nothing to show.</summary>
public sealed class PropertyLine
{
    public PropertyLine(PropertyChange change)
    {
        (Name, IsDax) = (change.Name, change.IsDax);
        HasBefore = change.Before is not null;
        HasAfter = change.After is not null;
        Before = Text(change.Before);
        After = Text(change.After);

        string Text(string? value) => value is null ? "(vazio)" : change.IsDax ? Display.Dax(value) : change.Name == "Tipo de dados" ? Display.DataType(value) : value;
    }

    public string Name { get; }
    public bool IsDax { get; }
    public bool HasBefore { get; }
    public bool HasAfter { get; }
    public string Before { get; }
    public string After { get; }

    /// <summary>"Filtro alterado: Vendas[Ano]" has no values: the tool never shows them.</summary>
    public bool HasValues => HasBefore || HasAfter;
    public bool IsPlain => HasValues && !IsDax;
    public string BeforeName => $"{Name}, antes";
    public string AfterName => $"{Name}, depois";
    public override string ToString() => HasValues ? $"{Name}: antes, {Before}; depois, {After}" : Name;
}

/// <summary>One difference in the list of a comparison. Each is itself: two equal lines must not share the same place on screen.</summary>
public sealed class DifferenceItem(Difference difference)
{
    public Difference Difference { get; } = difference;
    public ChangeImpact Impact => Difference.Impact;
    public ChangeKind Kind => Difference.Kind;

    /// <summary>Title of the group it is in.</summary>
    public string Group => Impact switch
    {
        ChangeImpact.Numbers => "Pode mudar números",
        ChangeImpact.Visuals => "Pode quebrar visuais",
        ChangeImpact.Structure => "Estrutura",
        _ => "Nomes, textos e aparência",
    };

    public string Name => Difference.Name;

    private static (string Name, bool IsFeminine) TypeOf(ComparedObject type) => type switch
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

    public string KindText
    {
        get
        {
            var (type, isFeminine) = TypeOf(Difference.Object);
            var end = isFeminine ? "a" : "o";
            return Kind switch
            {
                ChangeKind.New => $"{type} nov{end}",
                ChangeKind.Removed => $"{type} removid{end}",
                ChangeKind.Renamed => $"{type} renomead{end}",
                ChangeKind.FormattingOnly => $"{type}: só a formatação do DAX",
                _ => $"{type} alterad{end}",
            };
        }
    }

    public string Caption => Difference.Where is { } where ? $"{KindText} · {where}" : KindText;

    public SymbolRegular Icon => Kind switch
    {
        ChangeKind.New => SymbolRegular.AddCircle16,
        ChangeKind.Removed => SymbolRegular.SubtractCircle16,
        ChangeKind.Renamed => SymbolRegular.Rename16,
        _ => SymbolRegular.Edit16,
    };

    public string? OldNameText => Difference.OldName is { } old ? $"Antes se chamava {old}" : null;
    public IReadOnlyList<PropertyLine> Properties { get; } = difference.Properties.Select(p => new PropertyLine(p)).ToList();
    public bool IsRemoved => Kind == ChangeKind.Removed;

    /// <summary>What still asks for something that is gone, or that the user must check.</summary>
    public string? BrokenText
    {
        get
        {
            var parts = new List<string>();
            if (Difference.BrokenFormulas.Count > 0) parts.Add($"Ainda usada em: {List(Difference.BrokenFormulas)}.");
            if (Difference.BrokenVisuals.Count > 0) parts.Add($"Visuais que ainda pedem este campo: {List(Difference.BrokenVisuals)}.");
            return parts.Count == 0 ? null : string.Join("\n", parts);
        }
    }

    private const int MaxPlaces = 10;
    private static string List(IReadOnlyList<string> places) =>
        string.Join("; ", places.Take(MaxPlaces)) + (places.Count > MaxPlaces ? $" e mais {places.Count - MaxPlaces}" : "");

    /// <summary>A rename of what has no id cannot be told.</summary>
    public string? NoIdText => Difference.HasNoId && Kind is ChangeKind.New or ChangeKind.Removed && Difference.HasNoId
        ? "O Power BI não dá um identificador a este tipo de objeto: se ele só mudou de nome, aparece como um removido e um novo." : null;

    public string? NothingMoreText => Properties.Count == 0 && BrokenText is null && NoIdText is null && OldNameText is null
        ? "Não há outros detalhes para mostrar." : null;

    public bool Matches(string term) => Name.ContainsText(term) || Caption.ContainsText(term) || Difference.OldName?.ContainsText(term) == true
        || Properties.Any(p => p.Name.ContainsText(term) || p.Before.ContainsText(term) || p.After.ContainsText(term));

    public string AccessibleName => $"{Name}, {Caption}, {Group}";
    public override string ToString() => AccessibleName;
}
