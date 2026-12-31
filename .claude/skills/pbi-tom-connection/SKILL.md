---
name: pbi-tom-connection
description: Como conectar no modelo aberto no Power BI Desktop via TOM, gerar o retrato do modelo e gravar alterações com segurança. Use ao mexer em src/PbiQuality.Tom, ao ler metadados do modelo (tabelas, colunas, medidas, relacionamentos, RLS, hierarquias) ou antes de qualquer código que altere o modelo.
---

# Conexão com o Power BI Desktop (TOM)

## Como o Desktop chama a ferramenta

O Power BI Desktop roda uma instância local do Analysis Services (`msmdsrv.exe`) numa porta aleatória.
Ao clicar na ferramenta, ele executa o caminho do `.pbitool.json` com `"%server%" "%database%"`:

- `%server%` = `localhost:PORTA`
- `%database%` = id do banco (GUID). Pode vir vazio; o Desktop só tem um banco, use `Databases[0]`.

Validação dos argumentos: `PbiQuality.Core.ToolArguments`.

## Sem argumentos: encontrar o Desktop aberto

Quando o exe é aberto por duplo clique, `PbiQuality.Tom.PowerBiInstanceFinder.FindRunning()` procura as instâncias:
WMI `Win32_Process` → `msmdsrv.exe` com `-s "<workspace>\Data"` → porta em `msmdsrv.port.txt` (UTF-16, ler com `FileShare.ReadWrite`)
→ processo pai `PBIDesktop.exe` → caminho do arquivo (linha de comando) e nome (título da janela).
Um `msmdsrv` sem `PBIDesktop` pai é órfão (`HasDesktopWindow = false`) e vai para o fim da lista.
As funções de leitura (`Parse*`) são puras e testadas; a parte com processos só roda em Windows.
É a única E/S fora do App permitida pelo CLAUDE.md, sempre somente leitura e local.

## Conectar e ler

```csharp
using Microsoft.AnalysisServices.Tabular;

using var server = new Server();
server.Connect($"Data Source={args.Server}");
var db = args.Database is null
    ? server.Databases[0]
    : server.Databases.Find(args.Database) ?? server.Databases.FindByName(args.Database) ?? server.Databases[0];
var model = db.Model;
```

- O id que o Desktop passa costuma bater com `Database.ID` (`Find`), não com `Name` (`FindByName`). Procure pelos dois, nessa ordem.
- Leia `model.Tables`, `table.Columns` (inclui `CalculatedColumn` e `CalculatedTableColumn`), `table.Measures`,
  `table.Hierarchies`, `model.Relationships`, `model.Roles[].TablePermissions[].FilterExpression`,
  `column.SortByColumn`, `table.Partitions` (tabela calculada = `CalculatedPartitionSource`),
  `table.CalculationGroup`, `measure.KPI`, OLS (`TablePermission.MetadataPermission`, `ColumnPermissions`).
- Ainda **não** estão no retrato: `model.Perspectives` e `column.Variations`. Os relacionamentos com `LocalDateTable_*`
  já cobrem o uso das variações; perspectivas entram quando alguma regra precisar.
- Tipos especiais de tabela: data automática (`LocalDateTable_*` com `ShowAsVariationsOnly`, `DateTableTemplate_*` com `IsPrivate`)
  e parâmetro de campo (coluna com extended property `ParameterMetadata`).
- `Partition.Mode = Default` significa "herda `model.DefaultMode`": o retrato guarda o modo efetivo.
- No Desktop, `Database.Name` é um GUID, não o nome do .pbix. O nome do arquivo vem da skill `pbi-report-layout`.
- Tabelas, colunas e medidas guardam o `LineageTag` (não muda ao renomear), usado para reconhecer achados ignorados.
- Converta tudo para o **retrato** em `PbiQuality.Core` e feche a conexão. A análise nunca recebe objetos TOM.

## Onde está no código

- `PbiQuality.Tom.ModelReader.ReadSnapshot(ToolArguments)`: conecta, escolhe o banco, mapeia e desconecta.
- `PbiQuality.Tom.TomSnapshotMapper.Map(Model)`: conversão pura TOM → `PbiQuality.Core.Model.ModelSnapshot`.
  Toda propriedade nova do retrato entra aqui e ganha teste em `tests/PbiQuality.Tests/Tom/`.
