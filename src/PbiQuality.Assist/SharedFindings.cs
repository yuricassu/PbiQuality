using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Assist;

/// <summary>
/// What of a finding may go to Claude. The detail of a rule is free text, and some have what never goes: the message of the engine, a step of a query, a number of
/// rows, the title of a visual. So a rule is only told in its own words when it is in the list, and a new one says nothing until someone decides.
/// </summary>
internal sealed class SharedFindings(ModelSnapshot model, UsageAnalysis? usage)
{
    /// <summary>Their details have only names of the model, DAX of measures, counts of objects and fixed texts.</summary>
    internal static readonly HashSet<string> AsTheyAre =
    [
        "DAX001", "DAX002", "DAX003", "DAX005", "DAX007", "DAX009", "DAX011",
        "MOD001", "MOD002", "MOD003", "MOD004", "MOD006", "MOD007", "MOD008", "MOD009", "MOD010",
        "DOC001", "DOC002", "DOC003", "DOC004", "DOC005", "DOC006",
        "USO001", "USO002", "USO003", "USO006",
    ];

    /// <summary>Said here in other words, or not at all.</summary>
    internal static readonly HashSet<string> InOtherWords = ["DAX004", "DAX008", "MOD011", "USO005", "PQ001", "PQ002", "PQ003", "PQ004", "PQ005"];

    /// <summary>The rules whose lists and DAX were looked at: names of measures, types of visual, and the DAX of a measure. Of the others, none goes.</summary>
    private static readonly HashSet<string> WithMembers = ["DAX011", "DOC003", "MOD008"], WithVisualTypes = ["USO006"], WithDax = ["DAX011"];

    private readonly ReportLabels _labels = new(usage);

    /// <summary>Of a rule that nobody looked at, only that it found something.</summary>
    public SharedFinding Share(Finding f)
    {
        if (!AsTheyAre.Contains(f.RuleId) && !InOtherWords.Contains(f.RuleId)) return new(f.RuleId, null, null, null, null, null, null, null);
        return new(f.RuleId, f.Target?.ObjectType.ToLowerInvariant(), f.Target?.Table, NameOf(f.Target), DetailOf(f),
            WithMembers.Contains(f.RuleId) ? f.Members : null, WithVisualTypes.Contains(f.RuleId) ? f.Breakdown : null, WithDax.Contains(f.RuleId) ? f.Dax : null);
    }

    public string? DetailOf(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.RuleId switch
        {
            "DAX008" => "O Power BI diz que a medida tem um erro. A mensagem dele não é enviada.",
            // The name of the variable is a piece of the DAX of the table, which may have typed data.
            "DAX004" => finding.Target?.ObjectType == ObjectTypes.Table ? "Está no DAX da tabela, que não é enviado." : finding.Detail,
            "MOD011" => "A coluna só é somada por medidas.", // without the number of rows
            "USO005" => PagesWith(finding.Target),
            _ when finding.Target is { ObjectType: ObjectTypes.Query } query => NameOf(query) is null ? "O nome desta consulta não é enviado." : null,
            _ => AsTheyAre.Contains(finding.RuleId) ? finding.Detail : null,
        };
    }

    /// <summary>Null for a query that loads no table: its name is only in Power Query, which is not read by Claude.</summary>
    public string? NameOf(ObjectRef? target) =>
        target is not { ObjectType: ObjectTypes.Query } ? target?.Name
            : model.Tables.Any(t => t.Name == target.Name) ? target.Name : null; // with the same case: "VENDAS" may be another query, that loads nothing

    /// <summary>For a sentence: "[Margem]", "Vendas[Valor]".</summary>
    public string DisplayOf(Finding finding) =>
        finding.Target is { ObjectType: ObjectTypes.Query } ? NameOf(finding.Target) ?? "uma consulta" : Observations.Display(finding.Target);

    /// <summary>The pages where a field that the model lacks is. The rule says the titles of the visuals too, which are free text.</summary>
    private string? PagesWith(ObjectRef? target)
    {
        if (target is null || usage is null) return null;
        var pages = usage.MissingFields.Where(m => IsThis(m.Field)).Select(m => _labels.PageOf(m.Location)).OfType<string>().Distinct().ToList();
        return pages.Count switch
        {
            0 => "Usado no relatório, fora das páginas.",
            1 => $"Usado na página {pages[0]}.",
            <= 5 => $"Usado nas páginas {string.Join(", ", pages)}.",
            _ => $"Usado nas páginas {string.Join(", ", pages.Take(5))} e mais {pages.Count - 5}.",
        };

        bool IsThis(FieldRef field) => field.Table == (target.Table ?? FieldRef.UnknownTable)
            && target.Name == (field is { Kind: FieldKind.HierarchyLevel, Level: not null } ? $"{field.Name} › {field.Level}" : field.Name);
    }
}
