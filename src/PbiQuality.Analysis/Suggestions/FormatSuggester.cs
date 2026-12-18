using System.Globalization;
using PbiQuality.Analysis.Rules;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Suggestions;

/// <param name="Reason">pt-BR: where the suggestion comes from. Always shown with it.</param>
public sealed record FormatSuggestion(MeasureFormat Format, string Reason);

/// <summary>
/// Suggests a format only on strong evidence: a count, or a format somebody already chose for the column or measure
/// behind it. Never a currency from the model culture nor a percentage from DIVIDE (an average ticket divides too):
/// a wrong unit misleads whoever reads the report.
/// </summary>
public static class FormatSuggester
{
    private static readonly string[] Counts =
        ["COUNT", "COUNTA", "COUNTAX", "COUNTBLANK", "COUNTROWS", "COUNTX", "DISTINCTCOUNT", "DISTINCTCOUNTNOBLANK", "APPROXIMATEDISTINCTCOUNT"];

    private static readonly string[] Aggregations = ["SUM", "AVERAGE", "MIN", "MAX"];

    private static readonly string[] SuggestedTypes = ["Int64", "Double", "Decimal", "DateTime"];

    /// <summary>Null when the measure needs no format or nothing safe can be said about it.</summary>
    public static FormatSuggestion? Suggest(MeasureSnapshot measure, RuleContext context)
    {
        ArgumentNullException.ThrowIfNull(measure);
        ArgumentNullException.ThrowIfNull(context);

        // The type of a measure with error is not reliable; Variant may return text.
        if (!MeasureWithoutFormat.IsPending(measure) || measure.ErrorMessage is not null || !SuggestedTypes.Contains(measure.DataType)) return null;

        var dax = context.Dax(measure.Expression);
        if (dax.IsEmpty || !dax.IsWellFormed) return null;

        var suggestion = ForRange(dax, 0, dax.Tokens.Count, context.Index);
        return suggestion?.Format.IsDate == MeasureFormats.IsDate(measure.DataType) ? suggestion : null;
    }

    /// <summary>"* 100", "100 *" or "/ 0.01" in the DAX: a percentage format would multiply by 100 again.</summary>
    public static bool MultipliesBy100(DaxExpression dax)
    {
        ArgumentNullException.ThrowIfNull(dax);
        var t = dax.Tokens;
        for (var i = 1; i < t.Count; i++)
        {
            if (IsSymbol(t[i - 1], "*") && IsNumber(t[i], 100m)) return true;
            if (IsSymbol(t[i - 1], "/") && IsNumber(t[i], 0.01m)) return true;
            // "a / 100 * b" divides by 100.
            if (IsNumber(t[i - 1], 100m) && IsSymbol(t[i], "*") && !(i > 1 && IsSymbol(t[i - 2], "/"))) return true;
        }
        return false;
    }

    private static bool IsSymbol(DaxToken t, string symbol) => t.Kind == DaxTokenKind.Symbol && t.Text == symbol;

    private static bool IsNumber(DaxToken t, decimal value) =>
        t.Kind == DaxTokenKind.Number && decimal.TryParse(t.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n == value;

    private static FormatSuggestion? ForRange(DaxExpression dax, int start, int end, ModelIndex index)
    {
        if (SingleReference(dax, start, end) is { } reference)
        {
            // Alone, only a measure makes sense; 'table'[name] may be one too.
            return index.FindMeasure(reference.Name) is { FormatStringExpression: null } m && MeasureFormats.Find(m.FormatString) is { } f
                ? new FormatSuggestion(f, $"Mesmo formato de [{m.Name}].")
                : null;
        }

        // The whole expression must be one call: SUM ( a ) / SUM ( b ) says nothing about the unit.
        var call = dax.Calls.FirstOrDefault(c => c.NameIndex == start && c.Close == end - 1);
        if (call is null) return null;

        if (call.Is("CALCULATE") && call.Args.Count > 0) return ForRange(dax, call.Args[0].Start, call.Args[0].End, index);
        if (call.Is(Counts)) return new FormatSuggestion(MeasureFormats.WholeNumber, "A medida é uma contagem.");
        if (!call.Is(Aggregations) || call.Args.Count != 1) return null;

        var column = SingleReference(dax, call.Args[0].Start, call.Args[0].End) is { Table: not null } r ? index.FindColumn(r.Table, r.Name) : null;
        if (column is null || MeasureFormats.Find(column.FormatString) is not { } format) return null;

        // Power BI gives "0" to whole number columns by itself: there it is no choice of unit or of decimal places.
        var isDefault = format == MeasureFormats.PlainWholeNumber;
        if ((call.Is("AVERAGE") && (isDefault || format == MeasureFormats.WholeNumber)) || (call.Is("SUM") && isDefault))
        {
            if (column.DataType != "Int64") return null;
            return call.Is("AVERAGE")
                ? new FormatSuggestion(MeasureFormats.Decimal, $"Média de {column.Table}[{column.Name}], que é um número inteiro.")
                : new FormatSuggestion(MeasureFormats.WholeNumber, $"Soma de {column.Table}[{column.Name}], que é um número inteiro.");
        }
        return new FormatSuggestion(format, $"Mesmo formato da coluna {column.Table}[{column.Name}].");
    }

    /// <summary>The reference when the range is exactly [x], t[x] or 't'[x].</summary>
    private static DaxReference? SingleReference(DaxExpression dax, int start, int end)
    {
        if (end - start is < 1 or > 2) return null;
        var tokens = dax.Tokens.Skip(start).Take(end - start).ToList();
        if (tokens[^1].Kind != DaxTokenKind.BracketName) return null;
        if (tokens.Count == 2 && tokens[0].Kind is not (DaxTokenKind.Identifier or DaxTokenKind.QuotedName)) return null;
        return DaxReferences.Extract(tokens) is [{ Name: not null } only] ? only : null;
    }
}
