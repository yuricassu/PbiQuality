using CommunityToolkit.Mvvm.ComponentModel;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>What the list shows about a measure.</summary>
public enum DetailsStatus
{
    None,
    Suggested,
    /// <summary>The format the measure has shows wrong numbers in the visual.</summary>
    BadFormat,
    HasError,
    /// <summary>The description typed only repeats the name or the DAX.</summary>
    Refused,
    Chosen,
    Blocked,
}

/// <summary>
/// One measure of the "Ajustar medidas" page: what is known about it and the format, description and folder not written yet.
/// What the measure already has is locked until the user asks to change it.
/// </summary>
public sealed partial class DetailsItem(
    MeasureSnapshot measure, FormatSuggestion? suggestion, bool multipliesBy100,
    ValueDraft? formatDraft = null, ValueDraft? descriptionDraft = null, Action<DetailsItem>? descriptionChanged = null, ValueDraft? folderDraft = null) : ObservableObject, IFormatTarget
{
    public bool IsColumn => false;
    public string? DataType => Measure.DataType;
    public string? FormatString => Measure.FormatString;

    private MeasureFormat? _choice = MeasureFormats.Resolve(formatDraft?.Value);
    private string _description = descriptionDraft?.Value ?? "";
    private string _descriptionToWrite = ChangeText.Clean(descriptionDraft?.Value);
    private string? _descriptionProblem = ProblemOf(measure, ChangeText.Clean(descriptionDraft?.Value));

    // What the measure had when the draft was made, only while that is no longer what it has.
    private string? _formatBefore = Stale(formatDraft, measure, ModelProperty.FormatString);
    private string? _descriptionBefore = Stale(descriptionDraft, measure, ModelProperty.Description);

    private static string? Stale(ValueDraft? draft, MeasureSnapshot measure, ModelProperty property) =>
        draft is null || ModelWriteFlow.SameValue(property, draft.Before, ModelChange.ValueOf(measure, property)) ? null : draft.Before;

    public MeasureSnapshot Measure { get; } = measure;
    public FormatSuggestion? Suggestion { get; } = suggestion;
    public bool MultipliesBy100 { get; } = multipliesBy100;

    /// <summary>Changed only by the page view model, which also keeps the draft. A choice is made over the value on screen now.</summary>
    public MeasureFormat? Choice
    {
        get => _choice;
        set
        {
            _formatBefore = null;
            _choice = value;
            OnPropertyChanged(string.Empty); // almost everything below depends on it
        }
    }

    /// <summary>The user asked to change the format the measure has: only then the field appears.</summary>
    public bool IsChangingFormat
    {
        get => _isChangingFormat;
        set { if (SetProperty(ref _isChangingFormat, value)) OnPropertyChanged(string.Empty); }
    }
    private bool _isChangingFormat = formatDraft is not null && !string.IsNullOrWhiteSpace(measure.FormatString);

    /// <summary>The same for the description, which starts from the text the measure has.</summary>
    public bool IsEditingDescription { get; private set; } = descriptionDraft is not null && MeasureWithoutDescription.PendingReason(measure) is null;

    public void StartDescription()
    {
        if (!CanStartDescription) return;
        IsEditingDescription = true;
        Description = Measure.Description!;
    }

    public void CancelDescription()
    {
        IsEditingDescription = false;
        _descriptionBefore = null;
        Description = "";
        OnPropertyChanged(string.Empty); // when it was already empty
    }

    /// <summary>The user saw that the measure changed in Power BI and still wants what they chose.</summary>
    public void KeepMine()
    {
        _formatBefore = _descriptionBefore = _folderBefore = null;
        OnPropertyChanged(string.Empty);
    }

    public bool IsFormatStale => _formatBefore is not null && Choice is not null;
    public bool IsDescriptionStale => _descriptionBefore is not null && HasDescription;

    /// <summary>What the user is typing. Starts empty, except when they ask to edit the text the measure has.</summary>
    public string Description
    {
        get => _description;
        set
        {
            if (!SetProperty(ref _description, value ?? "")) return;
            _descriptionToWrite = ChangeText.Clean(_description);
            _descriptionProblem = ProblemOf(Measure, _descriptionToWrite);
            OnPropertyChanged(string.Empty);
            descriptionChanged?.Invoke(this);
        }
    }

    /// <summary>The text as it is written: no blank ends, the line endings the model uses and no control characters.</summary>
    public string DescriptionToWrite => _descriptionToWrite;

    private static string? ProblemOf(MeasureSnapshot measure, string text) =>
        text.Length > 0 && !measure.IsHidden ? DescriptionText.Problem(measure, text) : null;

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

    private bool IsTextOrBoolean => Measure.DataType is "String" or "Boolean";
    private bool IsDynamic => !string.IsNullOrWhiteSpace(Measure.FormatStringExpression);
    public bool HasFormat => !IsDynamic && !string.IsNullOrWhiteSpace(Measure.FormatString);

    /// <summary>Why the format the measure has shows wrong numbers, or null. A date has other rules, not checked here.</summary>
    public string? FormatProblem { get; } =
        string.IsNullOrWhiteSpace(measure.FormatStringExpression) && !measure.IsHidden && measure.DataType is not ("String" or "Boolean") && !MeasureFormats.IsDate(measure.DataType)
            ? CustomFormat.KnownProblem(measure.FormatString) : null;

    /// <summary>Can receive a format, whether or not it has one.</summary>
    public bool AcceptsFormat => !IsDynamic && !IsTextOrBoolean && !Measure.IsHidden;

    /// <summary>The field of the format is open: nothing to replace, or the user asked to replace it.</summary>
    public bool ShowsFormatField => AcceptsFormat && (!HasFormat || IsChangingFormat);
    public bool CanStartFormat => AcceptsFormat && !ShowsFormatField;

    /// <summary>Why this measure has no format field, or null.</summary>
    public string? NoFormatReason =>
        IsDynamic ? "Formato dinâmico: vem de uma expressão DAX e não é trocado aqui."
        : IsTextOrBoolean ? "Medida de texto ou verdadeiro/falso não usa formato de número."
        : null;

    public bool IsFormatPending => NeedsFormat && !IsFormatIgnored;
    public bool IsDescriptionPending => NeedsDescription && !IsDescriptionIgnored;

    /// <summary>A text that will not be written can be copied or discarded, not edited.</summary>
    public bool IsDescriptionReadOnly => DescriptionBlockedReason is not null;
    public bool IsDate { get; } = MeasureFormats.IsDate(measure.DataType);
    public bool HasError => Measure.ErrorMessage is not null;
    public bool IsVariant => Measure.DataType == "Variant" && !HasError && NeedsFormat;

    /// <summary>Why the format chosen will not be written (the model changed after it was chosen), or null.</summary>
    public string? FormatBlockedReason =>
        Choice is null ? null
        : IsDynamic ? "A medida agora usa formato dinâmico."
        : Measure.IsHidden ? "A medida agora está oculta."
        : IsTextOrBoolean ? "A medida agora é de texto ou verdadeiro/falso."
        : Choice.IsDate != IsDate ? "O tipo da medida mudou. Escolha outro formato."
        : _formatBefore is null ? null
        : _formatBefore.Length == 0 ? $"A medida já tem formato no Power BI, definido depois da sua escolha: {BeforeText}."
        : !HasFormat ? "A medida perdeu o formato no Power BI depois da sua escolha."
        : $"O formato mudou no Power BI depois da sua escolha. Agora é: {BeforeText}.";

    private bool IsSameDescription => ModelWriteFlow.SameValue(ModelProperty.Description, DescriptionToWrite, Measure.Description ?? "");

    /// <summary>There is a text other than the one the measure already has.</summary>
    public bool HasDescription => DescriptionToWrite.Length > 0 && !(IsEditingDescription && IsSameDescription);

    /// <summary>Same as <see cref="FormatBlockedReason"/> for the description typed.</summary>
    public string? DescriptionBlockedReason =>
        !HasDescription ? null
        : Measure.IsHidden ? "A medida agora está oculta."
        : _descriptionBefore is null ? null
        : _descriptionBefore.Length == 0 ? "A medida já tem descrição no Power BI, escrita depois da sua."
        : "A descrição mudou no Power BI depois que você escreveu a sua.";

    /// <summary>Why the text is refused (it only repeats the name or the DAX), or null.</summary>
    public string? DescriptionProblem => HasDescription ? _descriptionProblem : null;
    public string DescriptionProblemText =>
        DescriptionProblem is { } p ? $"{p} Não será gravada."
        : IsEditingDescription && DescriptionToWrite.Length == 0 ? "A descrição não pode ficar vazia; a atual será mantida. Para apagar, use o Power BI Desktop."
        : "";

    public string? BlockedReason
    {
        get
        {
            var reasons = new[] { ("Formato", FormatBlockedReason), ("Descrição", DescriptionBlockedReason), ("Pasta", FolderBlockedReason) }.Where(r => r.Item2 is not null).ToList();
            return reasons.Count == 0 ? null : reasons.Select(r => r.Item2).Distinct().Count() == 1 ? reasons[0].Item2 : string.Join(" ", reasons.Select(r => $"{r.Item1}: {r.Item2}"));
        }
    }

    public bool WillWriteFormat => Choice is not null && FormatBlockedReason is null;
    public bool WillWriteDescription => HasDescription && DescriptionBlockedReason is null && DescriptionProblem is null;

    /// <summary>Replaces a value somebody already chose, instead of filling in a missing one.</summary>
    public bool ReplacesFormat => WillWriteFormat && HasFormat;
    public bool ReplacesDescription => WillWriteDescription && !NeedsDescription;
    public bool Replaces => ReplacesFormat || ReplacesDescription;
    public bool WillWrite => WillWriteFormat || WillWriteDescription || WillWriteFolder;
    public bool MultipliesTwice => WillWriteFormat && MultipliesBy100 && Choice!.IsPercentage;

    /// <summary>The most important thing first.</summary>
    public DetailsStatus Status =>
        BlockedReason is not null ? DetailsStatus.Blocked
        : DescriptionProblem is not null ? DetailsStatus.Refused
        : WillWrite ? DetailsStatus.Chosen
        : HasError ? DetailsStatus.HasError
        : FormatProblem is not null ? DetailsStatus.BadFormat
        : Suggestion is not null ? DetailsStatus.Suggested
        : DetailsStatus.None;

    public string StatusText => Status switch
    {
        DetailsStatus.Blocked => WillWrite ? $"Grava só {ChangeText.Join(Writing.Select(w => w.WithArticle).ToList())}" : "Não será gravada",
        DetailsStatus.Chosen => ChosenText,
        DetailsStatus.Refused => "Descrição recusada",
        DetailsStatus.HasError => "Com erro",
        DetailsStatus.BadFormat => "Formato com problema",
        DetailsStatus.Suggested => "Sugestão",
        _ => NeedsFormat ? "" : BeforeText,
    };

    private List<(string Name, string WithArticle)> Writing => new (bool Is, string Name, string WithArticle)[]
    {
        (WillWriteFormat, "formato", "o formato"), (WillWriteDescription, "descrição", "a descrição"), (WillWriteFolder, "pasta", "a pasta"),
    }.Where(w => w.Is).Select(w => (w.Name, w.WithArticle)).ToList();

    private string ChosenText => Writing is [var only]
        ? WillWriteFormat ? Choice!.Name : WillWriteFolder ? (Folder!.Length == 0 ? "Sai da pasta" : $"Pasta: {AfterFolderText}") : "Descrição"
        : ChangeText.Join(Writing.Select((w, n) => n == 0 ? char.ToUpperInvariant(w.Name[0]) + w.Name[1..] : w.Name).ToList());

    public SymbolRegular StatusIcon => Status switch
    {
        DetailsStatus.Chosen => Replaces ? SymbolRegular.ArrowSwap20 : SymbolRegular.Edit16,
        DetailsStatus.Refused or DetailsStatus.HasError or DetailsStatus.BadFormat => SymbolRegular.Warning16,
        DetailsStatus.Suggested => SymbolRegular.Lightbulb16,
        _ => SymbolRegular.Info16,
    };

    public string BeforeText =>
        IsDynamic ? "Formato dinâmico"
        : HasFormat ? MeasureFormats.NameOf(Measure.FormatString!)
        : IsTextOrBoolean ? "Não usa formato"
        : "Sem formato";

    /// <summary>"Moeda (R$) · ex.: R$ 1.234,50"; no example for a text this tool does not know.</summary>
    public string CurrentFormatText => BeforeText + (CurrentFormat is { } f ? $" · ex.: {f.Example}" : "");

    /// <summary>The format the measure has, when this tool knows it.</summary>
    public MeasureFormat? CurrentFormat { get; } =
        string.IsNullOrWhiteSpace(measure.FormatStringExpression) && MeasureFormats.IsDate(measure.DataType) is var date
        && MeasureFormats.Resolve(measure.FormatString) is { } current && current.IsDate == date ? current : null;

    public string AfterText => WillWriteFormat ? Choice!.Name : "Sem mudança";
    public string ExampleText => WillWriteFormat ? Choice!.Example : "";

    /// <summary>The text in the model, or null when there is none.</summary>
    public string? CurrentDescription => string.IsNullOrWhiteSpace(Measure.Description) ? null : Measure.Description;

    public string CurrentDescriptionLabel => NeedsDescription
        ? $"Texto atual. {DescriptionText.Problem(Measure, Measure.Description)} Será substituído se você gravar outro."
        : DescriptionBlockedReason is not null ? "Texto atual, que será mantido:"
        : IsEditingDescription ? "Texto atual, que será substituído:" : "Texto atual:";

    public bool ShowsDescriptionBox => NeedsDescription || IsEditingDescription || HasDescription;
    public bool ShowsDescription => ShowsDescriptionBox || CanStartDescription;
    public bool CanStartDescription => !ShowsDescriptionBox && !Measure.IsHidden && CurrentDescription is not null;

    /// <summary>The line of this measure when several are selected.</summary>
    public string Summary => FormatSummary
        + (DescriptionBlockedReason is { } r ? $" · Descrição não será gravada. {r}"
            : WillWriteDescription ? " · Com descrição a gravar"
            : DescriptionProblem is { } p ? $" · {p}" : "")
        + (FolderBlockedReason is { } b ? $" · Pasta não será gravada. {b}" : WillWriteFolder ? $" · {BeforeFolderText} → {AfterFolderText}" : "");

    private string FormatSummary =>
        FormatBlockedReason is { } reason ? $"Formato não será gravado. {reason}"
        : WillWriteFormat && Choice is { } c ? $"{BeforeText} → {c.Name} · Exemplo: {c.Example}"
        : Suggestion is { } s ? $"{BeforeText} · Sugestão: {s.Format.Name}. {s.Reason}"
        : HasError ? $"{BeforeText} · Com erro no Power BI"
        : FormatProblem is { } p ? $"{BeforeText} · {p}"
        : BeforeText;

    public override string ToString() => AutomationName;

    public string AutomationName => $"{Name}, tabela {Table}, {(CurrentFolder.Length == 0 ? "" : $"pasta {BeforeFolderText}, ")}" + Status switch
    {
        DetailsStatus.Blocked => string.Join(" ", new[]
        {
            WillWrite ? $"a gravar: {ChosenText}." : null,
            FormatBlockedReason is { } f ? $"O formato não será gravado: {f}" : null,
            DescriptionBlockedReason is { } d ? $"A descrição não será gravada: {d}" : null,
            FolderBlockedReason is { } p ? $"A pasta não será gravada: {p}" : null,
        }.Where(s => s is not null)),
        DetailsStatus.Chosen => $"{Missing}, a gravar: {ChosenText}",
        DetailsStatus.Refused => $"{Missing}, {DescriptionProblemText}" + (WillWriteFormat ? $" A gravar: {Choice!.Name}" : ""),
        DetailsStatus.HasError => $"{Missing}, com erro no Power BI",
        DetailsStatus.BadFormat => $"{Missing}, com problema: {FormatProblem}",
        DetailsStatus.Suggested => $"{Missing}, sugestão {Suggestion!.Format.Name}",
        _ => Missing,
    };

    private string Missing => (IsFormatPending, IsDescriptionPending) switch
    {
        (true, true) => "sem formato e sem descrição útil",
        (true, false) => "sem formato",
        (false, true) => "sem descrição útil",
        _ => HasFormat ? $"formato {BeforeText}" : BeforeText.ToLowerInvariant(),
    };
}
