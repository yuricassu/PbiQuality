using PbiQuality.Analysis.Suggestions;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Analysis.Rules;

/// <summary>DOC002: visible measure without format (text measures need none).</summary>
public sealed class MeasureWithoutFormat : Rule
{
    public override RuleInfo Info { get; } = new(
        "DOC002", Categories.Documentation, Severity.Warning,
        "medida sem formato", "medidas sem formato",
        "Todas as medidas têm formato",
        "Sem formato, cada visual mostra o número de um jeito (casas decimais, sem separador de milhar ou de moeda).",
        "Selecione a medida e defina o formato em Ferramentas de medida › Formatação (moeda, porcentagem, número inteiro…).",
        Population: RulePopulation.VisibleNumericMeasures, NeedsDesktop: true);

    /// <summary>Text and true/false measures need no format.</summary>
    internal static bool IsTextOrBoolean(MeasureSnapshot m) => m.DataType is "String" or "Boolean";

    /// <summary>The measure needs a format and has none. Shared with the page that writes formats, so both show the same number.</summary>
    public static bool IsPending(MeasureSnapshot m) =>
        !m.IsHidden && m.FormatString is null && m.FormatStringExpression is null && !IsTextOrBoolean(m);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        ctx.Measures
            .Where(IsPending)
            .Select(m => Hit(Measure(m), "Formato não definido."));
}

/// <summary>DOC001: visible measure without description, or whose description only repeats its name or DAX.</summary>
public sealed class MeasureWithoutDescription : Rule
{
    public override RuleInfo Info { get; } = new(
        "DOC001", Categories.Documentation, Severity.Warning,
        "medida sem descrição útil", "medidas sem descrição útil",
        "Todas as medidas têm descrição",
        "A descrição aparece como dica no painel de campos e ajuda quem usa o modelo a escolher a medida certa.",
        "No painel Propriedades da medida, escreva em Descrição o que ela calcula e quando usar. Repetir o nome ou o DAX não ajuda quem lê.",
        Population: RulePopulation.VisibleMeasures,
        Revision: 2); // 1: an improvement, up to 1.4.0

    /// <summary>Why the measure needs a description, or null. Shared with the page that writes descriptions.</summary>
    public static string? PendingReason(MeasureSnapshot m) => m.IsHidden ? null : DescriptionText.Problem(m, m.Description);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        foreach (var m in ctx.Measures)
            if (PendingReason(m) is { } reason) yield return Hit(Measure(m), reason);
    }
}

/// <summary>DOC003: table with many visible measures where some sit outside any display folder.</summary>
public sealed class MeasuresWithoutFolder : Rule
{
    /// <summary>Below this, a flat list is still easy to scan.</summary>
    internal const int MinMeasures = 20;

    public override RuleInfo Info { get; } = new(
        "DOC003", Categories.Documentation, Severity.Info,
        "tabela com muitas medidas fora de pasta", "tabelas com muitas medidas fora de pasta",
        "Tabelas com muitas medidas estão organizadas em pastas",
        $"Em tabelas com mais de {MinMeasures} medidas, as que ficam fora de pasta se perdem no painel de campos.",
        "Agrupe as medidas em pastas, por assunto ou por tipo de cálculo. No Power BI Desktop, é a Pasta de exibição no painel Propriedades.",
        Kind: FindingKind.Improvement,
        Population: RulePopulation.TablesWithManyMeasures);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        foreach (var t in ctx.Index.Tables)
        {
            var visible = t.Measures.Where(m => !m.IsHidden).ToList();
            if (visible.Count <= MinMeasures) continue;
            var loose = visible.Where(m => string.IsNullOrWhiteSpace(m.DisplayFolder)).Select(m => m.Name).ToList();
            if (loose.Count > 0) yield return Hit(Table(t), $"{loose.Count} de {visible.Count} medidas sem pasta.") with { Members = loose };
        }
    }
}

/// <summary>DOC004: name with spaces at the start or the end, which look like typos and break typed references.</summary>
public sealed class NameWithOuterSpaces : Rule
{
    public override RuleInfo Info { get; } = new(
        "DOC004", Categories.Documentation, Severity.Info,
        "nome com espaço sobrando", "nomes com espaço sobrando",
        "Nenhum nome com espaço no começo ou no fim",
        "Um espaço invisível no começo ou no fim do nome faz duas medidas parecerem iguais e quebra referências digitadas à mão ('Vendas ' não é 'Vendas').",
        "Renomeie o objeto sem os espaços nas pontas. As referências no DAX são atualizadas pelo Power BI.",
        Population: RulePopulation.NamedObjects);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        foreach (var t in ctx.Index.Tables)
        {
            if (HasOuterSpace(t.Name)) yield return Hit(Table(t), Where(t.Name));
            foreach (var c in t.Columns.Where(c => HasOuterSpace(c.Name))) yield return Hit(Column(c), Where(c.Name));
            foreach (var m in t.Measures.Where(m => HasOuterSpace(m.Name))) yield return Hit(Measure(m), Where(m.Name));
        }
    }

    private static bool HasOuterSpace(string name) => name.Length > 0 && (char.IsWhiteSpace(name[0]) || char.IsWhiteSpace(name[^1]));

    private static string Where(string name) =>
        (char.IsWhiteSpace(name[0]), char.IsWhiteSpace(name[^1])) switch
        {
            (true, true) => "Espaço no começo e no fim do nome.",
            (true, false) => "Espaço no começo do nome.",
            _ => "Espaço no fim do nome.",
        };
}

