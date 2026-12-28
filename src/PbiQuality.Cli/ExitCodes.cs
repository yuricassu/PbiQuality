namespace PbiQuality.Cli;

/// <summary>What scripts look at. Documented in the README and in the help: the numbers do not change.</summary>
public static class ExitCodes
{
    public const int Ok = 0;

    /// <summary>The project was read, and a limit asked for was not met.</summary>
    public const int Failed = 1;

    /// <summary>The project, a report or a rule could not be read or evaluated: never taken for a pass.</summary>
    public const int NotRead = 2;

    public const int HtmlNotSaved = 3;
    public const int BadOption = 64;
    public const int Unexpected = 70;
}
