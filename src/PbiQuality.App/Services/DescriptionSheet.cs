using System.Text;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.Services;

/// <summary>What can be done with one description of the spreadsheet, compared with the open model.</summary>
public enum SheetState
{
    /// <summary>The object has no description, or one that only repeats its name.</summary>
    New,

    /// <summary>The object already has another description.</summary>
    Replaces,

    /// <summary>The description in the model is not the one that was exported: someone changed it since.</summary>
    Changed,

    /// <summary>The model already has this text.</summary>
    Same,

    NotFound,

    /// <summary>Never written; the note says why.</summary>
    Refused,
}

/// <param name="Line">The row in Excel.</param>
/// <param name="Property">Null when the type of the row is not known.</param>
/// <param name="Table">As the model writes it, when found.</param>
/// <param name="Name">The same; "" when the object is the table.</param>
/// <param name="Note">Something the user should know (pt-BR), or null.</param>
/// <param name="IsDoubtful">The user has to look at it first; the note says why. It never starts selected.</param>
public sealed record SheetItem(
    int Line, ModelProperty? Property, string Table, string Name, string Current, string Text, SheetState State, string? Note = null, bool IsDoubtful = false)
{
    public bool CanWrite => State is SheetState.New or SheetState.Replaces or SheetState.Changed;

    /// <summary>Only what loses nothing starts selected.</summary>
    public bool IsSelectedAtFirst => State == SheetState.New && !IsDoubtful;

    public ModelChange ToChange() => CanWrite && Property is { } property
        ? new(Table, Name, Current, Text, property)
        : throw new InvalidOperationException($"{State} is never written.");
}

/// <summary>One object to be listed in an exported spreadsheet.</summary>
/// <param name="Missing">What is missing (pt-BR); "" when nothing is.</param>
/// <param name="InReport">Null when it is not known.</param>
public sealed record SheetTarget(ObjectRef Object, string Missing, bool? InReport);

/// <param name="Items">Rows with a new description, in the order of the file.</param>
/// <param name="Blank">Rows left without a new description: nothing is done with them, never an erased text.</param>
/// <param name="OtherFile">The name of the file it was exported from, when it is not the open one.</param>
/// <param name="CheckAccents">See <see cref="CsvTable.IsGuessed"/>.</param>
public sealed record DescriptionSheet(IReadOnlyList<SheetItem> Items, int Blank, string? OtherFile, bool CheckAccents)
{
    /// <summary>From this number of objects on, the same text is not a description of each.</summary>
    internal const int ManyRepeated = 5;

    /// <summary>Line numbers told in the reason of a row.</summary>
    private const int MaxLines = 5;

    private const string TableColumn = "Tabela", NameColumn = "Nome", TypeColumn = "Tipo", CurrentColumn = "Descrição atual",
        TextColumn = "Nova descrição", FileColumn = "Arquivo", IdColumn = "Id";

    private static readonly (string Text, ModelObjectKind Kind)[] Types =
        [("Medida", ModelObjectKind.Measure), ("Coluna", ModelObjectKind.Column), ("Tabela", ModelObjectKind.Table)];

    /// <param name="Name">"" for a table.</param>
    /// <param name="Problem">Why a text is not a description of this object, or null.</param>
    private sealed record Target(ModelObjectKind Kind, string Table, string Name, string? Id, string Current, bool IsProtected, Func<string, string?> Problem)
    {
        public ModelProperty Property => Kind switch
        {
            ModelObjectKind.Measure => ModelProperty.Description,
            ModelObjectKind.Column => ModelProperty.ColumnDescription,
            _ => ModelProperty.TableDescription,
        };
    }

    private static IEnumerable<Target> Targets(ModelSnapshot model) => model.Tables.SelectMany(t =>
    {
        var kept = ModelValues.IsProtected(t);
        return t.Measures.Select(m => new Target(ModelObjectKind.Measure, t.Name, m.Name, m.LineageTag, m.Description ?? "", false, x => DescriptionText.Problem(m, x)))
            .Concat(t.Columns.Select(c => new Target(ModelObjectKind.Column, t.Name, c.Name, c.LineageTag, c.Description ?? "", kept, x => DescriptionText.Problem(c, x))))
            .Prepend(new Target(ModelObjectKind.Table, t.Name, "", t.LineageTag, t.Description ?? "", kept, x => DescriptionText.Problem(t, x)));
    });

    /// <summary>Everything that can be described, table by table.</summary>
    public static IEnumerable<ObjectRef> Objects(ModelSnapshot model) => Targets(model).Where(t => !t.IsProtected).Select(t => t.Kind switch
    {
        ModelObjectKind.Measure => new ObjectRef(ObjectTypes.Measure, t.Table, t.Name),
        ModelObjectKind.Column => new ObjectRef(ObjectTypes.Column, t.Table, t.Name),
        _ => new ObjectRef(ObjectTypes.Table, null, t.Table),
    });

