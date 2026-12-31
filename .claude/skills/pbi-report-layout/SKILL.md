---
name: pbi-report-layout
description: Formatos do layout de relatório do Power BI (.pbix legado, PBIR e PBIP) e como extrair as tabelas, colunas e medidas usadas por visuais, filtros e indicadores. Use ao mexer em src/PbiQuality.ReportLayout, ao detectar objetos não usados em visuais ou ao descobrir qual arquivo está aberto no Desktop.
---

# Layout do relatório

A conexão de ferramenta externa só enxerga o **modelo**. Os visuais vêm do arquivo do relatório.

## 1. Descobrir o arquivo aberto

Já implementado em `PbiQuality.Tom.PowerBiInstanceFinder` (usado quando o exe roda sem argumentos):
WMI `Win32_Process` → `msmdsrv.exe` (`-s "<workspace>\Data"`, porta em `msmdsrv.port.txt`, UTF-16) → processo pai
`PBIDesktop.exe` → linha de comando (caminho do arquivo, quando aberto por duplo clique) e título da janela
(versões recentes mostram só o nome do arquivo, sem " - Power BI Desktop"). Use `PowerBiInstance.FilePath` quando existir.

Ordem de tentativa:

1. Linha de comando do processo `PBIDesktop.exe` (WMI `Win32_Process.CommandLine`): contém o caminho quando o arquivo foi aberto por duplo clique.
2. Processo pai do `msmdsrv.exe` que escuta na porta recebida → seu `PBIDesktop.exe` → linha de comando.
3. Título da janela (`<nome> - Power BI Desktop`) só dá o nome; procurar nos arquivos recentes não é confiável.
4. Se nada funcionar: pedir ao usuário para escolher o .pbix ou a pasta .pbip (diálogo de arquivo / argumento `--report`).

Sempre mostre no relatório **qual arquivo foi lido** e avise se o Desktop tem alterações não salvas (o arquivo pode estar desatualizado).
Abra o .pbix com `FileShare.ReadWrite`: o Desktop mantém o arquivo aberto.

### Vários relatórios

O arquivo aberto entra sozinho; o usuário acrescenta outros em Não usados (`ReportsViewModel`).

- `ReportService.ResolveAsync` reduz `.pbip`, `definition.pbir`, pasta `.Report` e pasta do projeto ao mesmo caminho e recusa um PBIP cujo
  `definition.pbir` (`byPath`) aponta para outra pasta de modelo. Um .pbix não diz qual modelo usa: só há o aviso
  `UsageAnalysis.LooksForeign` (menos da metade dos campos existe, com 5 campos ou mais).
- A lista fica em `%LOCALAPPDATA%\PbiQuality\report-lists`, um arquivo por arquivo do Power BI (`ReportListStore`). A pasta
  `reports`, ao lado, é dos relatórios HTML. Sem caminho conhecido, ou sem poder gravar, a lista vale só na sessão.
- Falha de leitura vira `ReportFileException`, em português e sem o caminho; nunca mostre a mensagem do Windows ou do .NET.
- No máximo 2 leituras por vez; vale sempre o último pedido, e a página trocada cancela as leituras dela.

## 2. Formatos

| Formato | Onde está |
|---|---|
| .pbix legado | zip, entrada `Report/Layout`, JSON em **UTF-16 LE** |
| .pbix com PBIR | zip, pasta `Report/definition/...` (mesma estrutura do PBIP) |
| PBIP + PBIR | `<Nome>.Report/definition/report.json`, `pages/<id>/page.json`, `pages/<id>/visuals/<id>/visual.json` |
| PBIP legado | `<Nome>.Report/report.json` (mesmo conteúdo do `Layout`, em UTF-8) |

### Layout legado

- `sections[]` = páginas; `sections[].visualContainers[]` = visuais.
- `config`, `filters`, `query`, `dataTransforms` são **strings JSON dentro do JSON**: faça parse duas vezes.
- Campos usados: `config.singleVisual.prototypeQuery` (`From[]` mapeia alias → `Entity`; `Select[]` usa `SourceRef.Source` = alias),
  `config.singleVisual.projections`, `objects` (formatação condicional pode referenciar medidas), `vcObjects`.
- Filtros: `filters` no nível do relatório (raiz), da página (`sections[].filters`) e do visual.
- Indicadores (`config.bookmarks`), `config.singleVisual.objects` de botões e drillthrough (`sections[].config` com `filters` de drillthrough).

### PBIR

