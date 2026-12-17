# Fase 6: acabamento e versão 1.0.0

## Status

- **Etapa da fase:** Fechamento (integração concluída; CA1–CA8 aprovados)
- **Em andamento agora:** fechamento da fase: CA1–CA8 passaram; falta reinstalar e a tag `v1.0.0` (⛳ usuário)
- **Próximo passo:** reinstalar pelo `install.ps1` (⛳ administrador) e criar a tag `v1.0.0` com o OK do usuário (sem push).

## Objetivo

Deixar a nota e o relatório confiáveis para entregar a outra pessoa: pontos bons só do que foi de fato avaliado,
vocabulário sem ambiguidade (faixa x gravidade, leve x melhoria), leitura de projetos PBIP validada com um projeto real,
e a primeira versão oficial, 1.0.0.

## Escopo

**Dentro:**
- D8: cada regra declara sua **população** (os objetos que examina); o Ok só vira ponto bom com população > 0, no HTML
  e na página Regras. Inclui MOD003 (data/hora automática) só quando há coluna de data.
- D23: a faixa abaixo de 50 deixa de se chamar "Crítico"; ícone da faixa ao lado do nome no app.
- Vocabulário único no app e no HTML: Crítico / Atenção / **Leve** (Info que desconta) / **Melhoria** (não desconta).
  No HTML, as regras leves ficam num subgrupo "Ajustes leves" dentro de "Corrigir primeiro".
- Cartão Qualidade: subtítulo com a cobertura ("Regras avaliadas: 25 de 25"), contadores com plural certo
  ("1 crítico") e separados por leves e melhorias.
- D16: estados próprios para "a nota não pôde ser calculada" e "as regras não rodaram"; só modelo vazio diz "neste modelo".
- PBIP/PBIR: validar com um projeto real do usuário e corrigir os riscos já vistos no código (pasta do relatório pelo
  `.pbip`, data "salvo em" sem `localSettings.json`, Uso avaliada só com visuais que têm campos).
- Versão 1.0.0: `Directory.Build.props`, CHANGELOG com "Limitações conhecidas", README atualizado, tag `v1.0.0` (sem push).

**Fora (e por quê):**
- Desconto proporcional à população: muda as notas que o usuário já conhece; a contagem desta fase deixa isso pronto.
- Regras novas, gravação de outras propriedades no modelo, antes/depois no HTML: não entram na 1.0.
- D15 e D22 da fase 5 (relatório lido durante a geração; impressão sem JS): ficam como limitações conhecidas no CHANGELOG.
- Frases de Ok com número ("Todas as 12 medidas têm formato"): opcional, só se sobrar tempo.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| População como enum declarativo em `RuleInfo` (`RulePopulation`) + `PopulationCounter`, contada no `RuleEngine` e guardada no `RuleRun` como número | Listável na skill, testável, mesmo `RuleRun` para app e HTML; o número serve ao desconto proporcional futuro | dev-senior (analytics-engineer: contagem, não bool) |
| População que falha ao contar = Ok escondido | Nada de elogio falso | dev-senior + analytics-engineer |
| Teste de proteção: toda regra declara população; "achado implica população > 0" em todos os modelos de teste | Pega população declarada errada sem teste caso a caso | dev-senior |
| Faixa abaixo de 50: **"Insuficiente"**; enum `ScoreBand.Critical` → `Insufficient` | Curto, sem alarme; tira a colisão com a gravidade também no código | analytics-engineer |
| Faixa 50–74 continua "Precisa de atenção" (a menos que o usuário prefira "Regular") | Mudar muda o CA1 da fase 5; decisão do usuário | analytics-engineer |
| "Ajustes leves" é subgrupo de "Corrigir primeiro", não seção nova | Eles descontam e aparecem em "Por que esta nota"; um terceiro balde confundiria com Melhorias | designer-ui + dev-senior |
| Ícone da faixa: só o ícone tem cor; o número e o texto ficam neutros | Cor nunca sozinha, ponto focal limpo | designer-ui |
| Calculadora da nota injetável no `QualityReportViewModel` | Permite testar a falha do cálculo (D16) | dev-senior |

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Toda regra do catálogo declara população; nos modelos de teste, achado implica população > 0 | testes de proteção | passou (integração: QA no modelo real e testes) |
| CA2 | Modelo com 1 tabela, medidas só com SUM e sem relacionamentos: pontos bons sem MOD008, MOD009, DOC003, MOD007, DAX009; modelo só com coluna calculada: sem DAX001, DAX007 | testes do builder | passou (integração: QA no modelo real e testes) |
| CA3 | App (página Regras) e HTML mostram os mesmos pontos bons; bons + com achado + "sem nada a avaliar" = regras avaliadas | teste + captura | passou (integração: QA no modelo real e testes) |
| CA4 | Nenhum "Crítico" ligado à faixa no app nem no HTML; faixa < 50 = "Insuficiente"; notas dos exemplos A, B e C da fase 5 inalteradas | testes + golden revisado linha a linha | passou (integração: QA no modelo real e testes) |
| CA5 | Nenhum rótulo "Sugestão" sobra; leves e melhorias separados no cartão, na página Regras, nos filtros e no HTML; nenhuma regra Info em "Corrigir primeiro" fora de "Ajustes leves" | testes + captura | passou (integração: QA no modelo real e testes) |
| CA6 | Subtítulo do cartão não repete números dos contadores; "1 crítico"/"2 críticos" certos; ícone da faixa com a cor da faixa | testes de ViewModel + captura | passou (integração: QA no modelo real e testes) |
| CA7 | Cálculo da nota falhando: "Não foi possível calcular a nota…", botão de gerar desabilitado; regras falhando: mensagem própria; só modelo vazio diz "neste modelo" | 3 testes de ViewModel | passou (integração: QA no modelo real e testes) |
| CA8 | Projeto PBIP real aberto pelo `.pbip`: layout achado sozinho, formato certo, páginas e visuais iguais ao Desktop, "salvo em" certo, nenhum USO005 num projeto saudável; um objeto só em filtro de página, um só em indicador e um só em parâmetro de campo não aparecem como não usados | usuário + qa-tester no projeto real | passou: projeto do usuário salvo como PBIP (PBIR) e aberto pelo `.pbip`; pasta achada pelo `.pbip`, "salvo em" 20:42 (hora do salvamento), 2 páginas e 14 visuais iguais ao .pbix, mesmo não usado, sem USO005, nota 96 (capturas em `artifacts/qa/fase6-pbip`) |
| CA9 | Exe, Configurações e HTML mostram 1.0.0 (sem `+hash`); README atual; tag `v1.0.0` no commit aprovado; instala por cima da 0.1.0 | captura + usuário | versão 1.0.0 no exe, Configurações e HTML: passou; tag e reinstalação pendentes |

