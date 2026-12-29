namespace PbiQuality.Cli;

/// <summary>The options of "pbiq comparar".</summary>
/// <param name="Before">The .pbip or its folder, as written.</param>
/// <param name="Details">Shows the values and the DAX of the two sides.</param>
public sealed record CompareOptions(string Before, string After, bool Details, bool FailOnNumbers, bool FailOnBrokenVisuals)
{
    public const string Word = "comparar";
    public const string DetailsOption = "--detalhes";
    public const string FailOnNumbersOption = "--falhar-se-mudar-numeros";
    public const string FailOnBrokenVisualsOption = "--falhar-se-quebrar-visuais";
    private const string Usage = "Use: pbiq comparar <antes> <depois>.";

    public const string Help = $"""
        Mostra o que mudou entre dois projetos do Power BI (PBIP), sem abrir o Power BI Desktop. Só lê: não grava nada.

        Uso:
          pbiq comparar <antes> <depois> [opções]

        Cada lado é o arquivo .pbip ou a pasta do projeto. O primeiro é sempre "Antes".

        Opções:
          {DetailsOption}                    Mostra também os valores e o DAX dos dois lados.
          {FailOnNumbersOption}     Reprova se algo puder mudar números.
          {FailOnBrokenVisualsOption}   Reprova se um visual passou a pedir um campo que não existe.
          --ajuda

        Trocar o campo de um visual, um indicador ou as interações entre visuais aparece, mas não conta como mudar números.
        O texto das consultas do Power Query e os valores escolhidos nos filtros nunca aparecem.
        Com {DetailsOption}, o DAX pode mostrar dados, como e-mails em regras de segurança: cuidado ao guardar a saída.
        Não compara os dados das tabelas, os erros das medidas nem o tipo de dados das colunas calculadas: os arquivos
        não dizem.

        Códigos de saída:
          0   comparou, com ou sem mudanças, e passou no que foi pedido
          1   reprovou em uma das opções --falhar-se
          2   não leu um dos projetos, ou não pôde conferir tudo o que uma opção --falhar-se verifica
          64  opção errada, falta um lado ou é o mesmo projeto
          70  erro inesperado

        Exemplo:
          pbiq comparar C:\antes\Vendas C:\projetos\Vendas --falhar-se-mudar-numeros
        """;

    /// <summary>Whether the arguments are of this command. A project folder called "comparar" can still be evaluated, as it always could.</summary>
    public static bool AreIn(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Count == 0 || !args[0].Equals(Word, StringComparison.OrdinalIgnoreCase)) return false;
        if (args.Count == 1) return !Path.Exists(args[0]);
        return !args[1].StartsWith('-') || IsKnown(args[1]) || CommandOptions.AsksHelp([args[1]]);
    }

    private static bool IsKnown(string arg) => arg.ToLowerInvariant() is DetailsOption or FailOnNumbersOption or FailOnBrokenVisualsOption or "--falhar-se-mudar-números";

    /// <param name="args">With the word "comparar" first.</param>
    /// <exception cref="CommandOptionException"/>
    public static CompareOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var sides = new List<string>();
        bool details = false, numbers = false, visuals = false;
        foreach (var arg in args.Skip(1))
        {
            if (!arg.StartsWith('-'))
            {
                sides.Add(CommandOptions.CleanPath(arg));
                continue;
            }
            switch (arg.ToLowerInvariant())
            {
                case DetailsOption:
                    details = true;
                    break;
                case FailOnNumbersOption or "--falhar-se-mudar-números":
                    numbers = true;
                    break;
                case FailOnBrokenVisualsOption:
                    visuals = true;
                    break;
                default:
                    throw new CommandOptionException(CommandOptions.IsKnown(arg) ? $"{arg} não serve para comparar, só para avaliar um projeto." : $"Opção desconhecida: {arg}.");
            }
        }

        sides.RemoveAll(string.IsNullOrWhiteSpace);
        return sides.Count switch
        {
            0 => throw new CommandOptionException($"Faltam os dois projetos. {Usage}"),
            1 => throw new CommandOptionException($"Falta o projeto de depois. {Usage}"),
            2 => new CompareOptions(sides[0], sides[1], details, numbers, visuals),
            _ => throw new CommandOptionException($"São só dois projetos, e sobrou \"{sides[2]}\". Se um caminho tem espaços, ponha entre aspas."),
        };
    }
}
