using System.Globalization;
using PbiQuality.Analysis.Overview;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>Everything shown about one loaded model. Immutable: reloading creates a new instance.</summary>
public sealed class ModelViewModel
{
    public ModelViewModel(ModelSnapshot snapshot, PowerBiInstance instance, DateTime readAt, Action<string> copyToClipboard)
    {
        Snapshot = snapshot;
        Instance = instance;
        ReadAt = readAt;
        Overview = ModelOverview.From(snapshot);
        Observations = Analysis.Overview.Observations.From(snapshot).Select(o => new ObservationItem(o)).ToList();
        Tables = new TablesViewModel(snapshot);
        Measures = new MeasuresViewModel(snapshot, copyToClipboard);
        Relationships = new RelationshipsViewModel(snapshot);
        Security = new SecurityViewModel(snapshot);
    }

    public ModelSnapshot Snapshot { get; }
    public PowerBiInstance Instance { get; }
    public DateTime ReadAt { get; }
    public ModelOverview Overview { get; }
    public IReadOnlyList<ObservationItem> Observations { get; }
    public TablesViewModel Tables { get; }
    public MeasuresViewModel Measures { get; }
    public RelationshipsViewModel Relationships { get; }
    public SecurityViewModel Security { get; }

    public string FileName => Instance.DisplayName;
    public string Server => Instance.Server;
    public bool HasObservations => Observations.Count > 0;

    /// <summary>"Lido às 14:32 · compatibilidade 1606 · pt-BR".</summary>
    public string ReadInfo
    {
        get
        {
            var parts = new List<string>
            {
                $"Lido às {ReadAt.ToString("HH:mm", CultureInfo.CurrentCulture)}",
                $"compatibilidade {Snapshot.CompatibilityLevel}",
            };
            if (!string.IsNullOrEmpty(Snapshot.Culture)) parts.Add(Snapshot.Culture);
            return string.Join(" · ", parts);
        }
    }

    /// <summary>"5 de consulta · 1 parâmetro de campo" (only non-zero kinds).</summary>
    public string Composition
    {
        get
        {
            var o = Overview;
            var parts = new List<string>();
            if (o.QueryTables > 0) parts.Add($"{o.QueryTables} de consulta");
            if (o.CalculatedTables > 0) parts.Add(TableItem.Plural(o.CalculatedTables, "calculada", "calculadas"));
            if (o.CalculationGroups > 0) parts.Add(TableItem.Plural(o.CalculationGroups, "grupo de cálculo", "grupos de cálculo"));
            if (o.FieldParameters > 0) parts.Add(TableItem.Plural(o.FieldParameters, "parâmetro de campo", "parâmetros de campo"));
            return string.Join(" · ", parts);
        }
    }

    public string TablesDetail => Overview.CalculatedTables > 0
        ? TableItem.Plural(Overview.CalculatedTables, "calculada", "calculadas")
        : "nenhuma calculada";

    public string ColumnsDetail =>Overview.CalculatedColumns > 0
        ? TableItem.Plural(Overview.CalculatedColumns, "calculada", "calculadas")
        : "nenhuma calculada";

    public string MeasuresDetail => Measures.ErrorCount > 0
        ? TableItem.Plural(Measures.ErrorCount, "com erro", "com erro")
        : "nenhuma com erro";

    public string RelationshipsDetail
    {
        get
        {
            var inactive = Relationships.Relationships.Count(r => !r.IsActive);
            return inactive > 0 ? TableItem.Plural(inactive, "inativo", "inativos") : "todos ativos";
        }
    }

    public string AutoDateText => Snapshot.AutoDateTimeEnabled
        ? $"Ligada ({TableItem.Plural(Overview.AutoDateTables, "tabela oculta", "tabelas ocultas")})"
        : "Desligada";

    public string RolesText => Overview.Roles == 0 ? "Nenhuma" : Overview.Roles.ToString(CultureInfo.CurrentCulture);
}
