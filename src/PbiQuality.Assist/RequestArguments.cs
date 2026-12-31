using System.Text.Json;

namespace PbiQuality.Assist;

/// <summary>A request that is not answered. The message is for Claude and for people (pt-BR), always written here: never the one of another exception.</summary>
internal sealed class RefusedException(string message) : Exception(message);

/// <summary>The arguments of a tool, or one change of propose_changes, as Claude sent them: every name and every type is checked.</summary>
internal sealed class RequestArguments
{
    private readonly Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);

    /// <exception cref="RefusedException">It is not an object, or has a name that is not known, or twice the same.</exception>
    public RequestArguments(JsonElement arguments, params string[] known)
    {
        if (arguments.ValueKind != JsonValueKind.Object) throw new RefusedException("Os argumentos precisam vir num objeto JSON.");
        foreach (var property in arguments.EnumerateObject())
        {
            var name = Read(() => property.Name) ?? "";
            if (!known.Contains(name)) throw new RefusedException(known.Length == 0 ? "Esta ferramenta não recebe argumentos."
                : $"O argumento \"{PlainText.Clip(name)}\" não existe aqui. Os que existem: {string.Join(", ", known)}.");
            if (!_values.TryAdd(name, property.Value)) throw new RefusedException($"O argumento \"{name}\" veio duas vezes.");
        }
    }

    public bool Has(string name) => _values.ContainsKey(name);

    public string Text(string name) => OptionalText(name) ?? throw Missing(name);

    public string? OptionalText(string name)
    {
        if (!_values.TryGetValue(name, out var value)) return null;
        return (value.ValueKind == JsonValueKind.String ? Read(value.GetString) : null) ?? throw new RefusedException($"O argumento \"{name}\" precisa ser um texto.");
    }

    public int Number(string name)
    {
        if (!_values.TryGetValue(name, out var value)) throw Missing(name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : throw new RefusedException($"O argumento \"{name}\" precisa ser um número inteiro.");
    }

    public IReadOnlyList<string>? OptionalTexts(string name, int most)
    {
        if (!_values.ContainsKey(name)) return null;
        var texts = new List<string>();
        foreach (var item in Items(name, most))
            texts.Add((item.ValueKind == JsonValueKind.String ? Read(item.GetString) : null) ?? throw new RefusedException($"O argumento \"{name}\" precisa ser uma lista de textos."));
        return texts;
    }

    /// <summary>A list with something in it, up to a limit.</summary>
    public IReadOnlyList<JsonElement> Items(string name, int most)
    {
        if (!_values.TryGetValue(name, out var value)) throw Missing(name);
        if (value.ValueKind != JsonValueKind.Array) throw new RefusedException($"O argumento \"{name}\" precisa ser uma lista.");
        return value.GetArrayLength() switch
        {
            0 => throw new RefusedException($"A lista \"{name}\" está vazia."),
            var length when length > most => throw new RefusedException($"A lista \"{name}\" tem {length} itens. O limite é {most} por vez."),
            _ => [.. value.EnumerateArray()],
        };
    }

    private static RefusedException Missing(string name) => new($"Falta o argumento \"{name}\".");

    /// <summary>Half of an emoji, as "\ud800", is JSON but not a text.</summary>
    private static string? Read(Func<string?> text)
    {
        try { return text(); }
        catch (InvalidOperationException) { throw new RefusedException("Um dos textos tem um caractere inválido."); }
    }
}
