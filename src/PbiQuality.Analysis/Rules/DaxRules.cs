using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Rules;

/// <summary>Where DAX that a person wrote lives, with the object to point at.</summary>
internal static class DaxSources
{
    /// <summary>Measures (and their KPI / format / detail rows) and calculation items.</summary>
    public static IEnumerable<(ObjectRef Target, string Table, string? Dax)> MeasureLike(RuleContext ctx)
    {
        foreach (var t in ctx.Model.UserTables())
        {
            foreach (var m in t.Measures)
            {
                var target = new ObjectRef(Usage.ObjectTypes.Measure, t.Name, m.Name);
                yield return (target, t.Name, m.Expression);
                yield return (target, t.Name, m.FormatStringExpression);
                yield return (target, t.Name, m.DetailRowsExpression);
                yield return (target, t.Name, m.KpiTargetExpression);
                yield return (target, t.Name, m.KpiStatusExpression);
                yield return (target, t.Name, m.KpiTrendExpression);
            }
            foreach (var i in t.CalculationItems)
            {
                var target = new ObjectRef(Usage.ObjectTypes.CalculationItem, t.Name, i.Name);
                yield return (target, t.Name, i.Expression);
                yield return (target, t.Name, i.FormatStringExpression);
            }
        }
    }

    /// <summary>Everything above plus calculated columns and calculated tables.</summary>
    public static IEnumerable<(ObjectRef Target, string Table, string? Dax)> All(RuleContext ctx)
    {
        foreach (var x in MeasureLike(ctx)) yield return x;
        foreach (var t in ctx.Model.UserTables())
        {
            if (t.Expression is not null) yield return (new ObjectRef(Usage.ObjectTypes.Table, null, t.Name), t.Name, t.Expression);
            foreach (var c in t.Columns.Where(c => c.Expression is not null))
                yield return (new ObjectRef(Usage.ObjectTypes.Column, t.Name, c.Name), t.Name, c.Expression);
        }
    }

    /// <summary>Reports each object at most once per rule, even when several of its expressions match.</summary>
    public static IEnumerable<T> OncePerTarget<T>(IEnumerable<(ObjectRef Target, T Value)> hits)
    {
        var seen = new HashSet<ObjectRef>();
        foreach (var (target, value) in hits)
            if (seen.Add(target)) yield return value;
    }
}

/// <summary>DAX008: the engine reports an error for the measure.</summary>
public sealed class MeasureWithError : Rule
{
    public override RuleInfo Info { get; } = new(
        "DAX008", Categories.Dax, Severity.Error,
        "medida com erro", "medidas com erro",
        "Nenhuma medida com erro",
        "O Power BI não consegue calcular a medida: todo visual que a usa mostra erro.",
        "Abra a medida no Power BI Desktop e corrija o erro indicado.",
        Population: RulePopulation.Measures, NeedsDesktop: true);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        ctx.Measures.Where(m => m.ErrorMessage is not null).Select(m => Hit(Measure(m), m.ErrorMessage!));
}

/// <summary>DAX003: IFERROR / ISERROR hide errors and are slow.</summary>
public sealed class IfErrorUsed : Rule
{
    public override RuleInfo Info { get; } = new(
        "DAX003", Categories.Dax, Severity.Warning,
        "objeto usa IFERROR ou ISERROR", "objetos usam IFERROR ou ISERROR",
        "Nenhum uso de IFERROR ou ISERROR",
        "IFERROR e ISERROR escondem erros reais e impedem otimizações do motor, deixando a medida mais lenta.",
        "Trate o caso esperado explicitamente: DIVIDE para divisão, IF para testar a condição antes.",
        "DIVIDE ( [Vendas], [Meta] )   -- em vez de IFERROR ( [Vendas] / [Meta], 0 )",
        Population: RulePopulation.DaxObjects);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        DaxSources.OncePerTarget(
            from s in DaxSources.All(ctx)
            let calls = ctx.Dax(s.Dax).CallsTo("IFERROR", "ISERROR").Select(c => c.Name.ToUpperInvariant()).Distinct().ToList()
            where calls.Count > 0
            select (s.Target, Hit(s.Target, $"Usa {string.Join(" e ", calls)}.")));
}