- `visual.json`: `visual.query.queryState.<papel>.projections[].field`, `visual.objects`, `filterConfig.filters[].field`.
- `page.json`: `filterConfig`; `report.json`: `filterConfig`.
- `bookmarks/*.bookmark.json`.
- Oculto e dica (`PageInfo`): PBIR usa `type: "Tooltip"` na página e `isHidden: true` no visual ou no grupo (`parentGroupName`), conferidos em arquivo real; `visibility: "HiddenInViewMode"` na página é o nome documentado, ainda **não visto** num arquivo real. No legado, `visibility`/`type` diferentes de 0 no `config` da página e `display.mode: "hidden"` no `singleVisual` **não foram conferidos** num arquivo real; sem essas chaves, conta como visível.
- `reportExtensions.json` (opcional): medidas criadas no próprio relatório, `entities[].measures[]` com `name` e `expression` (esquema público `definition/reportExtension/1.0.0`). No legado, `config.modelExtensions[]` com a mesma forma (ainda sem amostra real). Um visual que usa uma delas não está quebrado (USO005), e o que a DAX delas cita conta como usado no relatório. Se elas não puderem ser lidas (`ReportUsage.MeasuresUnreadable`), nenhuma medida ausente é acusada na USO005.

### JSON que só falha depois de aberto

O `JsonNode.Parse` aceita uma chave repetida no mesmo objeto e um emoji cortado num texto (`\ud83d` sozinho), e só dá erro quando o objeto ou o texto é pedido. Leia sempre com `FieldWalker.TryParse`, que abre tudo na hora e devolve `null`: o arquivo inteiro (visual, página, indicador) conta em `UnreadableParts`. No legado, os visuais são textos dentro do layout: abra o layout com `includeInside: false` e cada texto à parte, para um visual ruim não derrubar os outros.

## 3. Referências de campo

Formas a reconhecer (em qualquer profundidade, recursivamente):

```json
{"Column":  {"Expression": {"SourceRef": {"Entity": "Sales"}}, "Property": "Amount"}}
{"Measure": {"Expression": {"SourceRef": {"Entity": "Sales"}}, "Property": "Total Sales"}}
{"Aggregation": {"Expression": {"Column": {...}}, "Function": 0}}
{"HierarchyLevel": {"Expression": {"Hierarchy": {"Expression": {"SourceRef": {"Entity": "Date"}}, "Hierarchy": "Calendar"}}, "Level": "Year"}}
```

- No legado, `SourceRef` pode ter `Source` (alias) em vez de `Entity`: resolva pelo `From[]`.
- `Entity` é o nome da tabela; medidas podem estar "hospedadas" em qualquer tabela: resolva pelo nome da medida no retrato.
- Use um caminhador genérico de JSON que procura essas chaves, em vez de mapear cada tipo de visual. Visuais personalizados seguem o mesmo padrão.

- `PropertyVariationSource` (hierarquia automática de data sobre uma coluna) conta como uso da coluna.
- Alias desconhecido é ignorado (nunca adivinhar a tabela).

## 4. Implementação e saída

- `FieldWalker`: caminhador genérico; abre strings JSON aninhadas (`config`, `query`, `filters`, `dataTransforms`), mantém a pilha de `From[]`.
- `LegacyLayoutParser` e `PbirParser` devolvem usos com local; `ReportReader.ReadPbix(stream)` e `ReadPbipFolder(arquivos)` escolhem o formato. A E/S (abrir o .pbix com `FileShare.ReadWrite | Delete`, achar a pasta do relatório pelo `artifacts[].report.path` do .pbip, com a pasta irmã `<Nome>.Report` como alternativa) fica no `ReportService` da App. A pasta `.pbi` (configurações locais e cache, regravadas ao abrir) não entra na leitura nem no "salvo em".
- Saída: `ReportUsage(Path, Format, SavedAt, Uses)`, cada `FieldUse` com `FieldRef` e `UsageLocation` (visual, filtro do visual/página/relatório, indicador) e `Describe()` em pt-BR.
- A decisão de "não usado" é do `UsageAnalyzer` (`PbiQuality.Analysis/Usage`), que cruza os usos de todos os relatórios lidos (e os que falharam, `ReportFailure`) com o retrato do modelo.
- **Retrato para comparar versões** (`ReportUsage.Snapshot`, só quando se passa um `Fingerprint`): `SnapshotParser` lê páginas, visuais, filtros e indicadores
  dos dois formatos. Valor de filtro, formatação e ordenação viram impressão (HMAC), nunca texto; os campos que elas citam ficam à parte, para o
  renome não parecer mudança. `CanonicalJson` tira a ordem das chaves e os nomes que o Power BI gera (`queryRef`, apelido de `From[]`).
- **Campo novo na comparação de versões:** suba `VersionManifest.CurrentFormat` e ponha o campo em `NotCompared` quando um dos lados for de formato menor.
  Sem isso, tudo o que está numa versão antiga aparece como alterado.
- Salvar no Desktop sem mudar nada só altera `.pbi/localSettings.json`; trocar de página só altera `activePageName` (testado em 28/12/2026).
- Testes em `tests/PbiQuality.Tests/ReportLayout` com layouts montados no próprio teste (legado, PBIR, zip UTF-16, PBIP), sem dados reais.