- Erros de conexão viram `ModelConnectionException` com mensagem para o usuário.
- `PbiQuality.Tom.TomQueryReader.Read(Model)`: as consultas do Power Query (partições M, `RefreshPolicy.SourceExpression`, `PollingExpression` só para procurar senha, e `Model.Expressions`) →
  `ModelSnapshot.Queries` (`QueryFacts`), ou null se falhar. O texto M entra em `QueryText` e não sai: `QuerySetReader` (projeto `PbiQuality.PowerQuery`)
  devolve só fatos. Erro daqui nunca leva o texto nem a mensagem da biblioteca. `Queries` tem `[JsonIgnore]`: não vai para o retrato salvo.
  `MAttributes` com `FunctionQueryBinding` liga a função de "Combinar arquivos" à consulta de exemplo.
- `PbiQuality.Tom.StorageReader.Read`: memória de tabelas e colunas, por `Server.ExecuteReader` com
  `DISCOVER_STORAGE_TABLE_COLUMNS` (dicionário) e `DISCOVER_STORAGE_TABLE_COLUMN_SEGMENTS` (dados). Conexão própria, só leitura,
  nunca atrasa o retrato. `StorageMapper` é a parte pura: `H$…` é a hierarquia da coluna, `R$…` o relacionamento, `U$…` a
  hierarquia do usuário e `RowNumber-…` a coluna interna; os três últimos só entram no total da tabela.
  Na tela, `ModelSizes` (App) traduz: DirectQuery "não se aplica", tabela sem linhas "sem dados carregados", medida "—". O
  tamanho nunca entra na nota, no histórico nem no HTML, e o texto nunca promete quanto vai ser economizado.

## Ler um projeto PBIP sem o Desktop

- `PbiQuality.Files.ProjectFiles` acha o modelo e o relatório e lê os textos; `PbiQuality.Tom.ProjectModelReader` (`FromTmdl`, `FromBim`) monta o
  retrato a partir dos textos e não abre arquivos. O retrato sai com `Source = ModelSource.ProjectFiles`.
- `FromTmdl` usa `MetadataSerializationContext` e `ToDatabase()`, que aceita o `database.tmdl`. O `model.bim` exige `CompatibilityMode.PowerBI`.
- Os arquivos não têm `Measure.ErrorMessage`, o tipo da medida, o tipo de algumas colunas calculadas (`Unknown`) nem os tamanhos.

## Testar sem Power BI

Monte o modelo TOM em memória. O TOM valida compatibilidade ao adicionar objetos, então declare o banco como Power BI:

```csharp
var db = new Database { Name = "x", ID = "id", CompatibilityLevel = 1601,
    CompatibilityMode = Microsoft.AnalysisServices.CompatibilityMode.PowerBI };
db.Model = new Model();
```

Sem isso, `Tables.Add` lança `CompatibilityViolationException`; `FormatStringDefinition` exige nível 1601 ou mais.
`Measure.ErrorMessage` só é preenchido pelo servidor: em memória fica vazio.

## O que conta como "uso" no modelo

Para não usados, junte referências de: expressões de medidas, colunas calculadas, tabelas calculadas,
itens de grupos de cálculo, filtros de RLS, relacionamentos (as duas pontas), hierarquias, `SortByColumn`,
`DetailRowsExpression`, `FormatStringDefinition`, parâmetros de campo (tabela com `NAMEOF`) e
`Variations` (tabelas de data automáticas, `LocalDateTable_*`: ignore-as como "não usadas", mas reporte a opção de data automática).
O uso nos visuais vem da skill `pbi-report-layout`.

## Gravar com segurança

Fluxo obrigatório (regra 2 do CLAUDE.md):

