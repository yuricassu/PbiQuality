# Fase 13: regras novas (1.7.0)

## Status

- **Etapa da fase:** Tarefas em andamento (quadro aprovado pelo usuário em 24/12/2026)
- **Em andamento agora:** V0 (T1 em testes)
- **Próximo passo:** T2 e T3

## Objetivo

Apontar quatro desperdícios que hoje passam em silêncio (coluna calculada que só é somada, medidas repetidas, página pesada e coluna
de valor sem formato), sem mexer na nota, e parar de acusar o que não é problema em modelos com medidas implícitas desencorajadas.

## Escopo

**Dentro:**
- Quatro regras novas, todas como **Melhoria** (não descontam da nota nem entram no histórico).
- MOD004 e MOD007 deixam de valer com "Desencorajar medidas implícitas" ligado.
- Nome do tipo de visual em português em todas as telas e no HTML.
- Dois consertos de tela: o destaque errado do menu (D21 da 1.6.1) e a lista baixa com dois avisos de gravação.

**Fora (e por quê):**
- **Medida longa** (estava no roteiro): é questão de estilo e acusa muito caso legítimo (SVG, `SWITCH` de seleção, cálculo financeiro).
  Também é a única que obriga a formatar todas as medidas em cada leitura. Volta se o usuário quiser, com limite de 80 linhas.
- **Data com hora e muitos valores distintos** (MOD005): a ferramenta ainda não lê a quantidade de valores distintos. Pede uma consulta
  nova ao motor; fica no roteiro.
- Trocar a coluna calculada por medida ou juntar medidas pela ferramenta: a regra 2 não permite, e continua assim.

## As regras

| Id | Regra | Dispara | Não dispara |
|---|---|---|---|
| MOD011 | Coluna calculada que poderia ser medida | numérica, conta só com colunas da própria linha, usada só como `SUM ( T[c] )` inteiro em medidas, em tabela com **1 milhão de linhas** ou mais | usada em visual, filtro, relacionamento, hierarquia, ordenação, RLS, outra coluna ou outra função; função fora da lista permitida (aritmética, `IF`, `DIVIDE`, `ROUND`, `COALESCE`…); algum relatório não lido; tamanhos desconhecidos |
| DAX011 | Medidas com o mesmo DAX | a fórmula **inteira** igual, sem contar espaços, comentários e maiúsculas de funções; um achado por grupo | formato, KPI ou linhas de detalhe diferentes; medida que só repete outra; constante e `BLANK()`; coluna sem tabela; medida com erro; item de cálculo |
| USO006 | Visuais demais na página | mais de **15** visuais com campos | texto, imagem, forma e botão; visual oculto; página oculta ou de dica |
| DOC007 | Coluna de valor sem formato | coluna decimal visível, sem formato, que um visual mostra | inteiro (ano, código), chave, parte de data, oculta; relatório não lido |

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Limite da coluna calculada em 1 milhão de linhas, não 100 mil | abaixo disso a economia é pequena | analytics-engineer |
| MOD011 só com `SUM`, sem `AVERAGE`, `MIN` e `MAX` | é o caso seguro; na dúvida, não dispara | roteiro, contra o parecer do analytics-engineer |
| O texto da MOD011 não promete o mesmo resultado nem economia: pede para comparar o total antes de apagar a coluna | o tipo da coluna pode arredondar cada linha, e a consulta pode ficar mais lenta | orquestrador |
| DAX011 compara a medida inteira, e o formato faz parte da comparação | a DAX006, cortada, olhava trechos e errava muito | analytics-engineer, dev-senior |
| A MOD011 roda de novo quando os tamanhos chegam (`NeedsStorage`) | os tamanhos chegam depois das regras | dev-senior |
| MOD004 e MOD007: "não se aplica", com `Revision` 2 e `ScoreRules.Version` 4 | a opção já impede a soma; grupo de cálculo exige a opção ligada | os três |
| O alvo da USO006 é a página, sempre com o nome do arquivo do relatório | a chave não muda quando entra outro relatório | dev-senior |
| O limite aparece uma vez no painel, como referência | o maior risco é o número parecer uma verdade | designer-ui |
| Um aviso de gravação aberto por vez; os outros ficam recolhidos | devolve altura à lista em 960x640 | designer-ui |

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Cada regra tem caso que dispara, que não dispara e que poderia enganar, um para cada item de "não dispara" | testes | pendente |
| CA2 | A nota e o histórico de um modelo sem a opção de medidas implícitas são iguais aos da 1.6.1 | teste | pendente |
| CA3 | Com a opção ligada, MOD004 e MOD007 não se aplicam, e a leitura anterior não vira "resolvido" | teste e cópia com a opção ligada | pendente |
| CA4 | MOD011 aparece numa tabela de 2 milhões de linhas, some quando a coluna entra num visual, e não aparece antes de os tamanhos chegarem | cópia de teste grande | pendente |
| CA5 | A chegada dos tamanhos não troca a regra selecionada, não pisca a página e não grava uma leitura nova | teste e captura | pendente |
| CA6 | DAX011 mostra um grupo por linha, o DAX em comum e onde cada medida aparece; ignorado, volta quando entra outra medida | teste e captura | pendente |
| CA7 | USO006 conta igual nos três formatos (.pbix legado, .pbix com PBIR e PBIP) | teste com arquivos dos três | pendente |
| CA8 | DOC007 abre "Colunas e tabelas" já filtrada em "Sem formato" | captura | pendente |
| CA9 | Nenhuma tela nem o HTML mostra o tipo técnico de um visual do Power BI | teste e captura | pendente |
| CA10 | Cada regra com limite diz que o número é uma referência, uma vez, no app e no HTML | captura | pendente |
| CA11 | Restaurar e planilha abertos por "Colunas e tabelas" mantêm o destaque do menu | captura das duas origens | pendente |
| CA12 | Em 960x640, com 2 gravações, a lista mostra pelo menos 4 linhas | captura | pendente |
| CA13 | Os achados das quatro regras num relatório maior são revistos um a um com o usuário ⛳ | validação | pendente |

