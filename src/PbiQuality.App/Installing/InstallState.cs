using System.IO;

namespace PbiQuality.App.Installing;

/// <summary>Where the tool goes: the program and the data in the folder of the user, the button in the one of Power BI.</summary>
public sealed record InstallPaths(string DataFolder, string ButtonFile)
{
    public string AppFolder => Path.Combine(DataFolder, "app");
    public string Exe => Path.Combine(AppFolder, "PbiQuality.exe");
    /// <summary>What Claude opens to talk to the window.</summary>
    public string Bridge => Path.Combine(AppFolder, "pbiq-mcp.exe");
    /// <summary>What the user installs in Claude.</summary>
    public string ClaudeExtension => Path.Combine(AppFolder, "PbiQuality.mcpb");
    /// <summary>There only while a window installs or removes.</summary>
    public string Lock => Path.Combine(DataFolder, "install.lock");

    public static InstallPaths Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            "Microsoft Shared", "Power BI Desktop", "External Tools", "PbiQuality.pbitool.json"));

    public bool IsInstalledExe(string? path) => string.Equals(path, Exe, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Why the program was opened.</summary>
public enum StartupMode { Analyze, Install, Remove }

public static class StartupModes
{
    public const string InstallOption = "--instalar";
    public const string RemoveOption = "--remover";

    /// <summary>
    /// Power BI always passes the server. A double click passes nothing: from the installed program it looks for an open
    /// Power BI; from anywhere else (Downloads) it installs. A build of the project is not one file and cannot be installed.
    /// </summary>
    public static StartupMode Of(IReadOnlyList<string> args, bool isSingleFile, bool isInstalled)
    {
        if (args.Count == 1 && args[0].Equals(InstallOption, StringComparison.OrdinalIgnoreCase) && isSingleFile && !isInstalled) return StartupMode.Install;
        if (args.Count == 1 && args[0].Equals(RemoveOption, StringComparison.OrdinalIgnoreCase) && isSingleFile) return StartupMode.Remove;
        return args.Count == 0 && isSingleFile && !isInstalled ? StartupMode.Install : StartupMode.Analyze;
    }
}

/// <summary>Whose program the button of Power BI opens. There is one button for the whole computer.</summary>
/// <remarks>Unknown: the file is there and could not be read. It may be of another account, so it is only replaced when the user says so.</remarks>
public enum ButtonOwner { Nobody, This, Another, Unknown }

/// <param name="Installed">Version of the installed program; null when there is none or it cannot be read.</param>
/// <param name="IsElevated">Opened with "Executar como administrador".</param>
public sealed record InstallFacts(string Running, bool HasInstalled, string? Installed, ButtonOwner Button, bool IsElevated = false);

public enum InstallSituation { FirstTime, Update, Same, SameWithoutButton, NewerInstalled, Elevated }

public static class InstallSituations
{
    /// <summary>Opening the downloaded file is enough. In the others there is something to say or to choose first, or nothing to do.</summary>
    public static bool InstallsAtOnce(InstallFacts facts) => Of(facts) is InstallSituation.FirstTime or InstallSituation.Update;

    public static InstallSituation Of(InstallFacts facts)
    {
        if (facts.IsElevated) return InstallSituation.Elevated;
        if (!facts.HasInstalled) return InstallSituation.FirstTime;
        // An installed file without a readable version is damaged: putting this one in its place repairs it.
        if (!TryRead(facts.Installed, out var installed) || !TryRead(facts.Running, out var running)) return InstallSituation.Update;
        if (installed > running) return InstallSituation.NewerInstalled;
        if (installed < running) return InstallSituation.Update;
        return facts.Button == ButtonOwner.This ? InstallSituation.Same : InstallSituation.SameWithoutButton;
    }

    /// <summary>"1.9.0-beta" counts as 1.9.0.</summary>
    private static bool TryRead(string? text, out Version? version) => Version.TryParse(text?.Split('-', '+')[0], out version);
}
