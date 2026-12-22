using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Suggestions;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// The format field for the selected measures, or columns, of one kind (numbers or dates): a format fits only one kind, so a mixed
/// selection has two fields. Choosing applies to all its measures at once, as a draft.
/// Numbers also take a format typed by the user: only a text <see cref="CustomFormat"/> accepts becomes a choice.
/// </summary>
public sealed partial class FormatGroup : ObservableObject
{
    /// <summary>The last option of the list. Never a choice: it only opens the box.</summary>
    public static MeasureFormat Own { get; } = new("Formato próprio…", "", "");

    private readonly IReadOnlyList<IFormatTarget> items;
    private readonly bool isMixed;
    private readonly Action<IReadOnlyList<IFormatTarget>, Func<IFormatTarget, MeasureFormat?>> choose;
    private readonly Action<IReadOnlyList<IFormatTarget>, MeasureFormat?> type;
    private string _ownText = "";
    private FormatCheck? _check; // null while the box is empty

    /// <param name="choose">A format picked for each measure.</param>
    /// <param name="type">One key typed in the box: the same format for all, or null while the text is refused.</param>
    public FormatGroup(IReadOnlyList<IFormatTarget> items, bool isMixed,
        Action<IReadOnlyList<IFormatTarget>, Func<IFormatTarget, MeasureFormat?>> choose, Action<IReadOnlyList<IFormatTarget>, MeasureFormat?> type)
    {
        (this.items, this.isMixed, this.choose, this.type) = (items, isMixed, choose, type);
        Options = items[0].IsDate ? MeasureFormats.For(items[0].DataType) : [.. MeasureFormats.For(items[0].DataType), Own];

        // A text outside the list opens the box, also when it is one of those that go wrong: that is what the user came to fix.
        if (items[0].IsDate || SharedText is not { } text || MeasureFormats.Find(text) is not null) return;
        var check = CustomFormat.Check(text);
        if (check.IsValid || CustomFormat.KnownProblem(text) is not null) (IsOwn, _ownText, _check) = (true, text, check);
    }

    public IReadOnlyList<MeasureFormat> Options { get; }

    // ---- The format typed by the user ----

    /// <summary>The box is open.</summary>
    public bool IsOwn { get; private set; }

    public string OwnText
    {
        get => _ownText;
        set
        {
            value ??= "";
            if (!IsOwn || value == _ownText) return;
            SetOwn(value);
            type(items, OwnFormat);
            Refresh();
        }
    }

    private void SetOwn(string text) => (_ownText, _check) = (text, string.IsNullOrWhiteSpace(text) ? null : CustomFormat.Check(text));

    private MeasureFormat? OwnFormat => _check is { IsValid: true } ? MeasureFormats.Resolve(_ownText) : null;

    public string? OwnProblem => IsOwn ? _check?.Problem : null;
    public string? OwnFix => IsOwn ? _check?.Fix : null;
    public string UseFixText => $"Usar {OwnFix}";
    public FormatExample? OwnExample => IsOwn ? _check?.Example : null;
    public string ExampleTitle => $"Como o Power BI mostra o número {OwnExample?.Value}:";
    public string OwnAutomationName => $"Código do formato, {AutomationName}";

    /// <summary>The user is leaving a text that was refused: nothing keeps it.</summary>
    public bool HasRefusedText => OwnProblem is not null && !items.All(i => i.FormatString == _ownText);

    [RelayCommand]
    private void UseFix()
    {
        if (OwnFix is { } fix) OwnText = fix;
    }

    // What the measures have or will have, when it is the same text for all.
    private string? SharedText => items
        .Select(i => i.WillWriteFormat ? i.Choice!.FormatString : i.FormatBlockedReason is null && i.HasFormat ? i.FormatString : null)
        .Distinct().ToList() is [var only] ? only : null;

    private string CountText => TableItem.Plural(items.Count, items[0].IsColumn ? "coluna" : "medida", items[0].IsColumn ? "colunas" : "medidas");

