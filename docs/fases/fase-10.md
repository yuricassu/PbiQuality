# Fase 10: limpar com segurança (1.4.0)

## Status

- **Etapa da fase:** Concluída em 21/12/2026 (quadro aprovado pelo usuário em 21/12/2026)
- **Em andamento agora:** nada
- **Próximo passo:** fase 11 (veja `roteiro.md`)

## Objetivo

"Não usado" passa a valer para todos os relatórios que o usuário listar, e a lista mostra quanto cada tabela e coluna ocupa.
Com isso dá para decidir o que limpar primeiro, sem confundir "não usado aqui" com "não usado em lugar nenhum".

## Escopo

**Dentro:**
- Lista de relatórios lidos, guardada por arquivo, com adicionar e remover.
- Tamanho de tabelas e colunas em Não usados e em Tabelas.
- Ícone do programa: barra de tarefas, janela, executável e botão do Power BI, tudo do mesmo desenho.
- Dois ajustes do filtro "Novos" em Regras.

**Fora (e por quê):**
- Excluir: é a fase 16 e muda uma regra inviolável.
- Procurar relatórios sozinho, no computador ou no serviço: o serviço exige rede (regra 1), e adivinhar traz relatório errado.
- "Economia estimada" e total de MB não usados: soma tabela e coluna duas vezes e soa como promessa.
- Tamanhos na Visão geral, na nota, no HTML e no histórico: mudam a cada atualização de dados e não medem qualidade.
- Matriz de objeto por relatório e filtro "usado só em 1 relatório": ficam para depois, se fizerem falta.

## Prova dos tamanhos (V0, 21/12/2026)

Feita na cópia de teste aberta no Power BI Desktop, só com consultas.
- `Server.ExecuteReader`, da biblioteca que já usamos, responde a `DISCOVER_STORAGE_TABLE_COLUMNS`,
  `DISCOVER_STORAGE_TABLE_COLUMN_SEGMENTS` e `DISCOVER_STORAGE_TABLES` em menos de 20 ms. **Não precisa de pacote novo.**
