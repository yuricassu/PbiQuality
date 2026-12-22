namespace PbiQuality.Core;

/// <summary>
/// The folder of a measure is only a text: "\" opens a level and ";" puts the measure in two folders. Power BI takes the
/// spaces around each level away by itself and does not tell "Vendas" from "vendas".
/// </summary>
public static class DisplayFolder
{
    /// <summary>The text as the model keeps it. What is written must already be like this, or it would come back as another one.</summary>
    public static string Clean(string? value) => string.Join(';', All(value));

    /// <summary>Each folder of the measure: usually none or one.</summary>
    public static IReadOnlyList<string> All(string? value) => (value ?? "").Split(';')
        .Select(folder => string.Join('\\', folder.Split('\\', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
        .Where(folder => folder.Length > 0).ToList();

    /// <summary>The folder itself or a level inside it: "Vendas" holds "Vendas\YTD", not "Vendas Online".</summary>
    public static bool Holds(string folder, string inner) =>
        inner.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (inner.Length == folder.Length || inner[folder.Length] == '\\');

    /// <summary>The value with one folder under another name; what is inside goes along and the other folder of the measure stays.</summary>
    public static string Rename(string? value, string from, string to) =>
        string.Join(';', All(value).Select(f => Holds(from, f) ? to + f[from.Length..] : f).Distinct(StringComparer.OrdinalIgnoreCase));
}
