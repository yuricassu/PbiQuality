namespace PbiQuality.PowerQuery;

/// <param name="Notice">Said in the place of the first line, when it is a whole block.</param>
internal readonly record struct HiddenRange(int Start, int End, string? Notice);

/// <summary>What was found in one file.</summary>
internal sealed class FileSecrets
{
    public List<HiddenRange> Ranges { get; } = [];
    /// <summary>What was recognized as a secret by the words around it.</summary>
    public List<string> Values { get; } = [];
    /// <summary>One of the secrets of the whole project is in the file.</summary>
    public bool HasKnown { get; set; }
}

/// <summary>One file of a project, split into its parts once, and searched as many times as needed.</summary>
internal sealed class FileScan
{
    private const int MaxNested = 6;
    /// <summary>In the last check, a query is read with this in the place of each dot: a name that was hidden is a name again, and "xxxx" is never a secret.</summary>
    private const char MaskedLetter = 'x';
    private readonly bool _isMasked;
    private readonly CancellationToken _ct;
    private readonly SourceView _file;
    private readonly JsonNode? _json;
    private readonly IReadOnlyList<TmdlPart>? _tmdl;
    private readonly bool _isBim;
    /// <summary>By where they start in the file: they are read once.</summary>
    private readonly Dictionary<int, MQuery?> _queries = [];
    /// <summary>Names of fields, already asked about.</summary>
    private readonly Dictionary<string, bool> _secretNames = new(StringComparer.Ordinal);

    // Of the search that is going on.
    private FileSecrets _found = new();
    private IReadOnlySet<string> _names = new HashSet<string>();
    private KnownSecrets? _known;

    /// <param name="isMasked">The text already went through the mask, and is being checked.</param>
    public FileScan(string path, string text, bool isMasked, CancellationToken ct)
    {
        (Path, Text, _isMasked, _ct, _file) = (path, text, isMasked, ct, SourceView.Whole(text));
        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        _isBim = extension == ".bim";
        IsOfModel = _isBim || extension == ".tmdl" || path.Split('/').SkipLast(1).Any(p => p.EndsWith(".SemanticModel", StringComparison.OrdinalIgnoreCase));
        IsEmpty = string.IsNullOrWhiteSpace(text);
        switch (extension)
        {
            case ".tmdl":
                _tmdl = TmdlText.Parse(text, isMasked, ct);
                break;
            case ".bim" or ".json" or ".pbip" or ".pbir" or ".pbism" or ".platform":
                if (!IsEmpty) _json = JsonText.Parse(text, isMasked, ct);
                break;
            default:
                IsUnknown = true;
                break;
        }
    }

    public string Path { get; }
    public string Text { get; }
    public bool IsOfModel { get; }
    public bool IsUnknown { get; }
    private bool IsEmpty { get; }
    public bool IsSplit => IsEmpty || _json is not null || _tmdl is not null;

    /// <summary>The names of the queries of the file: of the tables and of the shared ones.</summary>
    public IEnumerable<string> QueryNames()
    {
        if (_tmdl is not null) return TmdlText.NamesIn(_tmdl);
        return _isBim && _json is not null ? NamesIn(_json) : [];

        IEnumerable<string> NamesIn(JsonNode node) => node.Members.Select(m => (Key: NameOf(_file, m.Name), m.Value)).SelectMany(m =>
            Is(m.Key, "tables") || Is(m.Key, "expressions") ? m.Value.Items.Select(i => TextOf(_file, i, "name")).OfType<string>()
            : Is(m.Key, "model") || Is(m.Key, "database") || Is(m.Key, "createOrReplace") || Is(m.Key, "create") ? NamesIn(m.Value) : []);
    }

    /// <param name="names">Of all the queries of the project.</param>
    /// <param name="known">The secrets recognized in any of its files, in a second search.</param>
    public FileSecrets Search(IReadOnlySet<string> names, KnownSecrets? known)
    {
        (_found, _names, _known) = (new FileSecrets(), names, known);
        if (IsUnknown || IsEmpty) return _found;
        if (_known is not null && _tmdl is not null) HideKnown(_file); // of a JSON, only what is inside its texts: the signs between them are not of a password
        if (_tmdl is not null) foreach (var part in _tmdl) { _ct.ThrowIfCancellationRequested(); SearchPart(part); }
        else if (_json is not null) SearchJson(_file, _json, "", "", null, _isBim, 0);
        else SearchFree(_file, isNote: false, 0); // it will not be shown, but its secrets are looked for in the others
        return _found;
    }

