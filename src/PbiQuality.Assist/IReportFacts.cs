using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Assist;

/// <summary>
/// What the window has read, as it is. The answers take from here only what <see cref="SharedWithClaude"/> says, and never: the filters of security, the
/// paths of the files, the DAX of typed tables, and the message of the engine, which may have data of the tables. That message is in two places:
/// <see cref="MeasureSnapshot.ErrorMessage"/> and the <see cref="Finding.Detail"/> of the rule DAX008.
/// </summary>
/// <param name="FileName">Without the folder.</param>
/// <param name="Reading">Another number each time the window reads the model.</param>
/// <param name="Usage">Null while it is not known, and when no report was read.</param>
/// <param name="Findings">Null while the rules have not run. Without the ones that the user ignored.</param>
public sealed record ReportFacts(
    string FileName, int Reading, ModelSnapshot Model, UsageAnalysis? Usage, IReadOnlyList<Finding>? Findings, QualityScore? Score);

/// <summary>The only thing that the answers know about the window. Called from the threads of the pipe.</summary>
public interface IReportFacts
{
    /// <summary>Null when no model is open, or while it is being read. Always a finished object: another thread reads it.</summary>
    ReportFacts? Current { get; }
}