## Riscos

- População divergente da regra (ex.: regra passa a olhar ocultos e o contador não): listas compartilhadas
  (inteligência de tempo, `MinMeasures`) e o teste "achado implica população".
- Pontos bons somem do HTML e da página Regras: mudança visível; conferir no modelo real do usuário.
- Golden do HTML regerado por mais de uma tarefa: só uma tarefa por vez regera, diff revisado linha a linha.
- PBIP: relatório fino (medidas em `reportExtensions.json`) pode gerar USO005 falso, que é Error e limita a nota a 74.
  Se o projeto real mostrar isso, vira T-fix e pode atrasar a 1.0.0 (decidir com o usuário).

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão) ou sessão (worktree próprio).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Commit |
|---|---|---|---|---|---|---|---|
| T1 | População por regra (D8, MOD003), Ok filtrado no builder e na página Regras | `Analysis/Rules/**` (+ `RulePopulation.cs`), `Analysis/Report/QualityReportBuilder.cs`, `App/ViewModels/RulesViewModel.cs`, `Views/Pages/RulesPage.xaml`, testes de regras, builder e RulesViewModel | — | sessão (`claude/modest-heisenberg-afd09b`) | | Integrada | `9178aeb` (merge de `2a7f549`) |
| T2 | HTML: faixa "Insuficiente" e subgrupo "Ajustes leves" | `Analysis/Report/QualityReport.cs` (`Labels.Band`), `Analysis/Scoring/QualityScore.cs` (enum), `App/Views/Pages/OverviewPage.xaml` (só o DataTrigger do enum), `Html/HtmlReportWriter.cs`, `Html/Assets/report.css`, testes de nota e HTML, golden | — | esteira | — | Integrada | `df4ec6d` |
| T3 | Cartão Qualidade: subtítulo de cobertura, ícone da faixa, estados de falha (D16) | `App/ViewModels/QualityReportViewModel.cs`, `Views/Pages/OverviewPage.xaml`, `Views/Converters/Converters.cs`, testes do QualityReportViewModel | T2 (enum renomeado) | esteira | — | Integrada | `fad71f7` |
| T4 | PBIP/PBIR: correções preventivas + validação com projeto real | `App/Services/ReportService.cs`, `ReportLayout/**`, `Analysis/Usage/**` (visuais com campos), fixtures novas | — (⛳ projeto PBIP do usuário) | esteira | — | Integrada; validada com PBIP real | `c6e504c` |
| T5 | Vocabulário Leve/Melhoria no app e no HTML; contadores separados; nota "N regras sem nada a avaliar" | `Labels.Severity`, `App/ViewModels/Items.cs`, `RulesViewModel.cs`, `RulesPage.xaml`, `OverviewPage.xaml` (contadores), `HtmlReportWriter.cs` (chips, filtros, seção bons), testes, golden | T1, T2, T3 | esteira | — | Integrada | `c81ba2d` |
| T6 | Versão 1.0.0 | `Directory.Build.props`, `CHANGELOG.md`, `README.md`, `CLAUDE.md`, skills, este arquivo; tag ⛳ | T1–T5 | integração | — | Pronta (tag na integração) | `5c2d2e5` |

