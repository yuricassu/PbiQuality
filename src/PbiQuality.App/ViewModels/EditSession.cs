using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>A draft whose measure was renamed, moved or deleted in Power BI: shown so typed text is never lost silently.</summary>
public sealed record LostDraft(string Table, string Name, MeasureProperty Property, string Text);

/// <param name="Value">What the user chose or typed.</param>
/// <param name="Before">What the measure had at that moment: when it is no longer so, the choice was made over another value.</param>
public sealed record MeasureDraft(string Value, string Before);

/// <summary>
/// What must survive reading the model again: the last write of each property (for Desfazer), the formats and
/// descriptions chosen but not written yet and the list of reports. Lives in MainViewModel; every page of the
/// loaded model shares it.
/// </summary>
public sealed class EditSession
{
    private readonly Dictionary<MeasureProperty, WriteBatch> _writes = [];
    private readonly Dictionary<(string Model, string Table, string Name, MeasureProperty Property), MeasureDraft> _drafts = [];
    private readonly Dictionary<string, ReportChoices> _reports = [];
    private readonly List<(string Model, LostDraft Draft)> _lost = [];
    private string _model = "";
    private string? _databaseId;

    /// <summary>The file when known (<see cref="ModelIdentity"/>); otherwise only this opening of it.</summary>
    private static string KeyOf(ModelSnapshot snapshot, PowerBiInstance instance) =>
        ModelIdentity.PathOf(instance) is { } path ? ModelIdentity.Normalize(path) : snapshot.DatabaseId;

    /// <summary>The last write of this property, whole even when others were written after it.</summary>
    public WriteBatch? LastWrite(MeasureProperty property) => _writes.GetValueOrDefault(property);

    /// <summary>The backup of the most recent write, whatever it wrote.</summary>
    public string? LastBackupPath { get; private set; }

    /// <summary>
    /// Keeps the batch, split by property. What was written stops being a draft; what was skipped stays.
    /// A batch with everything skipped also replaces the last one: the page must say that nothing was written.
    /// </summary>
    public void AddWrite(WriteBatch batch)
    {
        LastBackupPath = batch.BackupPath;
        foreach (var property in batch.Changes.Concat(batch.Skipped.Select(s => s.Change)).Select(c => c.Property).Distinct().ToList())
            _writes[property] = batch with
            {
                Changes = batch.Changes.Where(c => c.Property == property).ToList(),
                Skipped = batch.Skipped.Where(s => s.Change.Property == property).ToList(),
            };

        foreach (var c in batch.Changes)
        {
            var key = (_model, c.Table, c.Name, c.Property);
            if (_drafts.TryGetValue(key, out var draft) && MeasureWriteFlow.SameValue(c.Property, draft.Value, c.After)) _drafts.Remove(key);
        }
    }

    public void ClearWrites()
    {
        _writes.Clear();
        LastBackupPath = null;
    }

    /// <summary>
    /// Call with each snapshot read, before the pages use this. Drops writes of another model and the drafts of this one
    /// that the model already has; those whose measure is gone move to <see cref="LostDrafts"/>. Drafts of other models wait.
    /// </summary>
    public void OpenModel(ModelSnapshot snapshot, PowerBiInstance instance)
    {
        var opened = KeyOf(snapshot, instance);
        if (opened != _model && snapshot.DatabaseId == _databaseId) MoveTo(opened); // "Salvar como": same model, other name
        (_model, _databaseId) = (opened, snapshot.DatabaseId);
        foreach (var (property, _) in _writes.Where(w => w.Value.DatabaseId != snapshot.DatabaseId).ToList()) _writes.Remove(property);
        if (_writes.Count == 0) LastBackupPath = null;

        var measures = snapshot.Tables.SelectMany(t => t.Measures).ToDictionary(m => (m.Table, m.Name));
        foreach (var (key, draft) in _drafts.Where(d => d.Key.Model == _model).ToList())
        {
            if (!measures.TryGetValue((key.Table, key.Name), out var m)) _lost.Add((_model, new(key.Table, key.Name, key.Property, draft.Value)));
            else if (!MeasureWriteFlow.SameValue(key.Property, draft.Value, MeasureChange.ValueOf(m, key.Property))) continue;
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

    /// <summary>Drafts of the open model whose measure is gone, kept until the user dismisses the notice.</summary>
    public IReadOnlyList<LostDraft> LostDrafts => _lost.Where(l => l.Model == _model).Select(l => l.Draft).ToList();

    public void DismissLostDrafts() => _lost.RemoveAll(l => l.Model == _model);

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
    public MeasureDraft? Draft(MeasureSnapshot measure, MeasureProperty property) =>
        _drafts.GetValueOrDefault((_model, measure.Table, measure.Name, property));

    /// <summary>
    /// Blank, null or the value the measure already has means there is no draft. Choosing a format again is a new choice, made
    /// over the value now on screen; a description is set at each key, so it keeps the value it started from.
    /// </summary>
    public void SetDraft(MeasureSnapshot measure, MeasureProperty property, string? value)
    {
        var key = (_model, measure.Table, measure.Name, property);
        var now = MeasureChange.ValueOf(measure, property);
        if (string.IsNullOrWhiteSpace(value) || MeasureWriteFlow.SameValue(property, value, now))
            _drafts.Remove(key);
        else
            _drafts[key] = new(value, property == MeasureProperty.Description && _drafts.TryGetValue(key, out var old) ? old.Before : now);
    }

    /// <summary>The user saw what the measure has now and keeps the drafts: they count as made over it.</summary>
    public void KeepDrafts(MeasureSnapshot measure)
    {
        foreach (var property in new[] { MeasureProperty.FormatString, MeasureProperty.Description })
            if (Draft(measure, property) is { } draft)
                _drafts[(_model, measure.Table, measure.Name, property)] = draft with { Before = MeasureChange.ValueOf(measure, property) };
    }

    /// <summary>The page of formats was showing every measure: it opens like that again after a write.</summary>
    public bool ShowsAllMeasures { get; set; }

    /// <summary>The question to ask before closing the window, or null when nothing would be lost.</summary>
    public string? CloseQuestion
    {
        get
        {
            var measures = _drafts.Keys.Select(k => (k.Model, k.Table, k.Name)).Distinct().ToList();
            var elsewhere = measures.Count(m => m.Model != _model);
            var other = elsewhere == 0 ? "" : $" ({elsewhere} em outro arquivo lido nesta sessão)";
            var lost = _lost.Count == 0 ? "" : $"{(measures.Count == 0 ? "Há" : "Também há")} {TableItem.Plural(_lost.Count, "escolha de medida que não existe mais", "escolhas de medidas que não existem mais")}. ";
            return measures.Count == 0 && lost.Length == 0 ? null :
                (measures.Count == 0 ? "" : $"Há formatos ou descrições ainda não gravados em {TableItem.Plural(measures.Count, "medida", "medidas")}{other}. ") + $"{lost}Fechar agora descarta o que você preencheu.\n\nFechar mesmo assim?";
        }
    }
}
