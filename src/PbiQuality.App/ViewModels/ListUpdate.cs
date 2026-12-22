using System.Collections.ObjectModel;

namespace PbiQuality.App.ViewModels;

internal static class ListUpdate
{
    /// <summary>Adds and removes only what changed, so the list on screen keeps its selection and scroll position. Both keep one same order.</summary>
    public static void Apply<T>(ObservableCollection<T> shown, IReadOnlyList<T> target) where T : class
    {
        var keep = target.ToHashSet();
        for (var i = shown.Count - 1; i >= 0; i--)
            if (!keep.Contains(shown[i])) shown.RemoveAt(i);
        for (var i = 0; i < target.Count; i++)
            if (i >= shown.Count || shown[i] != target[i]) shown.Insert(i, target[i]);
    }
}
