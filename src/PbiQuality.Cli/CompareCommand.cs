using System.Text;
using PbiQuality.Analysis.Versions;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files;
using PbiQuality.Tom;

namespace PbiQuality.Cli;

/// <summary>"pbiq comparar": what changed from one project to another. Only reads the two projects, and nothing that the window keeps.</summary>
internal sealed class CompareCommand(TextWriter output, TextWriter error, string version)
{
    internal const string BeforeName = "Antes";
    internal const string AfterName = "Depois";

    /// <returns>One of <see cref="ExitCodes"/>.</returns>
    /// <exception cref="CommandOptionException"/>
    public async Task<int> RunAsync(CompareOptions options)
    {
        // Both, so that two wrong sides are told at once.
        var first = await TryAsync($"{BeforeName} ({options.Before})", () => Task.FromResult(ProjectFiles.Locate(options.Before)));
        var second = await TryAsync($"{AfterName} ({options.After})", () => Task.FromResult(ProjectFiles.Locate(options.After)));
        if (first is null || second is null) return ExitCodes.NotRead;
        if (AreTheSame(first, second)) throw new CommandOptionException($"Os dois lados são o mesmo projeto: {first.File}. Indique uma cópia de antes e a de depois.");

        var print = Fingerprint.Temporary();
        var before = await TryAsync(BeforeName, () => ProjectReader.ForComparisonAsync(first, print));
        var after = await TryAsync(AfterName, () => ProjectReader.ForComparisonAsync(second, print));
        if (before is null || after is null) return ExitCodes.NotRead;

        var diff = VersionComparer.Compare(before.Content, after.Content);
        var text = new CompareText(before, after, diff, version, options.Details).Write();
        output.Write(text);
        if (!CanShow(text))
        {
            output.WriteLine();
            output.WriteLine("Este console não mostra todos os caracteres: alguns saem trocados ou como \"?\". No PowerShell, rode a linha abaixo e compare de novo:");
            output.WriteLine("  [Console]::OutputEncoding = [Text.Encoding]::UTF8");
        }
        return Judge(options, diff, isReportMissing: before.ReportProblem is not null || after.ReportProblem is not null);
    }

    private async Task<T?> TryAsync<T>(string side, Func<Task<T>> read) where T : class
    {
        try { return await read(); }
        catch (ProjectFileException ex) { error.WriteLine($"{side}: {ex.Message}"); }
        catch (ProjectModelException ex) { error.WriteLine($"{side}: {ProjectReader.Explain(ex)}"); }
        return null;
    }

    /// <summary>Two reports of one model are two projects.</summary>
    private static bool AreTheSame(ProjectLocation a, ProjectLocation b) => Same(a.ModelFolder, b.ModelFolder)
        && (a.ReportFolder is null || b.ReportFolder is null || Same(a.ReportFolder, b.ReportFolder));

    private static bool Same(string a, string b) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private bool CanShow(string text) => output.Encoding.GetString(output.Encoding.GetBytes(text)) == text;

    private int Judge(CompareOptions options, VersionDiff diff, bool isReportMissing)
    {
        bool failed = false, unknown = false;
        if (options.FailOnNumbers)
            Check(CompareOptions.FailOnNumbersOption, diff.MayMissNumbers || isReportMissing, diff.Differences.Count(d => d.Impact == ChangeImpact.Numbers),
                "mudança pode mudar números", "mudanças podem mudar números", "Nenhuma mudança encontrada está em \"Pode mudar números\".");
        if (options.FailOnBrokenVisuals)
            Check(CompareOptions.FailOnBrokenVisualsOption, diff.MayMissBrokenVisuals, diff.Differences.Count(d => d.Impact == ChangeImpact.Visuals || d.BrokenVisuals.Count > 0 || d.AsksForMissing),
                "mudança deixou visuais pedindo um campo que não existe mais", "mudanças deixaram visuais pedindo campos que não existem mais", "Nenhum visual passou a pedir um campo que não existe.",
                hint: " Procure acima por \"ainda pede\".");
        return unknown ? ExitCodes.NotRead : failed ? ExitCodes.Failed : ExitCodes.Ok;

        void Check(string option, bool isUnknown, int count, string one, string many, string passed, string hint = "")
        {
            if (count > 0) error.WriteLine($"Reprovado: {count} {(count == 1 ? one : many)}.{hint}");
            if (isUnknown) error.WriteLine($"Não aprovado: parte do que {option} verifica não pôde ser comparada. Veja \"NÃO COMPARADO\".");
            if (count == 0 && !isUnknown) output.WriteLine(Environment.NewLine + passed);
            failed |= count > 0;
            unknown |= isUnknown;
        }
    }
}

