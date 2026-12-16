using System.Diagnostics;
using System.Management;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using PbiQuality.Core;

namespace PbiQuality.Tom;

/// <summary>
/// Finds Power BI Desktop instances running on this machine. Read-only and local: it inspects processes
/// (msmdsrv.exe started by PBIDesktop.exe) and reads the msmdsrv.port.txt of each workspace.
/// </summary>
public static partial class PowerBiInstanceFinder
{
    [SupportedOSPlatform("windows")]
    public static IReadOnlyList<PowerBiInstance> FindRunning()
    {
        var processes = QueryProcesses();
        var byId = processes.ToDictionary(p => p.Id);
        var result = new List<PowerBiInstance>();

        foreach (var engine in processes.Where(p => p.Name.Equals("msmdsrv.exe", StringComparison.OrdinalIgnoreCase)))
        {
            var dataDir = ParseWorkspaceDataDir(engine.CommandLine);
            if (dataDir is null) continue;

            int? port;
            try
            {
                var portFile = Path.Combine(dataDir, "msmdsrv.port.txt");
                port = File.Exists(portFile) ? ParsePortFile(ReadShared(portFile)) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                port = null;
            }
            if (port is null) continue;

            string? title = null, filePath = null;
            var hasDesktop = byId.TryGetValue(engine.ParentId, out var desktop)
                && desktop.Name.Equals("PBIDesktop.exe", StringComparison.OrdinalIgnoreCase);
            if (hasDesktop)
            {
                filePath = ParseOpenedFile(desktop!.CommandLine);
                title = ParseWindowTitle(GetMainWindowTitle(desktop.Id));
            }

            result.Add(new PowerBiInstance(port.Value, title, filePath, hasDesktop));
        }

        // Orphan engines (Desktop crashed or closed) go last: they usually cannot be connected to.
        return result
            .OrderBy(i => i.HasDesktopWindow ? 0 : 1)
            .ThenBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The instance listening on <paramref name="port"/>, to show the file name when the tool is opened from
    /// External Tools (which only passes the port). Falls back to a nameless instance.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static PowerBiInstance FindByPort(int port)
    {
        try
        {
            return FindRunning().FirstOrDefault(i => i.Port == port) ?? new PowerBiInstance(port, null, null);
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return new PowerBiInstance(port, null, null);
        }
    }

    /// <summary>msmdsrv may keep the port file open; read it without blocking the writer.</summary>
    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private sealed record ProcessInfo(int Id, int ParentId, string Name, string? CommandLine);

    [SupportedOSPlatform("windows")]
    private static List<ProcessInfo> QueryProcesses()
    {
        const string query = "SELECT ProcessId, ParentProcessId, Name, CommandLine FROM Win32_Process " +
                             "WHERE Name = 'msmdsrv.exe' OR Name = 'PBIDesktop.exe'";
        using var searcher = new ManagementObjectSearcher(query);
        using var results = searcher.Get();
        return results.Cast<ManagementObject>()
            .Select(o => new ProcessInfo(
                Convert.ToInt32(o["ProcessId"]),
                Convert.ToInt32(o["ParentProcessId"]),
                (string)o["Name"],
                o["CommandLine"] as string))
            .ToList();
    }

    private static string? GetMainWindowTitle(int processId)
    {
        try
        {
            using var p = Process.GetProcessById(processId);
            return p.MainWindowTitle;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // exited meanwhile
        }
    }

    // ---- Pure parsing helpers (unit tested) ----

    /// <summary>msmdsrv.exe is started with -s "&lt;workspace&gt;\Data"; returns that folder.</summary>
    public static string? ParseWorkspaceDataDir(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var m = DataDirRegex().Match(commandLine);
        if (!m.Success) return null;
        var dir = m.Groups["dir"].Value.TrimEnd('\\');
        return dir.EndsWith(@"\Data", StringComparison.OrdinalIgnoreCase) ? dir : null;
    }

    /// <summary>msmdsrv.port.txt holds the port, usually as UTF-16 LE text.</summary>
    public static int? ParsePortFile(byte[] content)
    {
        if (content.Length == 0) return null;
        var text = content.Contains((byte)0) ? Encoding.Unicode.GetString(content) : Encoding.UTF8.GetString(content);
        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        return int.TryParse(digits, out var port) && port is > 0 and <= 65535 ? port : null;
    }

    /// <summary>"Vendas - Power BI Desktop" → "Vendas". Null when there is no file name.</summary>
    public static string? ParseWindowTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        const string suffix = " - Power BI Desktop";
        var name = title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? title[..^suffix.Length] : title;
        name = name.Trim().TrimEnd('*').Trim();
        return name.Length == 0 || name.Equals("Power BI Desktop", StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    /// <summary>PBIDesktop.exe "C:\...\Vendas.pbix" → the .pbix/.pbip path, when Desktop was opened with a file.</summary>
    public static string? ParseOpenedFile(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var m = OpenedFileRegex().Match(commandLine);
        return m.Success ? m.Groups["path"].Value : null;
    }

    [GeneratedRegex("""(?:^|\s)-s\s+(?:"(?<dir>[^"]+)"|(?<dir>[^\s"]+))""", RegexOptions.IgnoreCase)]
    private static partial Regex DataDirRegex();

    [GeneratedRegex("""(?:"(?<path>[^"]+\.(?:pbix|pbip))"|(?<path>[^\s"]+\.(?:pbix|pbip)))""", RegexOptions.IgnoreCase | RegexOptions.RightToLeft)]
    private static partial Regex OpenedFileRegex();
}