    private void Hide(SourceView view, int start, int end, string? value, string? notice = null)
    {
        foreach (var (from, to) in view.InFile(start, end))
        {
            _found.Ranges.Add(new HiddenRange(from, to, notice));
            notice = notice is null ? null : Masked.Dots; // said once
        }
        if (value is not null) AddValue(value);
    }

    /// <summary>In the last check, a secret of many lines is one group of dots in each.</summary>
    private void AddValue(string value)
    {
        if (!_isMasked || value.Any(c => c is not (Masked.Dot or MaskedLetter) && !char.IsWhiteSpace(c))) _found.Values.Add(value);
    }

    private void Hide(SourceView view, IEnumerable<SecretSpan> spans)
    {
        foreach (var span in spans)
        {
            Hide(view, span.Start, span.End, span.IsOnlyHere ? null : span.Value);
            if (!span.IsOnlyHere) AddValue(view.Text[span.Start..span.End].Trim('{', '}', '\'', '"', ' '));
        }
    }

    private void HideAll(SourceView view, string? value) => Hide(view, 0, view.Text.Length, value);

    private void HideKnown(SourceView view)
    {
        foreach (var (start, end) in _known!.In(view.Text, _ct))
        {
            _found.HasKnown = true;
            Hide(view, start, end, null);
        }
    }

    // TMDL

    private void SearchPart(TmdlPart part)
    {
        var view = _file.Slice(part.Start, part.End);
        switch (part.Kind)
        {
            case TmdlKind.Header or TmdlKind.Note:
                SearchFree(view, isNote: true, 0);
                break;
            case TmdlKind.Property or TmdlKind.Expression:
                var isDax = part.Kind == TmdlKind.Expression && !Is(part.Key, "annotation") && !Is(part.Key, "extendedProperty");
                SearchFree(view, isNote: false, 0, isWritten: !isDax);
                if (isDax)
                {
                    SearchDax(view, part.Name);
                    break;
                }
                var value = view.Text.Trim();
                var content = value is ['"', .., '"'] && value.Length > 1 ? value[1..^1] : value;
                if (Secrets.IsInField(part.Key, content, isMask: true) || Secrets.IsInField(part.Name, content, isMask: true))
                    HideAll(view.Slice(view.Text.Length - view.Text.TrimStart().Length, view.Text.TrimEnd().Length), Secrets.WithoutScheme(content));
                break;
            case TmdlKind.Query:
                if (!SearchQuery(view, part.Name)) HideBlock(_file.Slice(part.Wide.Start, part.Wide.End), Masked.UnreadQuery);
                break;
            case TmdlKind.DataSource:
                HideBlock(view, Masked.OldSource);
                break;
        }
    }

    /// <summary>DAX may have the name of a secret and be only code: "measure Senha = COUNTROWS(…)". It is one only when it is nothing but texts.</summary>
    private void SearchDax(SourceView view, string name)
    {
        if (!IsSecretName(name) || !Secrets.OnlyTexts().IsMatch(view.Text)) return;
        var texts = Secrets.Quoted().Matches(view.Text);
        var whole = string.Concat(texts.Select(t => t.Value[1..^1]));
        if (!Secrets.IsInField(name, whole, isMask: true)) return;
        foreach (System.Text.RegularExpressions.Match text in texts) HideAll(view.Slice(text.Index + 1, text.Index + text.Length - 1), null);
        AddValue(Secrets.WithoutScheme(whole));
    }

    private bool IsSecretName(string name)
    {
        if (!_secretNames.TryGetValue(name, out var isSecret)) isSecret = _secretNames[name] = Secrets.IsSecretName(name);
        return isSecret;
    }

    /// <summary>All of it goes. Its secrets are still looked for in the rest.</summary>
    private void HideBlock(SourceView view, string notice)
    {
        Hide(view, view.Text.Length - view.Text.TrimStart().Length, view.Text.TrimEnd().Length, null, notice);
        SearchFree(view, isNote: false, 0);
    }

    // JSON

