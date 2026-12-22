using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>Folders: moving the selected measures and giving a folder another name. Like the rest of the page, only drafts.</summary>
public sealed partial class MeasureDetailsViewModel
{
    // ---- Moving ----

    /// <summary>What the user typed or picked for the selected measures.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderProblem))]
    [NotifyCanExecuteChangedFor(nameof(MoveToFolderCommand))]
    private string _folderInput = "";

    /// <summary>The folders of the model, each level of them, and the ones chosen but not written yet.</summary>
    public IReadOnlyList<string> FolderOptions { get; private set; } = [];

    private List<DetailsItem> Movable => Selection.Where(i => !i.Measure.IsHidden).ToList();
    public bool CanChangeFolder => Movable.Count > 0;
    public string? FolderProblem => ProblemOfFolder(FolderInput);

    /// <summary>"Vendas\YTD" or, of several measures, "3 em Vendas · 2 sem pasta".</summary>
    public string CurrentFoldersText
    {
        get
        {
            if (Single is { } one)
                return one.BeforeFolderText + (DisplayFolder.All(one.CurrentFolder).Count > 1 ? ". Está nas duas; mover deixa só na nova." : "");
            var groups = Movable.GroupBy(i => i.CurrentFolder, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ToList();
            return string.Join(" · ", groups.Take(3).Select(g => $"{g.Count()} {(g.Key.Length == 0 ? "sem pasta" : $"em {DetailsItem.FolderText(g.Key)}")}"))
                + (groups.Count > 3 ? $" · e mais {TableItem.Plural(groups.Count - 3, "pasta", "pastas")}" : "");
        }
    }

    /// <summary>What was chosen for the selection: "Vai para Vendas\YTD".</summary>
    public string? NextFoldersText
    {
        get
        {
            var moving = Selection.Where(i => i.WillWriteFolder).ToList();
            if (moving.Count == 0) return null;
            var targets = moving.Select(i => i.Folder!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var many = moving.Count > 1;
            var what = targets is not [var only] ? "vão cada uma para a sua pasta"
                : only.Length == 0 ? (many ? "saem da pasta" : "sai da pasta") : $"{(many ? "vão" : "vai")} para {DetailsItem.FolderText(only)}";
            return IsMany ? $"{TableItem.Plural(moving.Count, "medida", "medidas")} {what}" : char.ToUpperInvariant(what[0]) + what[1..];
        }
    }

    public bool CanLeaveFolder => Movable.Any(i => i.CurrentFolder.Length > 0 && i.NextFolder.Length > 0);
    public bool CanClearFolder => Selection.Any(i => i.Folder is not null);

    private bool CanMoveToFolder() => !IsWriting && CanChangeFolder && FolderProblem is null && DisplayFolder.Clean(FolderInput).Length > 0;

    [RelayCommand(CanExecute = nameof(CanMoveToFolder))]
    private void MoveToFolder()
    {
        var folder = AsWritten(DisplayFolder.Clean(FolderInput));
        SetFolders(Movable, _ => folder);
        Announcement = $"{TableItem.Plural(Movable.Count, "medida vai", "medidas vão")} para a pasta {folder}.";
        ShowFolders();
    }

    [RelayCommand]
    private void LeaveFolder()
    {
        if (IsWriting) return;
        var items = Movable.Where(i => i.NextFolder.Length > 0).ToList();
        SetFolders(items, _ => "");
        Announcement = $"{TableItem.Plural(items.Count, "medida sai", "medidas saem")} da pasta.";
        ShowFolders();
    }

    [RelayCommand]
    private void ClearFolder()
    {
        if (IsWriting) return;
        var items = Selection.Where(i => i.Folder is not null).ToList();
        SetFolders(items, _ => null);
        Announcement = $"Mudança de pasta descartada em {TableItem.Plural(items.Count, "medida", "medidas")}.";
        ShowFolders();
    }

    /// <summary>"vendas" is the "Vendas" that exists: Power BI shows one folder, with one of the two spellings.</summary>
    private string AsWritten(string folder)
    {
        var known = FolderOptions.Where(o => DisplayFolder.Holds(o, folder)).MaxBy(o => o.Length);
        return known is null ? folder : known + folder[known.Length..];
    }

    private static string? ProblemOfFolder(string text) =>
        text.Contains(';') ? "Escolha uma pasta só: para o Power BI, o ponto e vírgula separa duas."
        : text.Any(char.IsControl) ? "O nome tem um caractere que o Power BI não mostra."
        : text.Trim().Length > 0 && DisplayFolder.Clean(text).Length == 0 ? "Falta o nome da pasta."
        : null;

    private void SetFolders(IReadOnlyList<DetailsItem> items, Func<DetailsItem, string?> folder)
    {
        foreach (var i in items)
        {
            var value = folder(i);
            i.Folder = value == i.CurrentFolder ? null : value;
            Edits.SetDraft(i.Measure, ModelProperty.MeasureDisplayFolder, i.Folder);
        }
    }

    private void ShowFolders()
    {
        PrepareFolders();
        ShowChoices();
    }

    /// <summary>The selection changed, or where it goes: the fields start again from it.</summary>
    private void PrepareFolders()
    {
        FolderOptions = Levels(_all.SelectMany(i => new[] { i.CurrentFolder, i.NextFolder }));
        OnPropertyChanged(nameof(FolderOptions)); // the lists change before what is selected in them
        FolderInput = "";
        var shared = Movable.Where(i => !i.IsFolderStale).Select(i => Levels([i.NextFolder])).ToList();
        RenameLevels = shared.Count == 0 ? [] : shared.Skip(1).Aggregate(shared[0], (a, b) => a.Intersect(b, StringComparer.OrdinalIgnoreCase).ToList());
        OnPropertyChanged(nameof(RenameLevels));
        RenameFrom = RenameLevels.LastOrDefault();
        RenameTo = LastLevel(RenameFrom);
    }

    /// <summary>"Vendas\YTD" is also inside "Vendas".</summary>
    private static IReadOnlyList<string> Levels(IEnumerable<string> values) => values.Distinct().SelectMany(DisplayFolder.All)
        .SelectMany(f => f.Split('\\') is var parts ? Enumerable.Range(1, parts.Length).Select(n => string.Join('\\', parts.Take(n))) : [])
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    // ---- Another name for a folder ----

    /// <summary>The folders, with the ones around them, that every selected measure is in.</summary>
    public IReadOnlyList<string> RenameLevels { get; private set; } = [];
    public bool CanRenameFolder => RenameLevels.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RenameInfo))]
    [NotifyCanExecuteChangedFor(nameof(RenameFolderCommand))]
    private string? _renameFrom;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RenameInfo))]
    [NotifyCanExecuteChangedFor(nameof(RenameFolderCommand))]
    private string _renameTo = "";

    partial void OnRenameFromChanged(string? value) => RenameTo = LastLevel(value);

    /// <summary>Only the name is edited: with the whole path, typing over it would also take the folder to another place.</summary>
    private static string LastLevel(string? folder) => folder is null ? "" : folder[(folder.LastIndexOf('\\') + 1)..];

    /// <summary>The whole path with the new name, or null while there is no valid one.</summary>
    private string? RenamedPath => RenameFrom is { } from && RenameProblem is null && DisplayFolder.Clean(RenameTo) is { Length: > 0 } name
        ? from[..^LastLevel(from).Length] + name : null;

    private string? RenameProblem => RenameTo.Contains('\\') ? "Aqui muda só o nome. Para levar as medidas a outro lugar, use Mover." : ProblemOfFolder(RenameTo);

    // A folder is inside a table: the one with the same name in another table is another folder.
    private HashSet<string> RenameTables => Movable.Select(i => i.Table).ToHashSet();

    private static bool IsIn(string folder, string? value) => DisplayFolder.All(value).Any(f => DisplayFolder.Holds(folder, f));

    /// <summary>A measure that someone moved in Power BI waits for the user to decide: another name for the folder does not decide for them.</summary>
    private List<DetailsItem> Renamed(string from)
    {
        var tables = RenameTables;
        return _all.Where(i => !i.Measure.IsHidden && !i.IsFolderStale && tables.Contains(i.Table) && IsIn(from, i.NextFolder)).ToList();
    }

    /// <summary>What the change reaches and what it leaves behind.</summary>
    public string RenameInfo
    {
        get
        {
            if (RenameFrom is not { } from) return "";
            if (RenameProblem is { } problem) return problem;
            if (RenamedPath is not { } to) return "Escreva o novo nome.";
            var tables = _snapshot.Tables.Where(t => RenameTables.Contains(t.Name)).ToList();
            var moved = Renamed(from);
            var stay = new[]
            {
                tables.SelectMany(t => t.Columns).Count(c => IsIn(from, c.DisplayFolder)) is > 0 and var c ? TableItem.Plural(c, "coluna", "colunas") : null,
                tables.SelectMany(t => t.Measures).Count(m => m.IsHidden && IsIn(from, m.DisplayFolder)) is > 0 and var h ? TableItem.Plural(h, "medida oculta", "medidas ocultas") : null,
            }.OfType<string>().ToList();
            var waiting = _all.Count(i => i.IsFolderStale && RenameTables.Contains(i.Table) && (IsIn(from, i.NextFolder) || IsIn(from, i.CurrentFolder)));
            var isTaken = !DisplayFolder.Holds(from, to) && _all.Except(moved).Any(i => RenameTables.Contains(i.Table) && IsIn(to, i.NextFolder));
            var elsewhere = _all.Any(i => !RenameTables.Contains(i.Table) && IsIn(from, i.NextFolder));
            return ChangeText.Sentences(
                to == from ? null : $"{from} passa a ser {to}.",
                $"Muda a pasta de {TableItem.Plural(moved.Count, "medida", "medidas")} da tabela {ChangeText.Join(tables.Select(t => t.Name).ToList())}, também nas subpastas.",
                stay.Count > 0 ? $"Continuam na pasta antiga: {ChangeText.Join(stay)}, que a ferramenta não muda de pasta." : null,
                waiting > 0 ? $"{TableItem.Plural(waiting, "medida fica", "medidas ficam")} de fora: a pasta mudou no Power BI depois da sua escolha." : null,
                isTaken ? $"Já existe uma pasta {to}: as medidas ficam junto das que estão nela." : null,
                elsewhere ? "A pasta de mesmo nome em outras tabelas não muda." : null);
        }
    }

    private bool CanRename() => !IsWriting && RenamedPath is { } to && to != RenameFrom;

    [RelayCommand(CanExecute = nameof(CanRename))]
    private void RenameFolder()
    {
        var (from, to) = (RenameFrom!, RenamedPath!);
        var items = Renamed(from);
        SetFolders(items, i => DisplayFolder.Rename(i.NextFolder, from, to));
        Announcement = $"{TableItem.Plural(items.Count, "medida passa", "medidas passam")} de {from} para {to}.";
        ShowFolders();
    }
}
