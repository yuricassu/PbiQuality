using CommunityToolkit.Mvvm.ComponentModel;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>What the rules found about a table or a column. The page has no judgement of its own, so its numbers match "Regras".</summary>
[Flags]
public enum StructureNeeds
{
    None = 0,
    /// <summary>MOD007 or MOD010: visible, and it should not be.</summary>
    Hide = 1,
    /// <summary>MOD004: summed, and the sum means nothing.</summary>
    NoSummary = 2,
    /// <summary>DOC005 or DOC006.</summary>
    Description = 4,
}

/// <summary>One table or column of "Colunas e tabelas", with what was chosen for it and not written yet.</summary>
public sealed partial class StructureItem : ObservableObject
{
    private readonly Action<StructureItem> _descriptionChanged;
    private string? _descriptionBefore; // what it had when the draft was made, only while that is no longer what it has

    public StructureItem(TableSnapshot table, ColumnSnapshot? column, Func<ModelProperty, ValueDraft?> draft, Action<StructureItem> descriptionChanged)
    {
        (TableSnapshot, Column, _descriptionChanged) = (table, column, descriptionChanged);
        IsProtected = ModelValues.IsProtected(table);
        if (column is not null)
        {
            CanHide = !IsProtected && !column.IsHidden;
            CanStopSummarizing = !IsProtected && column.DataType is "Int64" or "Double" or "Decimal" && column.SummarizeBy != ModelChange.NoSummary && ModelChange.DoNotSummarize(column).IsValid;
            _willHide = CanHide && draft(ModelProperty.ColumnIsHidden) is not null;
            _willStopSummarizing = CanStopSummarizing && draft(ModelProperty.ColumnSummarizeBy) is not null;
            StartFormat(column, draft(ModelProperty.ColumnFormatString));
        }
        if (draft(DescriptionProperty) is { } text)
        {
            _description = text.Value;
            _isEditing = !HasNoUsefulDescription;
            if (!ModelWriteFlow.SameValue(DescriptionProperty, text.Before, CurrentDescription ?? "")) _descriptionBefore = text.Before;
        }
    }

    public TableSnapshot TableSnapshot { get; }

    /// <summary>Null when this is the table itself.</summary>
    public ColumnSnapshot? Column { get; }
    public bool IsTable => Column is null;
    public string Table => TableSnapshot.Name;

    /// <summary>"" for a table, as in <see cref="ModelChange"/>.</summary>
    public string Name => Column?.Name ?? "";
    public string Title => Column?.Name ?? Table;
    public ModelProperty DescriptionProperty => IsTable ? ModelProperty.TableDescription : ModelProperty.ColumnDescription;
    public string Reference => ChangeText.Reference(Table, Name, DescriptionProperty);

    /// <summary>Under the name in the list.</summary>
    public string Caption => IsTable ? $"Tabela · {ColumnsText}" : Table;
    private string ColumnsText => TableItem.Plural(TableSnapshot.Columns.Count, "coluna", "colunas");
    public SymbolRegular Icon => IsTable ? SymbolRegular.Table20 : SymbolRegular.ColumnTriple20;

    /// <summary>Power BI keeps the table itself: nothing of it is changed here.</summary>
    public bool IsProtected { get; }
    public string? ProtectedReason => !IsProtected ? null : TableSnapshot.Kind switch
    {
        TableKind.CalculationGroup => "É de um grupo de cálculo. O Power BI depende de como ele o criou, e a ferramenta não o altera.",
        TableKind.FieldParameter => "É de um parâmetro de campo. O Power BI depende de como ele o criou, e a ferramenta não o altera.",
        _ => "É de uma tabela de data automática, que o próprio Power BI mantém. A ferramenta não a altera.",
    };

    // ---- What the rules say ----

    public StructureNeeds Needs { get; private set; }
    public bool ShouldHide => Needs.HasFlag(StructureNeeds.Hide);
    public bool ShouldStopSummarizing => Needs.HasFlag(StructureNeeds.NoSummary);
    public bool NeedsDescription => Needs.HasFlag(StructureNeeds.Description);

    /// <returns>True when something changed.</returns>
    public bool SetNeeds(StructureNeeds needs)
    {
        if (needs == Needs) return false;
        Needs = needs;
        OnPropertyChanged(string.Empty);
        return true;
    }

    // ---- Where it is used ----

