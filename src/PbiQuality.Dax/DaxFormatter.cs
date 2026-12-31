using System.Text;

namespace PbiQuality.Dax;

public enum DaxFormatStatus
{
    /// <summary>Already in the formatter's style (ignoring line endings and spaces at line ends).</summary>
    Unchanged,
    /// <summary>Formatted and verified: same tokens, same comments, formatting again gives the same text.</summary>
    Formatted,
    /// <summary>Not formatted (invalid DAX or failed verification); Text is the original.</summary>
    Rejected,
}

public sealed record DaxFormatOptions(int MaxWidth = 80, int Indent = 4)
{
    public static DaxFormatOptions Default { get; } = new();
}

/// <param name="Text">The formatted expression, or the original when Unchanged or Rejected.</param>
/// <param name="Reason">Why it was rejected, in pt-BR; null otherwise.</param>
public sealed record DaxFormatResult(string Text, DaxFormatStatus Status, string? Reason);

/// <summary>
/// Local DAX formatter (SQLBI-like style). It only changes whitespace and the case of function names and keywords,
/// and checks that on every call: if the check fails, the original text is returned as Rejected.
/// </summary>
public static class DaxFormatter
{
    public const string InvalidReason = "Erro de sintaxe: parênteses, texto ou comentário sem fechar.";
    public const string VerificationReason = "A verificação de segurança falhou; a medida fica como está.";

    public static DaxFormatResult Format(string? dax, DaxFormatOptions? options = null)
    {
        options ??= DaxFormatOptions.Default;
        var original = dax ?? "";

        string? formatted;
        try
        {
            formatted = FormatCore(original, options);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new(original, DaxFormatStatus.Rejected, VerificationReason);
        }

        // A "\r" alone looks like a new line and is not one for Power BI: who changes it brings the rest of the comment to life.
        if (DaxTokenizer.Tokenize(original).Any(t => t.Kind == DaxTokenKind.LineComment && t.Text.Contains('\r')))
            return new(original, DaxFormatStatus.Rejected, VerificationReason);
        if (formatted is null) return new(original, DaxFormatStatus.Rejected, InvalidReason);
        if (Normalize(formatted) == Normalize(original)) return new(original, DaxFormatStatus.Unchanged, null);

        return Verify(original, formatted, options) is { } problem
            ? new(original, DaxFormatStatus.Rejected, problem)
            : new(formatted, DaxFormatStatus.Formatted, null);
    }

    /// <summary>
    /// Null when <paramref name="after"/> is a safe formatting of <paramref name="before"/>: same significant tokens
    /// (identifiers compared ignoring case), same comments in the same order, and formatting it again changes nothing.
    /// </summary>
    public static string? Verify(string before, string after, DaxFormatOptions? options = null)
    {
        var a = DaxTokenizer.Tokenize(before);
        var b = DaxTokenizer.Tokenize(after);
        if (!SameCode(a, b)) return VerificationReason;

        if (!Comments(a).SequenceEqual(Comments(b))) return VerificationReason;

        return FormatCore(after, options ?? DaxFormatOptions.Default) == after ? null : VerificationReason;
    }

    private static IEnumerable<string> Comments(IEnumerable<DaxToken> tokens) =>
        tokens.Where(t => t.Kind is DaxTokenKind.LineComment or DaxTokenKind.BlockComment).Select(t => t.Text.TrimEnd());

    /// <summary>Replacing <paramref name="current"/> with <paramref name="other"/> would drop a comment.</summary>
    public static bool LosesComments(string current, string other)
    {
        var kept = Comments(DaxTokenizer.Tokenize(other)).ToLookup(c => c);
        return Comments(DaxTokenizer.Tokenize(current)).GroupBy(c => c).Any(g => g.Count() > kept[g.Key].Count());
    }

    /// <summary>The two texts are the same formula: only the layout, the comments and the case of the names differ.</summary>
    public static bool SameCode(string a, string b) => SameCode(DaxTokenizer.Tokenize(a), DaxTokenizer.Tokenize(b));