1. Calcular as alterações sem gravar (lista de `ModelChange { Table, Name, Before, After, Property }`).
2. Mostrar a prévia e pedir confirmação.
3. Salvar backup JSON em `%LOCALAPPDATA%\PbiQuality\backups\<arquivo>_<data>.json` com os valores originais.
4. Aplicar e chamar `model.SaveChanges()` **uma vez**, dentro de try/catch. Em erro, `model.UndoLocalChanges()` e informar.
5. Avisar que o arquivo .pbix só muda quando o usuário salvar no Desktop.

Como está implementado (`ModelWriter.Apply` em `PbiQuality.Tom`, chamado por `ModelWriteFlow`):

- **Conexão nova** só para a gravação, só em `localhost`, e banco achado pelo `DatabaseId` exato do retrato
  (`Databases.Find`), nunca "o primeiro banco".
- **`ModelProperty` é a regra 2 em código:** cada valor é uma propriedade de um tipo de objeto (`ColumnIsHidden`), e um teste trava
  a lista. Valor novo exige regra 2 nova, aprovada pelo usuário. Os nomes vão para o backup: não os renomeie.
- **Uma mudança = uma propriedade** (`ModelChange.Property`). Formato e descrição da mesma medida são duas mudanças.
  Use as fábricas (`ForFormat`, `ForDescription`, `Hide`, `DoNotSummarize`): o padrão do construtor é `Expression`. Em `TableDescription`, `Name` é `""`.
- **Só um sentido nas telas:** `ModelChange.IsOffered` recusa mostrar coluna, trocar o resumo por outro que não `None` e pôr uma medida em mais
  pastas; `ModelWriteFlow` recusa formato que `MeasureFormats.Resolve` não aceita ou que não serve para o tipo da coluna. Desfazer e Restaurar podem.
