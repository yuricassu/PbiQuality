using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.Core.Model;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>What the list shows about a measure.</summary>
public enum DetailsStatus
{
    None,
    Suggested,
    HasError,
    Chosen,
    Blocked,
}

/// <summary>One measure of the "Formato e descrição" page: what is known about it and the format chosen but not written yet.</summary>
public sealed partial class DetailsItem(MeasureSnapshot measure, FormatSuggestion? suggestion, bool multipliesBy100, MeasureFormat? choice) : ObservableObject
{
    private MeasureFormat? _choice = choice;

    public MeasureSnapshot Measure { get; } = measure;
    public FormatSuggestion? Suggestion { get; } = suggestion;
    public bool MultipliesBy100 { get; } = multipliesBy100;

    /// <summary>Changed only by the page view model, which also keeps the draft.</summary>
    public MeasureFormat? Choice
    {
        get => _choice;
        set { if (SetProperty(ref _choice, value)) OnPropertyChanged(string.Empty); } // almost everything below depends on it
    }

    public string Name => Measure.Name;
    public string Table => Measure.Table;
    public string Reference => $"[{Name}]";
    public string Expression { get; } = Display.Dax(measure.Expression);
    public bool IsPending { get; } = MeasureWithoutFormat.IsPending(measure);
    public bool IsDate { get; } = MeasureFormats.IsDate(measure.DataType);
    public bool HasError => Measure.ErrorMessage is not null;
    public bool IsVariant => Measure.DataType == "Variant" && !HasError;

    /// <summary>Why the choice will not be written (the model changed after it was made), or null.</summary>
    public string? BlockedReason =>
        Choice is null ? null
        : !string.IsNullOrWhiteSpace(Measure.FormatStringExpression) ? "A medida agora usa formato dinâmico."
        : !string.IsNullOrWhiteSpace(Measure.FormatString) ? "A medida já tem formato no Power BI. Esta página só preenche o que falta."
        : Measure.IsHidden ? "A medida agora está oculta."
        : !IsPending ? "A medida agora é de texto ou verdadeiro/falso."
        : Choice.IsDate != IsDate ? "O tipo da medida mudou. Escolha outro formato."
        : null;

    public bool WillWrite => Choice is not null && BlockedReason is null;
    public bool MultipliesTwice => WillWrite && MultipliesBy100 && Choice!.IsPercentage;

    /// <summary>The most important thing first.</summary>
    public DetailsStatus Status =>
        BlockedReason is not null ? DetailsStatus.Blocked
        : Choice is not null ? DetailsStatus.Chosen
        : HasError ? DetailsStatus.HasError
        : Suggestion is not null ? DetailsStatus.Suggested
        : DetailsStatus.None;

    public string StatusText => Status switch
    {
        DetailsStatus.Blocked => "Não será gravada",
        DetailsStatus.Chosen => Choice!.Name,
        DetailsStatus.HasError => "Com erro",
        DetailsStatus.Suggested => "Sugestão",
        _ => "",
    };

    public SymbolRegular StatusIcon => Status switch
    {
        DetailsStatus.Chosen => SymbolRegular.Edit16,
        DetailsStatus.HasError => SymbolRegular.Warning16,
        DetailsStatus.Suggested => SymbolRegular.Lightbulb16,
        _ => SymbolRegular.Info16,
    };

    public string BeforeText =>
        !string.IsNullOrWhiteSpace(Measure.FormatStringExpression) ? "Formato dinâmico"
        : string.IsNullOrWhiteSpace(Measure.FormatString) ? "Sem formato"
        : MeasureFormats.Find(Measure.FormatString)?.Name ?? Measure.FormatString;

    public string AfterText => WillWrite ? Choice!.Name : "Sem mudança";
    public string ExampleText => WillWrite ? Choice!.Example : "";

    /// <summary>The line of this measure when several are selected.</summary>
    public string Summary =>
        BlockedReason is { } reason ? $"Não será gravada. {reason}"
        : Choice is { } c ? $"{BeforeText} → {c.Name} · Exemplo: {c.Example}"
        : Suggestion is { } s ? $"{BeforeText} · Sugestão: {s.Format.Name}. {s.Reason}"
        : HasError ? $"{BeforeText} · Com erro no Power BI"
        : BeforeText;

