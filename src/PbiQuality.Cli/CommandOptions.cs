using System.Globalization;

namespace PbiQuality.Cli;

/// <summary>An option is wrong; the message (pt-BR) says which.</summary>
public sealed class CommandOptionException(string message) : Exception(message);

/// <param name="Project">The .pbip or its folder.</param>
/// <param name="Html">Where to write the report; null to write none.</param>
/// <param name="Reports">Other reports that use the same model.</param>
/// <param name="FailUnder">The lowest score that passes; null for no limit.</param>
public sealed record CommandOptions(
    string Project, string? Html, IReadOnlyList<string> Reports, int? FailUnder, bool FailOnCritical, bool NoIgnored)
{
    private const string HtmlOption = "--html";
    private const string ReportOption = "--relatorio";
    private const string FailUnderOption = "--falhar-abaixo-de";
    private const string FailOnCriticalOption = "--falhar-com-critico";
    private const string NoIgnoredOption = "--sem-ignorados";

    public const string Help = $"""
        Avalia a qualidade de um projeto do Power BI (PBIP) sem abrir o Power BI Desktop. Só lê: não grava no projeto.

        Uso:
          pbiq <arquivo .pbip ou pasta do projeto> [opções]
          pbiq comparar <antes> <depois>     Mostra o que mudou entre dois projetos. Veja pbiq comparar --ajuda.

        Opções:
          {HtmlOption} <arquivo>              Grava o relatório HTML neste arquivo.
          {ReportOption} <caminho>         Lê também este relatório (.pbix ou projeto) do mesmo modelo. Pode repetir.
          {FailUnderOption} <0 a 100>  Reprova se a nota ficar abaixo deste número.
          {FailOnCriticalOption}          Reprova se houver problema crítico. Não vê erros nas medidas.
          {NoIgnoredOption}               Conta também os achados ignorados neste computador.
          --ajuda, --versao

        Códigos de saída:
          0   leu o projeto e passou no que foi pedido (pode haver avisos)
          1   reprovou num limite pedido
          2   não leu o projeto ou um relatório, ou uma regra falhou
          3   não conseguiu gravar o HTML
          64  opção errada
          70  erro inesperado

        Exemplo:
          pbiq C:\projetos\Vendas --html C:\saida\vendas.html --falhar-abaixo-de 70
        """;

    public static bool AsksHelp(IReadOnlyList<string> args) => args.Any(a => a is "--ajuda" or "--help" or "-h" or "-?" or "/?");

    public static bool AsksVersion(IReadOnlyList<string> args) => args.Any(a => a is "--versao" or "--version" or "--versão");

    /// <summary>Whether an argument is one of these options, with or without its value.</summary>
    internal static bool IsKnown(string arg) => arg.Split('=')[0].ToLowerInvariant()
        is HtmlOption or ReportOption or "--relatório" or FailUnderOption or FailOnCriticalOption or "--falhar-com-crítico" or NoIgnoredOption;

    /// <exception cref="CommandOptionException"/>
    public static CommandOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? project = null, html = null;
        int? failUnder = null;
        bool failOnCritical = false, noIgnored = false;
        var reports = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith('-'))
            {
                if (project is not null) throw new CommandOptionException($"Só um projeto por vez: \"{project}\" e \"{arg}\". Se o caminho tem espaços, ponha entre aspas. Para ver o que mudou de um para o outro, use pbiq comparar.");
                project = CleanPath(arg);
                continue;
            }

            // "--html=x" is the same as "--html x".
            var equals = arg.IndexOf('=', StringComparison.Ordinal);
            var name = (equals < 0 ? arg : arg[..equals]).ToLowerInvariant();
            string Value() => equals >= 0 && equals < arg.Length - 1 ? arg[(equals + 1)..]
                : equals < 0 && i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i]
                : throw new CommandOptionException($"Falta o valor de {name}.");
            void Once(bool isRepeated)
            {
                if (isRepeated) throw new CommandOptionException($"{name} aparece mais de uma vez.");
            }

            switch (name)
            {
                case HtmlOption:
                    Once(html is not null);
                    html = CleanPath(Value());
                    break;
                case ReportOption or "--relatório":
                    reports.Add(CleanPath(Value()));
                    break;
                case FailUnderOption:
                    Once(failUnder is not null);
                    var text = Value();
                    failUnder = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var limit) && limit <= 100 ? limit
                        : throw new CommandOptionException($"{name} precisa de um número inteiro de 0 a 100, não \"{text}\".");
                    break;
                case FailOnCriticalOption or "--falhar-com-crítico" when equals < 0:
                    failOnCritical = true;
                    break;
                case NoIgnoredOption when equals < 0:
                    noIgnored = true;
                    break;
                default:
                    throw new CommandOptionException($"Opção desconhecida: {arg}.");
            }
        }

        if (string.IsNullOrWhiteSpace(project)) throw new CommandOptionException("Falta o projeto: indique o arquivo .pbip ou a pasta dele.");
        return new CommandOptions(project, html, reports, failUnder, failOnCritical, noIgnored);
    }

    /// <summary>Windows hands over "C:\a b\" (quoted, with a bar at the end) with a quote left at the end.</summary>
    internal static string CleanPath(string path)
    {
        var clean = path.TrimEnd('"');
        // With more options after it, the same quote swallows them too.
        return !clean.Contains('"') ? clean
            : throw new CommandOptionException("As opções vieram coladas num caminho. Tire a barra do fim do caminho entre aspas.");
    }
}
