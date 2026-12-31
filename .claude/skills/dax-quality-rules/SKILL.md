---
name: dax-quality-rules
description: Catálogo das regras de qualidade de DAX e de modelo do PbiQuality (ids, gravidade, o que detectam) e o passo a passo para criar ou alterar uma regra. Use ao implementar, revisar ou testar regras em src/PbiQuality.Analysis/Rules (que usam o tokenizador de src/PbiQuality.Dax).
---

# Regras de qualidade

## Como uma regra funciona

- Motor em `src/PbiQuality.Analysis/Rules/RuleEngine.cs`. Cada regra herda `Rule` (implementa `IRule`), declara um `RuleInfo` (id, categoria, gravidade, título singular/plural, texto "OK", por que importa, como corrigir, exemplo de DAX, `Kind`, `NeedsReport`, `Population`) e implementa `Evaluate(RuleContext) -> IEnumerable<Finding>`.
- **Um `Finding` por objeto afetado**, sempre com `Target` (medida, coluna, tabela, relacionamento ou `Model` para achados do modelo inteiro). A UI agrupa por regra com `RuleSummary` ("6 medidas sem formato").
- `RuleContext` tem o retrato, o `UsageAnalysis` (null quando o relatório não foi lido), o `ModelIndex` (busca por nome, sem diferenciar maiúsculas; lado "muitos" dos relacionamentos) e `Dax(texto)`, que tokeniza **uma vez por texto** e guarda em cache (`ConcurrentDictionary` compartilhado por `WithUsage`: rodadas com e sem relatório podem se sobrepor). O cache guarda só tokens e chamadas; a resolução de nomes depende de onde a expressão está e é feita pela regra.
- DAX é lido por **tokens** (`PbiQuality.Dax`), nunca com regex: comentários, strings e nomes entre colchetes já vêm separados. `DaxExpression` dá as chamadas de função com pai e argumentos (`CallsTo`, `Parent`, `HasAncestor`, `Arg`). Não é um parser completo: sem precedência de operadores. Expressão com parênteses desbalanceados tem `IsWellFormed = false` e regras de padrão não disparam nela.
- `RuleEngine.Run` captura exceção de cada regra (`RuleFailure`): uma regra com bug não derruba as outras. Regras `NeedsReport` só rodam com `Usage`; as `NeedsAllReports` (USO001 a USO003 e MOD011) também não rodam enquanto um relatório da lista não puder ser lido; as `NeedsStorage` (MOD011) só rodam com os tamanhos das tabelas, que chegam depois e fazem as regras rodar de novo sem sinal na tela.
- **Sem o Desktop** (`ModelSource.ProjectFiles`, o comando `pbiq`): a regra que depende de algo que só o Desktop sabe declara `NeedsDesktop`
  (DAX008, DOC002) e não roda; a que lê o tipo das colunas declara `ReadsColumnTypes` (MOD003, MOD004, MOD007, MOD008), roda sem acusar as colunas de
  tipo desconhecido e, sem achado, não vira ponto bom (`RuleRun.PartlyEvaluated`). `RuleRun.NotEvaluated` diz por que cada regra não rodou. Regra nova que
  leia erro ou tipo de medida, tipo de coluna ou tamanho precisa declarar isso e ter teste com o retrato dos arquivos.
- **Power Query** (`Rules/QueryRules.cs`): as regras leem `RuleContext.Queries` (`QueryFacts`, no Core), que **não tem texto da consulta**: nem valor,
  servidor, caminho ou tamanho da senha. O texto M só existe dentro do `PbiQuality.Tom` e do `PbiQuality.PowerQuery`, que o transforma em fatos
  (`QuerySetReader`); um fato novo entra ali, com teste no `QuerySetReaderTests`. A regra declara `ReadsQueries`: não roda se as consultas não foram lidas
  (`NoQueries`) e, se alguma não pôde ser entendida, não vira ponto bom. O alvo é `ObjectTypes.Query`. Nenhum texto fala de desempenho das consultas.
