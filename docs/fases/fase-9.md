# Fase 9: nota justa e evolução (1.3.0)

## Status

- **Etapa da fase:** Concluída em 21/12/2026
- **Resultado:** 1.3.0 instalada e validada pelo botão, numa cópia de um projeto PBIP real
- **Próximo passo:** tag `v1.3.0`, só com o OK do usuário. Planejado com analytics-engineer, designer-ui e dev-senior; quadro e fórmula
  aprovados pelo usuário em 21/12/2026.

## Objetivo

A nota deixa de castigar um modelo só por ser grande, e a Visão geral mostra o que mudou desde a última vez:
"Subiu 3 desde 12/12/2026 · 3 resolvidos · 1 novo". Nada é gravado no modelo nesta fase.

## Escopo

**Dentro:**
- Nota proporcional ao tamanho do modelo, com número de versão do cálculo (na tela, no histórico e no HTML).
- Histórico das leituras por arquivo, só neste computador e sem DAX.
- Evolução no cartão Qualidade; filtro "Novos", marca "Novo" e cartão "Resolvidos" em Regras.
- Visão geral deixa de piscar "Nenhuma regra se aplica a este modelo." enquanto as regras rodam.

**Fora (e por quê):**
- Marco escolhido pelo usuário: pede botão, estado e explicação a mais. O histórico guardado permite incluir depois, se fizer falta.
- Gráfico, lista de leituras e evolução dentro do HTML: primeiro ver se a comparação simples resolve.
- Recalcular notas antigas com a fórmula nova: o histórico já guarda achados e população por regra, que permitem isso depois.
- Extrair a leitura para um serviço sem janela: fica para a fase 14. Mexer agora no `LoadAsync` é risco sem ganho.
- Limite de 20 retratos: não é defeito. O Windows desvia o que grava um programa aberto pelo Claude para outra pasta, e daqui as
  duas aparecem somadas (conferido pelo dev-senior).

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Desconto por regra = `min(porAchado × n, teto × raiz(n / população))`, arredondado, mínimo de 1 ponto | Nunca desconta mais que hoje. A proporção pura ficou branda demais: 100 de 1.000 medidas com problema descontariam 2 pontos | analytics-engineer (o dev-senior aceitava a proporção pura); contas conferidas num programa à parte |
| Crítico continua por contagem: 10 por achado, teto 40, limite 74. Achado do modelo inteiro = teto inteiro | Um erro é um erro em qualquer tamanho | os três |
| População desconhecida: conta de hoje. População menor que n: proporção limitada a 1 | Nunca inventar uma proporção | dev-senior + analytics-engineer |
| Corrigir as populações da DOC004 (tabelas, colunas e medidas), MOD007 e MOD010 (colunas distintas) | Hoje contam uma coisa e apontam outra | dev-senior |
| Comparar com a última leitura **diferente** de antes de abrir a janela, fixa enquanto ela estiver aberta | Quem corrige 6 medidas em 3 gravações vê "6 resolvidos". Comparar com um minuto atrás não ajuda | designer-ui + analytics-engineer |
| Releituras da mesma janela atualizam o registro da sessão; leitura igual não vira registro | Desfazer volta sozinho a "sem mudança" | os três |
| Ordem da classificação: não comparado → ignorado → objeto removido → resolvido. Achado que deixou de ser ignorado é "voltou a ser avaliado", não "novo" | Só chamar de "resolvido" o que foi mesmo corrigido | os três |
| Regra fora de uma das leituras, com critério alterado (número de revisão por regra), ou de uso com outro relatório: "não comparada" | Relatório não lido ou troca de versão não é melhoria | analytics-engineer |
| Diferença da nota só com as mesmas regras comparáveis e a mesma versão do cálculo; senão, só os achados | Sem o relatório, a nota pode mudar sem nada ter melhorado ou piorado | analytics-engineer |
| Achado reconhecido como nos ignorados (`LineageTag` e, sem ele, o nome) | Renomear não vira "resolvido + novo" | dev-senior |
| Guardar 10 leituras por arquivo, com trava, versão e proteção de lista danificada, como nos ignorados | Ninguém vê 50 nesta fase, e com milhares de achados o arquivo cresceria muito | analytics-engineer + dev-senior |
| Melhorias não entram nos números principais | Elas não descontam da nota | analytics-engineer |

### Notas medidas (sem as regras de uso)