- A consulta vai dentro de `<Statement xmlns="urn:schemas-microsoft-com:xml-analysis">`.
- `DIMENSION_NAME` e `ATTRIBUTE_NAME` trazem os nomes atuais, mesmo depois de renomear (`medidas` aparece como `Tabela (1109)` só no `TABLE_ID`).
- Tabelas internas começam com `H$` (hierarquias da coluna) e `R$` (relacionamentos); a coluna `RowNumber-…` é interna.
- Uma coluna de texto quase vazia já ocupa cerca de 17 KB de dicionário: número exato para coluna pequena engana.
- **Falta provar:** modelo grande, DirectQuery e a comparação com uma ferramenta de referência. A maior tabela da cópia tem 49 linhas.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| O relatório do arquivo aberto entra sozinho na lista e pode ser removido | É o caso comum; no modelo separado, o arquivo aberto pode não ter visuais | analytics-engineer, dev-senior |
| Relatório que não pôde ser lido fica na lista, com o motivo. Enquanto houver um, USO001 a USO003 não são avaliadas e Uso sai da nota; a lista aparece com "pode estar incompleta" | O que só ele usa apareceria como sem uso. Deixar Uso na nota só com a USO005 daria 100 sem ter avaliado quase nada | analytics-engineer, dev-senior |
| Mudar a lista nunca gera "resolvido" nem "novo" nas regras de uso | Não foi o modelo que mudou | os dois |
| O histórico guarda o conjunto de relatórios no campo que já existe; com um só, o valor é igual ao da 1.3.0 | As leituras já guardadas continuam comparáveis | dev-senior |
| USO005: um achado por campo, com os relatórios no detalhe | Um achado por relatório quebraria os ignorados e o "Novos" de hoje | dev-senior (o analytics-engineer sugeriu um por relatório) |
| Visual quebrado em qualquer relatório da lista limita a nota a 74, como hoje, e o texto diz qual relatório | É um problema real; o usuário pode tirar o relatório da lista | analytics-engineer |
| PBIP que aponta para outra pasta de modelo é recusado. Se menos da metade dos campos existe no modelo, só avisa | No primeiro caso há certeza; no segundo, pode ser um relatório antigo | orquestrador, juntando os dois pareceres |
| Faixa recolhível "Relatórios lidos (3)", com os nomes sempre visíveis, no lugar de "Trocar arquivo" | Diálogo esconde a lista; flyout fecha ao abrir o seletor de arquivo | designer-ui |
| Colunas da lista: Objeto (tabela, tipo e situação na segunda linha) e Tamanho | Cabe em 960 de largura sem rolagem horizontal | designer-ui |
| Tamanho = dados + dicionário + hierarquias; na tabela, a soma das colunas e dos relacionamentos | É o critério das ferramentas de referência | analytics-engineer |
| Uma casa decimal, em MB ou GB; abaixo disso, "< 0,1 MB". Texto: "na memória do Power BI Desktop" | O V0 mostrou o piso de 17 KB; não é o tamanho do arquivo | orquestrador, a partir do V0 |
| Os tamanhos chegam depois, em paralelo, com limite de 30 s; se falharem, a página funciona sem eles | Não atrasam a leitura | dev-senior |
| Com tamanhos, a ordem padrão é o maior primeiro, com as medidas no fim | É a pergunta da tela | designer-ui |
| Ícone amarelo com visto preto e contorno âmbar | O amarelo some na barra de tarefas clara | designer-ui |
| Tudo na esteira, sem sessão paralela | As tarefas são pequenas e a lista de relatórios concentra os arquivos comuns | orquestrador |

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Coluna usada só no relatório B some de Não usados ao adicionar B e volta ao removê-lo | teste automático e tela | aprovado, com dois relatórios PBIP no mesmo modelo de teste |
| CA2 | Adicionar ou remover relatório: nenhum "resolvido" e nenhum "novo" de USO001 a USO003, e a tela diz que a lista mudou | teste automático e tela | aprovado |
| CA3 | Relatório ilegível ou ausente fica na lista com o motivo; Uso sai da nota; aviso no app e no HTML | teste automático e tela | aprovado |
| CA4 | O mesmo relatório pelo `.pbip`, pela pasta `.Report` ou pela pasta do projeto conta uma vez | teste automático | aprovado |
| CA5 | PBIP ligado a outra pasta de modelo é recusado, com o motivo | teste automático e tela | aprovado |
| CA6 | USO005 nomeia os relatórios; medida própria de um relatório não desculpa campo ausente em outro | teste automático | aprovado |
| CA7 | A lista de relatórios volta ao reabrir o arquivo; sem caminho conhecido, vale só na sessão, com aviso | teste automático e tela | aprovado |
| CA8 | Com um só relatório, nota, achados e histórico iguais aos da 1.3.0 | teste automático e cópia de teste | aprovado |
| CA9 | Tamanhos batem com uma ferramenta de referência, com até 2% de diferença, num modelo grande | usuário, no modelo real | aprovado num modelo de teste de 158 MB: 0% contra o cálculo do VertiPaq Analyzer refeito em DAX (mesma fonte: confere a soma) e 3% contra a memória devolvida pelo motor; não comparado com o DAX Studio |
| CA10 | DirectQuery: "não se aplica"; tabela sem dados: "sem dados carregados"; medida: "—"; falha não impede a leitura | teste automático | aprovado, também num modelo misto (DirectQuery sem servidor) aberto no Power BI Desktop |
| CA11 | Adicionar e remover enquanto lê, trocar de modelo ou ler de novo: vale sempre o último pedido | teste automático | aprovado |
| CA12 | O HTML lista os relatórios lidos só pelo nome, nunca pelo caminho | teste automático | aprovado |
| CA13 | Nenhum texto diz "pode apagar", "seguro", "liberar" ou "economiza" | busca no código | aprovado: nenhuma ocorrência |
| CA14 | Não usados em 960x640 e 1200x780, nos dois temas: sem rolagem horizontal, com faixa, total e filtros visíveis | capturas | aprovado |
| CA15 | Ícone na barra de tarefas, na janela, no Alt+Tab e no executável, legível a 16 px nos dois temas | capturas | aprovado; Alt+Tab não capturado |
| CA16 | "Novos" na primeira linha dos filtros a 1200x780; com ele ligado, a lista se chama "Objetos novos" | captura e teste | aprovado |
| CA17 | Adicionar, remover e ordenar só com o teclado; o foco não se perde e o Narrador ouve o resultado uma vez | qa-tester | foco e textos aprovados; falta ouvir com o Narrador |