- Os achados de uma regra só entram no resultado se ela terminar sem exceção (o motor materializa antes de juntar).
- **População** (`Population`, enum `RulePopulation` em `Rules/RulePopulation.cs`): o conjunto de objetos onde o problema da regra poderia aparecer. **Toda regra do catálogo declara** (`Unspecified` só existe para regras de teste e conta como desconhecida). O `RuleEngine` conta a população de cada regra avaliada com o mesmo contexto e cache de DAX (`PopulationCounter.Count`) e guarda em `RuleRun.Populations`; se a contagem lançar exceção, a população fica desconhecida e a regra não falha (os achados ficam).
- **Ponto bom só com população > 0**: regra sem achados vira ponto bom ("O que já está bom" no HTML, grupo "regras sem problema" na página Regras) só se a população é maior que zero e a categoria pôde ser avaliada (`QualityReportBuilder.SplitOk`, usado pelo app e pelo HTML). Com população 0 ou desconhecida, ela entra em "N regras não se aplicam a este modelo" (linha discreta da página Regras). `RuleRun` montado à mão (sem `Populations`) trata toda regra como aplicável.
- **População na mesma unidade do achado**: a nota pesa os achados contra ela (`ScoreRules.PointsFor`), então toda regra aponta no máximo tantos objetos quantos examina (teste do catálogo). Mudou o que a regra encontra? Suba a `Revision` dela: a evolução não compara achados de revisões diferentes. Mudou uma população? Suba `ScoreRules.Version`.
- Ao criar ou mudar uma regra, a população tem de cobrir tudo o que o `Evaluate` olha. Listas usadas pela regra e pelo contador são compartilhadas (funções de inteligência de tempo em `TimeIntelligenceWithoutDateTable.Functions`, `MeasuresWithoutFolder.MinMeasures`, `TableWithoutRelationship.DataTables`, `ColumnWithMeasureVisible.AggregatedColumns` e `IsCandidate`, `KeyColumnSummarized.IsCandidate`, `Describable`, `DivisionOperator.Divisors`, `FilterWholeTable.CalculateFunctions`, `TimeIntelligenceWithoutDateTable.CoveredByAutoDate`…). A população não pode incluir o que a regra deixa para outra (ex.: chaves estrangeiras são da MOD010), senão o Ok elogia o que outra regra aponta. Um teste roda o catálogo em vários modelos e exige que **todo achado tenha população > 0** (e que toda regra dispare em algum deles).
- `Kind = Improvement` para melhorias que não contam como problema (DOC003). Vocabulário único no app e no HTML (`Labels.Group`): Crítico, Atenção, **Leve** (Info que desconta) e **Melhoria** (Improvement, não desconta); nunca "Sugestão". Regra sem achados aparece no grupo "OK" com o texto `Ok` (se tiver população).
- **Achados ignorados** (`IgnoreFilter`, sobre o resultado do motor): o usuário aceita um achado, com motivo, por objeto. Sai de `RuleRun.Findings` e da nota e vai para `RuleRun.Ignored`; regra com tudo ignorado nunca é ponto bom (`OkRules.OnlyIgnored`). Crítico (`Severity.Error`) não pode ser ignorado. O objeto é reconhecido pelo `LineageTag` (relacionamento: o nome interno) ou, sem ele, pelo nome. Nas regras DAX, se os tokens mudarem, o achado volta (`Reopened`). Achado sobre vários objetos (MOD008, DOC003) lista-os em `Finding.Members` e volta quando entra outro.
- Na dúvida, **não dispara**: um achado falso ensina errado e faz o usuário desconfiar da ferramenta.

## Criar uma regra (checklist)

1. Escolher id no padrão `CAT###` e adicionar à tabela abaixo (um teste lê esta tabela e falha se faltar).
2. Implementar no arquivo da categoria: `DaxRules.cs`, `ModelRules.cs`, `DescriptionRules.cs` ou `DocUsageRules.cs` (regra grande: arquivo próprio, como `DuplicateMeasures.cs`), em `src/PbiQuality.Analysis/Rules`.
3. Registrar em `RuleCatalog.All` (lista escrita à mão, sem reflexão) e declarar a `Population` (nova entrada no enum e no `PopulationCounter` se nenhuma serve; coluna População abaixo).
4. Testes em `tests/PbiQuality.Tests/Rules/RuleTests.cs`: um caso que dispara, um que não dispara e um que poderia enganar (comentário, string, variável, coluna virtual). Em `tests/PbiQuality.Tests/Analysis/RulePopulationTests.cs`: um caso com população 0 (Ok ausente) e um com população > 0 sem achado (Ok presente), e um modelo em `Models()` onde a regra dispara.
5. Textos em pt-BR; título sem o número ("medida sem formato"); `Fix` diz o que fazer.
6. Rodar o agente `revisor-pbi`.

