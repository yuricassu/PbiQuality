using System.Globalization;
using System.Text.RegularExpressions;

namespace PbiQuality.Analysis.Suggestions;

/// <summary>The same three numbers with a format applied, as a table of the report shows them in pt-BR.</summary>
/// <param name="Value">The positive number before formatting.</param>
public sealed record FormatExample(string Value, string Positive, string Negative, string Zero);

/// <param name="Problem">pt-BR: why the text is refused, or null when it can be written.</param>
/// <param name="Fix">What the user probably meant, already checked, or null.</param>
/// <param name="Warning">pt-BR: a caution about a text that is accepted.</param>
public sealed record FormatCheck(string? Problem, string? Fix, string? Warning, FormatExample? Example)
{
    public bool IsValid => Problem is null;
}

/// <summary>
/// A number format typed by the user. The engine stores any text and the damage only shows in the visual, so only what was
/// seen working in a table of the report is accepted (docs/fases/fase-11b.md). The example is computed here because the
/// engine's FORMAT disagrees with the visual: it divides "#,0,\" mil\"" by a thousand and the visual does not.
/// </summary>
public static partial class CustomFormat
{
    private const int MaxLength = 200;
    private static readonly CultureInfo Brazil = CultureInfo.GetCultureInfo("pt-BR");

    private sealed record Found(string Message, string? Fix = null);

    /// <summary>One bare character, or a whole text in quotes or after a backslash.</summary>
    private readonly record struct Piece(string Raw, string Text, bool IsText)
    {
        public bool Is(char c) => !IsText && Raw[0] == c;
        public bool IsPlaceholder => !IsText && Raw[0] is '0' or '#' or '.' or ',';

        /// <summary>Safe without quotes: seen in the visual.</summary>
        public bool IsPlain => IsText || Raw[0] is ' ' or '$' or '+' or '-' or '(' or ')' or '%'
            || (Raw[0] > 127 && !char.IsLetterOrDigit(Raw[0]) && !char.IsControl(Raw[0]));
    }

    private sealed record Section(string Prefix, string Suffix, int Digits, bool Groups, int Scale, int MinDecimals, int MaxDecimals, bool Percent, bool HasNumber);

    public static FormatCheck Check(string? text)
    {
        text = text?.Trim() ?? "";
        var (found, sections) = Read(text);
        if (found is not null) return new(found.Message, WorkingFix(found), null, null);

        var warnings = new List<string>();
        if (sections.Any(s => s.Percent)) warnings.Add(MeasureFormats.PercentWarning);
        if (sections.Any(s => s.Scale > 0))
            warnings.Add("Num cartão com unidade de exibição automática, o valor é dividido de novo e sai errado: nele, escolha a unidade Nenhum.");
        if (sections.Count > 1 && IsEmpty(sections[1])) warnings.Add("Os valores negativos não aparecem.");
        if (sections.Count > 2 && IsEmpty(sections[2])) warnings.Add("O zero não aparece.");
        return new(null, null, warnings.Count == 0 ? null : string.Join(" ", warnings), ExampleOf(sections));
    }

    /// <summary>
    /// Why a format already in the model shows wrong numbers, or null. Only what was seen going wrong: a format this
    /// tool would not accept may still be fine.
    /// </summary>
    public static string? KnownProblem(string? formatString)
    {
        if (string.IsNullOrWhiteSpace(formatString) || !TrySplit(formatString, out var pieces)) return null;
        if (ColorTag().IsMatch(Bare(pieces))) return ColorMessage;
        foreach (var section in Sections(pieces))
        {
            for (var i = 0; i < section.Count; i++)
            {
                if (!section[i].IsPlaceholder) continue;
                var end = i;
                while (end < section.Count && section[end].IsPlaceholder) end++;
                if (NumberProblem(section, i, end, onlySeen: true) is { } p) return p.Message;
                i = end;
            }
        }
        return null;
    }

    private const string ColorMessage = "Cor entre colchetes, como [Red], não funciona no Power BI: ela estraga o número no visual.";

