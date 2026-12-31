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
        else if (_json is not null) SearchJson(_file, _json, "", "", _isBim, 0);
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
            Hide(view, span.Start, span.End, span.Value);
            AddValue(view.Text[span.Start..span.End].Trim('{', '}', '\'', '"', ' '));
        }
    }

    private void HideAll(SourceView view, string? value) => Hide(view, 0, view.Text.Length, value);

    private void HideKnown(SourceView view)
    {
        foreach (var (start, end) in _known!.In(view.Text))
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
                SearchFree(view, isNote: false, 0);
                var value = view.Text.Trim();
                var isText = value is ['"', .., '"'] && value.Length > 1;
                // DAX may start with the name of a secret and be only code: "measure Senha = COUNTROWS(…)".
                if (!isText && part.Kind == TmdlKind.Expression && !Is(part.Key, "annotation")) break;
                var content = isText ? value[1..^1] : value;
                if (Secrets.IsInField(part.Key, content) || Secrets.IsInField(part.Name, content)) HideAll(_file.Slice(part.Start + view.Text.Length - view.Text.TrimStart().Length, part.Start + view.Text.TrimEnd().Length), Secrets.WithoutScheme(content));
                break;
            case TmdlKind.Query:
                if (!SearchQuery(view, part.Name)) HideBlock(_file.Slice(part.Wide.Start, part.Wide.End), Masked.UnreadQuery);
                break;
            case TmdlKind.DataSource:
                HideBlock(view, Masked.OldSource);
                break;
        }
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
    private void SearchJson(SourceView view, JsonNode node, string key, string table, bool isBim, int nested)
    {
        switch (node.Kind)
        {
            case JsonKind.Text:
                var text = view.Unescaped(node.Start, node.End);
                SearchFree(text, Is(key, "description"), nested);
                if (Secrets.IsInField(key, text.Text)) HideAll(text, Secrets.WithoutScheme(text.Text));
                break;
            case JsonKind.Other:
                var word = view.Slice(node.Start, node.End);
                if (_known is not null) HideKnown(word);
                if (Secrets.IsInField(key, word.Text)) HideAll(word, word.Text);
                break;
            case JsonKind.Array:
                // A text of many lines, one in each item: something may start in one and end in another.
                if (node.Items.Count > 1 && node.Items.All(i => i.Kind == JsonKind.Text) && isBim) SearchFree(Joined(view, node), Is(key, "description"), nested);
                foreach (var item in node.Items) SearchJson(view, item, key, table, isBim, nested);
                break;
            case JsonKind.Object:
                _ct.ThrowIfCancellationRequested();
                var name = TextOf(view, node, "name");
                if (isBim && Is(key, "tables")) table = name ?? "";
                // { "name": "Password", "value": "x" }
                if (name is not null && node.Members.FirstOrDefault(m => Is(NameOf(view, m.Name), "value")).Value is { Kind: JsonKind.Text } value
                    && view.Unescaped(value.Start, value.End) is var given && Secrets.IsInField(name, given.Text)) HideAll(given, Secrets.WithoutScheme(given.Text));
                foreach (var member in node.Members)
                {
                    var memberName = view.Unescaped(member.Name.Start, member.Name.End);
                    SearchFree(memberName, isNote: true, nested);
                    if (isBim && Is(memberName.Text, "dataSources")) HideSources(view, member.Value);
                    if (isBim && QueryIn(view, key, memberName.Text, node, table, name) is { } query) SearchJsonQuery(view, member.Value, query);
                    else SearchJson(view, member.Value, memberName.Text, table, isBim, nested);
                }
                break;
        }
    }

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
        var isText = texts.All(t => t.Kind == JsonKind.Text);
        if (!isText) Hide(view, node.Start, node.End, null, $"\"{Masked.UnreadQuery}\"");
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

    private void SearchFree(SourceView view, bool isNote, int nested, bool isCode = false)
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
                SearchJson(view, json, "", "", isBim: false, nested + 1);
                return;
            }
        }
        if (!Secrets.MayHave(text)) return;
        SearchPiece(view, isNote, isCode);
        // By itself, each line has a start and an end, and so does each text between quotes.
        if (text.AsSpan().ContainsAny('\r', '\n'))
            foreach (var (start, end) in Masked.LinesOf(text)) SearchPiece(Trimmed(view.Slice(start, end)), isNote, isCode);
        foreach (System.Text.RegularExpressions.Match quoted in Secrets.Quoted().Matches(text))
        {
            var inside = view.Slice(quoted.Index + 1, quoted.Index + quoted.Length - 1);
            var isWritten = !inside.Text.Contains('"');
            var spans = Secrets.PlacesInText(isWritten ? inside.Text : inside.Text.Replace("\"\"", "\"", StringComparison.Ordinal)).Where(s => !_names.Contains(s.Value)).ToList();
            if (isWritten) Hide(inside, spans);
            else if (spans.Count > 0)
            {
                HideAll(inside, null);
                foreach (var span in spans) AddValue(span.Value);
            }
        }
    }

    private void SearchPiece(SourceView view, bool isNote, bool isCode)
    {
        Hide(view, Secrets.PlacesInNote(view.Text, _names, isCode));
        if (!isNote) Hide(view, Secrets.PlacesInText(view.Text).Where(s => !_names.Contains(s.Value)));
    }

    private static SourceView Trimmed(SourceView view) => view.Slice(view.Text.Length - view.Text.TrimStart().Length, view.Text.Length);

    // Queries

    /// <returns>False when the query cannot be read, and nothing can be said about where its texts are.</returns>
    private bool SearchQuery(SourceView view, string name)
    {
        if (string.IsNullOrWhiteSpace(view.Text)) return true;
        if (_known is not null && (_tmdl is null || view.IsRewritten)) HideKnown(view);
        var at = view.InFile(0, view.Text.Length).First().Start;
        if (!_queries.TryGetValue(at, out var query)) query = _queries[at] = MQuery.Parse(_isMasked ? view.Text.Replace(Masked.Dot, MaskedLetter) : view.Text);
        if (query is null) return false;

        foreach (var token in query.Tokens)
        {
            if (token.Kind == MTokenKind.Comment) SearchFree(view.Slice(token.Start, token.Start + token.Text.Length), isNote: true, 0, isCode: true);
            if (token.Kind is not (MTokenKind.Text or MTokenKind.QuotedName)) continue;
            _ct.ThrowIfCancellationRequested();
            var inside = Inside(view, token);
            var isWritten = inside.Text.Length == token.Value.Length; // with escapes, a place in the value is not a place in the text
            var spans = Secrets.PlacesInText(token.Value);
            if (spans.Count > 0 && (!isWritten || Secrets.NeedsWholeText(token.Value)))
            {
                HideAll(inside, null);
                foreach (var span in spans) AddValue(span.Value);
            }
            else Hide(inside, spans);
            if (_known is not null && !isWritten && _known.In(token.Value).Any())
            {
                _found.HasKnown = true;
                HideAll(inside, null);
            }
        }

        var items = query.Items;
        var isBasic = new Lazy<bool>(() => items.Any(t => t.Kind == MTokenKind.Text && t.Value.Trim().Equals("Basic", StringComparison.OrdinalIgnoreCase)));
        for (var i = 0; i + 2 < items.Count; i++)
        {
            var value = items[i + 2];
            if (value.Kind != MTokenKind.Text) continue;
            if (items[i].Role == MRole.Binding && Secrets.IsInField(items[i].Value, value.Value)) HideItem(value, Secrets.WithoutScheme(value.Value));
            if (items[i].IsReference && items[i].Value == "Text.ToBinary" && items[i + 1].Is("(") && Secrets.PasswordOfUser(value.Value) is { } password && isBasic.Value) HideItem(value, password);
        }
        SearchParameter();
        return true;

        void HideItem(MItem item, string value)
        {
            var token = query.Tokens[item.Position];
            HideAll(token.Kind == MTokenKind.Text ? Inside(view, token) : view.Slice(token.Start, token.Start + token.Text.Length), value);
        }

        // SenhaApi: its value, the ones it offers and the one it starts with. A query that calls a function brings the value from somewhere else.
        void SearchParameter()
        {
            var (field, isMeta) = ("", false);
            foreach (var item in items)
            {
                if (!isMeta && item.Is("(")) return;
                isMeta |= item.IsKeyword("meta");
                if (item.Role == MRole.Binding) field = item.Value;
                else if (item.Kind is MTokenKind.Text or MTokenKind.Number && (!isMeta || field is "List" or "DefaultValue") && Secrets.IsInParameter(name, item.Value))
                    HideItem(item, Secrets.WithoutScheme(item.Value));
            }
        }
    }

    private static SourceView Inside(SourceView view, MToken token) =>
        view.Slice(token.Start + (token.Kind == MTokenKind.QuotedName ? 2 : 1), token.Start + token.Text.Length - 1);

    private static bool Is(string? word, string expected) => string.Equals(word, expected, StringComparison.OrdinalIgnoreCase);
}
