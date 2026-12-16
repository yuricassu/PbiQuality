---
name: dax-quality-rules
description: Catálogo das regras de qualidade de DAX e de modelo do PbiQuality (ids, gravidade, o que detectam) e o passo a passo para criar ou alterar uma regra. Use ao implementar, revisar ou testar regras em src/PbiQuality.Analysis/Rules (que usam o tokenizador de src/PbiQuality.Dax).
---

# Regras de qualidade

## Como uma regra funciona

- Motor em `src/PbiQuality.Analysis/Rules/RuleEngine.cs`. Cada regra herda `Rule` (implementa `IRule`), declara um `RuleInfo` (id, categoria, gravidade, título singular/plural, texto "OK", por que importa, como corrigir, exemplo de DAX, `Kind`, `NeedsReport`, `Subject`) e implementa `Evaluate(RuleContext) -> IEnumerable<Finding>`.
- **Um `Finding` por objeto afetado**, sempre com `Target` (medida, coluna, tabela, relacionamento ou `Model` para achados do modelo inteiro). A UI agrupa por regra com `RuleSummary` ("6 medidas sem formato").
- `RuleContext` tem o retrato, o `UsageAnalysis` (null quando o relatório não foi lido), o `ModelIndex` (busca por nome, sem diferenciar maiúsculas; lado "muitos" dos relacionamentos) e `Dax(texto)`, que tokeniza **uma vez por texto** e guarda em cache (`ConcurrentDictionary` compartilhado por `WithUsage`: rodadas com e sem relatório podem se sobrepor). O cache guarda só tokens e chamadas; a resolução de nomes depende de onde a expressão está e é feita pela regra.
- DAX é lido por **tokens** (`PbiQuality.Dax`), nunca com regex: comentários, strings e nomes entre colchetes já vêm separados. `DaxExpression` dá as chamadas de função com pai e argumentos (`CallsTo`, `Parent`, `HasAncestor`, `Arg`). Não é um parser completo: sem precedência de operadores. Expressão com parênteses desbalanceados tem `IsWellFormed = false` e regras de padrão não disparam nela.
- `RuleEngine.Run` captura exceção de cada regra (`RuleFailure`): uma regra com bug não derruba as outras. Regras `NeedsReport` só rodam com `Usage`.
- Os achados de uma regra só entram no resultado se ela terminar sem exceção (o motor materializa antes de juntar).
- `Subject` (`ObjectTypes.Measure`, `Relationship`…): declare quando o texto "OK" só faz sentido se o modelo tiver esse tipo de objeto. Sem ele, o relatório elogiaria "todas as medidas têm formato" num modelo sem medidas. Um teste do catálogo exige `Subject` quando o OK cita medida ou relacionamento.
- `Kind = Improvement` para sugestões que não contam como problema (DOC001). Regra sem achados aparece no grupo "OK" com o texto `Ok`.
- Na dúvida, **não dispara**: um achado falso ensina errado e faz o usuário desconfiar da ferramenta.

## Criar uma regra (checklist)

1. Escolher id no padrão `CAT###` e adicionar à tabela abaixo (um teste lê esta tabela e falha se faltar).
2. Implementar no arquivo da categoria: `DaxRules.cs`, `ModelRules.cs` ou `DocUsageRules.cs` em `src/PbiQuality.Analysis/Rules`.
3. Registrar em `RuleCatalog.All` (lista escrita à mão, sem reflexão).
4. Testes em `tests/PbiQuality.Tests/Rules/RuleTests.cs`: um caso que dispara, um que não dispara e um que poderia enganar (comentário, string, variável, coluna virtual).
5. Textos em pt-BR; título sem o número ("medida sem formato"); `Fix` diz o que fazer.
6. Rodar o agente `revisor-pbi`.

## Catálogo

### DAX (DAX)

| Id | Gravidade | Detecta |
|---|---|---|
| DAX001 | Warning | `FILTER(<tabela>, pred)` como filtro direto de `CALCULATE`/`CALCULATETABLE`, com `pred` citando só colunas dessa tabela. Não dispara se `pred` cita medida ou outra tabela |
| DAX002 | Info (Improvement) | Divisão com `/` cujo denominador não é número literal (medida, coluna, variável, função ou expressão); sugere `DIVIDE`. Não dispara com número literal (também com sinal) nem com variável declarada como número (`VAR meses = 12`, também com sinal). Não conta como problema: não dá para provar que o denominador pode ser zero |
| DAX003 | Warning | Chamada de `IFERROR` / `ISERROR` (medidas, colunas e tabelas calculadas, itens de cálculo) |
| DAX004 | Info | Variável declarada com `VAR` e nunca usada. Nome repetido em escopos diferentes conta como usado |
| DAX005 | Warning | Em medidas, itens de cálculo e KPI: `[X]` que é coluna real (não medida), ou `'T'[X]` que é medida. Nome que não resolve ou que aparece como texto na expressão (coluna virtual de ADDCOLUMNS, SELECTCOLUMNS, SUMMARIZE…) não dispara; nome presente em várias tabelas recebe dica genérica; colunas calculadas ficam fora |
| DAX007 | Info | `SUMX`/`AVERAGEX`/`MINX`/`MAXX`/`COUNTX` com 2 argumentos: tabela do modelo e uma coluna dessa mesma tabela (`SUMX ( T, T[c] )`); equivale a `SUM ( T[c] )`. Só legibilidade (sobre coluna booleana, `COUNTX` sugere `COUNTA`, porque `COUNT` não aceita booleano) |
| DAX008 | Error | Medida com erro informado pelo motor |
| DAX009 | Info | `CALCULATE ( [Medida] )` com um único argumento que é uma medida: a referência a medida já tem CALCULATE implícito. `CALCULATE ( SUM ( … ) )` não dispara (faz transição de contexto) |

