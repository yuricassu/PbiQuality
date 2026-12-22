using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>The folder of the measure: only a text on it, so moving is writing another text (CLAUDE.md rule 2).</summary>
public sealed partial class DetailsItem
{
    private string? _folder = folderDraft?.Value;
    private string? _folderBefore = Stale(folderDraft, measure, ModelProperty.MeasureDisplayFolder);

    /// <summary>The folder chosen, "" to take it out of any, or null when nothing changes. Set only by the page view model, which also keeps the draft.</summary>
    public string? Folder
    {
        get => _folder;
        set
        {
            _folderBefore = null;
            _folder = value;
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>What the model has.</summary>
    public string CurrentFolder => Measure.DisplayFolder ?? "";

    /// <summary>Where the measure will be once everything is written.</summary>
    public string NextFolder => Folder ?? CurrentFolder;

    public bool HasNoFolder => CurrentFolder.Length == 0 && !Measure.IsHidden;
    public bool IsFolderStale => _folderBefore is not null && Folder is not null;

    /// <summary>Same as <see cref="FormatBlockedReason"/> for the folder chosen.</summary>
    public string? FolderBlockedReason =>
        Folder is null ? null
        : Measure.IsHidden ? "A medida agora está oculta."
        : _folderBefore is null ? null
        : $"A pasta mudou no Power BI depois da sua escolha. Agora: {FolderText(CurrentFolder)}.";

    public bool WillWriteFolder => Folder is not null && FolderBlockedReason is null;
    public string BeforeFolderText => FolderText(CurrentFolder);
    public string AfterFolderText => FolderText(NextFolder);

    /// <summary>"Vendas\YTD", "Margem e Vendas" for a measure that is in two, or "Sem pasta".</summary>
    internal static string FolderText(string value) => DisplayFolder.All(value) is { Count: > 0 } all ? ChangeText.Join(all) : "Sem pasta";

    /// <summary>The second line of the row.</summary>
    public string Caption => CurrentFolder.Length == 0 ? Table : $"{Table} · {BeforeFolderText}";
}
