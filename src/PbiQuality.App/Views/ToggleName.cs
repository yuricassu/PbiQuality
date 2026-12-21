using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace PbiQuality.App.Views;

/// <summary>
/// The button that opens a WPF-UI card or the navigation pane sits inside the control template and has no name:
/// a screen reader says only "button". This attached property names that inner button.
/// </summary>
public static class ToggleName
{
    // Names in the WPF-UI templates of CardExpander and NavigationView; ToggleNameTests fails if an update changes them.
    private static readonly string[] Parts = ["ExpanderToggleButton", "PART_ToggleButton"];

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(ToggleName), new PropertyMetadata("", OnTextChanged));

    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Control control) return;
        control.Loaded -= OnLoaded;
        control.Loaded += OnLoaded;
        if (control.IsLoaded) Apply(control); // the first text can arrive with the page already open
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Apply((Control)sender);

    private static void Apply(Control control)
    {
        control.ApplyTemplate(); // a collapsed control has no template yet
        foreach (var part in Parts)
            if (control.Template?.FindName(part, control) is ButtonBase button)
                button.SetBinding(AutomationProperties.NameProperty, new Binding { Source = control, Path = new PropertyPath(TextProperty) });
    }
}