    /// <summary>Places of the reports that show the column; empty also when no report was read.</summary>
    public IReadOnlyList<string> Places { get; private set; } = [];
    public bool IsInReports => Places.Count > 0;

    public void SetPlaces(IReadOnlyList<string> places)
    {
        if (places.SequenceEqual(Places)) return;
        Places = places;
        OnPropertyChanged(string.Empty);
    }

    // ---- Choices: changed only by the page, which also keeps the drafts ----

    public bool CanHide { get; }
    public bool CanStopSummarizing { get; }

    public bool WillHide
    {
        get => _willHide;
        set { if (SetProperty(ref _willHide, value && CanHide)) OnPropertyChanged(string.Empty); }
    }
    private bool _willHide;

    public bool WillStopSummarizing
    {
        get => _willStopSummarizing;
        set { if (SetProperty(ref _willStopSummarizing, value && CanStopSummarizing)) OnPropertyChanged(string.Empty); }
    }
    private bool _willStopSummarizing;

    // ---- Description ----

    public string? CurrentDescription => (IsTable ? TableSnapshot.Description : Column!.Description) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private string? ProblemOf(string? text) => IsTable ? DescriptionText.Problem(TableSnapshot, text) : DescriptionText.Problem(Column!, text);

    /// <summary>There is nothing worth keeping: the box is open from the start.</summary>
    private bool HasNoUsefulDescription => ProblemOf(CurrentDescription) is not null;

    /// <summary>What the user is typing. Starts empty, except when they ask to edit the text it has.</summary>
    public string Description
    {
        get => _description;
        set
        {
            if (!SetProperty(ref _description, value ?? "")) return;
            OnPropertyChanged(string.Empty);
            _descriptionChanged(this);
        }
    }
    private string _description = "";
    private bool _isEditing;

    public bool IsEditingDescription => _isEditing;
    public string DescriptionToWrite => ChangeText.Clean(_description);
    public bool ShowsDescriptionBox => HasDescription || !IsProtected && (HasNoUsefulDescription || _isEditing);
    public bool CanStartDescription => !IsProtected && !ShowsDescriptionBox;

    public void StartDescription()
    {
        if (!CanStartDescription) return;
        _isEditing = true;
        Description = CurrentDescription!;
    }

    public void CancelDescription()
    {
        _isEditing = false;
        _descriptionBefore = null;
        Description = "";
        OnPropertyChanged(string.Empty); // when it was already empty
    }

