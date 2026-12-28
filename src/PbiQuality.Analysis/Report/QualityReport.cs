using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Report;

/// <param name="FileName">Power BI file name without folder ("Vendas"), shown in the title.</param>
/// <param name="GeneratedAt">Local time; the HTML never reads the clock itself, so its output is deterministic.</param>
public sealed record ReportMetadata(string FileName, DateTime GeneratedAt, string ToolVersion);

/// <summary>The report layout that was read; null in <see cref="QualityReport.Layout"/> when visuals were not analysed.</summary>
/// <param name="FieldUses">Fields the visuals, filters and bookmarks use; 0 means nothing could show a column or measure as used.</param>
public sealed record LayoutSummary(string Path, string Format, DateTime SavedAt, int Pages, int Visuals, int FieldUses, int UnreadableParts, int MissingFields)
{
    /// <summary>
    /// Each report that was read, when the list of the user has more than one: then <c>Path</c>, <c>Format</c> and <c>SavedAt</c>
    /// are only about the first, and the counts are about all of them. Empty with a single report.
    /// </summary>
    public IReadOnlyList<LayoutReport> Reports { get; init; } = [];

    /// <summary>Names of the reports of the list that could not be read: the usage has no score because of them.</summary>
    public IReadOnlyList<string> NotRead { get; init; } = [];
}

/// <param name="Name">Never the path: the HTML file is sent to other people.</param>
public sealed record LayoutReport(string Name, string Format, DateTime SavedAt, int Pages, int Visuals);

/// <summary>
/// Everything the HTML report shows, already decided and ordered. The HTML writer gets only this (never the model
/// snapshot), so no expression or security filter leaks into the file by accident.
/// </summary>
/// <param name="Problems">Problem rules with findings, most severe first, then by category.</param>
/// <param name="Improvements">Improvement rules with findings.</param>
/// <param name="GoodPoints">"Ok" texts of rules that found nothing, only in evaluated categories.</param>
/// <param name="RulesEvaluated">Rules that ran (excludes failures and rules that need the report when it was not read).</param>
/// <param name="RulesTotal">Rules in the catalog.</param>
/// <param name="MeasuresToFormat">Measures the formatter would change (shown as one line, not as before/after).</param>
public sealed record QualityReport(
    ReportMetadata Meta,
    ModelOverview Overview,
    LayoutSummary? Layout,
    QualityScore Score,
    IReadOnlyList<RuleSummary> Problems,
    IReadOnlyList<RuleSummary> Improvements,
    IReadOnlyList<string> GoodPoints,
    IReadOnlyList<RuleFailure> Failures,
    int RulesEvaluated,
    int RulesTotal,
    int MeasuresToFormat)
{
    /// <summary>Rules without findings that had nothing to examine in this model: neither good points nor problems.</summary>
    public int RulesNotApplicable { get; init; }

    /// <summary>Rules whose population count failed: not praised, listed in the observations.</summary>
    public IReadOnlyList<RuleFailure> Uncounted { get; init; } = [];

    /// <summary>Findings the user accepted, with the reason, in evaluated categories. They are in no other list and not in the score.</summary>
    public IReadOnlyList<IgnoredHit> Ignored { get; init; } = [];

    /// <summary>The score as if nothing had been ignored; null when <see cref="Ignored"/> is empty.</summary>
    public QualityScore? ScoreWithIgnored { get; init; }

    /// <summary>What has a useful description; null when the model has nothing to describe.</summary>
    public MetadataCoverage? Coverage { get; init; }

    /// <summary>What could not be looked at because the model was read from project files; null for a model open in the Desktop.</summary>
    public WithoutDesktop? WithoutDesktop { get; init; }

    /// <summary>The Power Query queries; null when they were not read.</summary>
    public QuerySummary? Queries { get; init; }

    /// <summary>Rules that found nothing, but could not look at every column or query (<see cref="RuleRun.PartlyEvaluated"/>).</summary>
    public int RulesPartlyClean { get; init; }

    /// <summary>Rules whose findings were all ignored: neither problems nor good points.</summary>
    public int RulesOnlyIgnored { get; init; }
}