    /// <param name="key">The name this value was given to; the items of a list have the one of the list.</param>
    /// <param name="table">The table it is in, in a model.bim.</param>
    /// <param name="owner">The name of a secret, given to something this value is inside of: { "accessToken": { "expr": { "Literal": { "Value": "x" } } } }.</param>
    private void SearchJson(SourceView view, JsonNode node, string key, string table, string? owner, bool isBim, int nested)
    {
        switch (node.Kind)
        {
            case JsonKind.Text:
                var text = view.Unescaped(node.Start, node.End);
                var isCode = Is(key, "expression") || Is(key, "query");
                SearchFree(text, Is(key, "description"), nested, isWritten: !isCode);
                if (isCode && owner is not null) SearchDax(text, owner);
                else if (Secrets.IsInField(key, text.Text, isMask: true) || IsOfOwner(text.Text)) HideAll(text, Secrets.WithoutScheme(text.Text.Trim('\'')));
                break;
            case JsonKind.Other:
                var word = view.Slice(node.Start, node.End);
                if (_known is not null) HideKnown(word);
                if (Secrets.IsInField(key, word.Text, isMask: true) || IsOfOwner(word.Text)) HideAll(word, word.Text);
                break;
            case JsonKind.Array:
                // A text of many lines, one in each item: something may start in one and end in another.
                if (node.Items.Count > 1 && node.Items.All(i => i.Kind == JsonKind.Text) && isBim)
                {
                    var joined = Joined(view, node);
                    SearchFree(joined, Is(key, "description"), nested);
                    if (Is(key, "expression") && owner is not null) SearchDax(joined, owner);
                }
                foreach (var item in node.Items) SearchJson(view, item, key, table, owner, isBim, nested);
                break;
            case JsonKind.Object:
                _ct.ThrowIfCancellationRequested();
                var name = TextOf(view, node, "name");
                if (isBim && Is(key, "tables")) table = name ?? "";
                // { "name": "Password", "value": "x" }; a name written twice is each of them.
                var named = node.Members.Where(m => m.Value.Kind == JsonKind.Text && NameOf(view, m.Name) is var n && (Is(n, "name") || Is(n, "key")))
                    .Select(m => NameOf(view, m.Value)).FirstOrDefault(IsSecretName);
                // The language of the questions, inside of a model: its entities have the names of the tables and of the columns.
                var isLanguage = (nested > 0 || Is(key, "content")) && node.Members.Any(m => Is(NameOf(view, m.Name), "Language"));
                foreach (var member in node.Members)
                {
                    var memberName = view.Unescaped(member.Name.Start, member.Name.End);
                    SearchFree(memberName, isNote: true, nested);
                    if (isBim && Is(memberName.Text, "dataSources")) HideSources(view, member.Value);
                    var given = memberName.Text;
                    var inside = owner == NoOwner || (isLanguage && Is(given, "Entities")) ? NoOwner : named is not null && (given.Contains("value", StringComparison.OrdinalIgnoreCase) || Is(given, "expression")) ? named : IsSecretName(given) ? given : owner;
                    if (isBim && QueryIn(view, key, given, node, table, name) is { } query) SearchJsonQuery(view, member.Value, query);
                    else SearchJson(view, member.Value, given, table, inside, isBim, nested);
                }
                break;
        }

        bool IsOfOwner(string text) => owner is not null && !NotValues.Contains(key) && Secrets.IsInField(owner, text.Trim('\''), isMask: true);
    }

    /// <summary>From here on, the name of a field says nothing about what is inside of it.</summary>
    private const string NoOwner = "";

