using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Tom;

/// <summary>Raised when the model cannot be reached; Message is user-facing (pt-BR).</summary>
public sealed class ModelConnectionException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Connects to the Analysis Services instance of Power BI Desktop and reads a snapshot. Read-only.</summary>
public static class ModelReader
{
    public static ModelSnapshot ReadSnapshot(ToolArguments args, Fingerprint? print = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        // Defense in depth for the "no network" rule: only the local Power BI Desktop instance.
        if (!args.Server.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only localhost servers are allowed.", nameof(args));

        using var server = new Server();
        try
        {
            server.Connect($"Data Source={args.Server}");
        }
        catch (Exception ex)
        {
            throw new ModelConnectionException(
                $"Não foi possível conectar em {args.Server}. Confira se o Power BI Desktop está aberto com o arquivo carregado " +
                "e abra a ferramenta pela aba Ferramentas Externas.", ex);
        }

        // Disposing the server (using) also disconnects, without hiding an exception thrown while reading.
        var db = SelectDatabase(server, args.Database);
        return TomSnapshotMapper.Map(db.Model, print) with { Queries = TomQueryReader.Read(db.Model, print) };
    }

    private static Database SelectDatabase(Server server, string? id)
    {
        if (server.Databases.Count == 0)
            throw new ModelConnectionException("O Power BI Desktop não tem nenhum modelo carregado. Abra um arquivo e tente de novo.");

        if (id is null)
            return server.Databases[0];

        // Power BI Desktop hosts a single database, so falling back to the first one is safe there.
        return server.Databases.Find(id)
            ?? server.Databases.FindByName(id)
            ?? (server.Databases.Count == 1
                ? server.Databases[0]
                : throw new ModelConnectionException($"O modelo '{id}' não foi encontrado em {server.Name}."));
    }
}
