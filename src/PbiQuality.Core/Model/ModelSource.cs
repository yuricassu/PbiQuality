namespace PbiQuality.Core.Model;

/// <summary>Where a snapshot came from: project files know less than a model open in the Desktop.</summary>
public enum ModelSource
{
    Desktop = 0,

    /// <summary>The text files of a PBIP project: no errors, no types of measures, no sizes, and columns without a type.</summary>
    ProjectFiles = 1,
}