    private static bool SameCode(IReadOnlyList<DaxToken> a, IReadOnlyList<DaxToken> b)
    {
        if (b.Any(t => t.Kind == DaxTokenKind.Unknown)) return false;

        var sa = a.Where(t => !t.IsTrivia).ToList();
        var sb = b.Where(t => !t.IsTrivia).ToList();
        if (sa.Count != sb.Count) return false;
        for (var i = 0; i < sa.Count; i++)
        {
            if (sa[i].Kind != sb[i].Kind) return false;
            var comparison = sa[i].Kind == DaxTokenKind.Identifier ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!string.Equals(sa[i].Text, sb[i].Text, comparison)) return false;
        }
        return true;
    }

    /// <summary>For comparing expressions: line endings unified, spaces at line ends and around the whole text ignored.</summary>
    public static string Normalize(string s) =>
        string.Join('\n', s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd())).Trim();

    /// <summary>The formatted text, or null when the DAX cannot be parsed. Expressions with no code come back as they are.</summary>
    internal static string? FormatCore(string dax, DaxFormatOptions options)
    {
        var tokens = DaxTokenizer.Tokenize(dax);
        if (tokens.Any(t => t.Kind == DaxTokenKind.Unknown)) return null;
        if (tokens.All(t => t.IsTrivia)) return dax;

        var root = DaxLayoutParser.Parse(tokens, out var endComments);
        if (root is null) return null;

        var text = new DaxPrinter(options).Print(root, endComments);
        // Multi-line: start on a new line, so the formula bar shows "Name =" alone on the first line.
        return text.Contains('\n') ? "\n" + text : text;
    }
}

/// <summary>A significant token with the comments around it.</summary>
internal sealed class LayoutToken(DaxToken token)
{
    public DaxToken Token { get; } = token;
    public List<DaxToken> Leading { get; set; } = [];
    public List<DaxToken> Trailing { get; } = [];
    public DaxTokenKind Kind => Token.Kind;
    public string Text => Token.Text;

    public bool IsSymbol(string s) => Kind == DaxTokenKind.Symbol && Text == s;
    public bool IsWord(string w) => Kind == DaxTokenKind.Identifier && Text.Equals(w, StringComparison.OrdinalIgnoreCase);

    public IEnumerable<DaxToken> Comments => Leading.Concat(Trailing);
}

internal abstract class LayoutNode;

internal sealed class AtomNode(LayoutToken token) : LayoutNode
{
    public LayoutToken Token { get; } = token;
}

/// <summary>A function call NAME ( a, b ), or a bare ( a ) or { a, b } when Name is null.</summary>
internal sealed class ListNode(LayoutToken? name, LayoutToken open, List<SeqNode> items, List<LayoutToken> commas, LayoutToken close) : LayoutNode
{
    public LayoutToken? Name { get; } = name;
    public LayoutToken Open { get; } = open;
    public List<SeqNode> Items { get; } = items;
    public List<LayoutToken> Commas { get; } = commas;
    public LayoutToken Close { get; } = close;
}

/// <summary>Nodes written one after another on a line: operands and operators.</summary>
internal sealed class SeqNode(List<LayoutNode> items) : LayoutNode
{
    public List<LayoutNode> Items { get; } = items;
}

internal sealed record VarDefinition(LayoutToken Var, LayoutToken Name, LayoutToken EqualsSign, SeqNode Value);

internal sealed class VarBlockNode(List<VarDefinition> vars, LayoutToken @return, SeqNode body) : LayoutNode
{
    public List<VarDefinition> Vars { get; } = vars;
    public LayoutToken Return { get; } = @return;
    public SeqNode Body { get; } = body;
}

/// <summary>Builds the layout tree. Returns null for DAX it does not understand (the formatter then leaves it alone).</summary>
internal sealed class DaxLayoutParser
{
    private sealed class InvalidDax : Exception;

    private readonly List<LayoutToken> _tokens;
    private int _pos;

    private DaxLayoutParser(List<LayoutToken> tokens) => _tokens = tokens;

    public static SeqNode? Parse(IReadOnlyList<DaxToken> tokens, out List<DaxToken> endComments)
    {
        var significant = AttachComments(tokens, out endComments);
        var parser = new DaxLayoutParser(significant);
        try
        {
            var root = parser.Seq(stopAtVarReturn: false);
            return parser._pos == significant.Count ? root : null;
        }
        catch (InvalidDax)
        {
            return null;
        }
    }