/// <summary>The text of a comparison for the console.</summary>
internal sealed class CompareText(ComparedProject before, ComparedProject after, VersionDiff diff, string version, bool details)
{
    private readonly StringBuilder _text = new();
    private readonly (string Name, ComparedProject Project)[] _sides = [(CompareCommand.BeforeName, before), (CompareCommand.AfterName, after)];

    public string Write()
    {
        Line(0, $"PbiQuality {version}, comparação lida dos arquivos dos projetos");
        Line(0, $"Antes:  {before.Location.File}");
        Line(0, $"Depois: {after.Location.File}");
        if (diff.SharesNoTable) Block("ATENÇÃO", ["Nenhuma tabela está nos dois lados. Parecem projetos diferentes: confira os caminhos."]);
        Block("NÃO COMPARADO", NotCompared());

        _text.AppendLine();
        if (diff.IsSame)
        {
            Line(0, "Nada mudou entre os dois projetos.");
            Line(0, DifferenceTexts.Same(diff));
        }
        else
        {
            Line(0, DifferenceTexts.Summary(diff));
            foreach (var group in diff.Differences.GroupBy(d => d.Impact))
            {
                _text.AppendLine();
                Line(0, $"{DifferenceTexts.Group(group.Key).ToUpperInvariant()} ({group.Count()})");
                // Eighteen cards without a title are one line, not eighteen equal ones.
                foreach (var equal in group.Select(d => Describe(d).ToList()).GroupBy(lines => string.Join('\n', lines.Select(l => l.Text))))
                {
                    var lines = equal.First();
                    if (equal.Count() > 1) lines[0] = (lines[0].Level, $"{lines[0].Text} ({equal.Count()} vezes)");
                    foreach (var (level, text) in lines) Line(level, text);
                }
            }
        }

        var notes = Notes().ToList();
        if (notes.Count > 0) _text.AppendLine();
        foreach (var note in notes) Line(0, note);
        return _text.ToString();
    }

    private void Block(string title, IEnumerable<string> lines)
    {
        _text.AppendLine();
        Line(0, title);
        foreach (var line in lines) Line(1, line);
    }

    private IEnumerable<string> NotCompared()
    {
        yield return "Erros das medidas e tipo de dados das colunas calculadas: só o Power BI Desktop mostra.";
        // Says which side, better than the text for both.
        foreach (var text in diff.NotCompared.Where(t => t is not (DifferenceTexts.NoPages or DifferenceTexts.UnreadableParts))) yield return text;
        if (before.Location.ReportFolder is null && after.Location.ReportFolder is null) yield return "Páginas e visuais: os dois lados só têm o modelo.";
        else
        {
            foreach (var (side, project) in _sides)
            {
                if (project.Location.ReportFolder is not { } folder) yield return $"Páginas e visuais: o lado {side} só tem o modelo.";
                else if (project.ReportProblem is { } problem) yield return $"Páginas e visuais: o relatório {Path.GetFileName(folder)}, do lado {side}, não pôde ser lido: {problem}";
                else if (project.Content.Report is { UnreadableParts: > 0 and var parts })
                    yield return $"Páginas e visuais: {parts} {(parts == 1 ? "arquivo ou parte" : "arquivos ou partes")} do relatório {Path.GetFileName(folder)}, do lado {side}, não {(parts == 1 ? "pôde ser lido" : "puderam ser lidos")}. O que está ali pode aparecer como novo, removido ou renomeado.";
            }
        }
    }