| Caso | Hoje | Proporção pura | Escolhida |
|---|---|---|---|
| Projeto real (4 de 8 medidas sem formato, mais 2 leves) | 97 | 97 | 97 |
| O mesmo, 10 ou 50 vezes maior | 92 | 96 | 95 |
| Modelo de 10 medidas, 10% de achados em 5 regras e 50% em uma | 93 | 96 | 94 |
| Idem, 100 medidas | 74 | 96 | 89 |
| Idem, 1.000 medidas | 70 | 96 | 89 |

### Textos do cartão Qualidade

| Estado | Linha principal / detalhe |
|---|---|
| Regras rodando | nada, até a rodada final |
| Primeira leitura | "Primeira leitura deste arquivo." / "Na próxima, você verá aqui o que mudou." Corrigir algo na mesma janela já compara com ela |
| Ignorados ilegíveis | "Sem comparação com as leituras anteriores." / "A lista de achados ignorados não pôde ser lida. Veja o motivo em Regras." |
| Sem mudança | "Sem mudança desde 12/12/2026." (ou "desde hoje às 14:32", ao ler de novo na primeira janela de um arquivo) |
| Melhorou ou piorou | "Subiu 3 desde 12/12/2026" ou "Caiu 4 desde…" / "3 resolvidos · 1 novo · 2 de objetos removidos" |
| Mesma nota, achados diferentes | "Mesma nota de 12/12/2026" / "2 resolvidos · 2 novos" |
| Nota diferente, mesmos achados | "Subiu 1 desde…" / "Os achados são os mesmos: mudou o tamanho do modelo." |
| Só ignorou | "Subiu 2 desde…" / "2 ignorados, nenhum resolvido" |
| Cálculo mudou | "Cálculo da nota mudou nesta versão." / "A nota de 12/12/2026 não se compara com a de agora. Achados: 3 resolvidos · 1 novo." |
| Relatório não lido numa das leituras, ou trocado | "Nota não comparada com a de 12/12/2026." / motivo e "Comparadas só as regras do modelo: 1 resolvido." |
| Caminho desconhecido | "Sem comparação: o caminho deste arquivo não é conhecido." |
| Histórico ilegível | "Não foi possível ler as leituras anteriores." / "A comparação recomeça a partir desta leitura." |

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | As notas da tabela acima saem exatas; a mesma proporção em populações de 100 e 1.000 difere no máximo 1 ponto | teste automático | passou |
| CA2 | Nenhuma regra desconta mais que na 1.2.0; mais achados na mesma população nunca sobem a nota | teste automático | passou |
| CA3 | Críticos e achados do modelo inteiro descontam como hoje; o limite de 74 continua | teste automático | passou |
| CA4 | Os motivos somam o que a categoria perdeu; todo problema aparece com ao menos 1 ponto, salvo o corte nos 100 da categoria | teste automático | passou |
| CA5 | Nenhuma regra do catálogo aponta mais objetos do que examina | teste automático | passou |
| CA6 | Corrigir, ignorar, apagar e renomear dão resolvido, ignorado, removido e nenhuma mudança | teste automático + cópia real | passou nos testes; na cópia real, só corrigir |
| CA7 | Relatório lido antes e não agora, relatório trocado ou regra que falhou: nada vira "resolvido", a nota geral não é comparada e o motivo aparece | teste automático + captura | passou |
| CA8 | Só ignorar achados: 0 resolvidos, e a tela diz que a nota subiu por ignorar | teste automático + captura | passou |
| CA9 | Reabrir sem mudar nada não cria registro e mantém a mesma comparação | teste automático + botão do Power BI | passou |
| CA10 | Duas gravações na mesma janela somam na comparação; desfazer as duas volta a "sem mudança" | teste automático + cópia real | passou (desfazer tudo: só nos testes) |
| CA11 | Nada é registrado antes da rodada final das regras nem por leitura cancelada | teste automático | passou |
| CA12 | Histórico ilegível ou de versão mais nova: aviso, não é sobrescrito e a análise segue. Duas janelas não perdem dados | teste automático | passou |
| CA13 | O arquivo do histórico não contém DAX nem o motivo dos ignorados | teste automático | passou |
| CA14 | O filtro "Novos" bate com o número do cartão, funciona pelo teclado e na janela mínima; o leitor de tela recebe a linha de evolução uma vez | teste automático + captura | passou; número e janela mínima vistos com histórico simulado |
| CA15 | A Visão geral não mostra "Nenhuma regra se aplica" enquanto as regras rodam | teste automático + captura | passou |

## Riscos

