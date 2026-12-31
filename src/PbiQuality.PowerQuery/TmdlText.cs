namespace PbiQuality.PowerQuery;

internal enum TmdlKind
{
    /// <summary>The words before the ":" or the "=" of a line, or a whole line that has neither.</summary>
    Header,
    /// <summary>A line of a description (///).</summary>
    Note,
    /// <summary>What comes after ":".</summary>
    Property,
    /// <summary>What comes after "=" and is not a query: DAX, a note, a list, a word.</summary>
    Expression,
    /// <summary>A query of Power Query.</summary>
    Query,
    /// <summary>An old data source, with all that is in it.</summary>
    DataSource,
}

/// <param name="Key">The first word of the line: partition, source, annotation.</param>
/// <param name="Name">What the line gives a name to; of a query, the name of its table or of itself.</param>
/// <param name="Wide">Of a query: all the lines that may be part of it, when it turns out that it cannot be read.</param>
internal sealed record TmdlPart(TmdlKind Kind, int Start, int End, string Key = "", string Name = "", (int Start, int End) Wide = default);

/// <summary>
/// Splits a TMDL file by its lines and by how deep each one is. It does not know the words of the language, only the few that hold a query or a data
/// source, so a word of a newer Power BI does not stop it. A line that is not in one of the known forms does: what is there cannot be said.
/// </summary>
internal sealed class TmdlText
{
    private const string Fence = "```";

    /// <summary>What Power BI writes after a query, or after a data source: a property of the same object, or another object.</summary>
    private static readonly HashSet<string> AfterBlock = new(StringComparer.OrdinalIgnoreCase)
    {
        "annotation", "extendedProperty", "changedProperty", "lineageTag", "sourceLineageTag", "queryGroup", "resultType", "mAttributes", "remoteParameterName", "kind",
        "parameterValuesColumn", "expressionSource", "excludedArtifact", "mode", "dataView", "state", "retainDataTillForceCalculate", "dataCoverageDefinition", "source", "policyType", "rollingWindowGranularity", "rollingWindowPeriods",
        "incrementalGranularity", "incrementalPeriods", "incrementalPeriodsOffset", "sourceExpression", "pollingExpression",
        "partition", "column", "measure", "hierarchy", "calculationGroup", "refreshPolicy", "expression", "function", "table", "ref", "relationship", "role", "perspective", "cultureInfo",
        "dataSource", "model", "database", "createOrReplace", "create", "analyticsAIMetadata", "bindingInfo", "calendar",
        "description", "isHidden", "isPrivate", "showAsVariationsOnly", "excludeFromModelRefresh", "dataCategory", "alternateSourcePrecedence", "systemManaged",
        "defaultDetailRowsDefinition", "detailRowsDefinition", "set", "variation", "culture", "tablePermission", "linguisticMetadata",
    };
    private readonly string _text;
    private readonly bool _isMasked;
    private readonly List<(int Start, int End)> _lines;
    private readonly List<TmdlPart> _parts = [];

    private TmdlText(string text, bool isMasked) => (_text, _isMasked, _lines) = (text, isMasked, [.. Masked.LinesOf(text)]);

    /// <summary>The names of the tables and of the shared queries of the file.</summary>
    public static IEnumerable<string> NamesIn(IEnumerable<TmdlPart> parts) => parts.Where(p => p.Kind == TmdlKind.Query || (p.Kind == TmdlKind.Header && Is(p.Key, "table"))).Select(p => p.Name);

    /// <param name="isMasked">The text already went through the mask: there may be lines with nothing but dots.</param>
    /// <returns>Null when a line is not in a known form.</returns>
    public static IReadOnlyList<TmdlPart>? Parse(string text, bool isMasked, CancellationToken ct)
    {
        var tmdl = new TmdlText(text, isMasked);
        return tmdl.Read(ct) ? tmdl._parts : null;
    }

