using PbiQuality.Analysis.Suggestions;

namespace PbiQuality.App.ViewModels;

/// <summary>What can receive a number or date format in <see cref="FormatGroup"/>: a measure or a column.</summary>
public interface IFormatTarget
{
    string Name { get; }
    bool IsColumn { get; }
    string? DataType { get; }

    /// <summary>What the model has.</summary>
    string? FormatString { get; }
    bool HasFormat { get; }
    bool IsDate { get; }

    /// <summary>The format the object has, when this tool knows it.</summary>
    MeasureFormat? CurrentFormat { get; }

    /// <summary>Chosen and not written yet. Set only by the page view model, which also keeps the draft.</summary>
    MeasureFormat? Choice { get; }
    string? FormatBlockedReason { get; }
    bool WillWriteFormat { get; }

    /// <summary>Only for measures: a column is never judged by its name.</summary>
    FormatSuggestion? Suggestion { get; }
    bool MultipliesTwice { get; }
}