## Riscos

- **Relatório esquecido na lista.** Os nomes ficam sempre à vista e o texto é sempre "nestes relatórios". Relatórios publicados,
  Analisar no Excel e modelos compostos continuam invisíveis para a ferramenta, e a tela diz isso.
- **Relatório de outro modelo** com nomes iguais esconde o que não é usado. Erra para o lado seguro, e há o aviso.
- **Tamanhos incompletos**, se o Desktop não tiver carregado tudo na memória. Conferir no CA9.
- **Muitos relatórios grandes:** no máximo duas leituras ao mesmo tempo; remover não lê nada de novo.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada.

| Id | Tarefa | Arquivos / área | Depende de | Modo | Etapa | Commit |
|---|---|---|---|---|---|---|
| T0 | Vários relatórios na análise e nas regras | `ReportUsage.cs`, `UsageAnalyzer.cs`, `RuleEngine.cs`, `DocUsageRules.cs`, `RulePopulation.cs`, `ScoreCalculator.cs`, montagem do relatório | — | esteira | Integrada | 056ee1f |
| T1 | Leitura dos tamanhos | novos: `StorageReader.cs` (Tom), `Storage.cs` (Core), `StorageService.cs` (App) | — | esteira | Integrada | 81078b1 |
| T2 | Ícone e ajustes do "Novos" | `.ico`, `PbiQuality.App.csproj`, `MainWindow.xaml`, `tools/icon.png`, `RulesPage.xaml`, `RulesViewModel.History.cs`, `tools/make-icon.ps1` | — | esteira | Integrada | c8f4787 |
| T3 | Histórico e HTML com a lista de relatórios | `ReadingBuilder.cs`, `ReadingComparer.cs`, `HistoryLine.cs`, `HtmlReportWriter.cs` | T0 | esteira | Integrada | 14ff54e |
| T4 | Lista de relatórios na tela | novos: `ReportListStore.cs`, `ReportList.cs`, `ReportsViewModel.cs`; `UsageViewModel.cs`, `ModelViewModel.cs`, `MainViewModel.cs`, `EditSession.cs`, `ReportService.cs`, `UnusedPage.xaml` | T0 | esteira | Integrada | f0ea96e |
| T5 | Tamanho em Não usados e em Tabelas | `UsageViewModel.cs`, `ModelViewModel.cs`, `UnusedPage.xaml`, `TablesPage.xaml` | T1, T4 | esteira | Integrada | e50f5c0 |
| T6 | Fechamento: textos, skills, CHANGELOG, 1.4.0 | docs, skills, `Directory.Build.props` | todas | esteira | Integrada | 7f3af17 |

Ordem: T0, depois T1 e T2 enquanto os agentes testam; T3 e T4; T5; T6.

### Critérios de aceite por tarefa

