namespace PbiQuality.PowerQuery;

internal enum MRole
{
    None,
    /// <summary>Name that gets a value: a step of a let, or a field of a record.</summary>
    Binding,
    /// <summary>Field that is read: [Name of the field].</summary>
    Field,
    Keyword,
}

/// <param name="Position">Index of the token in the whole text, comments and spaces included.</param>
internal sealed record MItem(MTokenKind Kind, string Value, MRole Role, int Position)
{
    public bool Is(string symbol) => Kind == MTokenKind.Symbol && Value == symbol;
    public bool IsKeyword(string word) => Role == MRole.Keyword && Value == word;

    /// <summary>Stands for a value: a step, a parameter, another query or a function.</summary>
    public bool IsReference => Kind is MTokenKind.Name or MTokenKind.QuotedName && Role == MRole.None;
}

/// <param name="Start">First item of the expression.</param>
/// <param name="End">One past the last.</param>
internal sealed record MStep(string Name, int Start, int End);

/// <summary>
/// The structure of a query that the rules need: the steps of the outer let and what each name is. Not a full syntax tree.
/// </summary>
internal sealed class MQuery
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "and", "as", "each", "else", "error", "false", "if", "in", "is", "let", "meta", "not", "null", "nullable", "optional", "or",
        "otherwise", "section", "shared", "then", "true", "try", "type",
        "#infinity", "#nan",
    };

    private MQuery(IReadOnlyList<MToken> tokens, IReadOnlyList<MItem> items, IReadOnlyList<MStep> steps, int? resultStart, IReadOnlyList<(string Text, int Position)> comments) =>
        (Tokens, Items, Steps, ResultStart, Comments) = (tokens, items, steps, resultStart, comments);

    /// <summary>All of them, spaces and comments included: <see cref="MItem.Position"/> is an index of this list.</summary>
    public IReadOnlyList<MToken> Tokens { get; }
    public IReadOnlyList<MItem> Items { get; }
    public IReadOnlyList<MStep> Steps { get; }

    /// <summary>First item after the "in" of the outer let.</summary>
    public int? ResultStart { get; }

    public IReadOnlyList<(string Text, int Position)> Comments { get; }

    /// <returns>Null when the text is empty or its strings, brackets or let…in do not close: nothing can be said about it.</returns>
    public static MQuery? Parse(string? m, CancellationToken ct = default)
    {
        var tokens = MTokenizer.Tokenize(m, ct);
        if (tokens.Any(t => t.Kind == MTokenKind.Unknown)) return null;

        var comments = new List<(string, int)>();
        var significant = new List<(MToken Token, int Position)>();
        for (var p = 0; p < tokens.Count; p++)
        {
            if (tokens[p].Kind == MTokenKind.Comment) comments.Add((tokens[p].Text, p));
            else if (tokens[p].Kind != MTokenKind.Whitespace) significant.Add((tokens[p], p));
        }
        if (significant.Count == 0) return null;

        var items = new List<MItem>();
        var steps = new List<MStep>();
        var open = new Stack<string>(); // "(", "[", "{" or "let"
        bool hasOuter = false, isOuterOpen = false, expectsName = false;
        int? resultStart = null;
        (string Name, int Start)? step = null;

        for (var i = 0; i < significant.Count; i++)
        {
            if (i % 4096 == 0) ct.ThrowIfCancellationRequested();
            var (token, position) = significant[i];
            var isName = token.Kind is MTokenKind.Name or MTokenKind.QuotedName;

            if (expectsName && open.TryPeek(out var where) && (isName || (where == "[" && token.Kind == MTokenKind.Number)))
            {
                expectsName = false;
                var name = token.Value;
                if (where == "[" && token.Kind != MTokenKind.QuotedName)
                {
                    // [Name of the field]: inside brackets a name may have spaces, and may be a keyword.
                    while (i + 1 < significant.Count && significant[i + 1].Token.Kind is MTokenKind.Name or MTokenKind.Number)
                        name += " " + significant[++i].Token.Value;
                }
                var isBinding = i + 1 < significant.Count && significant[i + 1].Token is { Kind: MTokenKind.Symbol, Value: "=" };
                if (where == "let" && !isBinding) return null;
                items.Add(new MItem(MTokenKind.Name, name, isBinding ? MRole.Binding : MRole.Field, position));
                if (where == "let" && isOuterOpen && open.Count == 1) step = (name, items.Count + 1); // after the "="
                continue;
            }
            expectsName = false;

            if (token.Kind == MTokenKind.Name && Keywords.Contains(token.Value))
            {
                if (token.Value == "let")
                {
                    if (!hasOuter && open.Count == 0) hasOuter = isOuterOpen = true;
                    open.Push("let");
                    expectsName = true;
                }
                else if (token.Value == "in")
                {
                    if (!open.TryPop(out var opened) || opened != "let") return null;
                    if (isOuterOpen && open.Count == 0)
                    {
                        CloseStep();
                        isOuterOpen = false;
                        resultStart = items.Count + 1;
                    }
                }
                items.Add(new MItem(token.Kind, token.Value, MRole.Keyword, position));
                continue;
            }

            if (token.Kind == MTokenKind.Symbol)
            {
                switch (token.Value)
                {
                    case "(" or "{" or "[":
                        open.Push(token.Value);
                        expectsName = token.Value == "[";
                        break;
                    case ")" or "}" or "]":
                        if (!open.TryPop(out var opened) || opened != (token.Value switch { ")" => "(", "}" => "{", _ => "[" })) return null;
                        break;
                    case "," when open.TryPeek(out var inside):
                        if (inside == "let" && isOuterOpen && open.Count == 1) CloseStep();
                        expectsName = inside is "let" or "[";
                        break;
                }
            }
            items.Add(new MItem(token.Kind, token.Value, MRole.None, position));
        }

        return open.Count > 0 ? null : new MQuery(tokens, items, steps, resultStart, comments);

        void CloseStep()
        {
            if (step is { } s) steps.Add(new MStep(s.Name, s.Start, items.Count));
            step = null;
        }
    }

    /// <summary>
    /// What these items say, without spaces and comments. The length tells where each piece ends: two different queries never give the
    /// same text. #"Fonte" and Fonte are the same name.
    /// </summary>
    public string Code(int start, int end) =>
        string.Concat(Items.Skip(start).Take(end - start).Select(i => $"{(int)(i.Kind == MTokenKind.QuotedName ? MTokenKind.Name : i.Kind)},{(int)i.Role},{i.Value.Length}:{i.Value};"));

    /// <summary>Items between the brackets that open at <paramref name="opening"/>, which are known to close.</summary>
    public (int Start, int End) Inside(int opening)
    {
        var depth = 0;
        for (var i = opening; i < Items.Count; i++)
        {
            if (Items[i].Is("(") || Items[i].Is("[") || Items[i].Is("{")) depth++;
            else if ((Items[i].Is(")") || Items[i].Is("]") || Items[i].Is("}")) && --depth == 0) return (opening + 1, i);
        }
        return (opening + 1, Items.Count);
    }

    /// <summary>The first argument among these items: up to a comma that is not inside other brackets or a let.</summary>
    public (int Start, int End) FirstArgument((int Start, int End) arguments)
    {
        var depth = 0;
        for (var i = arguments.Start; i < arguments.End; i++)
        {
            if (Items[i].Is("(") || Items[i].Is("[") || Items[i].Is("{") || Items[i].IsKeyword("let")) depth++;
            else if (Items[i].Is(")") || Items[i].Is("]") || Items[i].Is("}") || Items[i].IsKeyword("in")) depth--;
            else if (depth == 0 && Items[i].Is(",")) return (arguments.Start, i);
        }
        return arguments;
    }

    /// <summary>The step an item is in, by its index; null outside the outer let.</summary>
    public int? StepOfItem(int item)
    {
        for (var s = 0; s < Steps.Count; s++) if (item >= Steps[s].Start && item < Steps[s].End) return s;
        return null;
    }

    /// <summary>The step a comment is in or just before.</summary>
    public int? StepOfPosition(int position)
    {
        for (var s = 0; s < Steps.Count; s++) if (Items[Steps[s].End - 1].Position > position) return s;
        return null;
    }

    /// <summary>The whole query is one text ("..." or "..." meta [...]), as the value of a parameter.</summary>
    public string? LiteralValue => Items[0].Kind == MTokenKind.Text && (Items.Count == 1 || Items[1].IsKeyword("meta")) ? Items[0].Value : null;

    public bool IsParameter
    {
        get
        {
            for (var i = 0; i + 2 < Items.Count; i++)
                if (Items[i].Role == MRole.Binding && Items[i].Value == "IsParameterQuery" && Items[i + 2].IsKeyword("true")) return true;
            return false;
        }
    }

    public bool IsFunction
    {
        get
        {
            if (IsFunctionAt(0)) return true;
            // let Source = (x) => … in Source
            return ResultStart is { } r && r == Items.Count - 1 && Steps.FirstOrDefault(s => s.Name == Items[r].Value) is { } step && IsFunctionAt(step.Start);
        }
    }

    private bool IsFunctionAt(int i)
    {
        if (i >= Items.Count) return false;
        if (Items[i].IsKeyword("each")) return true;
        if (!Items[i].Is("(")) return false;
        var after = Inside(i).End + 1;
        if (after < Items.Count && Items[after].IsKeyword("as"))
            while (after < Items.Count && Items[after].Kind == MTokenKind.Name) after++; // as nullable text
        return after < Items.Count && Items[after].Is("=>");
    }
}
