namespace PbiQuality.Core;

/// <summary>A running Power BI Desktop with a model loaded, found on this machine.</summary>
/// <param name="Port">Port of its local Analysis Services instance (msmdsrv.exe).</param>
/// <param name="FileName">File name shown in the Desktop window title (e.g. "Vendas"), when known.</param>
/// <param name="FilePath">Full path of the opened .pbix/.pbip, when Desktop was started with it.</param>
public sealed record PowerBiInstance(int Port, string? FileName, string? FilePath)
{
    public string Server => $"localhost:{Port}";

    public string DisplayName => FileName ?? (FilePath is null ? "(arquivo sem nome)" : Path.GetFileNameWithoutExtension(FilePath));
}