/// <summary>DAX004: a variable is declared and never used.</summary>
public sealed class UnusedVariable : Rule
{
    public override RuleInfo Info { get; } = new(
        "DAX004", Categories.Dax, Severity.Info,
        "objeto com variável não usada", "objetos com variável não usada",
        "Nenhuma variável declarada sem uso",
        "Variável sem uso deixa o código mais difícil de ler e pode indicar um cálculo esquecido.",
        "Remova a variável ou use-a no RETURN.",
        Population: RulePopulation.DaxObjectsWithVariables);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        DaxSources.OncePerTarget(
            from s in DaxSources.All(ctx)
            let unused = Unused(ctx.Dax(s.Dax))
            where unused.Count > 0
            select (s.Target, Hit(s.Target, $"Variável sem uso: {string.Join(", ", unused)}.")));

    /// <summary>
    /// A name declared with VAR that never appears again as an identifier. Shadowed names count as used
    /// when any declaration is used (a missed finding is better than a false one).
    /// </summary>
    internal static IReadOnlyList<string> Unused(DaxExpression dax)
    {
        var tokens = dax.Tokens;
        var declared = new List<string>();
        var uses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind != DaxTokenKind.Identifier) continue;
            var afterVar = i > 0 && tokens[i - 1].Kind == DaxTokenKind.Identifier
                                 && tokens[i - 1].Value.Equals("VAR", StringComparison.OrdinalIgnoreCase);
            if (afterVar) declared.Add(tokens[i].Value);
            else uses[tokens[i].Value] = uses.GetValueOrDefault(tokens[i].Value) + 1;
        }

        return declared.Distinct(StringComparer.OrdinalIgnoreCase).Where(v => uses.GetValueOrDefault(v) == 0).ToList();
    }
}

/// <summary>DAX005: column without table name, or measure with table name, in measure-like DAX.</summary>
public sealed class AmbiguousReference : Rule
{
    public override RuleInfo Info { get; } = new(
        "DAX005", Categories.Dax, Severity.Warning,
        "medida com referência ambígua", "medidas com referências ambíguas",
        "Colunas sempre com tabela e medidas sem tabela",
        "Na convenção do DAX, coluna leva o nome da tabela e medida não. Assim quem lê sabe na hora o que é cálculo e o que é dado, e renomear uma medida não confunde com uma coluna.",
        "Escreva colunas como Tabela[Coluna] e medidas como [Medida].",
        "SUM ( vendas[valor] )   -- coluna com tabela\n[soma_venda]           -- medida sem tabela",
        Population: RulePopulation.MeasureLikeWithReferences);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        DaxSources.OncePerTarget(
            from s in DaxSources.MeasureLike(ctx)
            let problems = Problems(ctx, ctx.Dax(s.Dax))
            where problems.Count > 0
            select (s.Target, Hit(s.Target, string.Join(" ", problems))));

    private static List<string> Problems(RuleContext ctx, DaxExpression dax)
    {
        var problems = new List<string>();
        var created = CreatedNames(dax);

        foreach (var r in dax.References)
        {
            switch (r.Kind)
            {
                // [x] that is no measure but is a real column (virtual columns match nothing or were created above).
                case DaxReferenceKind.Unqualified when ctx.Index.FindMeasure(r.Name) is null && !created.Contains(r.Name!):
                    var columns = ctx.Index.Tables.Select(t => ctx.Index.FindColumn(t.Name, r.Name)).OfType<ColumnSnapshot>().ToList();
                    if (columns.Count == 1) Add(problems, $"[{r.Name}] é coluna: escreva {Quote(columns[0].Table)}[{columns[0].Name}].");
                    else if (columns.Count > 1) Add(problems, $"[{r.Name}] é coluna: escreva com o nome da tabela.");
                    break;

                // 'T'[x] where x is a measure and not a column of T.
                case DaxReferenceKind.Qualified when ctx.Index.FindTable(r.Table) is not null
                                                     && ctx.Index.FindColumn(r.Table, r.Name) is null
                                                     && ctx.Index.FindMeasure(r.Name) is not null:
                    Add(problems, $"{Quote(r.Table!)}[{r.Name}] é medida: escreva [{r.Name}].");
                    break;
            }
        }
        return problems;
    }

    /// <summary>The expression refers to a measure or column of the model, well or badly written: what the rule judges.
    /// A virtual column, a name that does not exist or a table alone is none of its business.</summary>
    internal static bool HasReferences(RuleContext ctx, DaxExpression dax)
    {
        var created = CreatedNames(dax);
        return dax.References.Any(r => r.Kind switch
        {
            DaxReferenceKind.Unqualified => ctx.Index.FindMeasure(r.Name) is not null
                || (!created.Contains(r.Name!) && ctx.Index.Tables.Any(t => ctx.Index.FindColumn(t.Name, r.Name) is not null)),
            DaxReferenceKind.Qualified => ctx.Index.FindTable(r.Table) is not null
                && (ctx.Index.FindColumn(r.Table, r.Name) is not null || ctx.Index.FindMeasure(r.Name) is not null),
            _ => false,
        });
    }