Ordem: **T1 (sessão paralela), T2 e T4 começam juntas**; T3 logo depois da T2; T5 quando T1, T2 e T3 estiverem integradas;
T6 na integração. No máximo 3 em andamento.

### Critérios de aceite por tarefa

- **T1**: CA1, CA2, CA3 (parte do app); MOD003 sem coluna de data não dá achado nem Ok; skill `dax-quality-rules` com a coluna População.
- **T2**: CA4; "Ajustes leves" só com regras Info que descontam, sem o subgrupo quando não há, lead próprio quando só há leves; impressão sem quebrar o subgrupo.
- **T3**: CA6 (subtítulo e ícone), CA7.
- **T4**: pasta do relatório lida do `.pbip` (com a pasta irmã como alternativa); "salvo em" e leitura sem a pasta `.pbi` (configurações locais e cache, regravadas ao abrir); Uso avaliada só com visuais que têm campos; fixture sintética; CA8 com o usuário.
- **T5**: CA5, CA6 (contadores), CA3 (nota "sem nada a avaliar" no HTML e no app).
- **T6**: CA9.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T2 | designer-ui + qa-tester | MENOR | Lead do subgrupo podia ficar sozinho no fim da página impressa | corrigido (rodada 1): `break-after: avoid` |
| D2 | T2 | dev-senior + qa-tester | IMPORTANTE | Skill ainda dizia faixa "Crítico"; golden sem o subgrupo; sem teste de `role`/`aria-labelledby` e da classe da barra no CSS | corrigido (rodada 1) |
| D3 | T2 | dev-senior | MENOR | Separação dependia da ordem do enum; lead dizia "para os mais leves"; teste da tabela frágil | corrigido (rodada 1) |
| D4 | T4 | dev-senior | IMPORTANTE | App e HTML davam motivos diferentes para "Uso não avaliada" (HTML olhava falhas de regra; app, a falta de campos) | corrigido (rodada 1): `LayoutSummary.FieldUses` e o mesmo teste dos dois lados |
| D5 | T4 | dev-senior | MENOR | Caminho declarado sem unidade ou inválido no .pbip lançava exceção ou resolvia na unidade errada | corrigido (rodada 1): `Path.GetFullPath(declared, pasta)` com alternativa |
| D6 | T4 | qa-tester | MENOR | Critério dizia "salvo em" só de `definition/**`; implementado como "tudo menos `.pbi`" | critério ajustado ao implementado |
| D7 | T3 | qa-tester | MENOR | "neste modelo" aparecia também quando regras falharam; motor inteiro falhando dizia "1 com erro"; subtítulo sem "atualizando" | corrigido (rodada 1): decide por `CanEvaluate` de cada categoria; texto próprio para o motor |
| D8 | T3 | dev-senior | IMPORTANTE | Falha do cálculo sem detalhe técnico; sem teste da volta da nota | corrigido (rodada 1): `ScoreError` no ToolTip; teste de recuperação com notificações |
| D9 | T3 | designer-ui | MENOR | Subtítulo repetia o estado do corpo antes da primeira rodada; margem de 6 px | corrigido (rodada 1) |
| D10 | T3 | qa-tester | MENOR | Sem teste dos contadores "1 crítico"/"2 críticos" | corrigido na T5: teste no ViewModel com 1 e 2 regras de cada grupo |
| D11 | T5 | dev-senior | IMPORTANTE | App repetia as palavras (Crítico, Atenção, Leve, Melhoria) em vez de usar `Labels` | corrigido (rodada 1): `RulesViewModel.Label` e `ObservationItem` usam `Labels.Group`; teste de equivalência com o catálogo |
| D12 | T5 | designer-ui + qa-tester | IMPORTANTE | No HTML, Leve e Melhoria iguais e na cor de link | corrigido (rodada 1): classes `s-light`/`s-improve` em cinza, ícones chave e lâmpada como no app |
| D13 | T5 | qa-tester + designer-ui + dev-senior | MENOR | "1 regra … não contam"; subtítulo "1 leve" vago; ToolTip sem HelpText; `GroupRank` pela ordem do enum | corrigido (rodada 1) |
| D14 | T1 | dev-senior + revisor-pbi | MENOR | Falha na contagem da população vira "não se aplica" sem registro do erro | limitação conhecida (CHANGELOG 1.0.0); conservador, nunca gera elogio falso |
| D15 | Fase | qa-tester | MENOR | Ordem dentro da mesma gravidade difere: app por objetos, HTML por categoria (USO001 −3 antes de DOC002 −18) | pendência para depois da 1.0.0 (decisão de design) |

## Validação no modelo real

(pendente)
