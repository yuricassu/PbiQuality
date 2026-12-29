using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.PowerQuery;

/// <summary>What became of a step of the tool when it was looked for to be taken out.</summary>
internal enum StepRemoval
{
    Removed,
    /// <summary>Nobody has to take it out: it is not in the query any more.</summary>
    Gone,
    /// <summary>Changed, renamed or used by a step after it.</summary>
    Changed,
    /// <summary>As it was written, but another step of the tool came after it.</summary>
    Covered,
    Unreadable,
}

/// <summary>
/// The only place that writes M: puts one step that removes columns at the end of a query, and takes that same step out. Everything else
/// of the text stays as it is, character by character, and that is checked each time. Internal: only PbiQuality.Tom gives and gets text.
/// </summary>
internal static class QueryStepEditor
{
    private const string Function = "Table.RemoveColumns";
    private const string Missing = "MissingField.Ignore";

    /// <summary>How the query ends: only one that gives the value of a step can get another step.</summary>
    public static QueryEnd EndOf(MQuery query)
    {
        if (!query.Items[0].IsKeyword("let") || query.ResultStart is not { } result || query.Steps.Count == 0) return QueryEnd.NoSteps;
        return result == query.Items.Count - 1 && query.Items[result].IsReference && query.Steps.Count(s => s.Name == query.Items[result].Value) == 1
            && query.Steps.DistinctBy(s => s.Name, StringComparer.Ordinal).Count() == query.Steps.Count ? QueryEnd.Step : QueryEnd.Expression;
    }

    /// <returns>The new text and what the backup keeps of the step; null when it cannot be done without touching anything else.</returns>
    public static (string Text, AddedStep Step)? Append(string table, string? m, IReadOnlyList<string> columns, Fingerprint print)
    {
        if (m is null || columns.Count == 0 || MQuery.Parse(m) is not { } query || EndOf(query) != QueryEnd.Step) return null;
        var tokens = MTokenizer.Tokenize(m);
        var taken = query.Items.Select(i => i.Value).Concat(columns).ToHashSet(StringComparer.Ordinal);
        var name = AddedStep.BaseName;
        for (var n = 2; taken.Contains(name); n++) name = $"{AddedStep.BaseName} {n}";

        var result = query.Items[query.ResultStart!.Value].Position;
        var last = query.Items[query.Steps[^1].End - 1].Position;
        var newLine = m.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var step = $",{newLine}{IndentOf(tokens, query)}{Quoted(name)} = {Function}({tokens[result].Text}, {{{string.Join(", ", columns.Select(Text))}}}, {Missing})";
        var text = string.Concat(tokens.Take(last + 1).Select(t => t.Text)) + step
            + string.Concat(tokens.Skip(last + 1).Take(result - last - 1).Select(t => t.Text)) + Quoted(name) + string.Concat(tokens.Skip(result + 1).Select(t => t.Text));

        // Read again as Power BI will: the same steps, and after them the new one, with these columns and nothing else.
        if (MQuery.Parse(text) is not { } after || EndOf(after) != QueryEnd.Step || after.Steps.Count != query.Steps.Count + 1
            || after.Steps[^1].Name != name || after.Items[after.ResultStart!.Value].Value != name
            || after.Code(0, query.Steps[^1].End) != query.Code(0, query.Steps[^1].End)
            || !IsStep(after, after.Steps[^1], tokens[result].Value, columns)) return null;
        var added = new AddedStep(table, name, [.. columns], PrintOf(after, after.Steps[^1], print), print.Of(query.Code(0, query.Items.Count)));
        return Remove(text, added, print) is (StepRemoval.Removed, { } back) && back == m ? (text, added) : null;
    }

