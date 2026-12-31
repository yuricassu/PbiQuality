using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace PbiQuality.App.Installing;

/// <summary>
/// What Claude needs in the folder of the program: pbiq-mcp.exe, which comes inside PbiQuality.exe, and the extension, a file that
/// only says where that program is. So an update of PbiQuality also updates what Claude opens, without installing the extension again.
/// </summary>
/// <param name="open">The pbiq-mcp.exe of this version; null in a build of the project, which does not carry it.</param>
public sealed class ClaudeBridge(InstallPaths paths, string version, Func<Stream?> open)
{
    /// <summary>Of <c>tools\package.ps1</c>.</summary>
    public const string ResourceName = "pbiq-mcp.exe";

    private string New => paths.Bridge + ".novo";

    /// <summary>The old one, with another name: Windows does not let an open program be replaced nor deleted, but lets it have another name. With the time in it: the dates of the file do not say which one was in place last, because Windows repeats them in a new file of the same name.</summary>
    private string NewAside() => $"{paths.Bridge}.{DateTime.UtcNow:yyyyMMddHHmmssfffffff}.anterior";

    private string[] Aside() => Directory.Exists(paths.AppFolder) ? Directory.GetFiles(paths.AppFolder, Path.GetFileName(paths.Bridge) + ".*.anterior") : [];

    /// <summary>Claude may have the old one open, more than once: it goes on as it was until Claude closes, and what is left of it leaves in the next installation.</summary>
    /// <returns>Claude still has an old one open.</returns>
    public bool Install()
    {
        using var source = open();
        if (source is null) return false;
        PutBack(); // an earlier try stopped in the middle
        Installer.TryDelete(New);
        try
        {
            if (!IsSame(source))
            {
                using (var output = new FileStream(New, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(output);
                    output.Flush(flushToDisk: true);
                }
                source.Position = 0;
                if (!HashOf(source).AsSpan().SequenceEqual(HashOf(New))) throw new IOException("A cópia do pbiq-mcp.exe ficou diferente do original.");
                Swap();
            }
            WriteExtension();
        }
        finally { Installer.TryDelete(New); }
        return !DeleteAside();
    }

    private void Swap()
    {
        var old = NewAside();
        var had = File.Exists(paths.Bridge);
        if (had) File.Move(paths.Bridge, old);
        try
        {
            File.Move(New, paths.Bridge);
        }
        catch
        {
            if (had) File.Move(old, paths.Bridge);
            throw;
        }
    }

    /// <summary>Whole or not at all: the window offers it when it is there.</summary>
    private void WriteExtension()
    {
        File.WriteAllBytes(New, Extension(version, paths.Bridge));
        Installer.Unlock(paths.ClaudeExtension);
        File.Move(New, paths.ClaudeExtension, overwrite: true);
    }

    /// <summary>
    /// Before anything else is removed: with another name, Claude cannot open it any more, however long Windows waits for the permission.
    /// Until <see cref="Delete"/>, <see cref="PutBack"/> leaves everything as it was.
    /// </summary>
    /// <returns>False when Claude has it open. Nothing changed.</returns>
    public bool TryTakeAway()
    {
        if (File.Exists(paths.Bridge))
        {
            Installer.Unlock(paths.Bridge);
            File.Move(paths.Bridge, NewAside());
        }
        if (!Aside().Any(IsInUse)) return true;
        PutBack();
        return false;
    }

    public void PutBack()
    {
        if (!File.Exists(paths.Bridge) && Aside().Max(StringComparer.Ordinal) is { } last) File.Move(last, paths.Bridge);
    }

    /// <summary>After <see cref="TryTakeAway"/>, with the rest of the program.</summary>
    public void Delete()
    {
        DeleteAside();
        Installer.TryDelete(paths.ClaudeExtension);
    }

    private bool DeleteAside()
    {
        foreach (var file in Aside()) Installer.TryDelete(file);
        return Aside().Length == 0;
    }

    /// <summary>Asked of the file, and not of the list of programs: it also counts one of another version, or that Windows does not let us see.</summary>
    private static bool IsInUse(string file)
    {
        try
        {
            Installer.Unlock(file);
            using var whole = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private bool IsSame(Stream source)
    {
        if (!File.Exists(paths.Bridge)) return false;
        var same = HashOf(source).AsSpan().SequenceEqual(HashOf(paths.Bridge));
        source.Position = 0;
        return same;
    }

    private static byte[] HashOf(Stream content) => SHA256.HashData(content);

    private static byte[] HashOf(string file)
    {
        using var content = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return SHA256.HashData(content);
    }

    /// <summary>The .mcpb that Claude installs: a zip with the manifest. The format asks for a file of entry, even when the program is elsewhere.</summary>
    internal static byte[] Extension(string version, string bridge)
    {
        var manifest = new Dictionary<string, object>
        {
            ["manifest_version"] = "0.3",
            ["name"] = "pbiquality",
            ["display_name"] = "PbiQuality",
            ["version"] = version,
            ["description"] = "O Claude lê o relatório do Power BI aberto no PbiQuality e propõe melhorias nas medidas. Só você grava, na janela do PbiQuality.",
            ["author"] = new Dictionary<string, object> { ["name"] = "PbiQuality" },
            ["server"] = new Dictionary<string, object>
            {
                ["type"] = "binary",
                ["entry_point"] = "server/leia-me.txt",
                ["mcp_config"] = new Dictionary<string, object>
                {
                    ["command"] = bridge.Replace('\\', '/'),
                    ["args"] = Array.Empty<string>(),
                    ["env"] = new Dictionary<string, string>(),
                },
            },
            ["compatibility"] = new Dictionary<string, object> { ["platforms"] = new[] { "win32" } },
        };
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest));
            Add(zip, "server/leia-me.txt", "O programa desta extensão fica na pasta do PbiQuality. Se ele não abrir, instale o PbiQuality de novo.\r\n"u8);
        }
        return bytes.ToArray();
    }

    private static void Add(ZipArchive zip, string name, ReadOnlySpan<byte> content)
    {
        using var entry = zip.CreateEntry(name).Open();
        entry.Write(content);
    }
}