    public string AutomationName => $"{Name}, tabela {Table}, " + Status switch
    {
        DetailsStatus.Blocked => $"não será gravada: {BlockedReason}",
        DetailsStatus.Chosen => $"sem formato, escolhido {Choice!.Name}",
        DetailsStatus.HasError => "sem formato, com erro no Power BI",
        DetailsStatus.Suggested => $"sem formato, sugestão {Suggestion!.Format.Name}",
        _ => "sem formato",
    };
}

/// <summary>
/// The format field for the selected measures of one kind (numbers or dates): a format fits only one kind, so a mixed
/// selection has two fields. Choosing applies to all its measures at once, as a draft.
/// </summary>
public sealed partial class FormatGroup(IReadOnlyList<DetailsItem> items, bool isMixed, Action<IReadOnlyList<DetailsItem>, Func<DetailsItem, MeasureFormat?>> choose) : ObservableObject
{
    public IReadOnlyList<MeasureFormat> Options { get; } = MeasureFormats.For(items[0].Measure);

    public string Label => !isMixed ? "Formato"
        : $"{(items[0].IsDate ? "Formato das datas" : "Formato dos números")} ({TableItem.Plural(items.Count, "medida", "medidas")})";

    public string AutomationName => isMixed ? Label : items.Count == 1 ? $"Formato de {items[0].Name}" : $"Formato, {items.Count} medidas";

    // A choice of the other kind (the measure's type changed) is not in this field's list.
    private List<MeasureFormat?> Choices => items.Select(i => i.WillWrite ? i.Choice : null).Distinct().ToList();

    /// <summary>
    /// The format all of them share, or null. Setting null does nothing: WPF does it when the list goes away,
    /// and only "Limpar escolha" clears.
    /// </summary>
    public MeasureFormat? Selected
    {
        get => Choices is [var only] ? only : null;
        set { if (value is not null && value != Selected) choose(items, _ => value); }
    }

    public string? Placeholder => Selected is not null ? null : Choices.Count == 1 ? "Escolha um formato" : "Formatos diferentes na seleção";

    // One measure shows its suggestion even after another choice; several only offer it where there is no choice yet.
    private FormatSuggestion? Single => items.Count == 1 && items[0].Suggestion is { } s && s.Format != items[0].Choice ? s : null;

    private List<DetailsItem> Suggestable => items.Count == 1
        ? items.Where(_ => Single is not null).ToList()
        : items.Where(i => !i.WillWrite && i.Suggestion is not null).ToList();

    public bool HasSuggestion => Suggestable.Count > 0;
    public string SuggestionTitle => Single is { } s ? $"Sugestão: {s.Format.Name}" : TableItem.Plural(Suggestable.Count, "medida tem sugestão", "medidas têm sugestão");
    public string SuggestionReason => Single?.Reason ?? "O motivo está em cada linha abaixo.";
    public string UseText => items.Count == 1 ? "Usar" : $"Usar sugestões ({Suggestable.Count})";
    public string UseAutomationName => Single is { } s ? $"Usar sugestão: {s.Format.Name}. {s.Reason}" : UseText;

    [RelayCommand]
    private void UseSuggestion() => choose(Suggestable, i => i.Suggestion!.Format);

    private int TwiceCount => items.Count(i => i.MultipliesTwice);
    public bool HasTwice => TwiceCount > 0;

    public string TwiceTitle => items.Count == 1 ? "O DAX já multiplica por 100"
        : TableItem.Plural(TwiceCount, "medida já multiplica por 100 no DAX", "medidas já multiplicam por 100 no DAX");

    public string TwiceMessage => "Com porcentagem, 12,5 aparece como 1.250%. Tire o × 100 do DAX ou escolha um formato de número.";
    public string? Warning => HasTwice ? null : Choices.FirstOrDefault(c => c?.Warning is not null)?.Warning;

    internal void Refresh() => OnPropertyChanged(string.Empty);
}