/// <summary>USO001–USO003: translation of the usage analysis; the page "Não usados" has the full detail.</summary>
public sealed class NotUsedInReport(string id, string objectType, string singular, string plural, string ok, Severity severity = Severity.Warning) : Rule
{
    public override RuleInfo Info { get; } = new(
        id, Categories.Usage, severity,
        singular, plural, ok,
        "Objetos sem uso deixam o modelo maior e mais difícil de entender. Atenção: só contam os relatórios lidos; outros ligados ao mesmo modelo podem usar estes objetos.",
        "Confira na página Não usados e remova no Power BI Desktop o que de fato não for necessário.",
        NeedsReport: true,
        NeedsAllReports: true,
        Population: objectType switch
        {
            ObjectTypes.Column => RulePopulation.Columns,
            ObjectTypes.Measure => RulePopulation.Measures,
            ObjectTypes.Table => RulePopulation.Tables,
            _ => throw new ArgumentOutOfRangeException(nameof(objectType), objectType, "Object type without a population."),
        });

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        ctx.Usage!.Unused.Where(u => u.Object.ObjectType == objectType).Select(u => Hit(u.Object, u.Reason));
}

/// <summary>USO005: a visual uses a field the model no longer has: the visual is broken.</summary>
public sealed class MissingReportField : Rule
{
    public override RuleInfo Info { get; } = new(
        "USO005", Categories.Usage, Severity.Error,
        "campo do relatório que não existe no modelo", "campos do relatório que não existem no modelo",
        "Todos os campos usados no relatório existem no modelo",
        "O visual aponta para um campo renomeado ou removido e aparece quebrado. Se o arquivo não foi salvo depois da mudança, salve e leia de novo.",
        "Renomeie o campo de volta ou troque o campo nos visuais indicados.",
        NeedsReport: true,
        Population: RulePopulation.ReportFields);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        ctx.Usage!.MissingFields
            .GroupBy(f => f.Field)
            .Select(g => Hit(Target(g.Key), $"Usado em {Places(g.Select(f => f.Location).Distinct())}."));

    /// <summary>The first places of one report, or the first one of each report: none of them may be left out.</summary>
    private static string Places(IEnumerable<UsageLocation> locations)
    {
        var byReport = locations.GroupBy(l => l.Report).ToList();
        if (byReport is [{ Key: null } single]) return string.Join("; ", single.Select(l => l.Describe()).Distinct().Take(3));
        return string.Join("; ", byReport.Select(r =>
        {
            var places = r.Select(l => l.Describe()).Distinct().ToList();
            return places.Count == 1 ? places[0] : $"{places[0]} e mais {places.Count - 1}";
        }));
    }

    private static ObjectRef Target(FieldRef f) => new(
        f.Kind == FieldKind.Measure ? ObjectTypes.Measure : ObjectTypes.Column,
        f.IsUnresolved ? null : f.Table,
        f.Kind == FieldKind.HierarchyLevel && f.Level is not null ? $"{f.Name} › {f.Level}" : f.Name);
}

/// <summary>The single, hand-written list of rules (no reflection).</summary>
public static class RuleCatalog
{
    public static IReadOnlyList<IRule> All { get; } =
    [
        new MeasureWithError(),
        new MissingReportField(),
        new CrowdedPage(),
        new CalculatedColumnAsMeasure(),
        new IfErrorUsed(),
        new AmbiguousReference(),
        new FilterWholeTable(),
        new UnusedVariable(),
        new DivisionOperator(),
        new IteratorOverSingleColumn(),
        new CalculateWithoutFilter(),
        new DuplicateMeasures(),
        new AutoDateTime(),
        new TimeIntelligenceWithoutDateTable(),
        new BidirectionalRelationship(),
        new ManyToManyRelationship(),
        new InactiveRelationshipNotUsed(),
        new VisibleForeignKey(),
        new KeyColumnSummarized(),
        new ColumnWithMeasureVisible(),
        new TableWithoutRelationship(),
        new SecretInQuery(),
        new DynamicWebAddress(),
        new LocalFileInQuery(),
        new LocalPathParameter(),
        new UnusedQuery(),
        new MeasureWithoutFormat(),
        new MeasureWithoutDescription(),
        new TableWithoutDescription(),
        new ColumnWithoutDescription(),
        new MeasuresWithoutFolder(),
        new NameWithOuterSpaces(),
        new NotUsedInReport("USO001", ObjectTypes.Column, "coluna não usada nos relatórios lidos", "colunas não usadas nos relatórios lidos", "Todas as colunas são usadas nos relatórios lidos"),
        new NotUsedInReport("USO002", ObjectTypes.Measure, "medida não usada nos relatórios lidos", "medidas não usadas nos relatórios lidos", "Todas as medidas são usadas nos relatórios lidos",
            Severity.Info), // a measure takes no memory and often serves other (thin) reports
        new NotUsedInReport("USO003", ObjectTypes.Table, "tabela não usada nos relatórios lidos", "tabelas não usadas nos relatórios lidos", "Todas as tabelas são usadas nos relatórios lidos"),
    ];
}