/// <summary>pt-BR names shared by the app and the HTML report.</summary>
public static class Labels
{
    public static string Category(string code) => code switch
    {
        Categories.Usage => "Uso no relatório",
        Categories.Dax => "DAX",
        Categories.Model => "Modelo",
        Categories.Documentation => "Documentação",
        _ => code,
    };

    /// <summary>Where a query gets its data from.</summary>
    public static string QuerySource(QuerySourceKind kind) => kind switch
    {
        QuerySourceKind.Csv => "CSV ou texto",
        QuerySourceKind.Json => "JSON",
        QuerySourceKind.Xml => "XML",
        QuerySourceKind.Pdf => "PDF",
        QuerySourceKind.File => "Arquivo",
        QuerySourceKind.Folder => "Pasta",
        QuerySourceKind.SqlServer => "SQL Server",
        QuerySourceKind.MySql => "MySQL",
        QuerySourceKind.PostgreSql => "PostgreSQL",
        QuerySourceKind.Odbc => "ODBC",
        QuerySourceKind.OleDb => "OLE DB",
        QuerySourceKind.AnalysisServices => "Analysis Services",
        QuerySourceKind.Dataflow => "Fluxo de dados",
        QuerySourceKind.BigQuery => "Google BigQuery",
        QuerySourceKind.AzureStorage => "Armazenamento do Azure",
        QuerySourceKind.Typed => "Dados digitados",
        _ => kind.ToString(), // Excel, Web, SharePoint… are the same in pt-BR
    };

    public static string Severity(Core.Severity severity) => severity switch
    {
        Core.Severity.Error => "Crítico",
        Core.Severity.Warning => "Atenção",
        _ => "Leve",
    };

    /// <summary>What a rule is called everywhere: Crítico, Atenção, Leve (takes a little off) or Melhoria (never does).</summary>
    public static string Group(FindingKind kind, Core.Severity severity) => kind == FindingKind.Improvement ? "Melhoria" : Severity(severity);

    /// <summary>Order of <see cref="Group"/>, most serious highest: Crítico 3, Atenção 2, Leve 1, Melhoria 0.</summary>
    public static int GroupRank(FindingKind kind, Core.Severity severity) => kind == FindingKind.Improvement ? 0 : severity switch
    {
        Core.Severity.Error => 3,
        Core.Severity.Warning => 2,
        _ => 1,
    };

    /// <summary>
    /// "3 achados ignorados não entram na nota. Com eles, ela seria 71.": the app and the HTML say the same. Null when
    /// nothing was ignored.
    /// </summary>
    public static string? IgnoredNote(int count, int? score, int? withIgnored)
    {
        if (count == 0) return null;
        var text = count == 1 ? "1 achado ignorado não entra na nota." : $"{count} achados ignorados não entram na nota.";
        if (score is null || withIgnored is null) return text;
        return $"{text} {(count == 1 ? "Com ele" : "Com eles")}, ela seria {(score == withIgnored ? "a mesma" : withIgnored)}.";
    }

    /// <summary>"3 regras não se aplicam a este modelo": rules without findings that had nothing to examine.</summary>
    public static string NotApplicable(int count) => count == 1
        ? "1 regra não se aplica a este modelo"
        : $"{count} regras não se aplicam a este modelo";

    /// <summary>Layout format as read by ReportLayout (<see cref="LayoutSummary.Format"/>) in words.</summary>
    public static string LayoutFormat(string format) => format switch
    {
        "PbixLegacy" => ".pbix (layout antigo)",
        "PbixPbir" => ".pbix (PBIR)",
        "PbipLegacy" => "pasta PBIP (layout antigo)",
        "PbipPbir" => "pasta PBIP (PBIR)",
        _ => format,
    };

    public static string Band(ScoreBand band) => band switch
    {
        ScoreBand.Excellent => "Excelente",
        ScoreBand.Good => "Bom",
        ScoreBand.NeedsAttention => "Precisa de atenção",
        _ => "Insuficiente",
    };
}