- **Pasta da medida** (`DisplayFolder`, provado em PBIP na fase 12): `\` abre subpasta, `/` é texto comum, `;` põe em duas pastas, "Vendas" e
  "vendas" são uma só, e o modelo tira os espaços em volta de cada nível. Grave só o texto já limpo (`Core/DisplayFolder.Clean`), senão ele
  volta diferente e o Desfazer pula a medida.
- **Formato de coluna** (idem): fica depois de atualizar, salvar e reabrir, mesmo com a anotação `PBI_FormatHint` antiga, e vale também para a
  soma implícita. Uma data sem hora com formato de hora mostra "00:00".
- **Planilha de descrições** (`DescriptionSheet`): o objeto é achado pelo `LineageTag` e, sem ele, pelo nome; menos da metade achada, o arquivo
  é recusado. Grava direto da prévia, por um `RunAsync` só.
- **Tabelas que o Power BI mantém** (grupo de cálculo, parâmetro de campo, data automática): colunas e descrição são puladas (`Protected`). "Sem valor" é sempre `""`.
- **Concorrência:** cada mudança só é gravada se o valor daquela propriedade ainda for igual (ordinal) ao `Before` lido no
  retrato; em formato e descrição, vazio e só espaços são equivalentes. Se não for, vira `ChangedSinceRead`; se a medida
  sumiu, `NotFound`; formato em medida com formato dinâmico (`FormatStringDefinition`), `DynamicFormat`. Nada aplicado → nenhum `SaveChanges`.
- **Backup:** guarda o caminho do arquivo do Power BI (`FilePath`), quando conhecido. Cada item traz `Property`; arquivo anterior à 1.1.0 não tem o campo e vale `Expression`.
- **Ordem:** backup gravado e fechado no disco (`.tmp` + flush + move) → `SaveChanges`. Se o backup falhar, nada é gravado.
- **Desfazer:** monta as alterações a partir do retrato relido depois da gravação (`Before` = texto atual,
  `After` = original), só para medidas que ainda têm o texto formatado (comparação com `DaxFormatter.Normalize`).
  Passa pela mesma confirmação, backup e `ModelWriter`. Só vale para o mesmo `DatabaseId`.
- **Restaurar um backup:** `BackupReader` lê e valida o arquivo (recusa o que for estranho), `RestorePlanner` compara com o retrato
  (`Before` = valor atual, `After` = o `Before` do backup) e `RestoreViewModel` grava pelo mesmo `ModelWriteFlow`, com
  `WriteKind.Restore`. DAX só volta se for a mesma fórmula (`DaxFormatter.SameCode`); o que mudou depois vem desmarcado; origem
  desconhecida exige confirmação do usuário.
- **Resumo padrão:** `SummarizeBy = None` fica depois de atualizar esquema e dados, salvar e reabrir, mesmo com a anotação
  `SummarizationSetBy = Automatic` (provado em PBIP na fase 12). Ocultar e não resumir não mudam os visuais que já usam a coluna.
- **Backup com nomes novos** é recusado inteiro pelas versões que não os conhecem: colunas e tabelas até a 1.5.1; pasta e formato de coluna até a 1.6.0.
- O Ctrl+Z do Power BI não desfaz gravações feitas por ferramentas externas; por isso o Desfazer existe na tela.
- Validado no modelo real: o Desktop guarda a expressão exatamente como foi gravada (LF, `\n` inicial).
- Ao testar abrindo o exe a partir de outro app empacotado (MSIX), `%LOCALAPPDATA%` é redirecionado para a pasta do
  pacote e o Explorer não acha a pasta de backup. Aberto pelo botão do Power BI, isso não acontece.

Operações que o Desktop suporta de ferramentas externas incluem editar medidas, formatos, descrições, pastas de exibição,
grupos de cálculo, perspectivas, traduções e RLS. **Só gravamos `Measure.Expression`, `Measure.FormatString`, `Measure.Description`, `Measure.DisplayFolder`, `Column.IsHidden`, `Column.SummarizeBy`, `Column.FormatString`, `Column.Description` e `Table.Description`**
(regra 2 do CLAUDE.md), e nenhuma anotação.
As únicas exceções são excluir uma coluna sem uso e recriar a que a própria ferramenta excluiu, a etapa que acompanha uma coluna da consulta
e o que o Claude propõe para uma medida (as duas abaixo). Nunca crie nem remova outra coisa, nem altere partições ou outra parte de uma consulta, nem chame `RequestRefresh`.

## Excluir e recriar colunas

O Power BI recusa excluir coluna de relacionamento, ordenação, hierarquia ou perspectiva, mas **aceita** excluir a que é usada em DAX ou RLS e só
depois marca o erro (provado em PBIP na fase 16). A proteção é da ferramenta:

- `ColumnReferenceScanner` olha os vínculos conhecidos e depois **todo texto** do modelo aberto, menos o M. Referência em lugar desconhecido bloqueia.
  A partir do nível de compatibilidade 1702 (funções DAX próprias, que esta versão do TOM não lê) nada é excluído.
- `ColumnWriter.Check` só lê. `Remove` repete a conferência na mesma conexão, compara a definição com a do backup e grava num `SaveChanges` só: todas ou
  nenhuma. Depois lê os erros e devolve os que não existiam.
- `ColumnDefinition` guarda o JSON do TOM, sem datas nem estado. A coluna volta com a mesma identidade (`LineageTag`), mas sem valores
  (`CalculationNeeded`) até o usuário atualizar.
- `RemovalCandidates` (Analysis) decide o que pode ser marcado. Relatório ilegível, com parte ilegível ou de outro modelo: nada pode.
- `ModelWriteFlow.Columns`: confirmação → relatórios lidos de novo → versão (se pedida) → backup → excluir. Recriar não substitui nada e não faz backup novo.
- **Selo:** o `BackupStore` assina as exclusões (HMAC, `keys/backups.key`, desta conta do Windows). Sem o selo certo (arquivo alterado ou de outro
  computador), o backup aparece em Restaurar, mas nenhuma coluna dele pode ser recriada: é o que garante "só o que a ferramenta excluiu".
- Não compare o tamanho do modelo antes e depois: o Power BI libera memória por conta própria. Mostre só o que as colunas ocupavam.
- O backup com `WriteKind.Remove` é recusado inteiro pelas versões anteriores à 2.2.0.

### Coluna que vem da consulta (2.2.1)

Se sair só do modelo, volta ao atualizar. Por isso a consulta ganha, na mesma gravação, uma etapa no fim:
`#"Colunas Removidas (PbiQuality)" = Table.RemoveColumns(<etapa do in>, {"nome na consulta"}, MissingField.Ignore)`.