## Catálogo

### DAX (DAX)

"Medida/item" = medida ou item de cálculo (com suas expressões de formato, linhas de detalhe e KPI).

| Id | Gravidade | População | Detecta |
|---|---|---|---|
| DAX001 | Warning | `MeasureLikeWithCalculateFilters`: medidas/itens com `CALCULATE`/`CALCULATETABLE` de 2+ argumentos | `FILTER(<tabela>, pred)` como filtro direto de `CALCULATE`/`CALCULATETABLE`, com `pred` citando só colunas dessa tabela. Não dispara se `pred` cita medida ou outra tabela |
| DAX002 | Info (Improvement) | `MeasureLikeWithDivision`: medidas/itens com `DIVIDE` ou com `/` por algo que não é número | Divisão com `/` cujo denominador não é número literal (medida, coluna, variável, função ou expressão); sugere `DIVIDE`. Não dispara com número literal (também com sinal) nem com variável declarada como número (`VAR meses = 12`, também com sinal). Não conta como problema: não dá para provar que o denominador pode ser zero |
| DAX003 | Warning | `DaxObjects`: medidas, itens, colunas e tabelas calculadas com DAX | Chamada de `IFERROR` / `ISERROR` (medidas, colunas e tabelas calculadas, itens de cálculo) |
| DAX004 | Info | `DaxObjectsWithVariables`: objetos com DAX que declaram `VAR` | Variável declarada com `VAR` e nunca usada. Nome repetido em escopos diferentes conta como usado |
| DAX005 | Warning | `MeasureLikeWithReferences`: medidas/itens que citam uma medida ou coluna do modelo (coluna virtual, nome que não existe e tabela sozinha não contam) | Em medidas, itens de cálculo e KPI: `[X]` que é coluna real (não medida), ou `'T'[X]` que é medida. Nome que não resolve ou que aparece como texto na expressão (coluna virtual de ADDCOLUMNS, SELECTCOLUMNS, SUMMARIZE…) não dispara; nome presente em várias tabelas recebe dica genérica; colunas calculadas ficam fora |
| DAX007 | Info | `MeasureLikeWithAggregation`: medidas/itens que chamam `SUM`/`AVERAGE`/`MIN`/`MAX`/`COUNT` ou o iterador X | `SUMX`/`AVERAGEX`/`MINX`/`MAXX`/`COUNTX` com 2 argumentos: tabela do modelo e uma coluna dessa mesma tabela (`SUMX ( T, T[c] )`); equivale a `SUM ( T[c] )`. Só legibilidade (sobre coluna booleana, `COUNTX` sugere `COUNTA`, porque `COUNT` não aceita booleano) |
| DAX008 | Error | `Measures`: medidas | Medida com erro informado pelo motor |
| DAX009 | Info | `MeasureLikeWithCalculate`: medidas/itens que chamam `CALCULATE` | `CALCULATE ( [Medida] )` com um único argumento que é uma medida: a referência a medida já tem CALCULATE implícito. `CALCULATE ( SUM ( … ) )` não dispara (faz transição de contexto) |
| DAX011 | Info (Improvement) | `ComparableMeasures`: medidas que dá para comparar (as que sobram das exceções) | Medidas com a fórmula **inteira** igual, sem contar espaços, comentários, maiúsculas de nomes e aspas na tabela; um achado por grupo, com `Members` e `Dax`. Formato, formato dinâmico, linhas de detalhe e KPI fazem parte da comparação. Não entram: medida que só aponta para outra, constante, `BLANK()`, coluna sem tabela, medida com erro e item de cálculo |

Cortadas: DAX006 (expressão repetida: falso positivo alto), DAX010 (`ALL(Fato)` como modificador equivale a REMOVEFILTERS).

### Modelo (MOD)

