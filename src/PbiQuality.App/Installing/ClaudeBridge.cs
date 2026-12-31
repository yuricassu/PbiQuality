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

    /// <summary>
    /// Claude may have the old one open, more than once: Windows does not let it be replaced nor deleted, but lets it have another name.
    /// It goes on as it was until Claude closes, and the leftover leaves in the next installation.
    /// </summary>
    /// <returns>False when this program does not carry it.</returns>
    public bool Install()
    {
        using var source = open();
        if (source is null) return false;
        DeleteLeftovers();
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
        File.WriteAllBytes(paths.ClaudeExtension, Extension(version, paths.Bridge));
        return true;
    }

    /// <summary>With the rest of the program: from here on Claude cannot open it, and hold the folder.</summary>
    public void Delete()
    {
        foreach (var file in new[] { paths.Bridge, paths.ClaudeExtension }) Installer.TryDelete(file);
        DeleteLeftovers();
    }

    private void Swap()
    {
        var old = $"{paths.Bridge}.{Guid.NewGuid():N}.anterior";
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
        Installer.TryDelete(old);
    }

    private void DeleteLeftovers()
    {
        if (!Directory.Exists(paths.AppFolder)) return;
        foreach (var file in Directory.GetFiles(paths.AppFolder, Path.GetFileName(paths.Bridge) + ".*")) Installer.TryDelete(file);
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
