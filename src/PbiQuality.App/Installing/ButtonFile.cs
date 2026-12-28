using System.IO;
using System.Text;
using System.Text.Json;
using PbiQuality.App.Services;

namespace PbiQuality.App.Installing;

/// <summary>The .pbitool.json that puts the button in "Ferramentas externas", and the commands that write and delete it as administrator.</summary>
public static class ButtonFile
{
    private const string Arguments = "\"%server%\" \"%database%\"";

    /// <param name="exe">Whole path: Power BI does not expand environment variables here (tried on 28/12/2026).</param>
    public static string Json(string exe, byte[] icon) => JsonSerializer.Serialize(new
    {
        version = "1.0",
        name = "PbiQuality",
        description = "Avalia a qualidade do modelo e do relatório: estrutura, medidas e objetos não usados",
        path = exe,
        arguments = Arguments,
        iconData = "image/png;base64," + Convert.ToBase64String(icon),
    }, JsonFiles.Options);

    /// <summary>Only the path and the arguments count: a new text or icon is not worth asking for the administrator.</summary>
    public static ButtonOwner OwnerOf(string file, string exe)
    {
        try
        {
            if (!File.Exists(file)) return ButtonOwner.Nobody;
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String) return ButtonOwner.Nobody;
            if (!string.Equals(path.GetString(), exe, StringComparison.OrdinalIgnoreCase)) return ButtonOwner.Another;
            return json.RootElement.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.String && args.GetString() == Arguments
                ? ButtonOwner.This : ButtonOwner.Nobody;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return ButtonOwner.Nobody; // damaged: registering again repairs it
        }
    }

    /// <summary>The content goes inside the command. A temporary file could be changed by another program before the administrator step read it.</summary>
    public static string WriteScript(string file, string json) =>
        $"{Strict}[void][IO.Directory]::CreateDirectory({Quote(Path.GetDirectoryName(file)!)}); " +
        $"[IO.File]::WriteAllBytes({Quote(file)}, [Convert]::FromBase64String('{Convert.ToBase64String(Encoding.UTF8.GetBytes(json))}'))";

    public static string DeleteScript(string file) => $"{Strict}[IO.File]::Delete({Quote(file)})";

    // Only .NET calls, no cmdlets: nothing is loaded from a module folder the user could have changed.
    private const string Strict = "$ErrorActionPreference = 'Stop'; ";

    /// <summary>PowerShell also ends a text in single quotes at the curly ones, so each of them is doubled too.</summary>
    private static string Quote(string text)
    {
        var quoted = new StringBuilder("'");
        foreach (var c in text)
        {
            quoted.Append(c);
            if (c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B') quoted.Append(c);
        }
        return quoted.Append('\'').ToString();
    }
}