Cortadas: DAX006 (expressão repetida: falso positivo alto), DAX010 (`ALL(Fato)` como modificador equivale a REMOVEFILTERS).

### Modelo (MOD)

| Id | Gravidade | Detecta |
|---|---|---|
| MOD001 | Warning | Relacionamento bidirecional |
| MOD002 | Warning | Relacionamento muitos-para-muitos |
| MOD003 | Warning | Data/hora automática ligada (um achado para o modelo) |
| MOD004 | Info | Coluna numérica visível, somada por padrão, que é chave (IsKey ou lado "um" de relacionamento) ou parte de data pelo nome exato (ano, mês, dia, trimestre, semana) |
| MOD006 | Info | Tabela de dados (consulta ou calculada) sem nenhum relacionamento. As exceções saem antes de contar, e com uma só tabela de dados restante não dispara. Exceções: parâmetro de campo, grupo de cálculo, data automática; tabela calculada com `GENERATESERIES`/`DATATABLE` ou construtor `{ }`; tabela alvo de `TREATAS` (relação virtual); e, se nenhum DAX a agrega (`SUM`, `COUNTROWS`, `SUMX`, `FILTER`…), tabela sem coluna visível (tabela de medidas) ou lida por `SELECTEDVALUE`, `HASONEVALUE`, `ISFILTERED`, `ISCROSSFILTERED` (segmentação desconectada). Fato solta com colunas ocultas e calendário solto disparam |
| MOD007 | Info | Coluna numérica visível, somada por padrão, que é o argumento inteiro de `SUM`/`AVERAGE`/`MIN`/`MAX` numa medida (oculte e use a medida). Coluna usada só como filtro, chave ou parte de data não dispara |
| MOD008 | Warning | Inteligência de tempo (TOTALYTD, SAMEPERIODLASTYEAR, DATEADD…) em medidas ou itens de cálculo sem tabela com `DataCategory = Time`. Não dispara se algum relacionamento usa coluna DateTime nem com data/hora automática ligada (MOD003) |
| MOD009 | Info | Relacionamento inativo que nenhuma expressão ativa com `USERELATIONSHIP` |
| MOD010 | Info | Chave visível no lado "muitos" de um relacionamento (antes USO004) |

Adiadas: MOD005 (data com hora; precisa de cardinalidade).

### Documentação (DOC)

| Id | Gravidade | Detecta |
|---|---|---|
| DOC001 | Info (Improvement) | Medida visível sem descrição. Não conta como problema |
| DOC002 | Warning | Medida visível sem formato (nem `FormatString` nem formato dinâmico). Medidas de texto ou booleanas não disparam |
| DOC003 | Info (Improvement) | Tabela com mais de 20 medidas visíveis em que alguma está fora de pasta de exibição (um achado por tabela) |
| DOC004 | Info | Tabela, coluna ou medida com espaço no começo ou no fim do nome |

### Uso no relatório (USO) — precisam do arquivo do relatório

| Id | Gravidade | Detecta |
|---|---|---|
| USO001 | Warning | Coluna não usada neste relatório |
| USO002 | Info | Medida não usada neste relatório (Info desde a fase 5: medida não ocupa memória e costuma servir a relatórios finos) |
| USO003 | Warning | Tabela não usada neste relatório |
| USO005 | Error | Campo usado num visual que não existe mais no modelo (visual quebrado) |

USO001 a USO003 são só a tradução do `UsageAnalyzer` (`src/PbiQuality.Analysis/Usage`, fase 2): a lista completa e os motivos ficam na página "Não usados". Como o analisador decide:

- Raízes do relatório: campos em visuais (inclui formatação condicional e dicas), filtros de visual/página/relatório e indicadores.
- Raízes do modelo (estado "usado pelo modelo"): colunas de relacionamento (ativos ou não), referências em RLS, colunas-chave, grupos de cálculo inteiros e o que seus itens citam.
- Arestas: DAX de medida, string de formato dinâmica, linhas de detalhe, KPI, coluna e tabela calculadas (cobre `NAMEOF` dos parâmetros de campo), ordenar por coluna, todas as colunas de um parâmetro de campo juntas.
- Referência sem tabela: medida pelo nome; senão coluna da própria tabela; senão qualquer coluna com esse nome (conservador: prefere marcar usado). Campo do relatório com tabela não resolvida conta para qualquer objeto com esse nome.
- "Em cadeia" (UnusedChain): citado apenas por objetos também não usados.
- Não entram: tabelas de data automática (MOD003) e tabela só de medidas (julgada pelas medidas).
- Sem o arquivo do relatório, nada é listado. Texto sempre "não usado neste relatório", nunca "excluir".

## Gravidade e nota

A nota está na skill `quality-report-html`. Não mude pesos ou gravidades sem atualizar essa skill e os testes da nota.