    /// <summary>[x] that is a real column of some table, and neither a measure nor a virtual column.</summary>
    internal static bool HasColumnWithoutTable(RuleContext ctx, DaxExpression dax)
    {
        var created = CreatedNames(dax);
        return dax.References.Any(r => r.Kind == DaxReferenceKind.Unqualified && ctx.Index.FindMeasure(r.Name) is null && !created.Contains(r.Name!)
            && ctx.Index.Tables.Any(t => ctx.Index.FindColumn(t.Name, r.Name) is not null));
    }

    /// <summary>Names created as text (ADDCOLUMNS, SELECTCOLUMNS, SUMMARIZE, GROUPBY, ROW): virtual columns,
    /// even when a real column has the same name.</summary>
    private static HashSet<string> CreatedNames(DaxExpression dax) =>
        dax.Tokens.Where(t => t.Kind == DaxTokenKind.String).Select(t => t.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static void Add(List<string> list, string text)
    {
        if (!list.Contains(text)) list.Add(text);
    }

    internal static string Quote(string table) =>
        table.All(ch => char.IsLetterOrDigit(ch) || ch == '_') && !char.IsDigit(table[0]) ? table : $"'{table.Replace("'", "''")}'";
}

/// <summary>DAX001: FILTER over a whole table as a CALCULATE filter, when a column condition would do.</summary>
public sealed class FilterWholeTable : Rule
{
    public override RuleInfo Info { get; } = new(
        "DAX001", Categories.Dax, Severity.Warning,
        "medida com FILTER sobre tabela inteira", "medidas com FILTER sobre tabela inteira",
        "Nenhum FILTER sobre tabela inteira dentro de CALCULATE",
        "FILTER na tabela inteira faz o motor percorrer todas as linhas e filtra todas as colunas da tabela expandida, o que é mais lento e pode mudar o resultado.",
        "Filtre só a coluna: use a condição direto no CALCULATE (com KEEPFILTERS se quiser manter os filtros atuais).",
        "CALCULATE ( [Vendas], KEEPFILTERS ( Vendas[Qtd] > 1 ) )\n-- em vez de CALCULATE ( [Vendas], FILTER ( Vendas, Vendas[Qtd] > 1 ) )",
        Population: RulePopulation.MeasureLikeWithCalculateFilters);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        DaxSources.OncePerTarget(
            from s in DaxSources.MeasureLike(ctx)
            let tables = Matches(ctx, ctx.Dax(s.Dax))
            where tables.Count > 0
            select (s.Target, Hit(s.Target, $"FILTER ( {string.Join(", ", tables)}, … ) dentro de CALCULATE.")));

    /// <summary>The functions whose filter arguments this rule reads (and its population counts).</summary>
    internal static readonly string[] CalculateFunctions = ["CALCULATE", "CALCULATETABLE"];

    internal static List<string> Matches(RuleContext ctx, DaxExpression dax)
    {
        var tables = new List<string>();
        if (!dax.IsWellFormed) return tables;

        foreach (var filter in dax.CallsTo("FILTER"))
        {
            // Direct filter argument (position 2+) of CALCULATE / CALCULATETABLE.
            if (filter.Parent is not { } parent || !parent.Is(CalculateFunctions)) continue;
            var position = parent.Args.ToList().FindIndex(a => a.Start == filter.NameIndex);
            if (position < 1 || parent.Args[position].End != filter.Close + 1) continue;

            // First argument: a bare table name of the model.
            var source = dax.Arg(filter, 0);
            if (source.Count != 1) continue;
            var table = ctx.Index.FindTable(source[0].Value);
            if (table is null || source[0].Kind is not (DaxTokenKind.QuotedName or DaxTokenKind.Identifier)) continue;

            // Predicate: only columns of that same table (a measure or another table needs a different fix).
            if (filter.Args.Count != 2) continue;
            var predicate = DaxReferences.Extract(dax.Arg(filter, 1));
            var onlyOwnColumns = predicate.Count > 0 && predicate.All(r =>
                r.Kind == DaxReferenceKind.Qualified
                && string.Equals(r.Table, table.Name, StringComparison.OrdinalIgnoreCase)
                && ctx.Index.FindColumn(table.Name, r.Name) is not null);
            if (onlyOwnColumns && !tables.Contains(source[0].Text)) tables.Add(source[0].Text);
        }
        return tables;
    }
}

/// <summary>DAX002: division with "/" by something that is not a number literal. An improvement: it cannot be proven zero.</summary>
public sealed class DivisionOperator : Rule
{
    public override RuleInfo Info { get; } = new(
        "DAX002", Categories.Dax, Severity.Info,
        "medida divide com / por valor que pode ser zero", "medidas dividem com / por valores que podem ser zero",
        "Divisões por medida ou coluna usam DIVIDE",
        "Com /, uma divisão por zero ou vazio gera erro ou infinito no visual. DIVIDE devolve vazio (ou o valor que você escolher) nesses casos.",
        "Use DIVIDE quando o denominador pode ser zero ou vazio. Se ele nunca é zero, / é um pouco mais rápido e pode ficar.",
        "DIVIDE ( [Lucro], [Vendas] )   -- em vez de [Lucro] / [Vendas]",
        Kind: FindingKind.Improvement,
        Population: RulePopulation.MeasureLikeWithDivision);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        DaxSources.OncePerTarget(
            from s in DaxSources.MeasureLike(ctx)
            let divisors = Divisors(ctx.Dax(s.Dax))
            where divisors.Count > 0
            select (s.Target, Hit(s.Target, $"Divide por {NameList(divisors)}.")));

