using System.Collections.Specialized;
using System.Windows.Controls;

namespace PbiQuality.App.Views.Controls;

/// <summary>Keeps a "select all" box and the selection of a list saying the same. The list is virtualized, so this cannot be a binding.</summary>
internal sealed class SelectAllBox
{
    private readonly CheckBox _box;
    private readonly ListView _list;
    private bool _updating;

    /// <param name="selected">Told of each change of the selection.</param>
    public SelectAllBox(CheckBox box, ListView list, Action selected)
    {
        (_box, _list) = (box, list);
        list.SelectionChanged += (_, _) =>
        {
            selected();
            Update();
        };
        ((INotifyCollectionChanged)list.Items).CollectionChanged += (_, _) => Update();
        // Checked and Unchecked rather than Click: a screen reader toggles the box without clicking it.
        box.Checked += (_, _) => Toggle();
        box.Unchecked += (_, _) => Toggle();
    }

    private void Toggle()
    {
        if (_updating) return;
        if (_list.SelectedItems.Count == _list.Items.Count) _list.UnselectAll();
        else _list.SelectAll();
        Update();
    }

    private void Update()
    {
        _updating = true;
        _box.IsChecked = _list.SelectedItems.Count == 0 ? false : _list.SelectedItems.Count == _list.Items.Count ? true : null;
        _updating = false;
    }
}
