namespace PbiQuality.Core;

/// <summary>A running Power BI Desktop with a model loaded, found on this machine.</summary>
/// <param name="Port">Port of its local Analysis Services instance (msmdsrv.exe).</param>
/// <param name="FileName">File name shown in the Desktop window title (e.g. "Vendas"), when known.</param>
/// <param name="FilePath">Full path of the opened .pbix/.pbip, when Desktop was started with it.</param>
/// <param name="HasDesktopWindow">False for an engine left behind without its Power BI Desktop (usually unusable).</param>
public sealed record PowerBiInstance(int Port, string? FileName, string? FilePath, bool HasDesktopWindow = true)
{
    public string Server => $"localhost:{Port}";

    public string DisplayName =>
        FileName
        ?? (FilePath is not null ? Path.GetFileNameWithoutExtension(FilePath)
            : HasDesktopWindow ? "(arquivo sem nome)"
            : "(processo sem janela do Power BI)");

    /// <summary>What a screen reader says for it in the list of open models.</summary>
    public override string ToString() => DisplayName;
}