- `QueryStepEditor` (PowerQuery) põe e tira a etapa no texto; `ColumnStager` (Tom) é o único lugar que grava `Expression` de uma consulta.
  Tirar devolve o texto anterior, e só acontece se a etapa é a que foi posta (`AddedStep.Print`, HMAC com a chave dos backups).
- O nome é o `SourceColumn`, não o nome no modelo.
- `QueryBlock` diz por que uma consulta não pode ganhar a etapa, e a lista e a gravação usam o mesmo. Outra consulta que use esta bloqueia: a
  falha de uma derruba a atualização inteira. Sem nenhuma coluna, o Power BI desliga a carga da tabela: a última sempre fica.
- **Espere depois de gravar** (`ModelWriteFlow.SettleTime`): salvar ou atualizar no mesmo instante perdeu a mudança ou deu erro. Com a espera,
  10 gravações seguidas, atualizadas ou salvas logo depois, deram certo.
- **Alterações não aplicadas no editor** vencem a gravação: a etapa some e a coluna volta. Em PBIP há o arquivo `.pbi/unappliedChanges.json`; num
  `.pbix` não dá para ver, e a confirmação avisa.
- O Power BI só muda fins de linha e espaços do texto gravado. A coluna recriada vai para o fim da tabela.
- Backup: `Steps` guarda nomes e impressões, nunca o texto. Sem `Steps`, o selo é o da 2.2.0; com, é `backup-removals-2`.

## Medida nova e DAX novo, propostos pelo Claude (3.0.0)

Exceção da regra 2 só para propostas: criar uma medida e trocar o DAX de uma por outro com significado diferente. Não passa por `ModelChange`, e a
trava da mesma fórmula do `RunAsync` continua para todo o resto.

- `MeasureWrite` (Tom) é **uma** gravação de **uma** medida: `Edit`, `Created` ou `Deleted`, exatamente um. É também o que vai para o backup.
- `MeasureWriter.Check` só lê. `Write` repete a conferência na mesma conexão e grava num `SaveChanges` só. `MeasureStager` tem o único `Measures.Add` e o
  único `Measures.Remove`. No `Tom`, nenhum método se chama `Restore`, `Update`, `Drop` ou `Synchronize`: a trava os toma pelos do TOM.
- **DAX novo:** o texto atual tem de ser exatamente o `Before`, e a medida, a do mesmo `LineageTag`.
- **Medida nova:** a tabela existe e não é mantida pelo Power BI; o nome está livre em todo o modelo e entre as colunas da tabela, sem diferenciar maiúsculas
  (o TOM em memória aceita nome repetido: a conferência é nossa). Exige nível 1540, o primeiro com `LineageTag`, que é como a ferramenta a reconhece depois.
  Também não é criada a que a ferramenta não conseguiria desfazer: o nome já aparece em algum DAX (`[Custo]` sem a tabela pode ser uma coluna, e a conta mudaria)
  ou como texto, ou o modelo está no nível 1702 ou acima (`ColumnReferenceScanner.UsesOf`).
- **Excluir a que criou:** achada pelo `LineageTag`; nome, tabela, DAX, formato, pasta e descrição como foram gravados, e nenhuma outra propriedade no JSON do
  TOM, fora o que o Power BI põe sozinho (`PBI_*`). Depois, `ColumnReferenceScanner.BlocksOf(Measure)`: todo texto do modelo, perspectivas, traduções e a medida
  padrão. Do nível 1702 em diante nunca exclui (funções DAX que esta versão não lê). Os relatórios da lista são lidos de novo, antes e depois da pergunta.
- `ModelWriteFlow.Proposals`: conferir → perguntar → conferir → backup → gravar. O que é gravado vem de `ApprovedProposal`, que só existe depois de um "sim".
  O parâmetro `last` é de quem chama: o motor ainda aceita o DAX e a proposta ainda é a que está na tela. Em Desfazer e Restaurar, ele recebe o DAX que
  voltaria, que pode citar algo renomeado desde então. Depois de gravado, nada é contado como falha; um erro desconhecido durante a gravação diz que não deu
  para confirmar, e não que nada foi gravado.
