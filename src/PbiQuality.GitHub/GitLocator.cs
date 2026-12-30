namespace PbiQuality.GitHub;

/// <summary>Where the installed git is. Always a full path of this computer: a "git.exe" left in the current folder is never the one that runs.</summary>
internal static class GitLocator
{
    /// <returns>Null when there is none.</returns>
    public static string? Find() => Find(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("PATH"));

    /// <summary>The places of the installer of Git for Windows first; the PATH, which any program can change, only after them.</summary>
    internal static string? Find(string programFiles, string localData, string? path)
    {
        string[] installed = [Path.Combine(programFiles, "Git", "cmd"), Path.Combine(localData, "Programs", "Git", "cmd")];
        return installed.Concat((path ?? "").Split(Path.PathSeparator).Select(p => p.Trim().Trim('"')))
            .Where(IsOfThisComputer).Select(p => Path.Combine(p, "git.exe")).FirstOrDefault(File.Exists);
    }

    /// <summary>"." and "tools" depend on the current folder, and "\\server\folder" is of another computer.</summary>
    private static bool IsOfThisComputer(string folder) => Path.IsPathFullyQualified(folder) && folder[0] is not ('\\' or '/');
}
