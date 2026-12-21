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
    /// <summary>The description typed only repeats the name or the DAX.</summary>
    Refused,
    Chosen,
    Blocked,
}

/// <summary>One measure of the "Formato e descrição" page: what is known about it and the format and description not written yet.</summary>
public sealed partial class DetailsItem(
    MeasureSnapshot measure, FormatSuggestion? suggestion, bool multipliesBy100, MeasureFormat? choice,
    string? description = null, Action<DetailsItem>? descriptionChanged = null) : ObservableObject
{
    private MeasureFormat? _choice = choice;
    private string _description = description ?? "";
    private string _descriptionToWrite = Clean(description);
    private string? _descriptionProblem = ProblemOf(measure, Clean(description));

    public MeasureSnapshot Measure { get; } = measure;
    public FormatSuggestion? Suggestion { get; } = suggestion;
    public bool MultipliesBy100 { get; } = multipliesBy100;

    /// <summary>Changed only by the page view model, which also keeps the draft.</summary>
    public MeasureFormat? Choice
    {
        get => _choice;
        set { if (SetProperty(ref _choice, value)) OnPropertyChanged(string.Empty); } // almost everything below depends on it
    }

    /// <summary>What the user is typing. Starts empty: the DAX is next to it, and nothing is ever filled in for them.</summary>
    public string Description
    {
        get => _description;
        set
        {
            if (!SetProperty(ref _description, value ?? "")) return;
            _descriptionToWrite = Clean(_description);
            _descriptionProblem = ProblemOf(Measure, _descriptionToWrite);
            OnPropertyChanged(string.Empty);
            descriptionChanged?.Invoke(this);
        }
    }

    /// <summary>The text as it is written: no blank ends, the line endings the model uses and no control characters.</summary>
    public string DescriptionToWrite => _descriptionToWrite;

    // Word pastes a line break as \v; a control character could make the Desktop refuse the whole batch.
    private static string Clean(string? text) => text is null ? "" : string.Concat(
        text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\v', '\n').Where(c => c is '\n' or '\t' || !char.IsControl(c))).Trim();

    private static string? ProblemOf(MeasureSnapshot measure, string text) =>
        text.Length > 0 && MeasureWithoutDescription.PendingReason(measure) is not null ? DescriptionText.Problem(measure, text) : null;

    public string Name => Measure.Name;
    public string Table => Measure.Table;
    public string Reference => $"[{Name}]";
    public string Expression { get; } = Display.Dax(measure.Expression);
    public bool NeedsFormat { get; } = MeasureWithoutFormat.IsPending(measure);
    public bool NeedsDescription { get; } = MeasureWithoutDescription.PendingReason(measure) is not null;

    /// <summary>The user accepted the measure as it is on the rules page: it leaves the pending lists, but can still be filled in.</summary>
    public bool IsFormatIgnored { get; private set; }
    public bool IsDescriptionIgnored { get; private set; }

    /// <returns>True when something changed.</returns>
    public bool SetIgnored(bool format, bool description)
    {
        if (format == IsFormatIgnored && description == IsDescriptionIgnored) return false;
        (IsFormatIgnored, IsDescriptionIgnored) = (format, description);
        OnPropertyChanged(string.Empty);
        return true;
    }

    public bool IsFormatPending => NeedsFormat && !IsFormatIgnored;
    public bool IsDescriptionPending => NeedsDescription && !IsDescriptionIgnored;

    /// <summary>A text that will not be written can be copied or discarded, not edited.</summary>
    public bool IsDescriptionReadOnly => !NeedsDescription;
    public bool IsDate { get; } = MeasureFormats.IsDate(measure.DataType);
    public bool HasError => Measure.ErrorMessage is not null;
    public bool IsVariant => Measure.DataType == "Variant" && !HasError && NeedsFormat;

    /// <summary>Why the format chosen will not be written (the model changed after it was chosen), or null.</summary>
    public string? FormatBlockedReason =>
        Choice is null ? null
        : !string.IsNullOrWhiteSpace(Measure.FormatStringExpression) ? "A medida agora usa formato dinâmico."
        : !string.IsNullOrWhiteSpace(Measure.FormatString) ? "A medida já tem formato no Power BI. Esta página só preenche o que falta."
        : Measure.IsHidden ? "A medida agora está oculta."
        : !NeedsFormat ? "A medida agora é de texto ou verdadeiro/falso."
        : Choice.IsDate != IsDate ? "O tipo da medida mudou. Escolha outro formato."
        : null;

    public bool HasDescription => DescriptionToWrite.Length > 0;

    /// <summary>Same as <see cref="FormatBlockedReason"/> for the description typed.</summary>
    public string? DescriptionBlockedReason =>
        !HasDescription || NeedsDescription ? null
        : Measure.IsHidden ? "A medida agora está oculta."
        : "A medida já tem descrição no Power BI. Esta página só preenche o que falta.";

    /// <summary>Why the text is refused (it only repeats the name or the DAX), or null.</summary>
    public string? DescriptionProblem => _descriptionProblem;
    public string DescriptionProblemText => DescriptionProblem is { } p ? $"{p} Não será gravada." : "";

    public string? BlockedReason => FormatBlockedReason is { } f && DescriptionBlockedReason is { } d
        ? (f == d ? f : $"Formato: {f} Descrição: {d}")
        : FormatBlockedReason ?? DescriptionBlockedReason;

    public bool WillWriteFormat => Choice is not null && FormatBlockedReason is null;
    public bool WillWriteDescription => HasDescription && NeedsDescription && DescriptionProblem is null;
    public bool WillWrite => WillWriteFormat || WillWriteDescription;
    public bool MultipliesTwice => WillWriteFormat && MultipliesBy100 && Choice!.IsPercentage;

    /// <summary>The most important thing first.</summary>
    public DetailsStatus Status =>
        BlockedReason is not null ? DetailsStatus.Blocked
        : DescriptionProblem is not null ? DetailsStatus.Refused
        : WillWrite ? DetailsStatus.Chosen
        : HasError ? DetailsStatus.HasError
        : Suggestion is not null ? DetailsStatus.Suggested
        : DetailsStatus.None;

    public string StatusText => Status switch
    {
        DetailsStatus.Blocked => WillWriteFormat ? "Grava só o formato" : WillWriteDescription ? "Grava só a descrição" : "Não será gravada",
        DetailsStatus.Chosen => ChosenText,
        DetailsStatus.Refused => "Descrição recusada",
        DetailsStatus.HasError => "Com erro",
        DetailsStatus.Suggested => "Sugestão",
        _ => "",
    };

    private string ChosenText => (WillWriteFormat, WillWriteDescription) switch
    {
        (true, true) => "Formato e descrição",
        (true, false) => Choice!.Name,
        _ => "Descrição",
    };

    public SymbolRegular StatusIcon => Status switch
    {
        DetailsStatus.Chosen => SymbolRegular.Edit16,
        DetailsStatus.Refused or DetailsStatus.HasError => SymbolRegular.Warning16,
        DetailsStatus.Suggested => SymbolRegular.Lightbulb16,
        _ => SymbolRegular.Info16,
    };

    public string BeforeText =>
        !string.IsNullOrWhiteSpace(Measure.FormatStringExpression) ? "Formato dinâmico"
        : string.IsNullOrWhiteSpace(Measure.FormatString) ? "Sem formato"
        : MeasureFormats.Find(Measure.FormatString)?.Name ?? Measure.FormatString;

    public string AfterText => WillWriteFormat ? Choice!.Name : "Sem mudança";
    public string ExampleText => WillWriteFormat ? Choice!.Example : "";

    /// <summary>The text in the model, or null when there is none. Only one that says nothing can be replaced.</summary>
    public string? CurrentDescription => string.IsNullOrWhiteSpace(Measure.Description) ? null : Measure.Description;

    public string CurrentDescriptionLabel => NeedsDescription
        ? $"Texto atual. {DescriptionText.Problem(Measure, Measure.Description)} Será substituído se você gravar outro."
        : "Texto atual, que será mantido:";

    public bool ShowsDescriptionBox => NeedsDescription || HasDescription;

    /// <summary>The line of this measure when several are selected.</summary>
    public string Summary => FormatSummary
        + (DescriptionBlockedReason is { } r ? $" · Descrição não será gravada. {r}"
            : WillWriteDescription ? " · Com descrição a gravar"
            : DescriptionProblem is { } p ? $" · {p}" : "");

    private string FormatSummary =>
        FormatBlockedReason is { } reason ? $"Formato não será gravado. {reason}"
        : WillWriteFormat && Choice is { } c ? $"{BeforeText} → {c.Name} · Exemplo: {c.Example}"
        : Suggestion is { } s ? $"{BeforeText} · Sugestão: {s.Format.Name}. {s.Reason}"
        : HasError ? $"{BeforeText} · Com erro no Power BI"
        : BeforeText;

    public override string ToString() => AutomationName;

    public string AutomationName => $"{Name}, tabela {Table}, " + Status switch
    {
        DetailsStatus.Blocked => string.Join(" ", new[]
        {
            WillWrite ? $"a gravar: {ChosenText}." : null,
            FormatBlockedReason is { } f ? $"O formato não será gravado: {f}" : null,
            DescriptionBlockedReason is { } d ? $"A descrição não será gravada: {d}" : null,
        }.Where(s => s is not null)),
        DetailsStatus.Chosen => $"{Missing}, a gravar: {ChosenText}",
        DetailsStatus.Refused => $"{Missing}, {DescriptionProblemText}" + (WillWriteFormat ? $" A gravar: {Choice!.Name}" : ""),
        DetailsStatus.HasError => $"{Missing}, com erro no Power BI",
        DetailsStatus.Suggested => $"{Missing}, sugestão {Suggestion!.Format.Name}",
        _ => Missing,
    };

    private string Missing => (IsFormatPending, IsDescriptionPending) switch
    {
        (true, true) => "sem formato e sem descrição útil",
        (true, false) => "sem formato",
        _ => "sem descrição útil",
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
    private List<MeasureFormat?> Choices => items.Select(i => i.WillWriteFormat ? i.Choice : null).Distinct().ToList();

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
        : items.Where(i => !i.WillWriteFormat && i.Suggestion is not null).ToList();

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

    public override string ToString() => AutomationName;

    internal void Refresh() => OnPropertyChanged(string.Empty);
}