    /// <summary>
    /// A comment on the same line after a token belongs to it (Trailing); any other comment belongs to the next
    /// token (Leading), or to the end of the expression.
    /// </summary>
    private static List<LayoutToken> AttachComments(IReadOnlyList<DaxToken> tokens, out List<DaxToken> endComments)
    {
        var result = new List<LayoutToken>();
        var pending = new List<DaxToken>();
        var newLine = true;
        foreach (var t in tokens)
        {
            switch (t.Kind)
            {
                case DaxTokenKind.Whitespace:
                    if (t.Text.Contains('\n') || t.Text.Contains('\r')) newLine = true;
                    break;
                case DaxTokenKind.LineComment or DaxTokenKind.BlockComment:
                    if (result.Count > 0 && !newLine && pending.Count == 0) result[^1].Trailing.Add(t);
                    else pending.Add(t);
                    break;
                default:
                    result.Add(new LayoutToken(t) { Leading = pending });
                    pending = [];
                    newLine = false;
                    break;
            }
        }
        endComments = pending;
        return result;
    }

    private LayoutToken? Peek(int ahead = 0) => _pos + ahead < _tokens.Count ? _tokens[_pos + ahead] : null;

    private LayoutToken Next() => _pos < _tokens.Count ? _tokens[_pos++] : throw new InvalidDax();

    private SeqNode Seq(bool stopAtVarReturn)
    {
        var items = new List<LayoutNode>();
        while (Peek() is { } t)
        {
            if (t.IsSymbol(",") || t.IsSymbol(")") || t.IsSymbol("}")) break;
            if (stopAtVarReturn && (t.IsWord("VAR") || t.IsWord("RETURN"))) break;

            if (t.IsWord("VAR"))
            {
                if (items.Count > 0) throw new InvalidDax();
                items.Add(VarBlock(stopAtVarReturn));
            }
            else if (t.IsWord("RETURN"))
            {
                throw new InvalidDax();
            }
            else if (t.Kind == DaxTokenKind.Identifier && Peek(1) is { } p && p.IsSymbol("("))
            {
                var name = Next();
                items.Add(List(name, ")"));
            }
            else if (t.IsSymbol("("))
            {
                items.Add(List(null, ")"));
            }
            else if (t.IsSymbol("{"))
            {
                items.Add(List(null, "}"));
            }
            else
            {
                items.Add(new AtomNode(Next()));
            }
        }
        return new SeqNode(items);
    }

    private ListNode List(LayoutToken? name, string close)
    {
        var open = Next();
        var items = new List<SeqNode>();
        var commas = new List<LayoutToken>();
        if (Peek() is { } empty && empty.IsSymbol(close)) return new ListNode(name, open, items, commas, Next());

        while (true)
        {
            items.Add(Seq(stopAtVarReturn: false));
            var t = Next();
            if (t.IsSymbol(",")) commas.Add(t);
            else if (t.IsSymbol(close)) return new ListNode(name, open, items, commas, t);
            else throw new InvalidDax();
        }
    }

    private VarBlockNode VarBlock(bool stopAtVarReturn)
    {
        var vars = new List<VarDefinition>();
        while (Peek() is { } t && t.IsWord("VAR"))
        {
            var keyword = Next();
            var name = Next();
            var equals = Next();
            if (name.Kind != DaxTokenKind.Identifier || !equals.IsSymbol("=")) throw new InvalidDax();
            var value = Seq(stopAtVarReturn: true);
            if (value.Items.Count == 0) throw new InvalidDax();
            vars.Add(new VarDefinition(keyword, name, equals, value));
        }

        var ret = Next();
        if (!ret.IsWord("RETURN")) throw new InvalidDax();
        var body = Seq(stopAtVarReturn);
        if (body.Items.Count == 0) throw new InvalidDax();
        return new VarBlockNode(vars, ret, body);
    }
}

