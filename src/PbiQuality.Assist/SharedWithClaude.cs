namespace PbiQuality.Assist;

/// <summary>
/// What may go to Claude and what never goes (CLAUDE.md rule 1), in the words that the window shows before the user allows the reading. In one place, so
/// that the screen and the answers say the same.
/// </summary>
public static class SharedWithClaude
{
    /// <summary>
    /// The number of the list that the user reads and allows. It goes up when something enters "Goes" or gets wider there, or leaves "NeverGoes": then every user is
    /// asked again, and <see cref="NewSince"/> has to say what is new. Correcting a text does not count.
    /// </summary>
    public const int List = 1;

    /// <summary>What goes now and did not go in that list. Each line of <see cref="Goes"/> that got wider or is new, by the number of the list that brought it.</summary>
    public static IReadOnlyList<string> NewSince(int list) => [.. Added.Where(a => a.List > list).Select(a => a.Line)];

    private static readonly (int List, string Line)[] Added = [];

    public static IReadOnlyList<string> Goes { get; } =
    [
        "O nome do arquivo e o de cada relatório da lista, os nomes de tabelas, colunas, medidas e páginas, e os tipos de visual, com a quantidade",
        "O tipo de cada tabela e coluna, e se está oculta ou é calculada",
        "O DAX das medidas, das colunas calculadas e dos itens de cálculo, com os textos e comentários dentro dele",
        "Descrições (menos as que parecem ter uma senha), formatos, pastas e relacionamentos",
        "Quem usa cada medida e em que páginas ela aparece",
        "Os achados das regras e a nota",
        "Se um DAX proposto funciona, ou o tipo do erro, com a linha e a coluna",
        "A situação das propostas",
    ];

    public static IReadOnlyList<string> NeverGoes { get; } =
    [
        "Os dados das tabelas, os números calculados e a mensagem de erro do Power BI, que pode citar dados",
        "O texto das consultas do Power Query, com as senhas que estiverem nele. Uma senha escrita dentro do DAX vai junto com ele",
        "Os filtros de segurança: só que a tabela tem um. Mesmo assim, o Claude pode deduzir quais medidas e colunas eles usam, porque elas não aparecem como não usadas",
        "O DAX das tabelas calculadas, que pode ter dados digitados",
        "Os valores dos filtros e das segmentações, e os motivos dos achados ignorados",
        "O caminho do arquivo, o servidor, o nome do computador e o do usuário",
    ];
}
