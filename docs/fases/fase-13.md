# Fase 13: regras novas (1.7.0)

## Status

- **Etapa da fase:** Concluída (quadro aprovado pelo usuário em 24/12/2026)
- **Em andamento agora:** nada; a 1.7.0 está instalada e foi vista pelo botão do Power BI
- **Próximo passo:** tag `v1.7.0` ⛳; conferir os limites da USO006 e da MOD011 quando houver um relatório grande; depois, planejar a fase 14

## Objetivo

Apontar três desperdícios que hoje passam em silêncio (coluna calculada que só é somada, medidas repetidas e página pesada), sem mexer na nota,
e parar de acusar o que não é problema em modelos com medidas implícitas desencorajadas.

## Escopo

**Dentro:**
- Três regras novas, todas como **Melhoria** (não descontam da nota nem entram no histórico).
- MOD004 e MOD007 deixam de valer com "Desencorajar medidas implícitas" ligado.
- Nome do tipo de visual em português em todas as telas e no HTML.
- Dois consertos de tela: o destaque errado do menu (D21 da 1.6.1) e a lista baixa com dois avisos de gravação.

**Fora (e por quê):**
- **Medida longa** (estava no roteiro): é questão de estilo e acusa muito caso legítimo (SVG, `SWITCH` de seleção, cálculo financeiro).
  Também é a única que obriga a formatar todas as medidas em cada leitura. Volta se o usuário quiser, com limite de 80 linhas.
- **Data com hora e muitos valores distintos** (MOD005): a ferramenta ainda não lê a quantidade de valores distintos. Pede uma consulta
  nova ao motor; fica no roteiro.
- **Coluna de valor sem formato** (DOC007, estava no quadro): a prova no Power BI mostrou que a coluna decimal sem formato já aparece como
  `1.234.567,89`, tanto a calculada quanto a de dados. A regra acusaria o que não é problema.
- Trocar a coluna calculada por medida ou juntar medidas pela ferramenta: a regra 2 não permite, e continua assim.

## As regras

| Id | Regra | Dispara | Não dispara |
|---|---|---|---|
| MOD011 | Coluna calculada que poderia ser medida | numérica, conta só com colunas da própria linha, usada só como `SUM ( T[c] )` inteiro em medidas, em tabela com **1 milhão de linhas** ou mais | usada em visual, filtro, relacionamento, hierarquia, ordenação, RLS, outra coluna ou outra função; função fora da lista permitida (aritmética, `IF`, `DIVIDE`, `ROUND`, `COALESCE`…); algum relatório não lido; tamanhos desconhecidos |
| DAX011 | Medidas com o mesmo DAX | a fórmula **inteira** igual, sem contar espaços, comentários e maiúsculas de funções; um achado por grupo | formato, KPI ou linhas de detalhe diferentes; medida que só repete outra; constante e `BLANK()`; coluna sem tabela; medida com erro; item de cálculo |
| USO006 | Visuais demais na página | mais de **15** visuais com campos | texto, imagem, forma e botão; visual oculto; página oculta ou de dica |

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
| CA1 | Cada regra tem caso que dispara, que não dispara e que poderia enganar, um para cada item de "não dispara" | testes | passou |
| CA2 | A nota e o histórico de um modelo sem a opção de medidas implícitas são iguais aos da 1.6.1 | teste | passou, depois do D9 |
| CA3 | Com a opção ligada, MOD004 e MOD007 não se aplicam, e a leitura anterior não vira "resolvido" | teste e cópia com a opção ligada | passou |
| CA4 | MOD011 aparece numa tabela de 2 milhões de linhas, some quando a coluna entra num visual, e não aparece antes de os tamanhos chegarem | cópia de teste grande | passou |
| CA5 | A chegada dos tamanhos não troca a regra selecionada, não pisca a página e não grava uma leitura nova | teste e captura | passou nos testes; "não pisca" não foi visto em tela |
| CA6 | DAX011 mostra um grupo por linha, o DAX em comum e onde cada medida aparece; ignorado, volta quando entra outra medida | teste e captura | passou |
| CA7 | USO006 conta igual nos três formatos (.pbix legado, .pbix com PBIR e PBIP) | teste com arquivos dos três | passou; no .pbix legado real, página de dica e visual oculto ficam de fora; página oculta não testada |
| CA8 | (saiu com a T6) | — | — |
| CA9 | Nenhuma tela nem o HTML mostra o tipo técnico de um visual do Power BI | teste e captura | passou |
| CA10 | Cada regra com limite diz que o número é uma referência, uma vez, no app e no HTML | captura | passou |
| CA11 | Restaurar e planilha abertos por "Colunas e tabelas" mantêm o destaque do menu | captura das duas origens | passou |
| CA12 | Em 960x640, com 2 gravações, a lista mostra pelo menos 4 linhas | captura | passou no limite: a 4ª linha com o nome inteiro |
| CA13 | Os achados das três regras num relatório maior são revistos um a um com o usuário ⛳ | validação | parcial: relatório pequeno, sem nenhum achado das regras novas; o usuário aceitou instalar com os limites atuais |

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
| V0 | Provar: chaves de oculto e de dica no .pbix legado; filho de grupo oculto; botão com campo; coluna decimal sem formato no visual; nomes dos visuais na tela do Power BI | nada no produto; skill `pbi-report-layout` | — | esteira | Concluída | |
| T1 | Opção "Desencorajar medidas implícitas" no retrato; MOD004 e MOD007 | `ModelSnapshot`, `TomSnapshotMapper`, `ModelRules`, `RulePopulation`, `QualityScore` | — | esteira | Integrada | 774f40d |
| T2 | Nomes dos visuais em português | `ReportLayout/VisualTypes.cs` (novo), `LayoutParsers` | V0 | esteira | Integrada | c0b545b |
| T3 | Medidas com o mesmo DAX, com o painel do grupo e o HTML | `Rules/DuplicateMeasures.cs` (novo), `RulesPage`, `RulesViewModel`, `HtmlReportWriter` | T1 | esteira | Integrada | c0b545b |
| T4 | Visuais demais na página | `ReportUsage`, `LayoutParsers`, `Rules/CrowdedPage.cs` (novo), `RulesPage`, `HtmlReportWriter` | V0, T2, T3 | esteira | Integrada | 957bd38 |
| T5 | Coluna calculada que poderia ser medida, com a rodada dos tamanhos | `RuleEngine`, `Rules/CalculatedColumnAsMeasure.cs` (novo), `RulesViewModel`, `ModelViewModel` | T3 | esteira | Integrada | 957bd38 |
| T6 | Coluna de valor sem formato e o filtro "Sem formato" | `Rules/ColumnWithoutFormat.cs` (novo), `StructureViewModel`, `StructurePage` | V0, T5 | esteira | **Cancelada pelo V0** | |
| T7 | Destaque do menu e um aviso aberto por vez | `MainWindow.xaml.cs`, `WritePageViewModel`, `WriteStatus.xaml` | — | esteira | Integrada | 957bd38 |
| T8 | Versão 1.7.0, `CHANGELOG`, README, skills e roteiro | documentos | todas | esteira | Integrada | 957bd38 |