    // ---- Reading ----

    private static (Found? Problem, List<Section> Sections) Read(string text)
    {
        (Found?, List<Section>) No(string message, string? fix = null) => (new(message, fix), []);

        if (text.Length == 0) return No("Escreva o formato, como #,0.00.");
        if (text.Length > MaxLength) return No($"O formato passa de {MaxLength} caracteres.");
        if (HasBrokenCharacter(text)) return No("Há um caractere inválido no texto.");
        if (text.Any(char.IsControl)) return No("O formato precisa ficar numa linha só, sem tabulação.");
        if (!TrySplit(text, out var pieces))
            return No(text.EndsWith('\\') ? "A barra \\ no fim não tem o que marcar como texto." : "Há aspas sem fechar.");

        if (ColorTag().IsMatch(Bare(pieces))) return No(ColorMessage, WithoutTags(pieces));
        if (pieces.Any(p => p.Is('[') || p.Is(']'))) return No("Código entre colchetes, como [$-416], não é aceito aqui.");
        if (Scientific().IsMatch(Bare(pieces))) return No("Notação científica não é aceita aqui.");

        var sections = Sections(pieces);
        if (sections.Count > 3) return No("Use no máximo 3 partes: positivo;negativo;zero.");
        if (!sections[0].Any(p => p.Is('0') || p.Is('#'))) return No("Falta o número: use 0 ou #,0.");
        if (pieces.Any(p => !p.IsPlaceholder && !p.IsPlain && !p.Is(';')))
            return No("Ponha o texto entre aspas: sem elas, letras podem virar data ou hora.", Quoted(pieces));

        var read = new List<Section>();
        foreach (var section in sections)
        {
            var start = section.FindIndex(p => p.IsPlaceholder);
            var end = section.FindLastIndex(p => p.IsPlaceholder) + 1;
            if (section.Count(p => p.Is('%')) > 1) return No("Use só um %.");
            if (start < 0)
            {
                read.Add(new(Text(section), "", 0, false, 0, 0, 0, false, HasNumber: false));
                continue;
            }
            if (section.Skip(start).Take(end - start).Any(p => !p.IsPlaceholder)) return No("Deixe os dígitos juntos, sem nada no meio.");
            if (NumberProblem(section, start, end, onlySeen: false) is { } problem)
            {
                if (problem.Fix is null) return (problem, []);
                var at = sections.TakeWhile(s => s != section).Sum(s => s.Count + 1);
                var raw = pieces.Select(p => p.Raw).ToList();
                return (problem with { Fix = string.Concat(raw.Take(at + start)) + problem.Fix + string.Concat(raw.Skip(at + end)) }, []);
            }

            var number = string.Concat(section.Skip(start).Take(end - start).Select(p => p.Raw));
            var dot = number.IndexOf('.');
            var (whole, decimals) = dot < 0 ? (number, "") : (number[..dot], number[(dot + 1)..]);
            var core = whole.TrimEnd(',');
            read.Add(new(Text(section.Take(start)), Text(section.Skip(end)), core.Count(c => c == '0'), core.Contains(','),
                whole.Length - core.Length, decimals.Count(c => c == '0'), decimals.Length, section.Any(p => p.Is('%')), HasNumber: true));
        }
        return (null, read);
    }

