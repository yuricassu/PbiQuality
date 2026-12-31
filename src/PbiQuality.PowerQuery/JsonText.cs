namespace PbiQuality.PowerQuery;

internal enum JsonKind { Object, Array, Text, Other }

/// <summary>A value of a JSON and where it is written. For a text, <paramref name="Start"/> and <paramref name="End"/> are inside the quotes.</summary>
internal sealed record JsonNode(JsonKind Kind, int Start, int End)
{
    /// <summary>Of an object.</summary>
    public IReadOnlyList<(JsonNode Name, JsonNode Value)> Members { get; init; } = [];
    /// <summary>Of an array.</summary>
    public IReadOnlyList<JsonNode> Items { get; init; } = [];
}

/// <summary>Splits a JSON text into its values, with the place of each one. Anything that is not JSON gives nothing: it cannot be said where its texts are.</summary>
internal sealed class JsonText
{
    private const int MaxDepth = 128;
    private readonly string _text;
    private readonly bool _isMasked;
    private readonly CancellationToken _ct;
    private int _i;

    private JsonText(string text, bool isMasked, CancellationToken ct) => (_text, _isMasked, _ct) = (text, isMasked, ct);

    /// <param name="isMasked">The text already went through the mask: a "•" outside of a text stands for what was there.</param>
    /// <returns>Null when it is not a whole JSON.</returns>
    public static JsonNode? Parse(string text, bool isMasked, CancellationToken ct)
    {
        var json = new JsonText(text, isMasked, ct);
        var root = json.Value(0);
        json.SkipSpaces();
        return json._i == text.Length ? root : null;
    }

    private char Current => _i < _text.Length ? _text[_i] : '\0';

    /// <summary>A number or a word that was hidden: there is nothing else between the name and the comma.</summary>
    private bool IsAfterDots => _isMasked && _text.AsSpan(0, _i).TrimEnd(" \t\r\n") is [.., Masked.Dot];

    private void SkipSpaces()
    {
        while (_i < _text.Length && (_text[_i] is ' ' or '\t' or '\r' or '\n' || (_isMasked && _text[_i] == Masked.Dot))) _i++;
    }

    private JsonNode? Value(int depth)
    {
        if (depth > MaxDepth) return null;
        SkipSpaces();
        var start = _i;
        switch (Current)
        {
            case '{': return Object(depth);
            case '[': return Array(depth);
            case '"': return Text();
            case ',' or '}' or ']' when IsAfterDots: return new JsonNode(JsonKind.Other, start, start);
        }
        while (_i < _text.Length && (char.IsAsciiLetterOrDigit(_text[_i]) || _text[_i] is '+' or '-' or '.' || (_isMasked && _text[_i] == Masked.Dot))) _i++;
        return _i > start || IsAfterDots ? new JsonNode(JsonKind.Other, start, _i) : null;
    }

    private JsonNode? Object(int depth)
    {
        _ct.ThrowIfCancellationRequested();
        var start = _i++;
        var members = new List<(JsonNode, JsonNode)>();
        SkipSpaces();
        if (Current != '}')
        {
            do
            {
                SkipSpaces();
                if (Current != '"' || Text() is not { } name) return null;
                SkipSpaces();
                if (Current != ':') return null;
                _i++;
                if (Value(depth + 1) is not { } value) return null;
                members.Add((name, value));
                SkipSpaces();
            } while (Took(','));
            if (Current != '}') return null;
        }
        return new JsonNode(JsonKind.Object, start, ++_i) { Members = members };
    }

    private JsonNode? Array(int depth)
    {
        _ct.ThrowIfCancellationRequested();
        var start = _i++;
        var items = new List<JsonNode>();
        SkipSpaces();
        if (Current != ']')
        {
            do
            {
                if (Value(depth + 1) is not { } value) return null;
                items.Add(value);
                SkipSpaces();
            } while (Took(','));
            if (Current != ']') return null;
        }
        return new JsonNode(JsonKind.Array, start, ++_i) { Items = items };
    }

    private JsonNode? Text()
    {
        var start = ++_i;
        while (_i < _text.Length)
        {
            var c = _text[_i];
            if (c == '"') return new JsonNode(JsonKind.Text, start, _i++);
            if (c is '\n' or '\r') return null;
            if (c != '\\') { _i++; continue; }
            if (_i + 1 >= _text.Length) return null;
            if (_text[_i + 1] == 'u')
            {
                if (_i + 6 > _text.Length || _text.AsSpan(_i + 2, 4).ContainsAnyExcept("0123456789abcdefABCDEF")) return null;
                _i += 6;
            }
            else if ("\"\\/bfnrt".Contains(_text[_i + 1])) _i += 2;
            else return null;
        }
        return null;
    }

    private bool Took(char c)
    {
        if (Current != c) return false;
        _i++;
        return true;
    }
}