- Chamar de "resolvido" o que só não foi avaliado: CA7.
- Nota mais alta sem trabalho do usuário ao atualizar: o CHANGELOG e o cartão avisam que o cálculo mudou.
- Relatório lido do disco e modelo lido ao vivo: um campo recém-renomeado pode aparecer como USO005 "novo" até salvar.
- Os arquivos gravados pelo app aberto pelo Claude não aparecem no app aberto pelo Power BI: validar o histórico pelo botão.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão) ou sessão (worktree próprio).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Commit |
|---|---|---|---|---|---|---|---|
| T0 | Nota proporcional, populações, versão do cálculo | Analysis `Scoring/*`, `RulePopulation.cs`, `RuleEngine.cs`, `ModelRules.cs`, `DocUsageRules.cs`; Html `HtmlReportWriter.cs`; skills de regras e do HTML | — | esteira | — | Integrada | bc526bc |
| T1 | Leitura, chave dos achados e comparação | Core `Reading.cs`; Analysis `History/*`, `IgnoreFilter.cs` | — | esteira | — | Integrada | d2e2c42 |
| T2 | Guardar o histórico | App `Services/ModelFileStore.cs`, `HistoryStore.cs`, `IgnoreStore.cs` | T1 | esteira | — | Integrada | d2e2c42 |
| T3 | Registrar na hora certa | App `HistoryTracker.cs`, `MainViewModel.cs`, `ModelViewModel.cs`, `EditSession.cs`, `App.xaml.cs` | T0, T1, T2 | esteira | — | Integrada | bb675e7 |
| T4 | Evolução no cartão Qualidade; aviso que pisca | App `QualityReportViewModel.cs`, `OverviewPage.xaml` | T3 | esteira | — | Integrada | bb675e7 |
| T5 | "Novos" e "Resolvidos" em Regras | App `RulesViewModel.cs`, `RulesViewModel.Ignoring.cs`, `RulesPage.xaml` | T3 | esteira | — | Integrada | bb675e7 |
| T6 | Textos, leitor de tela, versão 1.3.0 | `CHANGELOG.md`, `README.md`, `CLAUDE.md`, versão | todas | esteira | — | Integrada | bb675e7 |

Juntas, sem tocar os mesmos arquivos: **T0 + T1**; depois T2; T3 sozinha; **T4 + T5**; por fim T6.
Nenhuma tarefa é grande e isolada o bastante para valer uma sessão paralela.

### Critérios de aceite por tarefa

- **T0**: CA1 a CA5; repetir a medição com as regras de uso; a ordem das regras é a mesma no app e no HTML.
- **T1**: CA6, CA7 e CA8 no nível dos tipos.
- **T2**: CA12 e CA13; a lista de ignorados continua funcionando como antes.
- **T3**: CA9, CA10 e CA11.
- **T4**: todos os estados da tabela de textos; CA15.
- **T5**: CA14.
- **T6**: todos os critérios da fase no conjunto; validação pelo botão do Power BI.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | qa-tester e dev-senior | IMPORTANTE | Objeto apagado cujo nome passou para outro sumia da comparação | corrigido: quem já existia pelo id não representa o apagado; teste com 600 pares sorteados |
| D2 | T1 | qa-tester e dev-senior | IMPORTANTE | Relatório sem campos contava como comparável | corrigido: regra de categoria sem nota não é guardada nem comparada |
| D3 | T1 | dev-senior | IMPORTANTE | Relatório lido em parte parecia melhoria | corrigido: o número de partes não lidas é guardado e precisa ser o mesmo nas duas |
| D9 | T3 | revisor-pbi e dev-senior | IMPORTANTE | Lista de ignorados ilegível virava leitura "pior" | corrigido: não compara nem guarda, e o cartão diz por quê |
| D10 | T3 | revisor-pbi e dev-senior | IMPORTANTE | Histórico só ocupado era tratado como perdido | corrigido: tenta de novo no próximo resultado |
| D11 | T3 | dev-senior | MENOR | Um erro ao mostrar parava as leituras seguintes da janela | corrigido, com teste |
| D4 | T1 | dev-senior | IMPORTANTE | Uma leitura sem o relatório escondia as anteriores | corrigido: `ReadingComparer.Baseline` prefere a última comparável |
| D5 | T1 | dev-senior | IMPORTANTE | Nada dizia qual janela fez a leitura | corrigido: `Reading.Session` |
| D6 | T0 | qa-tester e dev-senior | MENOR | "28%" para 29 de 100; faltava o mínimo de 1 ponto no texto | corrigido |
| D7 | T1 | qa-tester | MENOR | População contada em só uma das leituras | corrigido: regra não comparada |
| D8 | T1 | qa-tester e dev-senior | MENOR | Arquivo do histórico grande | melhorias não são guardadas e o arquivo vai sem recuo |
| D12 | T3 | qa-tester | IMPORTANTE | Na primeira janela de um arquivo, o que era corrigido nunca aparecia | corrigido: a leitura inicial fica como registro à parte |
| D13 | T2 | qa-tester | MENOR | 29 MB com 10 leituras de 20 mil achados | corrigido: leituras enormes saem antes da décima (mínimo de 3) |
| D14 | T3 | qa-tester | MENOR | Erros do Windows em inglês | corrigido: frases próprias |
| D15 | T4, T5 | designer-ui | IMPORTANTE | "2 removidos" parecia dizer que os achados foram apagados | corrigido: "2 de objetos removidos" |
| D16 | T4 | designer-ui | IMPORTANTE | Na janela mínima, "Relacionamentos" ficava com uns 9 px | corrigido: dois cartões por linha quando falta largura |
| D17 | T5 | dev-senior | MENOR | Com "Novos" ligado e outra base de comparação, a lista de objetos não mudava e o motivo sendo escrito se perdia | corrigido, com teste |
| D18 | T3 | dev-senior | MENOR | Um pedido antigo podia cobrir o aviso dos ignorados ilegíveis | corrigido, com teste |
| D19 | T3 | dev-senior | MENOR | Primeira leitura com o histórico ocupado: o que era corrigido em seguida não aparecia | corrigido, com teste |
| D20 | T4 | designer-ui | MENOR | O leitor de tela anunciava a evolução com outra página aberta | corrigido; conferido que "Ler de novo" anuncia uma vez |
| D21 | testes | sessão principal | MENOR | Testes do histórico falhavam às vezes: rodavam em várias threads, e a janela usa uma só | corrigido: `UiThread`; repetidos sob carga |