    /// <summary>Fields that say what a value is, or where it comes from.</summary>
    private static readonly HashSet<string> NotValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "type", "kind", "name", "key", "description", "displayName", "title", "$schema", "format", "formatString", "dataType", "lineageTag", "Entity", "Property", "Source", "Schema",
        "queryRef", "nativeQueryRef", "Version", "expression", "query",
    };

    /// <returns>The name of the query, when this member has one: the table, or its own.</returns>
    private static string? QueryIn(SourceView view, string key, string member, JsonNode node, string table, string? name)
    {
        if (Is(key, "refreshPolicy") && (Is(member, "sourceExpression") || Is(member, "pollingExpression"))) return table;
        if (!Is(member, "expression")) return null;
        if (Is(key, "expressions")) return name ?? "";
        return Is(key, "source") && !Is(TextOf(view, node, "type"), "calculated") ? table : null;
    }

    private void SearchJsonQuery(SourceView view, JsonNode node, string name)
    {
        var texts = node.Kind == JsonKind.Text ? [node] : node.Items;
        if (node.Kind is JsonKind.Object or JsonKind.Other || texts.Any(t => t.Kind != JsonKind.Text))
        {
            // Not the form of a query: nothing is shown, and what it has is still looked for in the rest.
            if (view.Text.AsSpan(node.Start, node.End - node.Start).SequenceEqual("null")) return;
            Hide(view, node.Start, node.End, null, $"\"{Masked.UnreadQuery}\"");
            SearchJson(view, node, "value", "", IsSecretName(name) || Secrets.IsInParameter(name, "S3gredo", isMask: true) ? name : null, isBim: true, 0);
        }
        else if (texts.Count > 0)
        {
            var query = node.Kind == JsonKind.Text ? view.Unescaped(node.Start, node.End) : Joined(view, node);
            if (!SearchQuery(query, name)) HideBlock(query, Masked.UnreadQuery);
        }
    }

    private void HideSources(SourceView view, JsonNode node)
    {
        if (node is { Kind: JsonKind.Array, Items.Count: 0 }) return;
        // Between quotes, as a text: it can be read again to be checked.
        if (node.Kind == JsonKind.Text) Hide(view, node.Start, node.End, null, Masked.OldSource);
        else Hide(view, node.Start, node.End, null, $"\"{Masked.OldSource}\"");
    }

    private static SourceView Joined(SourceView view, JsonNode node) => SourceView.Joined([.. node.Items.Select(i => view.Unescaped(i.Start, i.End))]);

    private static string NameOf(SourceView view, JsonNode name) => view.Unescaped(name.Start, name.End).Text;

    private static string? TextOf(SourceView view, JsonNode node, string member) =>
        node.Members.FirstOrDefault(m => Is(NameOf(view, m.Name), member)).Value is { Kind: JsonKind.Text } value ? view.Unescaped(value.Start, value.End).Text : null;

    // Texts that are not a query

    /// <param name="isWritten">It may be words of a person, and not a language with "=" of its own.</param>
    private void SearchFree(SourceView view, bool isNote, int nested, bool isCode = false, bool isWritten = false)
    {
        var text = view.Text;
        if (_known is not null && (_tmdl is null || view.IsRewritten)) HideKnown(view);
        if (text.AsSpan().TrimStart() is ['{' or '[', ..] && !isCode)
        {
            if (nested >= MaxNested)
            {
                HideAll(view, null); // nothing of Power BI goes this deep
                return;
            }
            if (JsonText.Parse(text, _isMasked, _ct) is { } json)
            {
                SearchJson(view, json, "", "", null, isBim: false, nested + 1);
                return;
            }
        }
        if (!Secrets.MayHave(text)) return;
        isWritten |= isNote;
        SearchPiece(view, isNote, isCode, isWritten);
        // By itself, each line has a start and an end, and so does each text between quotes.
        if (text.AsSpan().ContainsAny('\r', '\n'))
            foreach (var (start, end) in Masked.LinesOf(text)) SearchPiece(Trimmed(view.Slice(start, end)), isNote, isCode, isWritten);
        foreach (System.Text.RegularExpressions.Match quoted in Secrets.Quoted().Matches(text))
        {
            _ct.ThrowIfCancellationRequested();
            var inside = view.Slice(quoted.Index + 1, quoted.Index + quoted.Length - 1);
            var isAsIs = !inside.Text.Contains('"');
            var spans = Secrets.PlacesInText(isAsIs ? inside.Text : inside.Text.Replace("\"\"", "\"", StringComparison.Ordinal), isQuery: false, _ct).Where(s => !_names.Contains(s.Value)).ToList();
            if (isAsIs) Hide(inside, spans);
            else if (spans.Count > 0)
            {
                HideAll(inside, null);
                foreach (var span in spans) AddValue(span.Value);
            }
        }
    }

    private void SearchPiece(SourceView view, bool isNote, bool isCode, bool isWritten)
    {
        _ct.ThrowIfCancellationRequested();
        Hide(view, Secrets.PlacesInNote(view.Text, _names, isCode, isWritten, _ct));
        if (!isNote) Hide(view, Secrets.PlacesInText(view.Text, isQuery: false, _ct).Where(s => !_names.Contains(s.Value)));
    }

    private static SourceView Trimmed(SourceView view) => view.Slice(view.Text.Length - view.Text.TrimStart().Length, view.Text.Length);

    // Queries

    /// <returns>False when the query cannot be read, and nothing can be said about where its texts are.</returns>
    private bool SearchQuery(SourceView view, string name)
    {
        if (string.IsNullOrWhiteSpace(view.Text)) return true;
        if (_known is not null && (_tmdl is null || view.IsRewritten)) HideKnown(view);
        var at = view.InFile(0, view.Text.Length).First().Start;
        if (!_queries.TryGetValue(at, out var query)) query = _queries[at] = MQuery.Parse(_isMasked ? view.Text.Replace(Masked.Dot, MaskedLetter) : view.Text, _ct);
        if (query is null) return false;

        foreach (var token in query.Tokens)
        {
            if (token.Kind == MTokenKind.Comment) SearchFree(view.Slice(token.Start, token.Start + token.Text.Length), isNote: true, 0, isCode: true);
            if (token.Kind is not (MTokenKind.Text or MTokenKind.QuotedName)) continue;
            _ct.ThrowIfCancellationRequested();
            var inside = Inside(view, token);
            var isWritten = inside.Text.Length == token.Value.Length; // with escapes, a place in the value is not a place in the text
            var spans = Secrets.PlacesInText(token.Value, isQuery: true, _ct);
            if (spans.Count > 0 && (!isWritten || Secrets.NeedsWholeText(token.Value)))
            {
                HideAll(inside, null);
                foreach (var span in spans) AddValue(span.Value);
            }
            else Hide(inside, spans);
            if (_known is not null && !isWritten && _known.In(token.Value, _ct).Any())
            {
                _found.HasKnown = true;
                HideAll(inside, null);
            }
        }

        var items = query.Items;
        var isBasic = new Lazy<bool>(() => items.Any(t => t.Kind == MTokenKind.Text && t.Value.Trim().Equals("Basic", StringComparison.OrdinalIgnoreCase)));
        var renames = new HashSet<int>(); // where the new names of columns are
        for (var i = 0; i + 2 < items.Count; i++)
        {
            if (i % 1024 == 0) _ct.ThrowIfCancellationRequested();
            var item = items[i];
            if (item.Role == MRole.Binding)
            {
                if (IsSecretName(item.Value)) HideValue(i + 2, items.Count, v => Secrets.IsInField(item.Value, v, isMask: true));
            }
            else if (item.IsReference && items[i + 1].Is("("))
            {
                if (item.Value == "Text.ToBinary" && RunAt(i + 2, items.Count) is { Count: > 0 } login && Secrets.PasswordOfUser(ValueOf(login)) is { } password && isBasic.Value)
                {
                    HideRun(login);
                    AddValue(password);
                }
                else if (item.Value == "Table.RenameColumns" && query.Inside(i + 1) is var arguments)
                {
                    // Only the pairs of the list itself, and not what a function in it is given.
                    for (var (r, others) = (query.FirstArgument(arguments).End, 0); r < arguments.End; r++)
                    {
                        if (items[r].Is("(") || items[r].Is("[")) others++;
                        else if (items[r].Is(")") || items[r].Is("]")) others--;
                        else if (others == 0) renames.Add(r);
                    }
                }
                // Record.AddField(options, "Password", "x")
                else if (item.Value == "Record.AddField" && query.FirstArgument(query.Inside(i + 1)).End is var comma && comma + 3 < items.Count && items[comma + 1].Kind == MTokenKind.Text
                    && IsSecretName(items[comma + 1].Value) && items[comma + 2].Is(","))
                    HideValue(comma + 3, items.Count, v => Secrets.IsInField(items[comma + 1].Value, v, isMask: true));
            }
            else if (item.Kind == MTokenKind.Text && items[i + 1].Is("&") && Secrets.IsOpenEnd(item.Value))
            {
                // "…;pwd=" & "x"; and ";Encrypt=yes" after it is not the password.
                if (RunAt(i + 2, items.Count) is { Count: > 0 } run && ValueOf(run) is var rest && rest.TrimStart() is not ([';' or '&', ..] or "")) { HideRun(run); AddValue(rest); }
            }
            // {"Password", "x"}: a line of a list of names and values. {"Senha", "Nome"} may be two columns.
            else if (item.Kind == MTokenKind.Text && i > 0 && !renames.Contains(i) && items[i - 1].Is("{") && items[i + 1].Is(",") && i + 3 < items.Count && items[i + 2].Kind == MTokenKind.Text && items[i + 3].Is("}")
                && items[i + 2].Value is var second && second.AsSpan().ContainsAny("0123456789!@#$%&*") && IsSecretName(item.Value) && Secrets.IsInField(item.Value, second, isMask: true))
            {
                HideRun([i + 2]);
                AddValue(Secrets.WithoutScheme(second));
            }
        }
        SearchParameter();
        return true;

        string ValueOf(List<int> run) => string.Concat(run.Select(r => items[r].Value));

        void HideRun(List<int> run)
        {
            foreach (var r in run)
            {
                if (Secrets.WithoutScheme(items[r].Value + " ").Length == 0) continue; // "Basic "
                var token = query.Tokens[items[r].Position];
                HideAll(token.Kind == MTokenKind.Text ? Inside(view, token) : view.Slice(token.Start, token.Start + token.Text.Length), null);
            }
        }

        // The texts and numbers that start here, joined by "&".
        List<int> RunAt(int start, int end)
        {
            var run = new List<int>();
            for (var i = start; i < end; i++)
            {
                if (items[i].Kind is MTokenKind.Text or MTokenKind.Number)
                {
                    if (run.Count > 0 && !(items[i - 1].Is("&") || items[i - 1].Is("("))) break;
                    run.Add(i);
                }
                else if (!(items[i].Is("&") || items[i].Is("(") || (items[i].Is(")") && i + 1 < end && items[i + 1].Is("&")))) break;
            }
            return run;
        }

        // What a name is given, to its end: texts joined, in parentheses, in the branches of an if, or in a function that only changes a text. Any other
        // function brings the value from somewhere else, and its texts are not it.
        void HideValue(int start, int end, Func<string, bool> isSecret)
        {
            var depth = 0;
            for (var i = start; i < end; i++)
            {
                var item = items[i];
                if (item.Is("(") && i > start && items[i - 1].IsReference && !OfText.Contains(items[i - 1].Value)) i = query.Inside(i).End;
                else if (item.Is("[")) i = query.Inside(i).End;
                else if (item.Is("(") || item.Is("{")) depth++;
                else if (item.Is(")") || item.Is("}") || item.Is("]")) { if (--depth < 0) return; }
                else if ((item.Is(",") && depth == 0) || item.IsKeyword("in") || item.IsKeyword("let") || item.IsKeyword("each") || item.IsKeyword("meta")) return;
                else if (item.Kind is MTokenKind.Text or MTokenKind.Number && !IsCompared(i))
                {
                    var run = RunAt(i, end);
                    if (ValueOf(run) is var whole && isSecret(whole))
                    {
                        HideRun(run);
                        AddValue(Secrets.WithoutScheme(whole));
                    }
                    for (; i < run[^1]; i++) if (items[i].Is("(")) depth++; else if (items[i].Is(")")) depth--;
                }
            }
        }

        // if Ambiente = "prod" then …
        bool IsCompared(int i) => IsSign(i + 1) || (IsSign(i - 1) && !(i > 1 && items[i - 2].Role == MRole.Binding));

        bool IsSign(int i) => i >= 0 && i < items.Count && (items[i].Is("=") || items[i].Is("<>") || items[i].Is("<") || items[i].Is(">") || items[i].Is("<=") || items[i].Is(">="));

        // SenhaApi: its value, the ones it offers and the one it starts with. A query that calls a function brings the value from somewhere else.
        void SearchParameter()
        {
            if (!Secrets.IsInParameter(name, "S3gredoS3gredo", isMask: true)) return;
            var (field, isMeta) = ("", false);
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (!isMeta && item.Is("(") && i > 0 && items[i - 1].IsReference && !OfText.Contains(items[i - 1].Value)) return;
                isMeta |= item.IsKeyword("meta");
                if (item.Role == MRole.Binding) field = item.Value;
                else if (item.Kind is MTokenKind.Text or MTokenKind.Number && (!isMeta || field is "List" or "DefaultValue" or "AllowedValues") && !IsCompared(i))
                {
                    var run = RunAt(i, items.Count);
                    if (ValueOf(run) is var whole && Secrets.IsInParameter(name, whole, isMask: true))
                    {
                        HideRun(run);
                        AddValue(Secrets.WithoutScheme(whole));
                    }
                    i = run[^1];
                }
            }
        }
    }

    /// <summary>Functions that give back the text they receive, or almost.</summary>
    private static readonly HashSet<string> OfText = new(StringComparer.Ordinal)
    {
        "Text.From", "Text.Trim", "Text.TrimStart", "Text.TrimEnd", "Text.Combine", "Text.Lower", "Text.Upper", "Text.Clean", "Text.Reverse", "Text.ToBinary", "Binary.ToText", "Binary.FromText",
        "Number.ToText", "Character.FromNumber", "Uri.EscapeDataString",
    };

    private static SourceView Inside(SourceView view, MToken token) =>
        view.Slice(token.Start + (token.Kind == MTokenKind.QuotedName ? 2 : 1), token.Start + token.Text.Length - 1);

    private static bool Is(string? word, string expected) => string.Equals(word, expected, StringComparison.OrdinalIgnoreCase);
}
