using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PbiQuality.App.ViewModels;

/// <summary>What can be on one side of a comparison.</summary>
/// <param name="row">Null for the report that is open now.</param>
public sealed class CompareChoice(VersionRow? row)
{
    public const string Current = "Relatório atual";

    public VersionRow? Row { get; } = row;
    public string Name => Row?.Name ?? Current;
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
        (side, _wasChosen) = (value, true);
        Tell();
    }

    public bool IsSame => Before?.IsSameAs(After) == true;
    public bool IsBackwards => !IsSame && Before is { } before && After is { } after && before.At > after.At;

    /// <summary>What the user should know about the two before comparing.</summary>
    public string? Note => IsSame ? "Escolha duas versões diferentes."
        : IsBackwards ? "Antes é mais nova que Depois: a comparação mostra o que mudaria ao voltar para a mais antiga." : null;

    /// <summary>Why some of the list cannot be chosen.</summary>
    public string? LeftOutText { get; private set; }

    /// <summary>What was kept until the user chooses: the newest version and the report of now. A choice stays while its version is there.</summary>
    internal void Update(IReadOnlyList<VersionRow> versions)
    {
        var readable = versions.Where(v => v.IsReadable).OrderByDescending(v => v.CreatedAt).Select(v => new CompareChoice(v)).ToList();
        var current = new CompareChoice(null);
        var (before, after) = (_before, _after);
        Choices = [current, .. readable];
        CompareChoice? Kept(CompareChoice? side) => _wasChosen ? Choices.FirstOrDefault(c => c.IsSameAs(side)) : null;
        (_before, _after) = (Kept(before), Kept(after));
        if (_before is null && _after is null) _wasChosen = false;
        // The side that is gone gives its place to something other than what is on the other one.
        _before ??= readable.FirstOrDefault(c => !c.IsSameAs(_after));
        _after ??= current.IsSameAs(_before) ? readable.FirstOrDefault() : current;

        var (remote, unreadable) = (versions.Count(v => v.IsOnlyRemote), versions.Count(v => v is { IsOnlyRemote: false, IsReadable: false }));
        string?[] parts =
        [
            remote == 0 ? null : remote == 1 ? "1 versão só no GitHub: traga-a para comparar." : $"{remote} versões só no GitHub: traga-as para comparar.",
            unreadable == 0 ? null : unreadable == 1 ? "1 não pôde ser lida." : $"{unreadable} não puderam ser lidas.",
        ];
        LeftOutText = parts.OfType<string>().ToList() is { Count: > 0 } said ? string.Join(" ", said) : null;
        foreach (var name in new[] { nameof(Choices), nameof(HasChoices), nameof(LeftOutText) }) OnPropertyChanged(name);
        Tell(); // after the items: the list on the screen has just lost what it had chosen
    }

    /// <summary>What was compared from the detail of a version is what the two sides say afterwards.</summary>
    internal (CompareChoice Before, CompareChoice After)? WithCurrent(VersionRow row)
    {
        if (Choices.FirstOrDefault(c => c.Row?.IsSameAs(row) == true) is not { } before) return null;
        (_before, _after, _wasChosen) = (before, Choices[0], true);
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
        foreach (var name in new[] { nameof(Before), nameof(After), nameof(IsSame), nameof(IsBackwards), nameof(Note) }) OnPropertyChanged(name);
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
        Tell();
    }
}