    private bool Read(CancellationToken ct)
    {
        var (table, partition, firstNote, isAfterBlock) = ("", "", -1, false);
        for (var i = 0; i < _lines.Count;)
        {
            ct.ThrowIfCancellationRequested();
            var line = Line(i);
            if (IsBlank(i)) { i++; continue; }
            var (start, end) = (_lines[i].Start + Depth(i), _lines[i].End);
            if (line.TrimStart().StartsWith("///", StringComparison.Ordinal))
            {
                _parts.Add(new TmdlPart(TmdlKind.Note, start + 3, end));
                if (firstNote < 0) firstNote = i;
                i++;
                continue;
            }
            var isHeader = HeaderOf(start, end);
            // Words that were never seen here, right after a query or a source: what is left of a text that went on without its spaces.
            if (isAfterBlock && !_isMasked && isHeader is { } next && !AfterBlock.Contains(next.Key)) return false;
            isAfterBlock = false;
            if (isHeader is not { } header)
            {
                if (!_isMasked) return false;
                _parts.Add(new TmdlPart(TmdlKind.Expression, start, end));
                i++;
                continue;
            }
            var (key, name, sign) = header;
            var isProperty = sign < end && _text[sign] == ':';
            if (Is(key, "dataSource") && !(isProperty && name.Length == 0))
            {
                // With its description: the name is part of it too, and often is the one of the server.
                var last = LastDeeper(i);
                while (_parts.LastOrDefault()?.Kind == TmdlKind.Note) _parts.RemoveAt(_parts.Count - 1);
                _parts.Add(new TmdlPart(TmdlKind.DataSource, firstNote >= 0 ? _lines[firstNote].Start + Depth(firstNote) : start + key.Length + 1, _lines[last].End, key));
                (i, firstNote, isAfterBlock) = (last + 1, -1, true);
                continue;
            }
            firstNote = -1;
            _parts.Add(new TmdlPart(TmdlKind.Header, start, sign, key, name));
            if (Is(key, "table")) table = name;
            if (Is(key, "partition")) partition = isProperty || sign == end ? "" : _text[(sign + 1)..end].Trim();
            if (sign == end) { i++; continue; }
            if (isProperty)
            {
                _parts.Add(new TmdlPart(TmdlKind.Property, sign + 1, end, key, name));
                i++;
                continue;
            }

            var isOfTable = Is(key, "source") || Is(key, "sourceExpression") || Is(key, "pollingExpression");
            var isQuery = Is(key, "expression") || (isOfTable && !(Is(key, "source") && Is(partition, "calculated")));
            if (Content(i, sign + 1, isOfTable) is not { } content) return false;
            var deeper = LastDeeper(i);
            if (content.End > content.Start)
                _parts.Add(new TmdlPart(isQuery ? TmdlKind.Query : TmdlKind.Expression, content.Start, content.End, key, isOfTable ? table : name,
                    (content.IsBelow ? content.Start : sign + 1, Math.Max(content.End, _lines[deeper].End))));
            else if (isQuery && !_text.AsSpan(sign + 1, _lines[deeper].End - sign - 1).IsWhiteSpace()) return false;
            isAfterBlock = isQuery;
            i = content.Next;
        }
        return true;
    }

    /// <summary>What the "=" of a line gives: the rest of the line, the deeper lines below it, or what is between fences.</summary>
    /// <param name="hasNothingBelow">Nothing can belong to this line but its text: all the deeper lines are part of it.</param>
    /// <returns>Null when a fence does not close.</returns>
    private (int Start, int End, int Next, bool IsBelow)? Content(int i, int start, bool hasNothingBelow)
    {
        var rest = _text.AsSpan(start, _lines[i].End - start).Trim();
        var last = LastDeeper(i);
        if (rest.SequenceEqual(Fence))
        {
            for (var close = i + 1; close < _lines.Count; close++)
            {
                if (!Line(close).Trim().SequenceEqual(Fence)) continue;
                // Something deeper after the fence: it was not the end, and the query will not be read either.
                if (hasNothingBelow && last > close) return (start, _lines[last].End, last + 1, false);
                return close == i + 1 ? (start, start, close + 1, false) : (_lines[i + 1].Start, _lines[close - 1].End, close + 1, false);
            }
            return null;
        }
        if (rest.Length > 0) return hasNothingBelow ? (start, _lines[last].End, last + 1, false) : (start, _lines[i].End, i + 1, false);
        if (last == i) return (start, start, i + 1, false);

        var first = i + 1;
        while (IsBlank(first)) first++;
        // Spaces after the tabs are of the text: another line may have less.
        var tabs = Line(first).Length - Line(first).TrimStart('\t').Length;
        var floor = hasNothingBelow ? Depth(i) + 1 : tabs > 0 ? Math.Max(tabs, Depth(i) + 1) : Depth(first);
        var end = first;
        for (var j = first; j <= last; j++)
        {
            if (IsBlank(j)) continue;
            if (Depth(j) < floor) break;
            end = j;
        }
        return (_lines[first].Start + Depth(first), _lines[end].End, end + 1, true);
    }

    /// <summary>The key, the name and where the ":" or the "=" is (the end of the line, without one).</summary>
    private (string Key, string Name, int Sign)? HeaderOf(int start, int end)
    {
        var i = start;
        while (i < end && char.IsAsciiLetterOrDigit(_text[i])) i++;
        if (i == start || !char.IsAsciiLetter(_text[start])) return null;
        var key = _text[start..i];
        var name = "";
        while (i < end)
        {
            var c = _text[i];
            if (c is ':' or '=') return (key, name, i);
            if (char.IsWhiteSpace(c)) { i++; continue; }
            var from = i;
            if (c == '\'')
            {
                // 'it''s' is one name.
                do
                {
                    i = _text.IndexOf('\'', i + 1, end - i - 1);
                    if (i < 0) return null;
                    i++;
                } while (i < end && _text[i] == '\'');
                name = _text[(from + 1)..(i - 1)].Replace("''", "'", StringComparison.Ordinal);
            }
            else
            {
                while (i < end && !char.IsWhiteSpace(_text[i]) && _text[i] is not (':' or '=' or '\'')) i++;
                name = _text[from..i];
            }
        }
        return (key, name, end);
    }

    private ReadOnlySpan<char> Line(int i) => _text.AsSpan(_lines[i].Start, _lines[i].End - _lines[i].Start);

    private int Depth(int i) => Line(i).Length - Line(i).TrimStart().Length;

    private bool IsBlank(int i) => Line(i).IsWhiteSpace();

    /// <summary>The last line that is inside of this one.</summary>
    private int LastDeeper(int i)
    {
        var last = i;
        for (var j = i + 1; j < _lines.Count; j++)
        {
            if (Line(j).IsWhiteSpace()) continue;
            if (Depth(j) <= Depth(i)) break;
            last = j;
        }
        return last;
    }

    private static bool Is(string word, string expected) => word.Equals(expected, StringComparison.OrdinalIgnoreCase);
}
