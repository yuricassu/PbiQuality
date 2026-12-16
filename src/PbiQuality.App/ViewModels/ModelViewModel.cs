using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using PbiQuality.Analysis.Overview;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>Everything shown about one loaded model. Reloading creates a new instance.</summary>
public sealed class ModelViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private ObservationItem? _usageObservation;

    public ModelViewModel(
        ModelSnapshot snapshot, PowerBiInstance instance, DateTime readAt, Action<string> copyToClipboard,
        IReportService reports, IUserFiles files)
    {
        Snapshot = snapshot;
        Instance = instance;
        ReadAt = readAt;
        Overview = ModelOverview.From(snapshot);
        Observations = new ObservableCollection<ObservationItem>(Analysis.Overview.Observations.From(snapshot).Select(o => new ObservationItem(o)));
        Tables = new TablesViewModel(snapshot);
        Measures = new MeasuresViewModel(snapshot, copyToClipboard);
        Relationships = new RelationshipsViewModel(snapshot);
        Security = new SecurityViewModel(snapshot);
        Usage = new UsageViewModel(snapshot, reports, files, copyToClipboard);
        Usage.AnalysisChanged += Measures.ApplyUsage;
        Usage.PropertyChanged += OnUsageChanged;
    }

    /// <summary>Keeps one "unused objects" point of attention in sync with the report analysis.</summary>
    private void OnUsageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(UsageViewModel.State)) return;

        if (_usageObservation is not null) Observations.Remove(_usageObservation);
        _usageObservation = Usage.State switch
        {
            UsageState.Ready when Usage.HasUnused => new ObservationItem(new Observation(
                Core.Severity.Warning,
                $"{TableItem.Plural(Usage.TotalUnused, "objeto não usado", "objetos não usados")} neste relatório",
                Usage.Summary + ".",
                ObservationArea.Usage)),
            UsageState.NotFound or UsageState.Error => new ObservationItem(new Observation(
                Core.Severity.Info,
                "Uso nos visuais não verificado",
                "Não foi possível ler o arquivo do relatório. Escolha o arquivo na página Não usados.",
                ObservationArea.Usage)),
            _ => null,
        };
        if (_usageObservation is not null) Observations.Insert(0, _usageObservation);
        OnPropertyChanged(nameof(HasObservations));
    }

    public ModelSnapshot Snapshot { get; }
    public PowerBiInstance Instance { get; }
    public DateTime ReadAt { get; }
    public ModelOverview Overview { get; }
    public ObservableCollection<ObservationItem> Observations { get; }
    public TablesViewModel Tables { get; }
    public MeasuresViewModel Measures { get; }
    public RelationshipsViewModel Relationships { get; }
    public SecurityViewModel Security { get; }
    public UsageViewModel Usage { get; }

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
