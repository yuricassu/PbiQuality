using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Assist;

/// <summary>One item of an answer, inside the list of this name.</summary>
internal sealed record AnswerItem(string List, JsonObject Item)
{
    public static AnswerItem Of<T>(string list, T item) => new(list, (JsonObject)JsonSerializer.SerializeToNode(item, AssistJson.Options)!);
}

/// <summary>
/// Cuts an answer into parts of up to <see cref="AssistTools.MaxAnswerLength"/> characters, each one a whole JSON. The whole answer is made again for each part:
/// the cursor says which one, and is only good while the answer is the same.
/// </summary>
internal sealed class AnswerParts
{
    private const string Note = "Um item grande vem em pedaços, com o número em \"part\": junte os textos do mesmo campo, nessa ordem, até \"is_last_part\".";
    private const int NameLength = 200;

    /// <summary>What says which item it is: repeated in each piece of it.</summary>
    private static readonly HashSet<string> Names = ["table", "name", "rule", "report", "id", "from", "to"];

    /// <summary>Of this window only: a cursor that Claude makes up, or of another session, does not pass.</summary>
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    /// <param name="header">Short, in every part.</param>
    /// <exception cref="RefusedException">The cursor is not of this answer.</exception>
    public string Take(string tool, JsonObject header, IEnumerable<AnswerItem> items, string? cursor)
    {
        var parts = Cut(header, items);
        var whole = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', parts)));
        var at = 0;
        if (cursor is not null)
        {
            var dot = cursor.IndexOf('.');
            if (dot < 0 || !int.TryParse(cursor.AsSpan(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out at) || at < 1 || at >= parts.Count
                || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(cursor), Encoding.UTF8.GetBytes(CursorOf(tool, at, whole))))
                throw new RefusedException("Este cursor não vale: ele é de outra pergunta, ou o que ele continuava já mudou. Chame a ferramenta de novo, sem cursor.");
        }
        return at + 1 < parts.Count ? $"{parts[at][..^1]},\"next_cursor\":\"{CursorOf(tool, at + 1, whole)}\"}}" : parts[at];
    }

    private string CursorOf(string tool, int part, byte[] whole)
    {
        var mark = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{tool}|{part.ToString(CultureInfo.InvariantCulture)}|{Convert.ToHexString(whole)}"));
        return $"{part.ToString(CultureInfo.InvariantCulture)}.{Convert.ToHexString(mark, 0, 12)}";
    }

    private static List<string> Cut(JsonObject header, IEnumerable<AnswerItem> items)
    {
        var start = Json(header)[..^1];
        var room = AssistTools.MaxAnswerLength - start.Length - 100; // for the end of it and the cursor
        var parts = new List<string>();
        var text = new StringBuilder(start);
        string? list = null;

        foreach (var (name, item) in items)
        {
            var json = Json(item);
            if (Cost(name, json) <= room) Add(name, json);
            else foreach (var piece in Pieces(item, room - name.Length - 10)) Add(name, Json(piece));
        }
        Close();
        return parts;

        void Add(string name, string json)
        {
            if (text.Length - start.Length + Cost(name, json) > room) Close();
            if (list != name)
            {
                if (list is not null) text.Append(']');
                if (text.Length > 1) text.Append(',');
                text.Append('"').Append(name).Append("\":[");
                list = name;
            }
            else text.Append(',');
            text.Append(json);
        }

        void Close()
        {
            if (list is not null) text.Append(']');
            parts.Add(text.Append('}').ToString());
            text.Clear().Append(start);
            list = null;
        }

        static int Cost(string name, string json) => json.Length + name.Length + 6;
    }

    /// <summary>An item that does not fit in one part, in several that do: each long text and each long list is shared among them.</summary>
    private static IEnumerable<JsonObject> Pieces(JsonObject item, int room)
    {
        var number = 0;
        var (piece, left) = Next();
        var isEmpty = true;
        foreach (var (name, value) in item.Where(p => !IsName(p)))
        {
            if (AsText(value) is { } text)
            {
                for (var at = 0; at < text.Length;)
                {
                    var length = Fitting(text, at, left - name.Length - 6);
                    if (length < Math.Min(200, text.Length - at) && !isEmpty) // not a few words at the end of a piece
                    {
                        yield return piece;
                        ((piece, left), isEmpty) = (Next(), true);
                        continue;
                    }
                    Put(name, JsonValue.Create(text.Substring(at, length)));
                    at += length;
                    if (at == text.Length) break;
                    yield return piece;
                    ((piece, left), isEmpty) = (Next(), true);
                }
            }
            else if (value is JsonArray several)
            {
                var (kept, size) = (new JsonArray(), name.Length + 6);
                foreach (var element in several.Select(e => AsText(e) is { } t ? JsonValue.Create(PlainText.Clip(t, NameLength)) : e?.DeepClone()))
                {
                    var cost = Json(element).Length + 1;
                    if (size + cost > left)
                    {
                        if (kept.Count > 0) Put(name, kept);
                        yield return piece;
                        ((piece, left), isEmpty) = (Next(), true);
                        (kept, size) = ([], name.Length + 6);
                    }
                    kept.Add(element);
                    size += cost;
                }
                Put(name, kept);
            }
            else
            {
                if (Json(value).Length + name.Length + 6 > left)
                {
                    yield return piece;
                    ((piece, left), isEmpty) = (Next(), true);
                }
                Put(name, value?.DeepClone());
            }
        }
        piece["is_last_part"] = true;
        yield return piece;

        void Put(string name, JsonNode? value)
        {
            piece[name] = value;
            left -= Json(value).Length + name.Length + 4;
            isEmpty = false;
        }

        (JsonObject, int) Next()
        {
            var next = new JsonObject();
            foreach (var p in item.Where(IsName)) next[p.Key] = PlainText.Clip(AsText(p.Value)!, NameLength);
            next["part"] = ++number;
            if (number == 1) next["note"] = Note;
            return (next, room - Json(next).Length - 30); // for "is_last_part"
        }

        static bool IsName(KeyValuePair<string, JsonNode?> p) => Names.Contains(p.Key) && AsText(p.Value) is not null;
        static string? AsText(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
    }

    /// <summary>How many characters from there fit, written as JSON, without cutting an emoji in two.</summary>
    private static int Fitting(string text, int start, int room)
    {
        if (room <= 0) return 0;
        var (fits, over) = (0, Math.Min(text.Length - start, room) + 1);
        while (over - fits > 1)
        {
            var middle = (fits + over) / 2;
            if (JavaScriptEncoder.UnsafeRelaxedJsonEscaping.Encode(text.Substring(start, middle)).Length <= room) fits = middle;
            else over = middle;
        }
        return fits > 0 && start + fits < text.Length && char.IsHighSurrogate(text[start + fits - 1]) ? fits - 1 : fits;
    }

    private static string Json(JsonNode? node) => node?.ToJsonString(AssistJson.Options) ?? "null";
}
