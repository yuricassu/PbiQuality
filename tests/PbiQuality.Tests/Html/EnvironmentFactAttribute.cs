namespace PbiQuality.Tests.Html;

/// <summary>
/// A fact that runs only when an environment variable is "1"; otherwise the runner reports it as skipped instead of
/// as a pass that did nothing.
/// </summary>
public sealed class EnvironmentFactAttribute : FactAttribute
{
    public EnvironmentFactAttribute(string variable)
    {
        if (Environment.GetEnvironmentVariable(variable) != "1")
            Skip = $"Defina {variable}=1 para rodar.";
    }
}