    /// <summary>What is wrong with the digits from start to end. The fix replaces only them.</summary>
    private static Found? NumberProblem(List<Piece> section, int start, int end, bool onlySeen)
    {
        var number = string.Concat(section.Skip(start).Take(end - start).Select(p => p.Raw));

        if (Brazilian(number, onlySeen) is { } meant)
            return new("Parece o jeito brasileiro. No Power BI, a vírgula separa milhar e o ponto separa os decimais.", meant);

        var dot = number.IndexOf('.');
        var trailing = number.Length - number.TrimEnd(',').Length;
        const string scale = "Escrito assim, o Power BI não divide por mil. As vírgulas da divisão vêm logo antes do ponto, como em #,0,.0.";
        if (dot > 0 && trailing > 0)
            return new(scale, number[..dot] + new string(',', trailing) + number[dot..^trailing]);
        if (dot < 0 && trailing > 0 && trailing < number.Length && end < section.Count)
            return new(scale, number + ".0");
        if (onlySeen) return null;

        if (number.Count(c => c == '.') > 1) return new("Há mais de um ponto. O ponto separa os decimais.");
        var (whole, decimals) = dot < 0 ? (number, "") : (number[..dot], number[(dot + 1)..]);
        if (decimals.Length > 10) return new("Use no máximo 10 casas decimais.");
        if (!Decimals().IsMatch(decimals)) return new("Depois do ponto, use 0 para casa fixa e # para casa opcional, nessa ordem.");
        if (!Whole().IsMatch(whole)) return new("Antes do ponto, use # e depois 0, terminando em 0, como em #,0.");
        return null;
    }

    /// <summary>The Power BI way of writing "#.##0,00", "0,00" or "#,##0,00", or null when the digits are not in the Brazilian way.</summary>
    private static string? Brazilian(string number, bool onlySeen)
    {
        // #.##0,00 and #.##0. The second one also reads as three decimals, so it does not accuse a format already in the model.
        if (DotThousands().Match(number) is { Success: true } t && (t.Groups[2].Success || (!onlySeen && number.EndsWith("##0", StringComparison.Ordinal))))
            return "#,0" + Dot(t.Groups[2].Value.TrimStart(','));
        if (CommaDecimals().Match(number) is not { Success: true } c) return null;

        var (whole, decimals) = (c.Groups[1].Value, c.Groups[2].Value);
        if (decimals.Length == 3) return null; // 0,000 and #,##0: thousands
        var twice = whole.Contains(',');       // #,##0,00: a comma for each thing
        if (!twice && whole.EndsWith('#') && decimals != "00") return null; // #,0 and #,# are right; #,00 is not
        if (!twice && decimals.Length != 2 && (onlySeen || whole.EndsWith('#'))) return null; // 0,0: refused when typed, not accused in the model
        return (twice || whole.EndsWith('#') ? "#,0" : whole) + Dot(decimals);

        static string Dot(string decimals) => decimals.Length == 0 ? "" : "." + decimals;
    }

    private static bool TrySplit(string text, out List<Piece> pieces)
    {
        pieces = [];
        for (var i = 0; i < text.Length; i++)
        {
            var end = text[i] switch
            {
                '"' => text.IndexOf('"', i + 1),
                '\\' => i + 1 < text.Length ? i + (char.IsHighSurrogate(text[i + 1]) && i + 2 < text.Length ? 2 : 1) : -1,
                _ => i,
            };
            if (end < 0) return false;
            var raw = text[i..(end + 1)];
            pieces.Add(text[i] switch
            {
                '"' => new(raw, raw[1..^1], true),
                '\\' => new(raw, raw[1..], true),
                _ => new(raw, raw, false),
            });
            i = end;
        }
        return true;
    }

    private static List<List<Piece>> Sections(List<Piece> pieces)
    {
        var sections = new List<List<Piece>> { new() };
        foreach (var p in pieces)
            if (p.Is(';')) sections.Add([]);
            else sections[^1].Add(p);
        return sections;
    }

    private static string Text(IEnumerable<Piece> pieces) => string.Concat(pieces.Select(p => p.Text));

    /// <summary>The code alone: what is text becomes a character no pattern looks for.</summary>
    private static string Bare(List<Piece> pieces) => string.Concat(pieces.Select(p => p.IsText ? "\u0001" : p.Raw));

    private static bool IsEmpty(Section s) => !s.HasNumber && string.IsNullOrWhiteSpace(s.Prefix);

