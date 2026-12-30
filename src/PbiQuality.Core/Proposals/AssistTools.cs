namespace PbiQuality.Core.Proposals;

/// <summary>A tool offered to Claude. All the texts are constant: nothing of a model gets into them.</summary>
/// <param name="Title">For people, in the question that Claude asks before using it (pt-BR).</param>
/// <param name="Description">For Claude (pt-BR).</param>
/// <param name="InputSchema">JSON Schema of the arguments.</param>
public sealed record AssistTool(string Name, string Title, string Description, string InputSchema)
{
    /// <summary>False only for the one that leaves proposals. Even that one writes nothing to the model.</summary>
    public bool IsReadOnly { get; init; } = true;
}

/// <summary>
/// The whole of what Claude can ask for (CLAUDE.md rules 1 and 2). None writes, approves, refuses or changes a setting, and a test keeps the list
/// closed. pbiq-mcp.exe offers them; the window answers.
/// </summary>
public static class AssistTools
{
    /// <summary>Of an answer. Claude Code cuts at 50 thousand; what does not fit comes in parts, with "cursor".</summary>
    public const int MaxAnswerLength = 40_000;

    public const int MaxChanges = 50;

    // Arguments that more than one tool has. "report" is the id that list_reports gives: the process of the window, which tells the pipe.
    public const string Report = "report", Reading = "reading", Cursor = "cursor";

    public const string ListReports = "list_reports", ReadModel = "read_model", ReadMeasures = "read_measures",
        ReadFindings = "read_findings", ProposeChanges = "propose_changes", ReadProposals = "read_proposals";

    // The kinds of change of propose_changes.
    public const string NewMeasureKind = "new_measure", MeasureDaxKind = "measure_dax";

    /// <summary>The kinds that change a text, and the property of each one.</summary>
    public static IReadOnlyDictionary<string, ModelProperty> TextKinds { get; } = new Dictionary<string, ModelProperty>
    {
        ["measure_description"] = ModelProperty.Description,
        ["measure_format"] = ModelProperty.FormatString,
        ["measure_folder"] = ModelProperty.MeasureDisplayFolder,
        ["column_description"] = ModelProperty.ColumnDescription,
        ["table_description"] = ModelProperty.TableDescription,
    };

    private const string ReportSchema = """
        "report": { "type": "string", "description": "O id do relatório, de list_reports." }
        """;

    private const string ReadingSchema = """
        "reading": { "type": "integer", "description": "O número da leitura, de read_model. Se o modelo mudou, a resposta pede para ler de novo." }
        """;

    private const string CursorSchema = """
        "cursor": { "type": "string", "description": "Para continuar uma resposta que veio em partes: o valor de next_cursor." }
        """;

    public static IReadOnlyList<AssistTool> All { get; } =
    [
        new(ListReports, "Listar relatórios",
            "Lista os relatórios do Power BI abertos no PbiQuality em que a pessoa deixou o Claude ler. Comece por aqui: as outras ferramentas pedem o id.",
            """{ "type": "object", "properties": {}, "additionalProperties": false }"""),

        new(ReadModel, "Ler o resumo do modelo",
            "Tabelas, colunas, relacionamentos e nomes das medidas, os relatórios lidos e os que não puderam ser lidos, e o número da leitura. "
            + "Não traz dados das tabelas, consultas nem filtros de segurança.",
            $$"""{ "type": "object", "properties": { {{ReportSchema}}, {{CursorSchema}} }, "required": ["report"], "additionalProperties": false }"""),

        new(ReadMeasures, "Ler as medidas",
            "DAX, formato, pasta e descrição das medidas, se alguma tem erro, quem usa cada uma e em que páginas aparece. Sem table nem names, traz todas.",
            $$"""
            { "type": "object", "properties": { {{ReportSchema}}, {{ReadingSchema}},
              "table": { "type": "string", "description": "Só as medidas desta tabela." },
              "names": { "type": "array", "items": { "type": "string" }, "description": "Só as medidas com estes nomes." },
              {{CursorSchema}} }, "required": ["report", "reading"], "additionalProperties": false }
            """),

        new(ReadFindings, "Ler a nota e os achados",
            "A nota de qualidade e o que as regras do PbiQuality acharam, com o motivo e como corrigir. O que a pessoa ignorou não vem.",
            $$"""{ "type": "object", "properties": { {{ReportSchema}}, {{ReadingSchema}}, {{CursorSchema}} }, "required": ["report", "reading"], "additionalProperties": false }"""),

        new(ProposeChanges, "Propor mudanças",
            "Deixa propostas para a pessoa ver e decidir na janela do PbiQuality. Nada é gravado no modelo, e não há como gravar por aqui. "
            + "O DAX é conferido antes: a resposta diz o que foi aceito como proposta e o motivo do que não foi. Um DAX só pode citar medidas que já estão no modelo: "
            + "se uma medida nova depende de outra, proponha a segunda depois de a pessoa gravar a primeira. Outra proposta para o mesmo objeto troca a anterior.",
            $$"""
            { "type": "object", "properties": { {{ReportSchema}}, {{ReadingSchema}},
              "changes": { "type": "array", "minItems": 1, "maxItems": {{MaxChanges}}, "items": { "type": "object", "properties": {
                "kind": { "type": "string", "enum": [{{string.Join(", ", new[] { NewMeasureKind, MeasureDaxKind }.Concat(TextKinds.Keys).Select(k => $"\"{k}\""))}}] },
                "table": { "type": "string", "description": "A tabela, como em read_model." },
                "name": { "type": "string", "description": "A medida ou a coluna. Não use em table_description." },
                "value": { "type": "string", "description": "O DAX em new_measure e measure_dax, sem o nome da medida nem o sinal de igual; nos outros, o texto novo." },
                "format": { "type": "string", "description": "Só em new_measure: o formato, como #,0.00." },
                "folder": { "type": "string", "description": "Só em new_measure: a pasta." },
                "description": { "type": "string", "description": "Só em new_measure: a descrição." },
                "reason": { "type": "string", "description": "Por que mudar, em uma ou duas frases. A pessoa lê isto como texto seu, não conferido." }
              }, "required": ["kind", "table", "value", "reason"], "additionalProperties": false } }
            }, "required": ["report", "reading", "changes"], "additionalProperties": false }
            """) { IsReadOnly = false },

        new(ReadProposals, "Ver a situação das propostas",
            "O que aconteceu com cada proposta: esperando, gravada, recusada, desfeita, ou vencida, quando o que ela muda já não está como antes. Quem decide é a pessoa, na janela.",
            $$"""{ "type": "object", "properties": { {{ReportSchema}}, {{CursorSchema}} }, "required": ["report"], "additionalProperties": false }"""),
    ];
}