- **T0:** CA6 e CA8 na análise; união de dois relatórios; com falha, USO001 a USO003 não rodam nem viram ponto bom.
- **T1:** CA10 sobre linhas falsas (tabelas internas, `RowNumber`, nomes com acento); só aceita `localhost`; falha não lança para a tela.
- **T2:** CA15 e CA16.
- **T3:** CA2, CA12 e leitura dos históricos já gravados pela 1.3.0.
- **T4:** CA1, CA3, CA4, CA5, CA7, CA11, CA14 e CA17.
- **T5:** CA10 e CA14; ordenação por tamanho na lista, na cópia e no CSV.
- **T6:** CA13; skills e catálogo atualizados.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T0 | qa-tester | IMPORTANTE | Relatório não lido junto de achado crítico: nota presa em 74 sem o motivo em "Corrigir primeiro" | corrigido (rodada 1) |
| D2 | T0 | qa-tester, dev-senior | MENOR | USO005 sem o nome do relatório quando só um da lista foi lido | corrigido (rodada 1) |
| D3 | T0 | qa-tester | MENOR | Lista vazia tratada como completa: tudo aparecia como sem uso | corrigido (rodada 1) |
| D4 | T3 | dev-senior | IMPORTANTE | O histórico não guarda a regra crítica que segura a nota quando Uso fica sem nota | corrigido na T3 |
| D5 | T1 | dev-senior | MENOR | Tempos-limite não batiam: a consulta podia seguir depois da desistência; dicionário somado sem conferir o tipo da linha | corrigido (rodada 1) |
| D6 | T2 | designer-ui | MENOR | Visto borrado a 16 px; barra de título usava um PNG de 64 px | corrigido (rodada 1) |
| D7 | T3 | qa-tester | MENOR | Com nenhum relatório lido, o HTML diz só "não foram analisados", sem os nomes dos que falharam | pendência aceita: o app mostra o motivo de cada um |
| D8 | T3 | qa-tester, dev-senior | MENOR | Textos do histórico no singular ou imprecisos quando a lista tem vários relatórios | corrigido (T3 e T4) |
| D9 | T4 | orquestrador | MENOR | Faixa aberta deixava a lista sem altura; foco perdido ao remover o último relatório | corrigido antes dos testes |
| D10 | T4 | qa-tester | IMPORTANTE | Motivo da falha de leitura em inglês e com o caminho completo do arquivo | corrigido (rodada 1) |
| D11 | T4 | dev-senior | IMPORTANTE | O que mudava na lista enquanto ela não podia ser gravada se perdia ou voltava | corrigido (rodada 1) |
| D12 | T4 | dev-senior | IMPORTANTE | Ao reler o modelo, as leituras dos relatórios da página antiga continuavam | corrigido (rodada 1) |
| D13 | T4 | designer-ui | IMPORTANTE | A 960x640 com aviso, nenhuma linha da lista aparecia; o aviso não levava ao relatório com problema | corrigido (rodada 1): "Ver relatórios" e aviso fixo dentro da faixa |
| D14 | T4 | designer-ui, qa-tester | MENOR | Remover sem volta; partes não lidas sem o nome do relatório; relatório com pouquíssimos campos acusado de ser de outro modelo | corrigido (rodada 1) |
| D15 | T4 | dev-senior | MENOR | Projeto PBIP cujo `.pbip` declara a pasta com barra no fim ou `..`: uma comparação do histórico diz "outro relatório" ao vir da 1.3.0 | pendência aceita: acontece uma vez só |
| D16 | T5 | designer-ui | MENOR | Pediu KB abaixo de 1 MB: num modelo pequeno, tudo aparece como "< 0,1 MB" | mantida a decisão aprovada no plano; a ordem usa o valor exato e o CSV traz KB |
| D17 | T5 | designer-ui | MENOR | "Sem uso" repetido na segunda linha de todos os objetos | corrigido (rodada 1): só aparece "em cadeia" ou "ignorado" |
| D18 | T5 | qa-tester | MENOR | Tabelas a 960x640: a grade de colunas rola na horizontal e corta "Tipo de dado" | aceito (designer-ui): Nome e Tamanho ficam à vista |
| D19 | T4 | validação | IMPORTANTE | Relatório PBIP sem `.pbip`, só com `definition.pbir` (comum em projeto no git), não era aceito | corrigido |
| D20 | T5 | validação | MENOR | Tabela só de medidas dizia "sem dados carregados" | corrigido: não mostra tamanho |

## Validação num modelo de teste

Feita em 21/12/2026 num modelo de teste, a pedido do usuário ("teste voce"): cópia do projeto com tabelas geradas por DAX
(2 milhões de linhas, uma tabela de 1500 colunas), uma tabela DirectQuery e tabelas sem dados. Os arquivos do usuário não foram abertos.

- **Leitura dos tamanhos:** 0,3 s para 10 tabelas e 1523 colunas.
- **Contra a referência:** 0% de diferença em todas as tabelas, com `INFO.STORAGETABLECOLUMNS` e `INFO.STORAGETABLECOLUMNSEGMENTS`.
- **Medição física:** apagar a tabela de 161,5 milhões de bytes devolveu 156,8 milhões de bytes de memória do motor (3% a menos).
- **Dois relatórios:** uma coluna de 127,4 MB, a maior "não usada" com um relatório, sai da lista ao adicionar o segundo, volta ao
  removê-lo e sai de novo com Desfazer.
- **Instalada:** 1.4.0 em 21/12/2026; o usuário abriu pelo botão do Power BI e confirmou que deu certo.
- **Não feito:** modelo real do usuário, DirectQuery com servidor, comparação com o DAX Studio e escuta com o Narrador.