    public static string Export(ModelSnapshot model, string? fileName, IEnumerable<SheetTarget> rows)
    {
        var targets = Targets(model).ToDictionary(t => (t.Kind, t.Table, t.Name));
        var csv = new StringBuilder().AppendRow(
            TableColumn, NameColumn, TypeColumn, "O que falta", CurrentColumn, TextColumn, "Usado nos relatórios lidos", FileColumn, IdColumn);
        foreach (var row in rows)
        {
            var o = row.Object;
            var kind = o.ObjectType switch
            {
                ObjectTypes.Measure => ModelObjectKind.Measure,
                ObjectTypes.Column => ModelObjectKind.Column,
                ObjectTypes.Table => ModelObjectKind.Table,
                _ => (ModelObjectKind?)null,
            };
            if (kind is null || !targets.TryGetValue((kind.Value, o.Table ?? o.Name, kind == ModelObjectKind.Table ? "" : o.Name), out var target)) continue;
            csv.AppendRow(target.Table, o.Name, Types.First(t => t.Kind == kind).Text, row.Missing, target.Current, "",
                row.InReport switch { true => "Sim", false => "Não", null => "" }, fileName ?? "", target.Id ?? "");
        }
        return csv.ToString();
    }

    /// <exception cref="SheetException">It is not a spreadsheet of descriptions, or it is of another model.</exception>
    public static DescriptionSheet Read(CsvTable csv, ModelSnapshot model, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(csv);
        if (csv.Rows.Count == 0) throw new SheetException("A planilha está vazia.");
        var header = csv.Rows[0].Cells.Select(c => c.Trim()).ToList();
        int Find(string column) => header.FindIndex(h => string.Equals(h, column, StringComparison.OrdinalIgnoreCase));
        var missing = new[] { TableColumn, NameColumn, TypeColumn, TextColumn }.Where(c => Find(c) < 0).ToList();
        if (missing is [TextColumn] && Find(CurrentColumn) >= 0)
            throw new SheetException("Falta a coluna Nova descrição. Exporte a planilha de novo, porque as de versões anteriores não têm essa coluna, e preencha nela.");
        if (missing.Count > 0)
            throw new SheetException($"{(missing.Count == 1 ? "Falta a coluna" : "Faltam as colunas")} {string.Join(", ", missing)}. Use a planilha exportada por esta ferramenta, com os títulos na primeira linha.");

        var (table, name, type, current, text, file, id) =
            (Find(TableColumn), Find(NameColumn), Find(TypeColumn), Find(CurrentColumn), Find(TextColumn), Find(FileColumn), Find(IdColumn));
        var finder = new Finder(model);
        var rows = csv.Rows.Skip(1).Select(r =>
        {
            string Cell(int column) => column >= 0 && column < r.Cells.Count ? r.Cells[column] : "";
            var kind = Types.Where(t => string.Equals(t.Text, Cell(type).Trim(), StringComparison.OrdinalIgnoreCase)).Select(t => (ModelObjectKind?)t.Kind).FirstOrDefault();
            return new Row(r.Number, kind, Cell(table), Cell(name), Cell(type), ChangeText.Clean(Cell(text)), current < 0 ? null : Cell(current), Cell(file).Trim(),
                kind is null ? null : finder.Find(kind.Value, Cell(id).Trim(), Cell(table), Cell(name)), Cell(id).Trim());
        }).ToList();
        // Models of the same company often have the same names: then only the ids tell one from the other.
        var found = rows.Count(r => r.Target is not null && !r.HasOtherId);
        if (found * 2 < rows.Count)
            throw new SheetException($"Só {found} de {rows.Count} linhas são de objetos deste modelo. A planilha parece ser de outro.");

        var filled = rows.Where(r => r.Text.Length > 0).ToList();
        var items = new List<SheetItem>();
        foreach (var same in filled.GroupBy(r => (object?)r.Target ?? r, ReferenceEqualityComparer.Instance))
        {
            var texts = same.Select(r => r.Text).Distinct(StringComparer.Ordinal).Count();
            // The same row twice counts once; two texts for one object, none.
            if (texts == 1) items.Add(Compare(same.First()));
            else
            {
                var lines = same.Select(r => r.Line.ToString()).ToList();
                var shown = lines.Count > MaxLines ? [.. lines.Take(MaxLines), $"mais {lines.Count - MaxLines}"] : lines;
                items.AddRange(same.Select(r => Refuse(r, $"Aparece nas linhas {ChangeText.Join(shown)}, com textos diferentes. Nenhuma é gravada.")));
            }
        }
        var repeated = items.Where(i => i.CanWrite).GroupBy(i => i.Text, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() >= ManyRepeated).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        return new(
            items.Select(i => i.CanWrite && repeated.TryGetValue(i.Text, out var n)
                ? i with { IsDoubtful = true, Note = $"{(i.Note is null ? "" : i.Note + " ")}O mesmo texto está em {n} itens." } : i).OrderBy(i => i.Line).ToList(),
            rows.Count - filled.Count,
            fileName is null ? null : rows.Select(r => r.File).FirstOrDefault(f => f.Length > 0 && !string.Equals(f, fileName, StringComparison.OrdinalIgnoreCase)),
            csv.IsGuessed);
    }