    /// <summary>The user saw the text that is in the model now and still wants theirs.</summary>
    public void KeepMine()
    {
        _descriptionBefore = null;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>There is a text other than the one it already has.</summary>
    public bool HasDescription => DescriptionToWrite is { Length: > 0 } text && !ModelWriteFlow.SameValue(DescriptionProperty, text, CurrentDescription ?? "");

    public bool IsDescriptionStale => _descriptionBefore is not null && HasDescription;

    /// <summary>Why the text will not be written, or null.</summary>
    public string? DescriptionProblem =>
        !HasDescription ? (_isEditing && DescriptionToWrite.Length == 0 ? "A descrição não pode ficar vazia; a atual será mantida. Para apagar, use o Power BI Desktop." : null)
        : IsProtected ? "A tabela agora é mantida pelo próprio Power BI. Não será gravada."
        : IsDescriptionStale ? "A descrição mudou no Power BI depois que você escreveu a sua. Não será gravada."
        : ProblemOf(DescriptionToWrite) is { } p ? $"{p} Não será gravada."
        : null;

    public bool IsRefused => HasDescription && DescriptionProblem is not null;
    public bool WillDescribe => HasDescription && DescriptionProblem is null;
    public bool ReplacesDescription => WillDescribe && !HasNoUsefulDescription;
    public string CurrentDescriptionLabel => WillDescribe || _isEditing ? "Texto atual, que será substituído:" : "Texto atual:";

    // ---- In the list ----

    public bool WillWrite => WillHide || WillStopSummarizing || WillWriteFormat || WillDescribe;

    /// <summary>Something was chosen, even if it will not be written.</summary>
    public bool HasDraft => WillWrite || IsRefused;

    public string ChosenText => string.Join(", ", new[]
    {
        WillHide ? "ocultar" : null, WillStopSummarizing ? "não resumir" : null, WillWriteFormat ? "formato" : null, WillDescribe ? "descrição" : null,
    }.Where(t => t is not null)) is { Length: > 0 } text ? char.ToUpperInvariant(text[0]) + text[1..] : "";

    public string StatusText =>
        IsRefused ? "Descrição recusada"
        : WillWrite ? ChosenText
        : IsProtected ? "Do Power BI"
        : ShouldHide ? (IsInReports ? "Para ocultar · em uso" : "Para ocultar")
        : ShouldStopSummarizing ? "Soma sem sentido"
        : Column?.IsHidden == true ? "Oculta"
        : NeedsDescription ? "Sem descrição"
        : "";

    public bool IsStatusStrong => WillWrite && !IsRefused;
    public SymbolRegular StatusIcon => IsRefused ? SymbolRegular.Warning16 : WillWrite ? SymbolRegular.Edit16 : SymbolRegular.Empty;
    public bool HasStatusIcon => IsRefused || WillWrite;

    /// <summary>For screen readers, which stumble on the "·" of the visible texts.</summary>
    public string AutomationName => string.Join(", ", new[]
    {
        Title,
        IsTable ? $"tabela com {ColumnsText}" : $"coluna da tabela {Table}",
        IsRefused || !WillWrite ? (ShouldHide && StatusText.StartsWith("Para", StringComparison.Ordinal) ? "para ocultar" : StatusText.ToLowerInvariant()) : null,
        WillWrite ? $"a gravar: {ChosenText}" : null,
        IsInReports ? $"aparece em {TableItem.Plural(Places.Count, "lugar", "lugares")} dos relatórios" : null,
    }.Where(t => !string.IsNullOrEmpty(t)));
    public override string ToString() => AutomationName;

    /// <summary>The line of this object when several are selected.</summary>
    public string Summary => string.Join(" · ", new[]
    {
        ProtectedReason,
        WillHide ? "Visível → Oculta" : Column?.IsHidden == true ? "Oculta" : null,
        WillStopSummarizing ? $"{SummaryName} → Não resumir" : CanStopSummarizing ? $"Resumo: {SummaryName}" : null,
        FormatSummary,
        WillDescribe ? "Com descrição a gravar" : IsRefused ? DescriptionProblem : null,
        IsInReports ? $"Aparece em {TableItem.Plural(Places.Count, "lugar", "lugares")} dos relatórios" : null,
    }.Where(t => t is not null)) is { Length: > 0 } text ? text : "Sem mudança";

    public string SummaryName => Column is null ? "" : ChangeText.Summary(Column.SummarizeBy);

    /// <summary>"Coluna calculada · Número inteiro · Resumo: Soma".</summary>
    public string Facts => IsTable
        ? $"{TableItem.Plural(TableSnapshot.Columns.Count, "coluna", "colunas")} · {TableItem.Plural(TableSnapshot.Measures.Count, "medida", "medidas")}"
        : string.Join(" · ", new[]
        {
            Column!.Expression is null ? "Coluna" : "Coluna calculada", TypeName(Column.DataType), Column.IsHidden ? "Oculta" : "Visível",
            Column.DataType is "Int64" or "Double" or "Decimal" ? $"Resumo: {SummaryName}" : null,
        }.Where(t => t is not null));

    private static string TypeName(string type) => type switch
    {
        "Int64" => "Número inteiro",
        "Double" => "Número decimal",
        "Decimal" => "Número decimal fixo",
        "String" => "Texto",
        "DateTime" => "Data/hora",
        "Boolean" => "Verdadeiro/falso",
        "Binary" => "Binário",
        _ => type,
    };

    public string? Expression { get; private set; }

    /// <summary>"vendas[id produto] → produto[id]".</summary>
    public IReadOnlyList<string> Relationships { get; private set; } = [];

    public StructureItem With(IReadOnlyList<string> relationships)
    {
        Relationships = relationships;
        Expression = (IsTable ? TableSnapshot.Expression : Column!.Expression) is { } dax ? Display.Dax(dax) : null;
        return this;
    }

    public IEnumerable<ModelChange> Changes()
    {
        if (WillHide) yield return ModelChange.Hide(Column!);
        if (WillStopSummarizing) yield return ModelChange.DoNotSummarize(Column!);
        if (WillWriteFormat) yield return ModelChange.ForFormat(Column!, Choice!.FormatString);
        if (WillDescribe) yield return IsTable ? ModelChange.ForDescription(TableSnapshot, DescriptionToWrite) : ModelChange.ForDescription(Column!, DescriptionToWrite);
    }
}