| Id | Gravidade | População | Detecta |
|---|---|---|---|
| MOD001 | Warning | `Relationships`: relacionamentos | Relacionamento bidirecional |
| MOD002 | Warning | `Relationships` | Relacionamento muitos-para-muitos |
| MOD003 | Warning | `DateColumns`: colunas de data/hora | Data/hora automática ligada (um achado para o modelo). Sem coluna de data não dispara (a opção não cria nada) |
| MOD004 | Info | `KeyOrDatePartNumericColumns`: colunas numéricas que são chave, de relacionamento ou parte de data, menos chaves estrangeiras (MOD010); 0 com "Desencorajar medidas implícitas" ligado (`Revision` 2) | Coluna numérica visível, somada por padrão, que é chave (IsKey ou lado "um" de relacionamento) ou parte de data pelo nome exato (ano, mês, dia, trimestre, semana) |
| MOD006 | Info | `DataTablesToRelate`: tabelas de dados (depois das exceções), só se forem 2 ou mais | Tabela de dados (consulta ou calculada) sem nenhum relacionamento. As exceções saem antes de contar, e com uma só tabela de dados restante não dispara. Exceções: parâmetro de campo, grupo de cálculo, data automática; tabela calculada com `GENERATESERIES`/`DATATABLE` ou construtor `{ }`; tabela alvo de `TREATAS` (relação virtual); e, se nenhum DAX a agrega (`SUM`, `COUNTROWS`, `SUMX`, `FILTER`…), tabela sem coluna visível (tabela de medidas) ou lida por `SELECTEDVALUE`, `HASONEVALUE`, `ISFILTERED`, `ISCROSSFILTERED` (segmentação desconectada). Fato solta com colunas ocultas e calendário solto disparam |
| MOD007 | Info | `AggregatedColumns`: colunas que alguma medida agrega com `SUM`/`AVERAGE`/`MIN`/`MAX` e que a regra julga (não chave nem parte de data), ocultas ou somadas por padrão; 0 com "Desencorajar medidas implícitas" ligado (`Revision` 2) | Coluna numérica visível, somada por padrão, que é o argumento inteiro de `SUM`/`AVERAGE`/`MIN`/`MAX` numa medida (oculte e use a medida). Coluna usada só como filtro, chave ou parte de data não dispara |
| MOD008 | Warning | `MeasureLikeWithTimeIntelligence`: medidas/itens que chamam inteligência de tempo; 0 quando só a data/hora automática as atende (MOD003 julga) | Inteligência de tempo (TOTALYTD, SAMEPERIODLASTYEAR, DATEADD…) em medidas ou itens de cálculo sem tabela com `DataCategory = Time`. Não dispara se algum relacionamento usa coluna DateTime nem com data/hora automática ligada (MOD003) |
| MOD009 | Info | `InactiveRelationships`: relacionamentos inativos | Relacionamento inativo que nenhuma expressão ativa com `USERELATIONSHIP` |
| MOD010 | Info | `ForeignKeys`: colunas do lado "muitos" de um relacionamento | Chave visível no lado "muitos" de um relacionamento (antes USO004) |

Adiadas: MOD005 (data com hora; precisa de cardinalidade).

### Documentação (DOC)

| Id | Gravidade | População | Detecta |
|---|---|---|---|
| DOC001 | Warning | `VisibleMeasures`: medidas visíveis | Medida visível sem descrição, ou com descrição que só repete o nome ou o DAX (`DescriptionText`, sem contar maiúsculas, acentos, espaços e pontuação). Até a 1.4.0 era Melhoria e não descontava (`Revision` 2) |
| DOC002 | Warning | `VisibleNumericMeasures`: medidas visíveis que não são texto nem booleanas | Medida visível sem formato (nem `FormatString` nem formato dinâmico). Medidas de texto ou booleanas não disparam |
| DOC003 | Info (Improvement) | `TablesWithManyMeasures`: tabelas com mais de 20 medidas visíveis (`MinMeasures`) | Tabela com mais de 20 medidas visíveis em que alguma está fora de pasta de exibição (um achado por tabela) |
| DOC004 | Info | `NamedObjects`: tabelas, colunas e medidas | Tabela, coluna ou medida com espaço no começo ou no fim do nome |
| DOC005 | Warning | `DescribableTables`: tabelas com algo visível, menos parâmetro de campo, tabela só de medidas e tabela calculada de opções (`GENERATESERIES`, `DATATABLE`, `{ }`) sem relacionamento e que não seja a de datas | Tabela sem descrição, ou que só repete o nome ou o DAX |
| DOC006 | Info | `DescribableColumns`: colunas visíveis dessas tabelas, menos chaves do lado "muitos" (MOD010), colunas de grupo de cálculo e, na tabela marcada como de datas, ano, mês, dia, trimestre, semana e data | Coluna sem descrição, ou que só repete o nome, a tabela e o nome, ou o DAX |

