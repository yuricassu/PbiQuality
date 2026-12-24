using System.Globalization;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

public enum IgnoredState
{
    /// <summary>The problem is there, accepted.</summary>
    Active,
    /// <summary>The problem does not show up any more.</summary>
    Gone,
    /// <summary>Its rule did not run in this reading (the report was not read, or the rule failed).</summary>
    NotEvaluated,
}

/// <summary>One accepted finding, in the list at the bottom of the rules page.</summary>
public sealed class IgnoredRow(IgnoredFinding entry, IgnoredState state)
{
    public IgnoredFinding Entry => entry;
    public IgnoredState State => state;
    public string Name => Observations.Display(entry.Target, entry.Members);
    public string RuleTitle { get; } =
        $"{entry.RuleId} · {RuleCatalog.All.FirstOrDefault(r => r.Info.Id == entry.RuleId)?.Info.Singular ?? "regra desconhecida"}";
    public string Reason => entry.Reason;
    public string Date => entry.IgnoredAt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    public string ReasonAndDate => $"{Reason} · {Date}";

    public string? StateText => state switch
    {
        IgnoredState.Gone => "Este achado não aparece mais.",
        IgnoredState.NotEvaluated => "Esta regra não foi avaliada nesta leitura.",
        _ => null,
    };

    public string RestoreText => state == IgnoredState.Gone ? "Remover da lista" : "Voltar a avaliar";
    /// <summary>The name of a button loses a single "_", taken as the mark of a shortcut key.</summary>
    public string RestoreAccessibleName => $"{RestoreText}: {Name.Replace("_", "__")}, regra {entry.RuleId}";

    public override string ToString() =>
        $"{Name}, {RuleTitle}, motivo: {Reason}, {Date}{(StateText is null ? "" : $". {StateText}")}";
}
