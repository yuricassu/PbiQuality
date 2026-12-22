using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Suggestions;

/// <summary>One choice of the closed list of formats.</summary>
/// <param name="Name">pt-BR, shown in the list.</param>
/// <param name="FormatString">Exactly what is written to the model: "," is always the thousands separator and "." the decimal one.</param>
/// <param name="Example">Fixed pt-BR sample, never a value of the model: show it labelled "Exemplo".</param>
/// <param name="Warning">Optional pt-BR caution to show next to the choice.</param>
public sealed record MeasureFormat(string Name, string FormatString, string Example, bool IsDate = false, string? Warning = null)
{
    public bool IsPercentage => FormatString.Contains('%');

    /// <summary>For screen readers (pt-BR).</summary>
    public string AccessibleName => Name + (Example.Length == 0 ? "" : $", exemplo {Example}") + (Warning is null ? "" : $". {Warning}");
}

/// <summary>The formats the tool offers, all seen working in a table of the report. A text typed by the user goes through <see cref="CustomFormat"/>.</summary>
public static class MeasureFormats
{
    internal const string PercentWarning = "Multiplica o valor por 100: 0,5 aparece como 50%.";

    public static MeasureFormat WholeNumber { get; } = new("Número inteiro", "#,0", "1.235");
    public static MeasureFormat Decimal { get; } = new("Número com 2 casas", "#,0.00", "1.234,50");
    public static MeasureFormat PlainWholeNumber { get; } = new("Inteiro sem separador (ano, código)", "0", "2026");

    public static IReadOnlyList<MeasureFormat> All { get; } =
    [
        WholeNumber,
        Decimal,
        new("Número com 1 casa", "#,0.0", "1.234,5"),
        PlainWholeNumber,
        Currency("Moeda (R$)", "R$", "#,0.00", "R$ 1.234,50"),
        Currency("Moeda (R$), sem centavos", "R$", "#,0", "R$ 1.235"),
        new("Moeda (R$), negativo entre parênteses", "\"R$\"\\ #,0.00;(\"R$\"\\ #,0.00);\"R$\"\\ #,0.00", "(R$ 1.234,50)"),
        Currency("Moeda (US$)", "US$", "#,0.00", "US$ 1.234,50"),
        Currency("Moeda (€)", "€", "#,0.00", "€ 1.234,50"),
        new("Porcentagem com 2 casas", "0.00%;-0.00%;0.00%", "12,50%", Warning: PercentWarning),
        new("Porcentagem com 1 casa", "0.0%;-0.0%;0.0%", "12,5%", Warning: PercentWarning),
        new("Porcentagem sem casas", "0%;-0%;0%", "13%", Warning: PercentWarning),
        new("Variação com sinal", "+0.0%;-0.0%;0.0%", "+12,5%", Warning: PercentWarning),
        new("Data", "Short Date", "18/12/2026", IsDate: true),
        new("Data e hora", "General Date", "18/12/2026 14:30:00", IsDate: true),
        new("Data, hora e minuto", "dd/MM/yyyy HH:mm", "18/12/2026 14:30", IsDate: true),
        new("Mês e ano", "MMM/yyyy", "dez/2026", IsDate: true),
    ];

    /// <summary>Date formats for date measures, number formats for the others.</summary>
    public static IReadOnlyList<MeasureFormat> For(MeasureSnapshot measure)
    {
        ArgumentNullException.ThrowIfNull(measure);
        return All.Where(f => f.IsDate == IsDate(measure.DataType)).ToList();
    }

    public static MeasureFormat? Find(string? formatString) =>
        All.FirstOrDefault(f => string.Equals(f.FormatString, formatString, StringComparison.Ordinal));

    /// <summary>The format of the list, or the one typed by the user when it can be written. Null for anything else.</summary>
    public static MeasureFormat? Resolve(string? formatString) =>
        Find(formatString) ?? (CustomFormat.Check(formatString) is { IsValid: true } check
            ? new($"Formato próprio {formatString!.Trim()}", formatString.Trim(), check.Example!.Positive, Warning: check.Warning)
            : null);

    public static bool IsDate(string? dataType) => dataType == "DateTime";

    private static MeasureFormat Currency(string name, string symbol, string number, string example)
    {
        var positive = $"\"{symbol}\"\\ {number}";
        return new(name, $"{positive};-{positive};{positive}", example);
    }
}