### Uso no relatório (USO) — precisam do arquivo do relatório

| Id | Gravidade | População | Detecta |
|---|---|---|---|
| USO001 | Warning | `Columns`: colunas | Coluna não usada nos relatórios lidos |
| USO002 | Info | `Measures`: medidas | Medida não usada nos relatórios lidos (Info desde a fase 5: medida não ocupa memória e costuma servir a relatórios finos) |
| USO003 | Warning | `Tables`: tabelas | Tabela não usada nos relatórios lidos |
| MOD011 | Info (Improvement) | `CalculatedColumnsOfBigTables`: colunas calculadas numéricas de tabelas com 1 milhão de linhas ou mais (`MinRows`) | Coluna que só usa a própria linha (lista de funções permitidas, sem variável, medida ou outra tabela) e só aparece como `SUM ( T[c] )` em medidas. Qualquer outro uso (visual, filtro, chave, relacionamento, RLS, ordenação, hierarquia, outra coluna, cópia da tabela, `UNION`/`EXCEPT` e parentes sobre a tabela, outra função) faz a regra calar. Também cala com papel que não vê a coluna ou alguma da fórmula (OLS) e com coluna de número inteiro que pode arredondar cada linha. Pede os tamanhos (`NeedsStorage`) e todos os relatórios lidos (`NeedsAllReports`) |
| PQ001 | Warning | `Queries`: consultas do Power Query que puderam ser lidas | Senha, chave ou token escrito na consulta: texto de conexão (`pwd=`), endereço, campo de registro (`api_key`, `Authorization`), valor, lista de valores ou valor padrão de parâmetro com nome de senha, comentário, descrição da consulta e detecção de alterações da atualização incremental (`Revision` 3 desde a 3.1.0; antes, uma senha começada com `@`, `$`, `:`, `?`, `<` ou `[` passava por marcador, e não eram procurados `passphrase`, `refresh_token`, `private_token` e `SharedAccessKey`, nem uma conexão escrita dentro de um SQL. `Revision` 2 desde a 2.3.0; antes, sem a lista, a descrição e parte da atualização incremental). Não dispara com valor vazio, valor vindo de outro parâmetro, SQL (fora uma conexão escrita entre aspas simples nele, ou no comentário que vem antes dele), `ChaveAcesso` (a chave da nota fiscal), comparação nem um marcador, e só conta como marcador a forma inteira: `?`, `@p`, `:p1`, `{0}`, `{senha}`, `<sua senha>`, `[senha]`, `${senha}`, `%SENHA%`, `****`, `xxx`, `null`, `$senha` (só com um nome de senha, sem número), `$1`, `:1`, `$(senha)`, `$env:SENHA`, `<<senha>>`, `@senha2_prod`, `#{0}` e `#[Senha]`. `$3nh4Forte!`, `$enha#2024`, `@Dm1n2024` e `<abc` são senhas. A máscara da visão em código (`ProjectTextMask`) procura mais que a regra e, na dúvida, esconde. O achado nunca diz o valor nem o tamanho dele |
| PQ002 | Warning | `WebQueries`: consultas com origem Web | `Web.Contents` com o primeiro argumento montado com campo, etapa não fixa ou outra consulta. Texto fixo e parâmetros (e `RelativePath`/`Query`) não disparam; argumento de função sozinho também não |
| PQ003 | Warning | `FileQueries`: consultas que abrem arquivo ou pasta por um caminho | Letra de unidade dentro de `File.Contents`, `Folder.Files` ou `Folder.Contents`, direto ou por uma etapa que é só texto. Caminho de rede, filtro e comentário não disparam |
| PQ004 | Info | `QueryParameters`: parâmetros | Parâmetro com caminho deste computador, usado por uma função que lê arquivos. Um achado no parâmetro, não em cada consulta |
| PQ005 | Info (Improvement) | `UnloadedQueries`: consultas sem carga, menos parâmetros, funções e as usadas pelo Direct Lake | Consulta sem carga que nenhuma outra cita. Cala se alguma consulta não pôde ser lida ou usa `#shared`/`Expression.Evaluate`. A consulta de exemplo do "Combinar arquivos" conta como usada pela função (`FunctionQueryBinding`) |
| USO006 | Info (Improvement) | `PagesWithData`: páginas visíveis com algum visual com campos | Mais de 15 (`CrowdedPage.Limit`) visuais com campos na página. Não contam texto, imagem, forma, botão, navegador, campo só no filtro, visual oculto (ou dentro de grupo oculto), página oculta e página de dica. O alvo é a página (`ObjectTypes.Page`), com `Table` = nome do relatório; `Breakdown` tem a contagem por tipo; `Reference` diz que o limite é só uma referência |
| USO005 | Error | `ReportFields`: campos distintos usados no relatório | Campo usado num visual que não existe mais no modelo (visual quebrado). Um achado por campo, que nomeia todos os relatórios. Medida criada no próprio relatório não conta, mas só para esse relatório |

