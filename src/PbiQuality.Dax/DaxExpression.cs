namespace PbiQuality.Dax;

/// <summary>
/// A function call in a DAX expression, e.g. CALCULATE ( [Total], FILTER ( Sales, ... ) ).
/// Positions are indexes into <see cref="DaxExpression.Tokens"/> (comments and whitespace removed).
/// </summary>
public sealed class DaxCall
{
    internal DaxCall(string name, int nameIndex, int open, DaxCall? parent)
    {
        Name = name;
        NameIndex = nameIndex;
        Open = open;
        Parent = parent;
    }

    /// <summary>Function name as written (compare with OrdinalIgnoreCase).</summary>
    public string Name { get; }
    public int NameIndex { get; }
    /// <summary>Index of the opening parenthesis.</summary>
    public int Open { get; }
    /// <summary>Index of the closing parenthesis.</summary>
    public int Close { get; internal set; }
    /// <summary>The innermost call this one is an argument of, if any.</summary>
    public DaxCall? Parent { get; }

    /// <summary>Token ranges of each argument (start inclusive, end exclusive), split on top-level commas.</summary>
    public IReadOnlyList<(int Start, int End)> Args => _args;
    internal readonly List<(int Start, int End)> _args = [];

    public bool Is(params string[] names) => names.Any(n => Name.Equals(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when any enclosing call has one of the names.</summary>
    public bool HasAncestor(params string[] names)
    {
        for (var p = Parent; p is not null; p = p.Parent)
            if (p.Is(names)) return true;
        return false;
    }

    public IEnumerable<DaxCall> Ancestors()
    {
        for (var p = Parent; p is not null; p = p.Parent) yield return p;
    }
}

/// <summary>
/// The significant tokens of one DAX expression and its function calls, computed once.
/// Not a full parser: no operator precedence, only calls and their arguments. Use <see cref="IsWellFormed"/>
/// before pattern rules, so an expression with unbalanced parentheses never produces a finding.
/// </summary>
public sealed class DaxExpression
{
    private IReadOnlyList<DaxReference>? _references;
    private readonly List<DaxCall> _calls = [];

    private DaxExpression(string text, IReadOnlyList<DaxToken> tokens)
    {
        Text = text;
        Tokens = tokens;
        IsWellFormed = BuildCalls();
    }

    public static DaxExpression Empty { get; } = new("", []);

    public string Text { get; }

    /// <summary>Tokens without whitespace and comments.</summary>
    public IReadOnlyList<DaxToken> Tokens { get; }

    public IReadOnlyList<DaxCall> Calls => _calls;

    /// <summary>False when parentheses are unbalanced or a token could not be read.</summary>
    public bool IsWellFormed { get; }

    public bool IsEmpty => Tokens.Count == 0;

    public IReadOnlyList<DaxReference> References => _references ??= DaxReferences.Extract(Tokens);

    public static DaxExpression Parse(string? dax) =>
        string.IsNullOrWhiteSpace(dax)
            ? Empty
            : new DaxExpression(dax, DaxTokenizer.Tokenize(dax).Where(t => !t.IsTrivia).ToList());

    public IEnumerable<DaxCall> CallsTo(params string[] names) => _calls.Where(c => c.Is(names));

    /// <summary>Tokens of argument <paramref name="index"/> of a call; empty when the argument does not exist.</summary>
    public IReadOnlyList<DaxToken> Arg(DaxCall call, int index)
    {
        if (index < 0 || index >= call.Args.Count) return [];
        var (start, end) = call.Args[index];
        return Tokens.Skip(start).Take(end - start).ToList();
    }

    /// <summary>Source text of a token range, rebuilt with single spaces (for messages, not for formatting).</summary>
    public string TextOf(IEnumerable<DaxToken> tokens) => string.Join(" ", tokens.Select(t => t.Text));

    private bool BuildCalls()
    {
        if (Tokens.Any(t => t.Kind == DaxTokenKind.Unknown)) return false;

        // Each open parenthesis pushes a frame: a call when preceded by an identifier, otherwise just grouping.
        var frames = new Stack<(DaxCall? Call, int ArgStart)>();
        for (var i = 0; i < Tokens.Count; i++)
        {
            var t = Tokens[i];
            if (t.Kind != DaxTokenKind.Symbol) continue;

            switch (t.Text)
            {
                case "(":
                    DaxCall? call = null;
                    if (i > 0 && Tokens[i - 1].Kind == DaxTokenKind.Identifier)
                    {
                        call = new DaxCall(Tokens[i - 1].Value, i - 1, i, CurrentCall(frames));
                        _calls.Add(call);
                    }
                    frames.Push((call, i + 1));
                    break;

                case ",":
                    if (frames.Count > 0 && frames.Peek().Call is { } c)
                    {
                        var (_, argStart) = frames.Pop();
                        c._args.Add((argStart, i));
                        frames.Push((c, i + 1));
                    }
                    break;

                case ")":
                    if (frames.Count == 0) return false;
                    var (closing, start) = frames.Pop();
                    if (closing is not null)
                    {
                        if (i > start || closing._args.Count > 0) closing._args.Add((start, i));
                        closing.Close = i;
                    }
                    break;
            }
        }

        return frames.Count == 0;
    }

    private static DaxCall? CurrentCall(Stack<(DaxCall? Call, int ArgStart)> frames)
    {
        foreach (var f in frames)
            if (f.Call is not null) return f.Call;
        return null;
    }
}