- **Textos** (descrição, formato, pasta) vão em grupo, pelo `ModelWriter.Apply` e com backup comum (`WriteKind.Write`), que versões antigas também leem. O que
  mudou no modelo fica de fora, com o motivo; qualquer outro problema, e nenhum é gravado.
- **Backup:** `WriteKind.Proposal` com `Measure`, sempre com selo (`backup-measure`, a mesma `keys/backups.key`), que cobre o arquivo inteiro. As versões até a
  2.3.0 o recusam. O de um Desfazer ou Restaurar diz isso em `TakenBackBy`. Na lista, vem em `BackupList.Measures`, separado dos outros.
- **Desfazer** só mexe no que ainda está como foi gravado. **Restaurar** pode trocar um DAX mais novo, que vai para o backup, mas uma medida criada que alguém
  mudou nunca é excluída, e uma excluída não é criada de novo: a definição fica no backup.

## Perguntar um DAX ao Power BI, sem gravar (3.0.0)

`DaxQuery` é o único que manda DAX ao motor: conexão própria, só `localhost:`, só o banco lido, uma conta e uma conferência por vez no programa, tempo limite do próprio motor e
cancelamento (`Server.CancelCommand`, nunca na thread da tela). Enquanto o Power BI pergunta à pessoa como acessar uma fonte, o motor não conta o tempo nem atende o
cancelamento: por isso a ferramenta também para de esperar sozinha. `DEFINE MEASURE` não muda a versão nem a data do modelo. O texto vai escapado em XML, com `\r` como `&#xD;`.

- **Antes de sair daqui, o DAX passa por `DaxFragment`**, e vai entre parênteses, com quebra de linha antes do último: uma palavra a mais vira erro de sintaxe.
  Isso só vale se o tokenizador lê o DAX como o motor: um comentário `//` só acaba no `\n` (não no `\r`), e um `/* */` pode ter outro dentro.
- **Conferir (`DaxChecker`) define a medida e não pede o valor** (`EVALUATE ROW ( "v", 1 )`): o motor valida o DAX inteiro, não calcula e não vai à fonte.
  Pedir a medida, mesmo filtrando a linha com `FALSE ()`, **vai à fonte em DirectQuery**.
- A exceção é a referência circular, que só aparece quando a medida é pedida, e só se as do meio forem redefinidas na mesma consulta: elas ainda veem o DAX antigo.
  `ModelNames.Between` acha as do meio pelos nomes, e a segunda consulta só acontece quando o DAX volta à própria medida.
- **O tipo do erro sai do código**, igual em qualquer idioma: `C10E` sintaxe; `C13A0002` circular; `C13A0003`, `0004`, `0005`, `002C` e `002D` nome que não
  existe (menos quando a coluna existe e falta um SUM); outros `C10A` e `C13A`, "outro"; o resto, como `C10C0031` (tempo), não diz nada do DAX: `NotChecked`.
  A linha é contada na consulta: descontar as 2 de antes.
- Um erro ao **calcular** chega como `OperationException`, e a mensagem traz o dado. Ela só aparece na janela, em `MeasureComparison.NotCalculated`.
- **Os números (`MeasureValues`)** põem o DAX do modelo, com outro nome, e o novo na mesma consulta. Se falha ou demora demais, tentam só o novo: a proposta pode ser o conserto.
  Na quebra por coluna ficam 50 linhas, primeiro as que mudam. `FORMAT` numa coluna de textos dá erro de tipo: por isso o `ISTEXT`.
- Ler o modelo pelo TOM leva uns 0,3 s com 3.000 medidas; o `DaxChecker` guarda os nomes enquanto `Database.Version` e `LastUpdate` forem os mesmos.

## Armadilhas

- Modelos em DirectQuery/Live connection para datasets do serviço: a porta local pode não existir ou o modelo é remoto. Detecte e informe.
- Nomes com aspas ou colchetes: escape ao montar referências (`'Ta''bela'[Col]]una]`).
- Não guarde a conexão aberta durante a interação com o usuário; reconecte para aplicar.