USO001 a USO003 são só a tradução do `UsageAnalyzer` (`src/PbiQuality.Analysis/Usage`, fase 2): a lista completa e os motivos ficam na página "Não usados". Como o analisador decide:

- Raízes do relatório: campos em visuais (inclui formatação condicional e dicas), filtros de visual/página/relatório e indicadores.
- Raízes do modelo (estado "usado pelo modelo"): colunas de relacionamento (ativos ou não), referências em RLS, colunas-chave, grupos de cálculo inteiros e o que seus itens citam.
- Arestas: DAX de medida, string de formato dinâmica, linhas de detalhe, KPI, coluna e tabela calculadas (cobre `NAMEOF` dos parâmetros de campo), ordenar por coluna, todas as colunas de um parâmetro de campo juntas.
- Referência sem tabela: medida pelo nome; senão coluna da própria tabela; senão qualquer coluna com esse nome (conservador: prefere marcar usado). Campo do relatório com tabela não resolvida conta para qualquer objeto com esse nome.
- "Em cadeia" (UnusedChain): citado apenas por objetos também não usados.
- Não entram: tabelas de data automática (MOD003) e tabela só de medidas (julgada pelas medidas).
- Sem o arquivo do relatório, nada é listado. Texto sempre "não usado nos relatórios lidos", nunca "excluir".
- Vários relatórios: basta um usar para o objeto ser usado. Os lugares ganham o nome do relatório (`ReportNames`) só quando há mais de um.

## Gravidade e nota

A nota está na skill `quality-report-html`. Não mude pesos ou gravidades sem atualizar essa skill e os testes da nota.

## Texto de formato de número (`CustomFormat`)

O motor grava qualquer texto; o erro só aparece no visual. `CustomFormat.Check` só aceita o que foi visto funcionando numa tabela do
relatório (`docs/fases/fase-11b.md`). Não troque o exemplo por uma consulta `FORMAT`: o motor e o visual discordam.

- Vírgula separa milhar e ponto separa decimais, em qualquer idioma. `#.##0,00` e `0,00` saem errados.
- Dividir por mil ou milhão: vírgulas **logo antes do ponto** (`#,0,.0" mil"`, `#,0,,.0" Mi"`), ou no fim da parte sem nada depois (`#,0,`).
  `#,0," mil"` e `#,0.0,," Mi"` não dividem no visual. Cartão com unidade automática divide de novo.
- Texto entre aspas ou depois de `\` pode conter qualquer coisa, até `;` e `%`. Letra sem aspas é recusada, porque pode virar data.
- `%` fora de aspas multiplica por 100. Cor (`[Red]`) não funciona.
- Partes: `positivo;negativo;zero`. Com uma parte só, o visual põe o `-` antes de tudo (`-R$ 1,00`). Parte vazia não mostra nada.
- Na tela, `FormatGroup` usa `Check` a cada tecla; só um texto aceito vira rascunho, e `MeasureFormats.Resolve` o reconhece depois de reler.
- `KnownProblem` (formatos que já estão no modelo) só acusa o que foi visto sair errado; desconhecido não é erro.
- Para aceitar algo novo, veja antes numa tabela do Power BI Desktop e acrescente a linha em `CustomFormatTests`.
