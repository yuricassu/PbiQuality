using System.Text.Json;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Dax;

namespace PbiQuality.Assist;

/// <summary>
/// One change that Claude asked for, checked against what the window read. The names and the "before" come from the reading, never from Claude. What does not pass
/// is a <see cref="RefusedException"/> that says why.
/// </summary>
internal sealed class ProposalChecks(ReportFacts facts, IDaxChecker checker)
{
    public const int MaxName = 200, MaxDescription = 4000, MaxFolder = 300, MaxReason = 1000;

    private const string Kind = "kind", Table = "table", Name = "name", Value = "value", Format = "format", Folder = "folder", Description = "description", Reason = "reason";

    private readonly ModelValues _values = new(facts.Model);
    private readonly DaxNames _names = new(facts.Model);

    /// <summary>The name of the measure that a change would create; null for the others, and for what is not even a change.</summary>
    public static string? NameOfNewMeasure(JsonElement change)
    {
        try
        {
            return change.ValueKind == JsonValueKind.Object
                && change.TryGetProperty(Kind, out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == AssistTools.NewMeasureKind
                && change.TryGetProperty(Name, out var name) && name.ValueKind == JsonValueKind.String ? name.GetString()!.Trim() : null;
        }
        catch (InvalidOperationException) { return null; } // half of an emoji: said when it is checked
    }

    /// <param name="proposed">New measures that are still only proposals, with their table; without it, the ones of this request that were not looked at yet.</param>
    /// <exception cref="RefusedException">It does not become a proposal.</exception>
    public async Task<(ProposedChange Change, string Reason)> CheckAsync(JsonElement change, IReadOnlyDictionary<string, string?> proposed, CancellationToken cancellationToken)
    {
        var arguments = new RequestArguments(change, Kind, Table, Name, Value, Format, Folder, Description, Reason);
        var kind = arguments.Text(Kind);
        if (kind != AssistTools.NewMeasureKind && new[] { Format, Folder, Description }.FirstOrDefault(arguments.Has) is { } extra)
            throw new RefusedException($"O argumento \"{extra}\" só vale em {AssistTools.NewMeasureKind}. Aqui, o texto novo vai em \"{Value}\".");
        var reason = Plain(arguments.Text(Reason), Reason, MaxReason).Trim();
        if (reason.Length == 0) throw new RefusedException("Diga o motivo em \"reason\".");

        ProposedChange result = kind switch
        {
            AssistTools.NewMeasureKind => NewMeasure(arguments, proposed),
            AssistTools.MeasureDaxKind => NewDax(arguments, proposed),
            _ => AssistTools.TextKinds.TryGetValue(kind, out var property) ? NewText(arguments, property)
                : throw new RefusedException($"\"{PlainText.Clip(kind)}\" não é um tipo de mudança."),
        };
        if (result.ChangesNumbers) await AskPowerBiAsync(result, cancellationToken).ConfigureAwait(false);
        return (result, reason);
    }

    private ProposedChange.Measure NewMeasure(RequestArguments arguments, IReadOnlyDictionary<string, string?> proposed)
    {
        var table = FindTable(arguments.Text(Table));
        if (ModelValues.IsProtected(table)) throw new RefusedException(OfPowerBi);
        var name = Plain(arguments.Text(Name), Name, MaxName, oneLine: true);
        if (name.Length == 0 || name != name.Trim()) throw new RefusedException("O nome da medida não pode ser vazio nem ter espaço no começo ou no fim.");
        if (_names.Measure(name) is { } same) throw new RefusedException($"Já existe uma medida com este nome, na tabela {PlainText.Clip(same.Table)}. Para mudar o DAX dela, use {AssistTools.MeasureDaxKind}.");
        if (_names.IsColumn(table.Name, name)) throw new RefusedException("A tabela já tem uma coluna com este nome.");

        if (proposed.GetValueOrDefault(name) is { } other && !string.Equals(other, table.Name, StringComparison.OrdinalIgnoreCase))
            throw new RefusedException($"Já há uma proposta de medida com este nome, na tabela {PlainText.Clip(other)}. O nome é um só no modelo inteiro.");

        var dax = Dax(arguments, name, proposed);
        var format = arguments.OptionalText(Format) is { Length: > 0 } text ? FormatOf(text).FormatString : "";
        var folder = FolderOf(arguments.OptionalText(Folder) ?? "", "");
        var description = Plain(arguments.OptionalText(Description) ?? "", Description, MaxDescription).Trim();
        if (description.Length > 0 && DescriptionText.Problem(new MeasureSnapshot { Table = table.Name, Name = name, Expression = dax }, description) is { } problem) throw new RefusedException(problem);

        // The tag is ours: it is how a measure that this tool created is known later.
        return new(new NewMeasure(table.Name, name, dax, Guid.NewGuid().ToString()) { FormatString = format, DisplayFolder = folder, Description = description });
    }

    private ProposedChange.Dax NewDax(RequestArguments arguments, IReadOnlyDictionary<string, string?> proposed)
    {
        var measure = FindMeasure(arguments);
        var dax = Dax(arguments, measure.Name, proposed);
        if (dax == measure.Expression) throw new RefusedException("A medida já tem este DAX.");
        if (IsTheSame(dax, measure.Expression)) throw new RefusedException("O cálculo é o mesmo: só mudam espaços, linhas ou comentários. Para arrumar o DAX, a pessoa usa a página Formatar DAX.");
        var edit = new DaxEdit(measure.Table, measure.Name, measure.LineageTag, measure.Expression, dax);
        return edit.IsValid ? new(edit) : throw new RefusedException("Esta medida está vazia no modelo: o DAX dela não pode ser trocado por aqui.");
    }

    private ProposedChange.Text NewText(RequestArguments arguments, ModelProperty property)
    {
        var value = arguments.Text(Value);
        var change = property switch
        {
            ModelProperty.TableDescription => OfTable(),
            ModelProperty.ColumnDescription => OfColumn(),
            ModelProperty.FormatString => OfFormat(),
            _ => OfMeasure(FindMeasure(arguments)),
        };
        if (change.Before == change.After) throw new RefusedException("Já está assim no modelo.");
        return change is { IsValid: true, IsOffered: true } ? new(change) : throw new RefusedException("Este valor não pode ser gravado.");

        ModelChange OfTable()
        {
            if (arguments.Has(Name)) throw new RefusedException($"Em table_description, use só \"{Table}\", sem \"{Name}\".");
            var table = FindTable(arguments.Text(Table));
            if (ModelValues.IsProtected(table)) throw new RefusedException(OfPowerBi);
            return ModelChange.ForDescription(table, DescriptionOf(value, t => DescriptionText.Problem(table, t)));
        }

        ModelChange OfColumn()
        {
            var table = FindTable(arguments.Text(Table));
            var name = arguments.Text(Name);
            if (_values.Find(table.Name, name, property) is not { } found) throw new RefusedException($"A tabela {PlainText.Clip(table.Name)} não tem a coluna \"{PlainText.Clip(name)}\".");
            if (found.IsProtected) throw new RefusedException(OfPowerBi);
            var column = table.Columns.First(c => c.Name == found.Name);
            return ModelChange.ForDescription(column, DescriptionOf(value, t => DescriptionText.Problem(column, t)));
        }

        ModelChange OfMeasure(MeasureSnapshot measure) => property == ModelProperty.MeasureDisplayFolder
            ? ModelChange.ForFolder(measure, FolderOf(value, measure.DisplayFolder ?? ""))
            : ModelChange.ForDescription(measure, DescriptionOf(value, t => DescriptionText.Problem(measure, t)));

        ModelChange OfFormat()
        {
            var measure = FindMeasure(arguments);
            if (!string.IsNullOrWhiteSpace(measure.FormatStringExpression)) throw new RefusedException("A medida tem formato dinâmico, em DAX: um formato fixo não o substitui.");
            if (measure.DataType is "String" or "Boolean") throw new RefusedException("Medida de texto ou de verdadeiro e falso não usa formato.");
            var format = FormatOf(value);
            if (measure.DataType is "Int64" or "Double" or "Decimal" or "DateTime" && format.IsDate != MeasureFormats.IsDate(measure.DataType))
                throw new RefusedException(format.IsDate ? "Este formato é de data, e a medida é um número." : "Este formato é de número, e a medida é uma data.");
            return ModelChange.ForFormat(measure, format.FormatString);
        }
    }

    private const string OfPowerBi = "O próprio Power BI cuida desta tabela (grupo de cálculo, parâmetro de campo ou datas automáticas): ela não é alterada.";

    /// <summary>One formula, with names that exist, and that does not depend on itself.</summary>
    private string Dax(RequestArguments arguments, string measure, IReadOnlyDictionary<string, string?> proposed)
    {
        var dax = arguments.Text(Value);
        if (DaxFragment.ProblemOf(dax) is { } problem) throw new RefusedException(problem switch
        {
            DaxFragmentProblem.Empty => "O DAX está vazio.",
            DaxFragmentProblem.TooLong => $"O DAX passa de {DaxFragment.MaxLength} caracteres.",
            DaxFragmentProblem.Character => "O DAX tem um caractere inválido.",
            DaxFragmentProblem.Unclosed => "O DAX tem um parêntese, uma chave, um texto, um nome ou um comentário sem fechar, ou fechado a mais.",
            _ => "Mande só a fórmula: comandos de consulta, como EVALUATE, DEFINE e MEASURE, não são aceitos.",
        });
        if (!PlainText.IsPlain(dax, oneLine: false) && DaxTokenizer.Tokenize(dax).Any(t => !PlainText.IsPlain(t.Text, oneLine: false) && !IsKnownName(t))) throw new RefusedException("O DAX tem um caractere que não aparece na tela ou que muda a ordem do texto. Se ele for necessário, use UNICHAR.");
        return _names.ProblemOf(dax, measure, proposed.ContainsKey) is { } wrong ? throw new RefusedException(wrong) : dax;
    }

    private async Task AskPowerBiAsync(ProposedChange change, CancellationToken cancellationToken)
    {
        DaxProblem? problem;
        // Whatever the checker does, even holding the thread, the request ends in time and turning it off does not wait.
        try { problem = await Task.Run(() => checker.CheckAsync(change, cancellationToken), cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception) when (!cancellationToken.IsCancellationRequested) { problem = new(DaxProblemKind.NotChecked); } // its message may have data
        if (problem is null) return;

        var at = problem.Line is { } line ? problem.Column is { } column ? $" (linha {line}, coluna {column})" : $" (linha {line})" : "";
        throw new RefusedException(problem.Kind switch
        {
            DaxProblemKind.Syntax => $"O Power BI não aceita este DAX: erro de sintaxe{at}.",
            DaxProblemKind.UnknownName => $"O Power BI não aceita este DAX: ele cita uma tabela, coluna, medida ou função que não existe{at}.",
            DaxProblemKind.Circular => $"O Power BI não aceita este DAX: referência circular{at}.",
            DaxProblemKind.Other => $"O Power BI não aceita este DAX{at}. O motivo não é enviado, porque a mensagem pode ter dados.",
            _ => "O Power BI não respondeu, e o DAX não foi conferido. Tente de novo em instantes.",
        });
    }

    /// <summary>The model may already have a name with a character that is not seen: citing it is not hiding anything.</summary>
    private bool IsKnownName(DaxToken token) => token.Kind is DaxTokenKind.BracketName or DaxTokenKind.QuotedName && _names.IsName(token.Value);

    /// <summary>The names too, with their case: only what the formatter could change is not a new DAX.</summary>
    private static bool IsTheSame(string a, string b) =>
        DaxExpression.Parse(a).Tokens.Select(t => (t.Kind, t.Text)).SequenceEqual(DaxExpression.Parse(b).Tokens.Select(t => (t.Kind, t.Text)));

    private TableSnapshot FindTable(string name) => facts.Model.Tables.FirstOrDefault(t => t.Name == name) ?? facts.Model.FindTable(name)
        ?? throw new RefusedException($"A tabela \"{PlainText.Clip(name)}\" não existe no modelo.");

    private MeasureSnapshot FindMeasure(RequestArguments arguments)
    {
        var (table, name) = (arguments.Text(Table), arguments.Text(Name));
        if (_names.Measure(name) is not { } measure) throw new RefusedException($"A medida \"{PlainText.Clip(name)}\" não existe no modelo.");
        return string.Equals(measure.Table, table, StringComparison.OrdinalIgnoreCase) ? measure
            : throw new RefusedException($"A medida \"{PlainText.Clip(measure.Name)}\" fica na tabela {PlainText.Clip(measure.Table)}, e não em \"{PlainText.Clip(table)}\".");
    }

    private static MeasureFormat FormatOf(string text)
    {
        if (MeasureFormats.Resolve(text) is { } format) return format;
        var check = CustomFormat.Check(text);
        throw new RefusedException($"Formato não aceito. {check.Problem}{(check.Fix is { } fix ? $" Talvez: {PlainText.Clip(fix, 200)}" : "")}");
    }

    private static string FolderOf(string text, string before)
    {
        var folder = DisplayFolder.Clean(Plain(text, Folder, MaxFolder, oneLine: true));
        return new ModelChange("t", "m", before, folder, ModelProperty.MeasureDisplayFolder).IsOffered ? folder : throw new RefusedException("Use uma pasta só, sem ponto e vírgula. A barra \\ abre um nível.");
    }

    private static string DescriptionOf(string text, Func<string, string?> problemOf)
    {
        var description = Plain(text, Value, MaxDescription).Trim();
        return problemOf(description) is { } problem ? throw new RefusedException(description.Length == 0 ? "A descrição está vazia." : problem) : description;
    }

    private static string Plain(string text, string argument, int most, bool oneLine = false)
    {
        if (text.Length > most) throw new RefusedException($"O texto de \"{argument}\" passa de {most} caracteres.");
        return PlainText.IsPlain(text, oneLine) ? text
            : throw new RefusedException($"O texto de \"{argument}\" tem um caractere que não é aceito{(oneLine ? " ou uma quebra de linha" : "")}: de controle, que não aparece na tela ou que muda a ordem do texto.");
    }
}