    /// <summary>Says which measures the field changes: the ones with a format only enter when the user asks.</summary>
    public string Label => !isMixed ? (items.Count == 1 ? "Formato" : $"Formato para {CountText}{Mix}")
        : $"{(items[0].IsDate ? "Formato das datas" : "Formato dos números")} ({CountText})";

    private string Mix => items.Count(i => i.HasFormat) is > 0 and var changing && changing < items.Count
        ? $" ({items.Count - changing} sem formato e {changing} para trocar)" : "";

    public string AutomationName => isMixed ? Label : items.Count == 1 ? $"Formato de {items[0].Name}" : $"Formato, {CountText}";

    // A choice of the other kind (the measure's type changed) is not in this field's list. While changing, the field starts at the format the measure has.
    private List<MeasureFormat?> Choices => items.Select(i => i.WillWriteFormat ? i.Choice : i.FormatBlockedReason is null ? i.CurrentFormat : null).Distinct().ToList();

    /// <summary>
    /// The format all of them share, or null. Setting null does nothing: WPF does it when the list goes away,
    /// and only "Limpar escolha" clears.
    /// </summary>
    public MeasureFormat? Selected
    {
        get => IsOwn ? Own : Choices is [{ } only] ? MeasureFormats.Find(only.FormatString) : null;
        set
        {
            if (value is null || value == Selected) return;
            if (value == Own)
            {
                SetOwn(SharedText ?? ""); // starts from what was chosen
                IsOwn = true;
                type(items, OwnFormat);
                Refresh();
                return;
            }
            IsOwn = false;
            choose(items, _ => value);
        }
    }

    public string? Placeholder => Selected is not null ? null : Choices.Count == 1 ? "Escolha um formato" : "Formatos diferentes na seleção";

    // One measure shows its suggestion even after another choice; several only offer it where there is no choice yet.
    private FormatSuggestion? Single => items.Count == 1 && items[0].Suggestion is { } s && s.Format != items[0].Choice ? s : null;

    private List<IFormatTarget> Suggestable => items.Count == 1
        ? items.Where(_ => Single is not null).ToList()
        : items.Where(i => !i.WillWriteFormat && i.Suggestion is not null).ToList();

    public bool HasSuggestion => Suggestable.Count > 0;
    public string SuggestionTitle => Single is { } s ? $"Sugestão: {s.Format.Name}" : TableItem.Plural(Suggestable.Count, "medida tem sugestão", "medidas têm sugestão");
    public string SuggestionReason => Single?.Reason ?? "O motivo está em cada linha abaixo.";
    public string UseText => items.Count == 1 ? "Usar" : $"Usar sugestões ({Suggestable.Count})";
    public string UseAutomationName => Single is { } s ? $"Usar sugestão: {s.Format.Name}. {s.Reason}" : UseText;

    [RelayCommand]
    private void UseSuggestion()
    {
        IsOwn = false;
        choose(Suggestable, i => i.Suggestion!.Format);
    }

    private int TwiceCount => items.Count(i => i.MultipliesTwice);
    public bool HasTwice => TwiceCount > 0;

    public string TwiceTitle => items.Count == 1 ? "O DAX já multiplica por 100"
        : TableItem.Plural(TwiceCount, "medida já multiplica por 100 no DAX", "medidas já multiplicam por 100 no DAX");

    public string TwiceMessage => "Com porcentagem, 12,5 aparece como 1.250%. Tire o × 100 do DAX ou escolha um formato de número.";
    public string? Warning => HasTwice ? null
        : items[0] is { IsColumn: true, IsDate: true } && items.Any(i => i.Choice is { } c && (c.FormatString == "General Date" || c.FormatString.Contains('H'))) ? "Se a coluna guarda só a data, a hora aparece como 00:00."
        : items.Where(i => i.WillWriteFormat).Select(i => i.Choice!.Warning).FirstOrDefault(w => w is not null) ?? (IsOwn ? _check?.Warning : null);

    public override string ToString() => AutomationName;

    internal void Refresh() => OnPropertyChanged(string.Empty);
}