/// <summary>Writes the layout tree: a call or list stays on one line when it fits, otherwise one argument per line.</summary>
internal sealed class DaxPrinter(DaxFormatOptions options)
{
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "VAR", "RETURN", "IN", "NOT", "AND", "OR", "ASC", "DESC", "TRUE", "FALSE",
    };

    private readonly Dictionary<LayoutNode, string?> _flat = new(ReferenceEqualityComparer.Instance);

    public string Print(SeqNode root, List<DaxToken> endComments)
    {
        var w = new Writer();
        Seq(w, root, flat: false);
        foreach (var c in endComments)
        {
            w.NewLine();
            w.Raw(CommentText(c));
        }
        return w.ToString();
    }

    // ---- nodes ----

    private void Node(Writer w, LayoutNode node, bool flat)
    {
        switch (node)
        {
            case AtomNode a: Token(w, a.Token, Case(a.Token)); break;
            case ListNode l: List(w, l, flat || Fits(w, l)); break;
            case SeqNode s: Seq(w, s, flat); break;
            case VarBlockNode v: VarBlock(w, v); break;
        }
    }

    private void Seq(Writer w, SeqNode seq, bool flat)
    {
        for (var i = 0; i < seq.Items.Count; i++)
        {
            if (i > 0 && NeedsSpace(seq.Items, i)) w.Space();
            Node(w, seq.Items[i], flat);
        }
    }

    private void List(Writer w, ListNode l, bool flat)
    {
        if (l.Name is { } name)
        {
            Token(w, name, name.Text.ToUpperInvariant());
            w.Space();
        }
        Token(w, l.Open, l.Open.Text);

        if (l.Items.Count == 0)
        {
            Token(w, l.Close, l.Close.Text);
            return;
        }

        if (flat)
        {
            w.Space();
            for (var i = 0; i < l.Items.Count; i++)
            {
                if (i > 0)
                {
                    Token(w, l.Commas[i - 1], ",");
                    w.Space();
                }
                Seq(w, l.Items[i], flat: true);
            }
            w.Space();
            Token(w, l.Close, l.Close.Text);
            return;
        }

        var indent = w.Indent;
        w.Indent = indent + options.Indent;
        w.NewLine();
        for (var i = 0; i < l.Items.Count; i++)
        {
            if (i > 0)
            {
                Token(w, l.Commas[i - 1], ",");
                w.NewLine();
            }
            Seq(w, l.Items[i], flat: false);
        }
        w.Indent = indent;
        w.NewLine();
        Token(w, l.Close, l.Close.Text);
    }

    private void VarBlock(Writer w, VarBlockNode v)
    {
        var indent = w.Indent;
        for (var i = 0; i < v.Vars.Count; i++)
        {
            var d = v.Vars[i];
            if (i > 0) w.NewLine();
            Token(w, d.Var, "VAR");
            w.Space();
            Token(w, d.Name, d.Name.Text);
            w.Space();
            Token(w, d.EqualsSign, "=");

            if (Flat(d.Value) is { } text && w.Column + 1 + text.Length <= options.MaxWidth)
            {
                w.Space();
                Seq(w, d.Value, flat: true);
            }
            else
            {
                w.Indent = indent + options.Indent;
                w.NewLine();
                Seq(w, d.Value, flat: false);
                w.Indent = indent;
            }
        }

        w.NewLine();
        Token(w, v.Return, "RETURN");
        w.Indent = indent + options.Indent;
        w.NewLine();
        Seq(w, v.Body, flat: false);
        w.Indent = indent;
    }

    // ---- tokens and spacing ----

    private static void Token(Writer w, LayoutToken t, string text)
    {
        var leading = w.SkipNextLeading ? [] : t.Leading;
        w.SkipNextLeading = false;
        foreach (var c in leading)
        {
            if (c.Kind == DaxTokenKind.LineComment)
            {
                if (w.LineHasContent) w.NewLine();
                w.Raw(CommentText(c));
                w.BreakPending = true;
            }
            else if (!w.LineHasContent)
            {
                w.Raw(c.Text); // a block comment on its own line stays there
                w.BreakPending = true;
            }
            else
            {
                w.Raw(c.Text);
                w.Space();
            }
        }

        w.Raw(text);

        foreach (var c in ReferenceEquals(t, w.SkipTrailingOf) ? [] : t.Trailing)
        {
            w.Space();
            w.Raw(CommentText(c));
            if (c.Kind == DaxTokenKind.LineComment) w.BreakPending = true;
        }
    }

    private static string CommentText(DaxToken c) => c.Kind == DaxTokenKind.LineComment ? c.Text.TrimEnd() : c.Text;

    private static string Case(LayoutToken t) =>
        t.Kind == DaxTokenKind.Identifier && Keywords.Contains(t.Text) ? t.Text.ToUpperInvariant() : t.Text;

    /// <summary>No space in Table[Column] and after a unary sign (but never "- -", which would read as a comment).</summary>
    private static bool NeedsSpace(List<LayoutNode> items, int i)
    {
        var prev = items[i - 1];
        var node = items[i];

        if (prev is AtomNode { Token: var p } && node is AtomNode { Token.Kind: DaxTokenKind.BracketName }
            && (p.Kind == DaxTokenKind.QuotedName || (p.Kind == DaxTokenKind.Identifier && !Keywords.Contains(p.Text))))
            return false;

        if (IsUnarySign(items, i - 1))
            return node is AtomNode { Token: var n } && (n.IsSymbol("-") || n.IsSymbol("+"));

        return true;
    }

    private static bool IsUnarySign(List<LayoutNode> items, int i)
    {
        if (items[i] is not AtomNode { Token: var t } || !(t.IsSymbol("-") || t.IsSymbol("+"))) return false;
        if (i == 0) return true;
        return items[i - 1] is AtomNode { Token: var p } && (p.Kind == DaxTokenKind.Symbol || (p.Kind == DaxTokenKind.Identifier && Keywords.Contains(p.Text)));
    }

    // ---- one-line width ----

    private bool Fits(Writer w, ListNode l) => Flat(l) is { } text && w.Column + text.Length <= options.MaxWidth;

    /// <summary>The node on one line, or null when it cannot be (line comment, multi-line comment, VAR block).</summary>
    private string? Flat(LayoutNode node)
    {
        if (_flat.TryGetValue(node, out var cached)) return cached;
        string? text = null;
        if (!HasHardBreak(node))
        {
            var w = new Writer { SkipNextLeading = true, SkipTrailingOf = LastToken(node) };
            Node(w, node, flat: true);
            text = w.ToString();
        }
        _flat[node] = text;
        return text;
    }

    /// <summary>
    /// A line comment or a multi-line comment inside the node forces line breaks. Comments before the node's first
    /// token and after its last token are written outside the node, so they do not count.
    /// </summary>
    private static bool HasHardBreak(LayoutNode node)
    {
        var tokens = Tokens(node).ToList();
        if (tokens.Contains(null)) return true; // VAR block
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i]!;
            var comments = (i == 0 ? [] : t.Leading).Concat(i == tokens.Count - 1 ? [] : t.Trailing);
            if (comments.Any(c => c.Kind == DaxTokenKind.LineComment || c.Text.Contains('\n') || c.Text.Contains('\r')))
                return true;
        }
        return false;
    }

    private static LayoutToken? LastToken(LayoutNode node) => Tokens(node).LastOrDefault();

    /// <summary>The node's tokens in order; null for a VAR block.</summary>
    private static IEnumerable<LayoutToken?> Tokens(LayoutNode node)
    {
        switch (node)
        {
            case AtomNode a:
                yield return a.Token;
                break;
            case ListNode l:
                if (l.Name is { } n) yield return n;
                yield return l.Open;
                for (var i = 0; i < l.Items.Count; i++)
                {
                    if (i > 0) yield return l.Commas[i - 1];
                    foreach (var t in Tokens(l.Items[i])) yield return t;
                }
                yield return l.Close;
                break;
            case SeqNode s:
                foreach (var item in s.Items)
                foreach (var t in Tokens(item))
                    yield return t;
                break;
            default:
                yield return null;
                break;
        }
    }

    private sealed class Writer
    {
        private readonly StringBuilder _sb = new();
        private int _lineStart;

        public int Indent { get; set; }

        /// <summary>Measuring one-line width: the first token's leading comments are written before the node, not in it.</summary>
        public bool SkipNextLeading { get; set; }

        /// <summary>Measuring one-line width: the last token's trailing comments are written after the node.</summary>
        public LayoutToken? SkipTrailingOf { get; set; }
        public bool LineHasContent { get; private set; }

        /// <summary>Set after a line comment: whatever comes next starts on a new line.</summary>
        public bool BreakPending { get; set; }

        public int Column => BreakPending ? Indent : _sb.Length - _lineStart;

        public void NewLine()
        {
            while (_sb.Length > _lineStart && _sb[^1] == ' ') _sb.Length--;
            _sb.Append('\n');
            _lineStart = _sb.Length;
            _sb.Append(' ', Indent);
            LineHasContent = false;
            BreakPending = false;
        }

        public void Space()
        {
            if (!BreakPending && LineHasContent && _sb.Length > 0 && _sb[^1] != ' ') _sb.Append(' ');
        }

        public void Raw(string text)
        {
            if (BreakPending) NewLine();
            _sb.Append(text);
            var nl = text.LastIndexOfAny(['\n', '\r']);
            if (nl >= 0) _lineStart = _sb.Length - text.Length + nl + 1;
            LineHasContent = true;
        }

        public override string ToString()
        {
            while (_sb.Length > _lineStart && _sb[^1] == ' ') _sb.Length--;
            return _sb.ToString();
        }
    }
}
