namespace PbiQuality.Core;

/// <summary>
/// Arguments Power BI Desktop passes to an external tool: "%server%" "%database%".
/// Server is "localhost:PORT"; database is the model's id (a GUID), and may be empty.
/// </summary>
public sealed record ToolArguments(string Server, string? Database)
{
    /// <summary>Port of the local Analysis Services instance; 0 when Server is not "localhost:PORT".</summary>
    public int Port =>
        Server.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase)
        && int.TryParse(Server["localhost:".Length..], out var port) ? port : 0;

    public static bool TryParse(IReadOnlyList<string> args, out ToolArguments? result, out string? error)
    {
        result = null;
        error = null;

        if (args.Count < 1 || string.IsNullOrWhiteSpace(args[0]))
        {
            error = "Servidor não informado. Abra a ferramenta pela aba Ferramentas Externas do Power BI Desktop, ou passe: PbiQuality.exe localhost:PORTA [banco].";
            return false;
        }

        var server = args[0].Trim().Trim('"');
        if (!server.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(server["localhost:".Length..], out var port)
            || port is <= 0 or > 65535)
        {
            error = $"Servidor inválido: '{server}'. Esperado localhost:PORTA.";
            return false;
        }

        var database = args.Count > 1 ? args[1].Trim().Trim('"') : null;
        result = new ToolArguments(server, string.IsNullOrWhiteSpace(database) ? null : database);
        return true;
    }
}
