using PbiQuality.Analysis.Suggestions;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>The format of a column: numbers and dates only, always chosen by the user and never suggested ("#,0" would show a year as "2.025").</summary>
public sealed partial class StructureItem : IFormatTarget
{
    private MeasureFormat? _choice;
    private bool _isChangingFormat;

    public bool CanFormat { get; private set; }
    public bool IsColumn => true;
    public string? DataType => Column?.DataType;
    public string? FormatString => Column?.FormatString;
    public bool HasFormat => !string.IsNullOrWhiteSpace(FormatString);
    public bool IsDate => MeasureFormats.IsDate(DataType);

    public MeasureFormat? CurrentFormat => MeasureFormats.Resolve(FormatString) is { } current && current.IsDate == IsDate ? current : null;

    public MeasureFormat? Choice
    {
        get => _choice;
        set
        {
            _choice = CanFormat && value?.IsDate == IsDate && value.FormatString != FormatString ? value : null; // what it already has is no change
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>The user asked to change the format: only then the field appears.</summary>
    public bool IsChangingFormat
    {
        get => _isChangingFormat;
        set { if (SetProperty(ref _isChangingFormat, value && CanFormat)) OnPropertyChanged(string.Empty); }
    }

    public bool WillWriteFormat => Choice is not null;
    public string? FormatBlockedReason => null; // a choice that no longer fits is dropped when the model is read
    public FormatSuggestion? Suggestion => null;
    public bool MultipliesTwice => false;

    public string FormatName => HasFormat ? MeasureFormats.NameOf(FormatString!) : "Sem formato";
    public string CurrentFormatText => FormatName + (CurrentFormat is { } f ? $" · ex.: {f.Example}" : "");
    private string? FormatSummary => WillWriteFormat ? $"{FormatName} → {Choice!.Name}. Exemplo: {Choice.Example}" : null;

    private void StartFormat(ColumnSnapshot column, ValueDraft? draft)
    {
        CanFormat = !IsProtected && MeasureFormats.IsForColumn(column.DataType);
        if (!CanFormat || draft is null) return;
        Choice = MeasureFormats.Resolve(draft.Value);
        _isChangingFormat = Choice is not null;
    }
}