`RuleCatalog`, `RulePopulation`, `RuleTests` e a skill `dax-quality-rules` recebem linhas de quase todas as tarefas: entram uma por vez.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T5 | dev-senior | IMPORTANTE | Ignorar um achado enquanto as regras rodavam com os tamanhos trazia de volta o resultado antigo, sem a MOD011 | Corrigido, com teste |
| D2 | T5 | dev-senior | IMPORTANTE | MOD011 aparecia mesmo com coluna escondida de um papel (OLS): a medida daria erro ou mostraria o total a quem não vê | Corrigido, com teste |
| D3 | T5 | dev-senior | MENOR | MOD011 com coluna de número inteiro que arredonda cada linha, e com `EXCEPT` e parentes sobre a tabela inteira | Corrigido, com teste |
| D4 | T7 | captura | IMPORTANTE | O segundo aviso, recolhido, ocupava a altura de um aviso: a lista não ganhava nada em 960x640 | Corrigido: "Mais 1" fica na linha do aviso; a dica do cartão, que repetia o painel ao lado, saiu; 4 linhas à vista, a quarta com o nome inteiro |
| D5 | T5 | qa-tester | MENOR | Na primeira leitura de um arquivo, a chegada tardia dos tamanhos comparava a leitura com ela mesma | Corrigido, com teste |
| D6 | T4 | qa-tester | MENOR | Página ignorada aparecia sem o relatório, e era dada como resolvida quando o relatório dela saía da lista | Corrigido, com teste |
| D7 | T5 | qa-tester | MENOR | O texto dizia que toda coluna calculada arredonda; só a de número decimal fixo arredonda cada linha | Corrigido |
| D9 | T1 | qa-tester | IMPORTANTE | Num modelo sem a opção de medidas implícitas, a primeira leitura da 1.7.0 dizia que o cálculo mudou e não comparava com a da 1.6.1 (CA2) | Corrigido, com teste |
| D10 | T5 | qa-tester | MENOR | Um teste dos tamanhos falhava às vezes (1 em 12): não esperava a rodada das regras | Corrigido no teste |
| D8 | T4 | qa-tester | Pendência | Página oculta num .pbix legado real: não há um arquivo assim para conferir (página de dica e visual oculto: conferidos) | Fica para quando houver um |

## Validação no modelo real

Nenhuma regra desta fase grava no modelo. Em 24/12/2026, só leitura:

- **`projeto.pbix` do usuário (formato legado, 2 páginas, maior tabela com 49 linhas):** nota 91, 30 regras avaliadas, nenhuma falha. Home tem 9 visuais
  com campos, igual ao arquivo; a página de dica, um gráfico oculto e os botões ficaram de fora. As três regras novas não apontaram nada, e está certo.
- **Limites (15 visuais, 1 milhão de linhas):** não conferidos num relatório grande. São sugestões e não descontam da nota.
- **Versão instalada:** aberta pelo botão do Power BI, mesma nota.

### Provas (V0, 24/12/2026, cópia `artifacts/v16`)

- **Opção de medidas implícitas:** `discourageImplicitMeasures` no TMDL é lida pelo motor (TOM) como `true`.
- **Coluna decimal sem formato:** a tabela do relatório mostrou `1.234.567,89` (coluna de dados) e `12.407.407,29` (calculada).
- **Nomes dos visuais:** lidos no painel Visualizações do Power BI Desktop em português. Os avisos do Desktop ("será desativado") não entram no nome.
- **Não provado:** a chave de página oculta no .pbix legado. A pesquisa na internet não confirmou. As de página de dica (`type: 1`) e de visual oculto (`display.mode: hidden`) foram vistas num arquivo real.