    /// <summary>What follows each "/" when it is not a number literal: "[Meta]", "T[c]", "SUM ( … )" or "( … )".</summary>
    internal static IReadOnlyList<string> Divisors(DaxExpression dax)
    {
        var tokens = dax.Tokens;
        var constants = ConstantVariables(tokens);
        var result = new List<string>();
        for (var i = 0; i < tokens.Count - 1; i++)
        {
            if (tokens[i] is not { Kind: DaxTokenKind.Symbol, Value: "/" }) continue;

            // Skip a sign: "/ -[x]" is reported as "-[x]", "/ -2" is a literal.
            var at = i + 1;
            var sign = "";
            if (tokens[at] is { Kind: DaxTokenKind.Symbol, Value: "-" or "+" } && at + 1 < tokens.Count)
            {
                sign = tokens[at].Value == "-" ? "-" : "";
                at++;
            }
            var next = tokens[at];
            if (next.Kind == DaxTokenKind.Number) continue;
            if (next.Kind == DaxTokenKind.Identifier && constants.Contains(next.Value) && !IsCall(tokens, at)) continue;

            var text = next.Kind switch
            {
                DaxTokenKind.BracketName => next.Text,
                DaxTokenKind.Identifier or DaxTokenKind.QuotedName when at + 1 < tokens.Count && tokens[at + 1].Kind == DaxTokenKind.BracketName
                    => next.Text + tokens[at + 1].Text,
                DaxTokenKind.Identifier when IsCall(tokens, at) => next.Value.ToUpperInvariant() + " ( … )",
                DaxTokenKind.Identifier => next.Value,
                _ => "( … )",
            };
            text = sign + text;
            if (!result.Contains(text)) result.Add(text);
        }
        return result;
    }

    private static bool IsCall(IReadOnlyList<DaxToken> tokens, int at) => at + 1 < tokens.Count && tokens[at + 1].Value == "(";

    /// <summary>Variables declared as a plain number: VAR meses = 12.</summary>
    private static HashSet<string> ConstantVariables(IReadOnlyList<DaxToken> tokens)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 3 < tokens.Count; i++)
        {
            if (tokens[i] is not { Kind: DaxTokenKind.Identifier } || !tokens[i].Value.Equals("VAR", StringComparison.OrdinalIgnoreCase)) continue;
            if (tokens[i + 1].Kind != DaxTokenKind.Identifier || tokens[i + 2].Value != "=") continue;
            var at = i + 3;
            if (tokens[at] is { Kind: DaxTokenKind.Symbol, Value: "-" or "+" } && at + 1 < tokens.Count) at++; // VAR x = -12
            if (tokens[at].Kind != DaxTokenKind.Number) continue;
            var end = at + 1 == tokens.Count || tokens[at + 1].Kind == DaxTokenKind.Identifier
                && tokens[at + 1].Value.ToUpperInvariant() is "VAR" or "RETURN";
            if (end) result.Add(tokens[i + 1].Value);
        }
        return result;
    }
}

