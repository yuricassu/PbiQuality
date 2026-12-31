using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PbiQuality.App.ViewModels;

/// <summary>What can be on one side of a comparison.</summary>
/// <param name="row">Null for the report that is open now.</param>
/// <param name="hasTwin">Another one was kept in the same minute with the same comment: the seconds tell them apart.</param>
public sealed class CompareChoice(VersionRow? row, bool hasTwin = false)
{
    public const string Current = "Relatório atual";

    public VersionRow? Row { get; } = row;
    public string Name { get; } = row is null ? Current : hasTwin ? row.NameWithSeconds : row.Name;
    internal DateTime At => Row?.CreatedAt ?? DateTime.MaxValue;

    /// <summary>The same one in another reading of the list.</summary>
    internal bool IsSameAs(CompareChoice? other) => other is not null && (Row is null ? other.Row is null : Row.IsSameAs(other.Row));
    public override string ToString() => Name;
}

/// <summary>
/// The two sides to compare, above the list of versions. The order is the one of the user, also with the newer one first: that shows what going back
/// would take away.
/// </summary>
public sealed partial class VersionPickerViewModel : ObservableObject
{
    private readonly Func<CompareChoice, CompareChoice, Task> _compare;
    private CompareChoice? _before, _after;
    private bool _wasChosen, _isFree = true;

    internal VersionPickerViewModel(Func<CompareChoice, CompareChoice, Task> compare) => _compare = compare;

    /// <summary>The report of now, and each version that can be read.</summary>
    public IReadOnlyList<CompareChoice> Choices { get; private set; } = [];

    /// <summary>There is at least one version to compare with the report of now.</summary>
    public bool HasChoices => Choices.Count > 1;

    /// <remarks>A list on the screen asks for null while its items change: that is not a choice.</remarks>
    public CompareChoice? Before { get => _before; set => Choose(ref _before, value); }
    public CompareChoice? After { get => _after; set => Choose(ref _after, value); }

    private void Choose(ref CompareChoice? side, CompareChoice? value)
    {
        if (value is null || ReferenceEquals(side, value)) return;
        (side, _wasChosen, SwappedText) = (value, true, null);
        Tell();
    }

    public bool IsSame => Before?.IsSameAs(After) == true;
    public bool IsBackwards => !IsSame && Before is { } before && After is { } after && before.At > after.At;

    internal const string BackwardsText = "O que está em Antes é mais novo do que o que está em Depois. A comparação mostra o que mudaria ao voltar para o mais antigo.";

    /// <summary>What the user should know about the two before comparing.</summary>
    public string? Note => IsSame ? "Antes e Depois são iguais. Troque um dos dois para comparar."
        : IsBackwards ? BackwardsText : null;

    /// <summary>For a screen reader: the button itself does not say what it did.</summary>
    public string? SwappedText { get; private set; }

    /// <summary>Why some of the list cannot be chosen.</summary>
    public string? LeftOutText { get; private set; }

    /// <summary>The newest version and the report of now, until the user chooses. The choice stays while both sides are there.</summary>
    internal void Update(IReadOnlyList<VersionRow> versions)
    {
        var rows = versions.Where(v => v.IsReadable).OrderByDescending(v => v.CreatedAt).ToList();
        var twins = rows.GroupBy(v => v.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        Choices = [new CompareChoice(null), .. rows.Select(v => new CompareChoice(v, twins.Contains(v.Name)))];
        CompareChoice? Kept(CompareChoice? side) => Choices.FirstOrDefault(c => c.IsSameAs(side));
        _wasChosen = _wasChosen && Kept(_before) is not null && Kept(_after) is not null;
        (_before, _after) = _wasChosen ? (Kept(_before), Kept(_after)) : (Choices.ElementAtOrDefault(1), Choices[0]);
        SwappedText = null;

        string?[] parts =
        [
            Count(v => v.IsOnlyRemote, "1 versão só no GitHub: traga-a para comparar.", "versões só no GitHub: traga-as para comparar."),
            Count(v => v.Entry?.IsNewer == true, "1 versão é de um PbiQuality mais novo: atualize o deste computador para comparar.", "versões são de um PbiQuality mais novo: atualize o deste computador para comparar."),
            Count(v => v is { IsReadable: false, Entry.IsNewer: false }, "1 versão não pôde ser lida e não dá para comparar.", "versões não puderam ser lidas e não dá para comparar."),
        ];
        string? Count(Func<VersionRow, bool> what, string one, string many) => versions.Count(what) switch { 0 => null, 1 => one, var n => $"{n} {many}" };
        LeftOutText = parts.OfType<string>().ToList() is { Count: > 0 } said ? string.Join(" ", said) : null;
        foreach (var name in new[] { nameof(Choices), nameof(HasChoices), nameof(LeftOutText) }) OnPropertyChanged(name);
        Tell(); // after the items: the list on the screen has just lost what it had chosen
    }

    /// <summary>What was compared from the detail of a version is what the two sides say afterwards. It is not a choice: a newer version takes its place.</summary>
    internal (CompareChoice Before, CompareChoice After)? WithCurrent(VersionRow row)
    {
        if (Choices.FirstOrDefault(c => c.Row?.IsSameAs(row) == true) is not { } before) return null;
        (_before, _after, _wasChosen, SwappedText) = (before, Choices[0], false, null);
        Tell();
        return (before, Choices[0]);
    }

    /// <param name="isFree">Nothing else is going on in the page.</param>
    internal void SetFree(bool isFree)
    {
        _isFree = isFree;
        CompareCommand.NotifyCanExecuteChanged();
        SwapCommand.NotifyCanExecuteChanged();
    }

    private void Tell()
    {
        foreach (var name in new[] { nameof(Before), nameof(After), nameof(IsSame), nameof(IsBackwards), nameof(Note), nameof(SwappedText) }) OnPropertyChanged(name);
        CompareCommand.NotifyCanExecuteChanged();
        SwapCommand.NotifyCanExecuteChanged();
    }

    private bool CanCompare() => _isFree && Before is not null && After is not null && !IsSame;

    [RelayCommand(CanExecute = nameof(CanCompare))]
    private Task CompareAsync() => _compare(Before!, After!);

    [RelayCommand(CanExecute = nameof(CanCompare))]
    private void Swap()
    {
        (_before, _after, _wasChosen) = (_after, _before, true);
        SwappedText = $"Antes: {Before!.Name}. Depois: {After!.Name}.";
        Tell();
    }
}