    private IEnumerable<(int Level, string Text)> Describe(Difference difference)
    {
        var isFormatting = difference.Kind == ChangeKind.FormattingOnly;
        var name = difference.Object == ComparedObject.Relationship ? ForConsole(difference.Name) : difference.Name;
        yield return (1, $"{DifferenceTexts.Kind(isFormatting ? difference with { Kind = ChangeKind.Changed } : difference)}: {name}{(difference.Where is { } where ? $", em {where}" : "")}");
        if (DifferenceTexts.OldName(difference) is { } oldName) yield return (2, oldName);
        if (isFormatting) yield return (2, "Só a formatação do DAX");
        foreach (var line in DifferenceTexts.StillUsed(difference, details ? int.MaxValue : DifferenceTexts.MaxPlaces)) yield return (2, ForConsole(line));

        // Of what is new or gone, the property is the object itself.
        var isWhole = difference.Kind is ChangeKind.New or ChangeKind.Removed;
        foreach (var change in difference.Properties)
        {
            if (change.Before is null && change.After is null) yield return (2, ForConsole(change.Name));
            else if (!details) { if (!isWhole && !isFormatting) yield return (2, change.Name); }
            else if (isWhole) foreach (var line in Value(change, change.Name, change.Before ?? change.After)) yield return line;
            else
            {
                foreach (var line in Value(change, $"{change.Name}, antes", change.Before)) yield return line;
                foreach (var line in Value(change, $"{change.Name}, depois", change.After)) yield return line;
            }
        }
    }

    private static IEnumerable<(int Level, string Text)> Value(PropertyChange change, string title, string? value)
    {
        var text = DifferenceTexts.Value(change, value);
        // Made by the tool with its own separators; the others are what the user wrote.
        if (change.Name is "Níveis" or "Campos") text = ForConsole(text);
        var lines = text.ReplaceLineEndings("\n").Replace("\t", "    ", StringComparison.Ordinal).Split('\n');
        if (lines.Length == 1 && (!change.IsDax || value is null)) yield return (2, $"{title}: {lines[0]}");
        else
        {
            yield return (2, $"{title}:");
            foreach (var line in lines) yield return (3, line);
        }
    }

    private IEnumerable<string> Notes()
    {
        if (DifferenceTexts.UpdatedByRename(diff) is { } updated) yield return updated;

        bool Both(Func<Difference, bool> which) => diff.Differences.Any(d => which(d) && d.Kind == ChangeKind.New) && diff.Differences.Any(d => which(d) && d.Kind == ChangeKind.Removed);
        var noId = diff.Differences.Where(DifferenceTexts.MayBeRenamed).Select(d => d.Object).Distinct().Where(type => Both(d => d.Object == type)).Select(DifferenceTexts.TypeOf).ToList();
        if (noId.Count > 0) yield return $"{string.Join(", ", noId)}: o Power BI não identifica estes objetos. Se um só mudou de nome, aparece como removido e novo.";
        if (Both(d => d.Object is ComparedObject.Measure or ComparedObject.Column or ComparedObject.Table))
        {
            foreach (var (side, project) in _sides)
                if (HasNoIds(project.Content.Model)) yield return $"O modelo do lado {side} não tem identificadores (lineageTag): o que mudou de nome aparece como removido e novo.";
        }
        if (!details && diff.Differences.Any(d => d.Properties.Any(p => p.Before is not null || p.After is not null)))
            yield return $"Veja os valores de antes e depois com {CompareOptions.DetailsOption}.";
    }

    private static bool HasNoIds(ModelSnapshot model) => model.Tables.All(t => t.LineageTag is null && t.Columns.All(c => c.LineageTag is null) && t.Measures.All(m => m.LineageTag is null));

    /// <summary>The console of Windows does not have these two in many languages.</summary>
    private static string ForConsole(string text) => text.Replace(" → ", " -> ", StringComparison.Ordinal).Replace(" › ", " > ", StringComparison.Ordinal);

    /// <summary>A name may have a line break, or a code that would move the cursor.</summary>
    private void Line(int level, string text)
    {
        _text.Append(' ', level * 2);
        foreach (var c in text) _text.Append(char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c);
        _text.AppendLine();
    }
}
