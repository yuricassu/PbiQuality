using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>pt-BR labels for model metadata values.</summary>
public static class Display
{
    public static string TableKind(TableKind kind) => kind switch
    {
        Core.Model.TableKind.Query => "Consulta",
        Core.Model.TableKind.Calculated => "Calculada",
        Core.Model.TableKind.CalculationGroup => "Grupo de cálculo",
        Core.Model.TableKind.FieldParameter => "Parâmetro de campo",
        Core.Model.TableKind.AutoDate => "Data automática",
        _ => kind.ToString(),
    };

    public static string StorageMode(string? mode) => mode switch
    {
        null => "",
        "Import" => "Importação",
        "DirectQuery" => "DirectQuery",
        "Dual" => "Dual",
        "Push" => "Push",
        _ => mode,
    };

    public static string DataType(string type) => type switch
    {
        "String" => "Texto",
        "Int64" => "Número inteiro",
        "Double" => "Número decimal",
        "Decimal" => "Decimal fixo",
        "DateTime" => "Data/hora",
        "Boolean" => "Verdadeiro/falso",
        "Binary" => "Binário",
        "Variant" => "Variante",
        _ => type,
    };

    public static string SummarizeBy(string value) => value switch
    {
        "Default" => "Padrão",
        "None" => "Não resumir",
        "Sum" => "Soma",
        "Count" => "Contagem",
        "Average" => "Média",
        "Min" => "Mínimo",
        "Max" => "Máximo",
        "DistinctCount" => "Contagem distinta",
        _ => value,
    };

    public static string ColumnKind(ColumnKind kind) => kind switch
    {
        Core.Model.ColumnKind.Calculated => "Calculada",
        Core.Model.ColumnKind.CalculatedTableColumn => "De tabela calculada",
        _ => "Dados",
    };

    public static string Cardinality(RelationshipSnapshot r) =>
        $"{End(r.FromCardinality)} : {End(r.ToCardinality)}";

    public static string Direction(string crossFilter) => crossFilter switch
    {
        "OneDirection" => "Única",
        "BothDirections" => "Ambas",
        "Automatic" => "Automática",
        _ => crossFilter,
    };

    /// <summary>DAX as stored often starts with a line break; drop leading/trailing blank lines only.</summary>
    public static string Dax(string? expression) =>
        (expression ?? "").Trim('\r', '\n').TrimEnd();

    private static string End(string cardinality) => cardinality == "Many" ? "*" : "1";
}
