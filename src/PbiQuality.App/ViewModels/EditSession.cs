using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>A draft whose object was renamed, moved or deleted in Power BI: shown so typed text is never lost silently.</summary>
public sealed record LostDraft(string Table, string Name, ModelProperty Property, string Text);

/// <param name="Value">What the user chose or typed.</param>
/// <param name="Before">What the object had at that moment: when it is no longer so, the choice was made over another value.</param>
public sealed record ValueDraft(string Value, string Before);

/// <summary>
/// What must survive reading the model again: the last write of each property (for Desfazer), the formats and
/// descriptions chosen but not written yet and the list of reports. Lives in MainViewModel; every page of the
/// loaded model shares it.
/// </summary>
public sealed class EditSession
{
    private readonly Dictionary<ModelProperty, WriteBatch> _writes = [];
    private readonly Dictionary<(string Model, string Table, string Name, ModelProperty Property), ValueDraft> _drafts = [];
    private readonly Dictionary<string, ReportChoices> _reports = [];
    private readonly List<(string Model, LostDraft Draft)> _lost = [];
    private string _model = "";
    private string? _databaseId;

    /// <summary>The file when known (<see cref="ModelIdentity"/>); otherwise only this opening of it.</summary>
    private static string KeyOf(ModelSnapshot snapshot, PowerBiInstance instance) =>
        ModelIdentity.PathOf(instance) is { } path ? ModelIdentity.Normalize(path) : snapshot.DatabaseId;

    /// <summary>The last write of this property, whole even when others were written after it.</summary>
    public WriteBatch? LastWrite(ModelProperty property) => _writes.GetValueOrDefault(property);

    private readonly Dictionary<ModelProperty, int> _writeOrder = [];
    private int _writeCount;

    /// <summary>The higher, the more recent the last write of this property; the same for what was written together.</summary>
    public int OrderOf(ModelProperty property) => _writeOrder.GetValueOrDefault(property);

    /// <summary>The last time columns were deleted or brought back in the open model, or null.</summary>
    public ColumnBatch? LastColumns { get; set; }

    /// <summary>The backup of the most recent write, whatever it wrote.</summary>
    public string? LastBackupPath { get; private set; }

    /// <summary>
    /// Keeps the batch, split by property. What was written stops being a draft; what was skipped stays.
    /// A batch with everything skipped also replaces the last one: the page must say that nothing was written.
    /// </summary>
    public void AddWrite(WriteBatch batch)
    {
        LastBackupPath = batch.BackupPath;
        _writeCount++;
        foreach (var property in batch.Changes.Concat(batch.Skipped.Select(s => s.Change)).Select(c => c.Property).Distinct().ToList())
        {
            _writeOrder[property] = _writeCount;
            _writes[property] = batch with
            {
                Changes = batch.Changes.Where(c => c.Property == property).ToList(),
                Skipped = batch.Skipped.Where(s => s.Change.Property == property).ToList(),
            };
        }

        foreach (var c in batch.Changes)
        {
            var key = (_model, c.Table, c.Name, c.Property);
            if (_drafts.TryGetValue(key, out var draft) && ModelWriteFlow.SameValue(c.Property, draft.Value, c.After)) _drafts.Remove(key);
        }
    }

    public void ClearWrites()
    {
        _writes.Clear();
        LastBackupPath = null;
        LastColumns = null;
    }

    /// <summary>
    /// Call with each snapshot read, before the pages use this. Drops writes of another model and the drafts of this one
    /// that the model already has; those whose object is gone move to <see cref="LostDrafts"/>. Drafts of other models wait.
    /// </summary>
    public void OpenModel(ModelSnapshot snapshot, PowerBiInstance instance)
    {
        var opened = KeyOf(snapshot, instance);
        if (opened != _model && snapshot.DatabaseId == _databaseId) MoveTo(opened); // "Salvar como": same model, other name
        (_model, _databaseId) = (opened, snapshot.DatabaseId);
        foreach (var (property, _) in _writes.Where(w => w.Value.DatabaseId != snapshot.DatabaseId).ToList()) _writes.Remove(property);
        if (_writes.Count == 0) LastBackupPath = null;
        if (LastColumns?.DatabaseId != snapshot.DatabaseId) LastColumns = null;

        var drafts = _drafts.Where(d => d.Key.Model == _model).ToList();
        if (drafts.Count == 0) return;
        var values = new ModelValues(snapshot);
        foreach (var (key, draft) in drafts)
        {
            if (values.Find(key.Table, key.Name, key.Property) is not { } now || (now.Table, now.Name) != (key.Table, key.Name)) _lost.Add((_model, new(key.Table, key.Name, key.Property, draft.Value)));
            else if (!ModelWriteFlow.SameValue(key.Property, draft.Value, now.Value)) continue;
            _drafts.Remove(key);
        }
    }

    /// <summary>The open model is now known by another key: everything kept for it goes along.</summary>
    private void MoveTo(string key)
    {
        foreach (var (old, draft) in _drafts.Where(d => d.Key.Model == _model).ToList())
        {
            _drafts.Remove(old);
            _drafts[old with { Model = key }] = draft;
        }
        for (var i = 0; i < _lost.Count; i++)
            if (_lost[i].Model == _model) _lost[i] = (key, _lost[i].Draft);
        if (_reports.Remove(_model, out var report)) _reports[key] = report;
        if (_ignores.Remove(_model, out var ignores)) _ignores[key] = ignores;
    }

    /// <summary>Drafts of the open model whose object is gone, kept until the user dismisses the notice.</summary>
    public IReadOnlyList<LostDraft> LostDrafts => _lost.Where(l => l.Model == _model).Select(l => l.Draft).ToList();