    /// <param name="Exported">The description at the time of the export; null when the spreadsheet does not say.</param>
    private sealed record Row(int Line, ModelObjectKind? Kind, string Table, string Name, string Type, string Text, string? Exported, string File, Target? Target, string Id)
    {
        /// <summary>Found by the name, but it is not the object that was exported.</summary>
        public bool HasOtherId => Id.Length > 0 && Target is { Id.Length: > 0 } t && !string.Equals(t.Id, Id, StringComparison.OrdinalIgnoreCase);
    }

    private static SheetItem Refuse(Row r, string why) => Item(r, SheetState.Refused, why);

    private static SheetItem Item(Row r, SheetState state, string? note) => r.Target is { } t
        ? new(r.Line, t.Property, t.Table, t.Name, t.Current, r.Text, state,
            r.HasOtherId ? ChangeText.Sentences(note, "Tem o mesmo nome, mas não é o item que foi exportado: o Id é outro.") : note, r.HasOtherId)
        : new(r.Line, r.Kind switch
        {
            ModelObjectKind.Measure => ModelProperty.Description,
            ModelObjectKind.Column => ModelProperty.ColumnDescription,
            ModelObjectKind.Table => ModelProperty.TableDescription,
            _ => null,
        }, r.Table, r.Name, "", r.Text, state, note);

    private static SheetItem Compare(Row r)
    {
        if (r.Kind is null) return Refuse(r, $"O tipo \"{r.Type}\" não é Medida, Coluna nem Tabela.");
        if (r.Target is not { } target) return Item(r, SheetState.NotFound, "Não existe no modelo com esse nome.");
        if (target.IsProtected) return Refuse(r, "O próprio Power BI mantém esta tabela.");
        if (IsSame(r.Text, ChangeText.Clean(target.Current))) return Item(r, SheetState.Same, null);
        if (target.Problem(r.Text) is { } problem) return Refuse(r, problem);

        var before = target.Name.Length == 0 ? r.Table : r.Name;
        var renamed = before.Trim().Length > 0 && !string.Equals(before.Trim(), (target.Name.Length == 0 ? target.Table : target.Name).Trim(), StringComparison.OrdinalIgnoreCase)
            ? $"Na planilha, o nome era {before.Trim()}." : null;
        if (r.Exported is { } exported && !IsSame(ChangeText.Clean(exported), ChangeText.Clean(target.Current)))
            return string.IsNullOrWhiteSpace(target.Current)
                ? Item(r, SheetState.New, ChangeText.Sentences("A descrição que ela tinha foi apagada no modelo depois da exportação.", renamed)) with { IsDoubtful = true }
                : Item(r, SheetState.Changed, ChangeText.Sentences("A descrição mudou no modelo depois da exportação.", renamed));
        return Item(r, target.Problem(target.Current) is null ? SheetState.Replaces : SheetState.New, renamed);
    }

    private static bool IsSame(string a, string b) => ModelWriteFlow.SameValue(ModelProperty.Description, a, b);

    /// <summary>By the id that survives a rename; without it, by the names, as Power BI compares them.</summary>
    private sealed class Finder(ModelSnapshot model)
    {
        private readonly List<Target> _all = Targets(model).ToList();
        private ILookup<(ModelObjectKind, string), Target>? _ids;
        private ILookup<(ModelObjectKind, string, string), Target>? _names;

        public Target? Find(ModelObjectKind kind, string id, string table, string name)
        {
            _ids ??= _all.Where(t => !string.IsNullOrEmpty(t.Id)).ToLookup(t => (t.Kind, t.Id!.ToUpperInvariant()));
            _names ??= _all.ToLookup(t => (t.Kind, t.Table.ToUpperInvariant(), t.Name.ToUpperInvariant()));
            if (id.Length > 0 && _ids[(kind, id.ToUpperInvariant())].ToList() is [var only]) return only;
            if (kind == ModelObjectKind.Table) (table, name) = (table.Trim().Length > 0 ? table : name, "");
            return Named(table, name) ?? Named(table.Trim(), name.Trim());

            Target? Named(string t, string n)
            {
                var same = _names[(kind, t.ToUpperInvariant(), n.ToUpperInvariant())].ToList();
                return same.FirstOrDefault(x => x.Table == t && x.Name == n) ?? same.FirstOrDefault();
            }
        }
    }
}