    /// <summary>Half of an emoji: the model cannot store it.</summary>
    private static bool HasBrokenCharacter(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i])) continue;
            if (i + 1 == text.Length || !char.IsSurrogatePair(text[i], text[i + 1])) return true;
            i++;
        }
        return false;
    }

    // ---- Fixes ----

    /// <summary>A text may need more than one fix ("#.##0,00 kg"); only one that ends up accepted is offered.</summary>
    private static string? WorkingFix(Found found)
    {
        Found? now = found;
        string? fix = null;
        for (var i = 0; i < 6 && now is not null; i++)
        {
            fix = now.Fix?.Trim();
            if (string.IsNullOrEmpty(fix)) return null;
            now = Read(fix).Problem;
        }
        return now is null ? fix : null;
    }

    private static string WithoutTags(List<Piece> pieces)
    {
        var inside = false;
        return string.Concat(pieces.Where(p =>
        {
            if (p.Is('[')) inside = true;
            var keep = !inside;
            if (p.Is(']')) inside = false;
            return keep;
        }).Select(p => p.Raw));
    }

    /// <summary>Quotes each run of letters, with the spaces and "$" next to them: R$ #,0 kg → "R$ "#,0" kg".</summary>
    private static string Quoted(List<Piece> pieces)
    {
        var result = "";
        for (var i = 0; i < pieces.Count;)
        {
            var end = i;
            while (end < pieces.Count && (pieces[end].Is(' ') || pieces[end].Is('$') || (!pieces[end].IsPlain && !pieces[end].IsPlaceholder && !pieces[end].Is(';')))) end++;
            var raw = string.Concat(pieces.Skip(i).Take(end - i).Select(p => p.Raw));
            if (end == i) result += pieces[i++].Raw;
            else
            {
                result += raw.All(c => c is ' ' or '$') ? raw : $"\"{raw}\"";
                i = end;
            }
        }
        return result;
    }

    // ---- Example ----

    private static FormatExample ExampleOf(List<Section> sections)
    {
        var value = sections.Any(s => s.Scale > 0) ? 1234567.891m : sections.Any(s => s.Percent) ? 0.125m : 1234.5m;
        return new(value.ToString("#,0.###", Brazil), Apply(sections, value), Apply(sections, -value), Apply(sections, 0));
    }

    /// <summary>The number as the visual shows it, for tests against what was seen in Power BI.</summary>
    internal static string? Show(string text, decimal value) => Read(text) is (null, var sections) ? Apply(sections, value) : null;

    private static string Apply(List<Section> sections, decimal value)
    {
        var section = value < 0 && sections.Count > 1 ? sections[1] : value == 0 && sections.Count > 2 ? sections[2] : sections[0];
        if (!section.HasNumber) return section.Prefix;

        var scaled = Math.Abs(value) * (section.Percent ? 100 : 1);
        for (var i = 0; i < section.Scale; i++) scaled /= 1000;
        var rounded = Math.Round(scaled, section.MaxDecimals, MidpointRounding.AwayFromZero);
        var pattern = (section.Groups ? "#," : "") + new string('0', section.Digits)
            + (section.MaxDecimals == 0 ? "" : "." + new string('0', section.MinDecimals) + new string('#', section.MaxDecimals - section.MinDecimals));
        var minus = value < 0 && sections.Count == 1 && rounded != 0 ? "-" : "";
        return minus + section.Prefix + rounded.ToString(pattern, Brazil) + section.Suffix;
    }

    [GeneratedRegex(@"\[(Black|Blue|Cyan|Green|Magenta|Red|White|Yellow|Color ?[0-9]+)\]", RegexOptions.IgnoreCase)] private static partial Regex ColorTag();
    [GeneratedRegex(@"[0#.][Ee][+-]0")] private static partial Regex Scientific();
    [GeneratedRegex(@"^[#0]{0,3}(\.[#0]{3})+(,[0#]*)?$")] private static partial Regex DotThousands();
    [GeneratedRegex(@"^([#0,]*[#0]),(0+#*|#+)$")] private static partial Regex CommaDecimals();
    [GeneratedRegex(@"^0{0,10}#{0,10}$")] private static partial Regex Decimals();
    [GeneratedRegex(@"^(?=[#0])(?!.*,,.*[#0])(#,?)*(0,?)*0,{0,3}$")] private static partial Regex Whole();
}