Aceitos como estão (qa-tester, MENOR):
- Um achado novo ignorado na mesma hora não aparece na comparação: ele não existia antes nem conta agora.
- O aviso de histórico danificado sai do cartão depois que algo é corrigido na mesma janela; o arquivo danificado fica guardado.
- "Definir formatos" com o filtro "Novos" ligado abre todas as medidas sem formato, não só as novas. Rever na fase 11.

## Validação no modelo real

Pelo botão do Power BI, com a 1.3.0 instalada, numa cópia do projeto PBIP real, em 21/12/2026. Gravações autorizadas pelo usuário.

| O que foi feito | O que a tela disse |
|---|---|
| Abrir pela primeira vez | "Primeira leitura deste arquivo." |
| Fechar e abrir de novo, sem mudar nada | "Sem mudança desde hoje às 18:07."; o arquivo do histórico ficou igual |
| Gravar o formato de uma medida e depois o de outra | "Subiu 1 desde hoje às 18:07 · 2 resolvidos", num só registro da janela |
| Desfazer a segunda | "Mesma nota de hoje às 18:07 · 1 resolvido" |
| Fechar o Power BI sem salvar e abrir de novo | "Mesma nota de hoje às 18:15 · 1 novo": o formato descartado voltou a faltar |
| "Novos" pelo teclado, com histórico simulado | Tab chega nele, o leitor de tela recebe "1 achado novo desde…" e Espaço liga e desliga |
| "Ler de novo" com Regras aberta, ouvindo os avisos ao leitor de tela | nada é anunciado |
| Tema claro, com histórico simulado | Visão geral e Regras legíveis |

O que foi visto de outro jeito:
- Ignorar, apagar e renomear (CA6) foram conferidos só nos testes automáticos.
- O filtro "Novos" pelo teclado, o tema claro, a janela mínima e os estados com data de 12/12/2026 foram vistos com um histórico
  simulado. Neles, o cartão dizia "1 novo" e o filtro, "Novos (1)". A janela mínima foi vista na versão de desenvolvimento.
- O anúncio único da evolução na Visão geral também foi conferido na versão de desenvolvimento, pelos avisos que o Windows entrega
  ao leitor de tela, sem o Narrador ligado.

O histórico real não tem DAX. A volta a "Sem mudança" ao desfazer tudo (CA10) foi conferida só nos testes automáticos: o app
desfaz apenas a última gravação de cada tipo.

Pequenos ajustes para a fase 10:
- Na largura padrão da janela, "Novos" cai sozinho para a segunda linha dos filtros.
- Com "Novos" ligado, a lista ainda se chama "Objetos afetados" para o leitor de tela, embora o título diga "Objetos novos".