/// <summary>DAX007: SUMX ( T, T[c] ) and friends: the iterator only aggregates one column, like SUM ( T[c] ).</summary>
public sealed class IteratorOverSingleColumn : Rule
{
    private static readonly Dictionary<string, string> Simple = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SUMX"] = "SUM", ["AVERAGEX"] = "AVERAGE", ["MINX"] = "MIN", ["MAXX"] = "MAX", ["COUNTX"] = "COUNT",
    };

    private static readonly string[] Iterators = [.. Simple.Keys];

    /// <summary>The iterators and their simple aggregators: where this rule could ever apply (its population).</summary>
    internal static readonly string[] Aggregations = [.. Simple.Keys, .. Simple.Values];

    public override RuleInfo Info { get; } = new(
        "DAX007", Categories.Dax, Severity.Info,
        "medida com iterador que equivale a agregação simples", "medidas com iterador que equivale a agregação simples",
        "Nenhum iterador que só soma uma coluna",
        "SUMX ( T, T[c] ) faz o mesmo que SUM ( T[c] ) e tem o mesmo desempenho, mas é mais longo de ler. Iteradores fazem sentido quando a expressão usa mais de uma coluna.",
        "Troque pelo agregador simples.",
        "SUM ( vendas[valor] )   -- em vez de SUMX ( vendas, vendas[valor] )",
        Population: RulePopulation.MeasureLikeWithAggregation);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        DaxSources.OncePerTarget(
            from s in DaxSources.MeasureLike(ctx)
            let found = Matches(ctx, ctx.Dax(s.Dax))
            where found.Count > 0
            select (s.Target, Hit(s.Target, string.Join(" ", found))));

    private static List<string> Matches(RuleContext ctx, DaxExpression dax)
    {
        var result = new List<string>();
        if (!dax.IsWellFormed) return result;
        foreach (var call in dax.CallsTo(Iterators))
        {
            if (call.Args.Count != 2) continue;
            var table = dax.Arg(call, 0);
            var column = dax.Arg(call, 1);
            if (table.Count != 1 || table[0].Kind is not (DaxTokenKind.Identifier or DaxTokenKind.QuotedName)) continue;
            if (column.Count != 2 || column[0].Kind is not (DaxTokenKind.Identifier or DaxTokenKind.QuotedName) || column[1].Kind != DaxTokenKind.BracketName) continue;
            if (!string.Equals(table[0].Value, column[0].Value, StringComparison.OrdinalIgnoreCase)) continue;
            if (ctx.Index.FindColumn(table[0].Value, column[1].Value) is not { } col) continue;

            // COUNT does not take Boolean columns; COUNTA takes any.
            var mayBeBoolean = string.Equals(col.DataType, "Boolean", StringComparison.OrdinalIgnoreCase) || ctx.IsUntyped(col);
            var simple = Simple[call.Name] == "COUNT" && mayBeBoolean ? "COUNTA" : Simple[call.Name];
            var text = $"{call.Name.ToUpperInvariant()} ( {table[0].Text}, … ) pode ser {simple} ( {column[0].Text}{column[1].Text} ).";
            if (!result.Contains(text)) result.Add(text);
        }
        return result;
    }
}

/// <summary>DAX009: CALCULATE ( [Medida] ) with no filter: a measure reference already has an implicit CALCULATE.</summary>
public sealed class CalculateWithoutFilter : Rule
{
    public override RuleInfo Info { get; } = new(
        "DAX009", Categories.Dax, Severity.Info,
        "medida com CALCULATE sem filtro", "medidas com CALCULATE sem filtro",
        "Nenhum CALCULATE sem filtro em volta de medida",
        "Chamar uma medida já faz a transição de contexto, como um CALCULATE. Envolver a medida em CALCULATE sem filtros não muda o resultado e só alonga o código.",
        "Use a medida direto.",
        "[Vendas]   -- em vez de CALCULATE ( [Vendas] )",
        Population: RulePopulation.MeasureLikeWithCalculate);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        DaxSources.OncePerTarget(
            from s in DaxSources.MeasureLike(ctx)
            let found = Matches(ctx, ctx.Dax(s.Dax))
            where found.Count > 0
            select (s.Target, Hit(s.Target, $"{string.Join(", ", found)} sem filtro.")));

    private static List<string> Matches(RuleContext ctx, DaxExpression dax)
    {
        var result = new List<string>();
        if (!dax.IsWellFormed) return result;
        foreach (var call in dax.CallsTo("CALCULATE"))
        {
            if (call.Args.Count != 1) continue;
            var arg = dax.Arg(call, 0);
            if (arg.Count != 1 || arg[0].Kind != DaxTokenKind.BracketName || ctx.Index.FindMeasure(arg[0].Value) is null) continue;
            var text = $"CALCULATE ( {arg[0].Text} )";
            if (!result.Contains(text)) result.Add(text);
        }
        return result;
    }
}