## Riscos

- **Limites sem prova.** Nas cópias de teste há no máximo 12 visuais por página e 1 coluna calculada. 1 milhão e 15 são julgamento, apoiado
  em orientações gerais; o CA13 é o que confirma ou muda.
- **Falso positivo do DAX igual.** É o motivo do corte da DAX006; cada exclusão tem teste próprio.
- **Rodada a mais das regras** quando os tamanhos chegam (CA5).
- **.pbix legado:** os nomes das chaves de página e visual ocultos não foram vistos. Se o V0 não achar, o que não der para saber não conta.
- **Página renomeada** perde o "ignorado": ela não tem identificador no achado.

## Quadro de tarefas

| Id | Tarefa | Arquivos / área | Depende de | Modo | Etapa | Commit |
|---|---|---|---|---|---|---|
| V0 | Provar: chaves de oculto e de dica no .pbix legado; filho de grupo oculto; botão com campo; coluna decimal sem formato no visual; nomes dos visuais na tela do Power BI | nada no produto; skill `pbi-report-layout` | — | esteira | Desenvolvimento | |
| T1 | Opção "Desencorajar medidas implícitas" no retrato; MOD004 e MOD007 | `ModelSnapshot`, `TomSnapshotMapper`, `ModelRules`, `RulePopulation`, `QualityScore` | — | esteira | Testes | |
| T2 | Nomes dos visuais em português | `ReportLayout/VisualTypes.cs` (novo), `LayoutParsers` | V0 | esteira | Pendente | |
| T3 | Medidas com o mesmo DAX, com o painel do grupo e o HTML | `Rules/DuplicateMeasures.cs` (novo), `RulesPage`, `RulesViewModel`, `HtmlReportWriter` | T1 | esteira | Pendente | |
| T4 | Visuais demais na página | `ReportUsage`, `LayoutParsers`, `Rules/CrowdedPage.cs` (novo), `RulesPage`, `HtmlReportWriter` | V0, T2, T3 | esteira | Pendente | |
| T5 | Coluna calculada que poderia ser medida, com a rodada dos tamanhos | `RuleEngine`, `Rules/CalculatedColumnAsMeasure.cs` (novo), `RulesViewModel`, `ModelViewModel` | T3 | esteira | Pendente | |
| T6 | Coluna de valor sem formato e o filtro "Sem formato" | `Rules/ColumnWithoutFormat.cs` (novo), `StructureViewModel`, `StructurePage` | V0, T5 | esteira | Pendente | |
| T7 | Destaque do menu e um aviso aberto por vez | `MainWindow.xaml.cs`, `WritePageViewModel`, `App.xaml` | — | esteira | Pendente | |
| T8 | Versão 1.7.0, `CHANGELOG`, README, skills e roteiro | documentos | todas | esteira | Pendente | |

`RuleCatalog`, `RulePopulation`, `RuleTests` e a skill `dax-quality-rules` recebem linhas de quase todas as tarefas: entram uma por vez.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|

## Validação no modelo real

Pendente. Nenhuma gravação é necessária nas regras; só a DOC007 leva a uma página que grava, já validada na 1.6.1.