    /// <param name="kinds">What the page that shows them is about; the others keep theirs.</param>
    public void DismissLostDrafts(IReadOnlyCollection<ModelObjectKind> kinds) =>
        _lost.RemoveAll(l => l.Model == _model && kinds.Contains(ModelChange.KindOf(l.Draft.Property)));

    /// <summary>The list of reports of the open model that only this session knows (<see cref="ReportList"/>), or null.</summary>
    public ReportChoices? SessionReports => _reports.GetValueOrDefault(_model);

    /// <summary>Called for the model of the list, which may no longer be the open one. Null when it is saved.</summary>
    public void KeepReports(ModelSnapshot snapshot, PowerBiInstance instance, ReportChoices? choices)
    {
        if (choices is null) _reports.Remove(KeyOf(snapshot, instance));
        else _reports[KeyOf(snapshot, instance)] = choices;
    }

    private readonly Dictionary<string, IReadOnlyList<IgnoredFinding>> _ignores = [];

    /// <summary>Findings accepted for the open model when its path is unknown: they last as long as this session.</summary>
    public IReadOnlyList<IgnoredFinding> SessionIgnores => _ignores.GetValueOrDefault(_model) ?? [];

    /// <summary>Lists of other files that the user chose not to copy.</summary>
    public ISet<string> DeclinedLists { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public void KeepIgnores(IReadOnlyList<IgnoredFinding> entries) => _ignores[_model] = entries;

    private readonly Dictionary<string, HistorySession> _histories = [];

    /// <summary>The comparison of the open model with its earlier readings: the same one each time it is read again.
    /// Not carried along by "Salvar como": the new file has readings of its own.</summary>
    public HistorySession History => _histories.TryGetValue(_model, out var history) ? history : _histories[_model] = new HistorySession();

    /// <summary>The value chosen for this measure of the open model and not written yet, or null.</summary>
    public ValueDraft? Draft(MeasureSnapshot measure, ModelProperty property) => Draft(measure.Table, measure.Name, property);

    /// <summary>The same for any object; the name of a table is "".</summary>
    public ValueDraft? Draft(string table, string name, ModelProperty property) => _drafts.GetValueOrDefault((_model, table, name, property));

    /// <summary>
    /// Blank, null or the value the object already has means there is no draft. Choosing a format again is a new choice, made
    /// over the value now on screen; a description is set at each key, so it keeps the value it started from.
    /// </summary>
    /// <param name="now">What the object has.</param>
    public void SetDraft(string table, string name, ModelProperty property, string? value, string now)
    {
        var key = (_model, table, name, property);
        // No folder is a choice as good as any other; for the rest, blank is nothing chosen.
        if (value is null || (string.IsNullOrWhiteSpace(value) && property != ModelProperty.MeasureDisplayFolder) || ModelWriteFlow.SameValue(property, value, now))
            _drafts.Remove(key);
        else
            _drafts[key] = new(value, ChangeText.IsDescription(property) && _drafts.TryGetValue(key, out var old) ? old.Before : now);
    }

    /// <inheritdoc cref="SetDraft(string, string, ModelProperty, string?, string)"/>
    public void SetDraft(MeasureSnapshot measure, ModelProperty property, string? value) =>
        SetDraft(measure.Table, measure.Name, property, value, ModelChange.ValueOf(measure, property));

    /// <summary>The user saw what the measure has now and keeps the drafts: they count as made over it.</summary>
    public void KeepDrafts(MeasureSnapshot measure)
    {
        foreach (var property in new[] { ModelProperty.FormatString, ModelProperty.Description, ModelProperty.MeasureDisplayFolder })
            if (Draft(measure, property) is { } draft)
                _drafts[(_model, measure.Table, measure.Name, property)] = draft with { Before = ModelChange.ValueOf(measure, property) };
    }

    /// <summary>The list that was open in "Ajustar medidas", when it is one that a write does not empty: it opens there again.</summary>
    public DetailsFilter? DetailsFilter { get; set; }

    /// <summary>The list that was open in "Colunas e tabelas": it opens there again after a write.</summary>
    public StructureFilter? StructureFilter { get; set; }

    /// <summary>The question to ask before closing the window, or null when nothing would be lost.</summary>
    public string? CloseQuestion
    {
        get
        {
            var objects = _drafts.Keys.Select(k => (k.Model, Kind: ModelChange.KindOf(k.Property), k.Table, k.Name)).Distinct().ToList();
            var elsewhere = objects.Count(o => o.Model != _model);
            var onlyMeasures = _drafts.Keys.All(k => k.Property is ModelProperty.FormatString or ModelProperty.Description);
            var where = string.Join(" e ", objects.GroupBy(o => o.Kind).OrderBy(g => g.Key).Select(g => TableItem.Plural(g.Count(), ChangeText.Noun(g.Key).One, ChangeText.Noun(g.Key).Many)));
            var lostNoun = _lost.All(l => ModelChange.KindOf(l.Draft.Property) == ModelObjectKind.Measure) ? "medida" : "item";
            var other = elsewhere == 0 ? "" : $" ({elsewhere} em outro arquivo lido nesta sessão)";
            var lost = _lost.Count == 0 ? "" : $"{(objects.Count == 0 ? "Há" : "Também há")} {TableItem.Plural(_lost.Count, $"escolha de {lostNoun} que não existe mais", $"escolhas de {(lostNoun == "item" ? "itens" : "medidas")} que não existem mais")}. ";
            return objects.Count == 0 && lost.Length == 0 ? null :
                (objects.Count == 0 ? "" : $"Há {(onlyMeasures ? "formatos ou descrições ainda não gravados" : "alterações ainda não gravadas")} em {where}{other}. ") + $"{lost}Fechar agora descarta o que você preencheu.\n\nFechar mesmo assim?";
        }
    }
}
