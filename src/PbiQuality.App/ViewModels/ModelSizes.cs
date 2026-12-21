using System.Globalization;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>The size of one object, or why there is none.</summary>
/// <param name="Bytes">Null when it has no size: a measure, or a table that is not kept in memory.</param>
/// <param name="Text">"12,4 MB", "não se aplica"…</param>
/// <param name="Share">Part of the whole model, from 0 to 1.</param>
/// <param name="IsMeasured">The text is a size, not a reason.</param>
public sealed record ObjectSize(long? Bytes, string Text, double Share = 0, bool IsMeasured = false)
{
    public static ObjectSize None { get; } = new(null, "—");

    /// <summary>"12,4 MB na memória do Power BI Desktop, 8,1% do modelo"; the reason when there is no size; empty for a measure.</summary>
    public string Detail => this == None ? ""
        : IsMeasured ? $"{Text} na memória do Power BI Desktop, {ModelSizes.Percent(Share)} do modelo" : $"Tamanho: {Text}";
}

/// <summary>What the sizes of the model mean for each table and column. Never part of the score, of the HTML report or of the history.</summary>
public sealed class ModelSizes(ModelSnapshot model, StorageSnapshot storage)
{
    private const double Megabyte = 1024 * 1024;
    private const double Smallest = 0.1; // even an almost empty text column takes 17 KB: an exact number would mislead
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly Dictionary<string, TableSnapshot> _tables =
        model.Tables.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    public ObjectSize OfTable(string table) => Of(table, storage.Find(table)?.Total);

    public ObjectSize OfColumn(string table, string column) => Of(table, storage.Find(table, column)?.Total);

    private ObjectSize Of(string table, long? bytes)
    {
        // Only measures: there is no data to load.
        if (_tables.GetValueOrDefault(table) is { Columns.Count: 0 }) return ObjectSize.None;
        // Its data stays in the source.
        if (_tables.GetValueOrDefault(table)?.StorageMode == "DirectQuery") return new(null, "não se aplica");
        if (bytes is not { } size) return ObjectSize.None;
        var share = storage.Total == 0 ? 0 : (double)size / storage.Total;
        return storage.Find(table) is { Rows: 0 } ? new(size, "sem dados carregados", share) : new(size, Format(size), share, IsMeasured: true);
    }

    /// <summary>One decimal place, in MB or GB.</summary>
    public static string Format(long bytes)
    {
        var mb = bytes / Megabyte;
        return mb < Smallest ? "< 0,1 MB"
            : Math.Round(mb, 1) < 1024 ? string.Create(PtBr, $"{mb:0.0} MB")
            : string.Create(PtBr, $"{mb / 1024:#,0.0} GB");
    }

    internal static string Percent(double share) => share < 0.001 ? "menos de 0,1%" : string.Create(PtBr, $"{share * 100:0.0}%");
}