    /// <summary>Only a step that is as this tool wrote it, and still the last one.</summary>
    /// <returns>The text without it, only with <see cref="StepRemoval.Removed"/>.</returns>
    public static (StepRemoval Outcome, string? Text) Remove(string? m, AddedStep step, Fingerprint print)
    {
        if (MQuery.Parse(m) is not { } query) return (StepRemoval.Unreadable, null);
        if (query.Steps.FirstOrDefault(s => s.Name == step.Name) is not { } found)
            // With another name it still takes the columns out.
            return (query.Steps.Any(s => PrintOf(query, s, print) == step.Print) ? StepRemoval.Changed : StepRemoval.Gone, null);
        if (PrintOf(query, found, print) != step.Print) return (StepRemoval.Changed, null);
        if (found != query.Steps[^1]) return (query.Steps[^1].Name.StartsWith(AddedStep.BaseName, StringComparison.Ordinal) ? StepRemoval.Covered : StepRemoval.Changed, null);
        if (EndOf(query) != QueryEnd.Step || query.Steps.Count < 2 || query.Items[query.ResultStart!.Value].Value != step.Name
            || query.Items.Count(i => i.Value == step.Name) != 2) return (StepRemoval.Changed, null);

        var tokens = MTokenizer.Tokenize(m);
        var (from, to) = (query.Items[query.Steps[^2].End - 1].Position, query.Items[found.End - 1].Position);
        if (tokens.Skip(from).Take(to - from).Any(t => t.Kind == MTokenKind.Comment)) return (StepRemoval.Changed, null); // somebody wrote it
        var result = query.Items[query.ResultStart.Value].Position;
        var previous = tokens[query.Items[found.Start + 2].Position].Text; // Table.RemoveColumns ( previous
        var text = string.Concat(tokens.Take(from + 1).Select(t => t.Text)) + string.Concat(tokens.Skip(to + 1).Take(result - to - 1).Select(t => t.Text))
            + previous + string.Concat(tokens.Skip(result + 1).Select(t => t.Text));
        return MQuery.Parse(text) is { } after && EndOf(after) == QueryEnd.Step && after.Steps.Count == query.Steps.Count - 1
            && after.Code(0, after.Steps[^1].End) == query.Code(0, query.Steps[^2].End) ? (StepRemoval.Removed, text) : (StepRemoval.Changed, null);
    }

    /// <summary>The step is in the query, as it was written.</summary>
    public static bool Has(string? m, AddedStep step, Fingerprint print) =>
        MQuery.Parse(m) is { } query && query.Steps.Any(s => s.Name == step.Name && PrintOf(query, s, print) == step.Print);

    /// <summary>Of the whole query, without spaces and comments; null when it cannot be read.</summary>
    public static string? PrintOf(string? m, Fingerprint print) => MQuery.Parse(m) is { } query ? print.Of(query.Code(0, query.Items.Count)) : null;

    private static string PrintOf(MQuery query, MStep step, Fingerprint print) => print.Of(query.Code(step.Start, step.End));

    private static bool IsStep(MQuery query, MStep step, string previous, IReadOnlyList<string> columns)
    {
        var items = query.Items.Skip(step.Start).Take(step.End - step.Start).ToList();
        var texts = items.Where(i => i.Kind == MTokenKind.Text).Select(i => i.Value);
        // name ( previous , { "a" , "b" } , name )
        return items.Count == 8 + 2 * columns.Count && items[0].Value == Function && items[2].Value == previous && items[2].IsReference
            && items[^2].Value == Missing && texts.SequenceEqual(columns, StringComparer.Ordinal);
    }

    /// <summary>The spaces before the last step, when it starts a line.</summary>
    private static string IndentOf(IReadOnlyList<MToken> tokens, MQuery query)
    {
        var before = query.Items[query.Steps[^1].Start - 2].Position - 1; // name = value
        return before >= 0 && tokens[before] is { Kind: MTokenKind.Whitespace } space && space.Text.LastIndexOf('\n') is >= 0 and var line ? space.Text[(line + 1)..] : "    ";
    }

    private static string Quoted(string name) => "#" + Text(name);

    /// <summary>As a text of M: quotes doubled, and what M would read as an escape written as one.</summary>
    internal static string Text(string value) => "\"" + value.Replace("#(", "#(#)(", StringComparison.Ordinal).Replace("\"", "\"\"", StringComparison.Ordinal)
        .Replace("\r", "#(cr)", StringComparison.Ordinal).Replace("\n", "#(lf)", StringComparison.Ordinal).Replace("\t", "#(tab)", StringComparison.Ordinal) + "\"";
}
