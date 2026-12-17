# Fase 5: relatório HTML com nota

## Status

- **Etapa da fase:** Integração da fase
- **Em andamento agora:** QA do conjunto e ajustes de tela feitos; HTML conferido no navegador embutido (busca, filtros, teclado, nomes hostis, sem erros de CSP)
- **Próximo passo:** commit de fechamento; reinstalar (⛳ administrador); usuário gera o relatório pelo botão do Power BI e confere tema escuro e impressão no navegador dele (CA8, CA11).

## Objetivo

Um arquivo HTML que pode ser repassado e responde, em segundos, "este modelo está bom e o que corrijo primeiro?":
nota de 0 a 100 com o motivo ao lado, problemas agrupados por regra, melhorias e pontos bons. A mesma nota aparece
na Visão geral do app, com o botão "Gerar relatório".

Leitores, em ordem: revisor (pode publicar?), dono do modelo (o que corrigir primeiro?), gestor (só a nota e a faixa,
por isso a nota nunca aparece sem o motivo).

## Escopo

**Dentro:**
- Cálculo da nota em `PbiQuality.Analysis` (fonte única para o app e o HTML), com testes.
- Gerador HTML autocontido em `PbiQuality.Html` (sem E/S), com CSS/JS embutidos, CSP que bloqueia rede, escape garantido por tipo.
- Seções: cabeçalho; nota + "Por que esta nota" + notas por categoria; resumo do modelo (uma linha de números);
  Corrigir primeiro (problemas por regra); Melhorias sugeridas; O que já está bom (recolhido); Todos os achados
  (tabela com busca e filtros, funciona sem JS e impressa); rodapé "Gerado localmente".
- Tema claro e escuro, impressão, acessibilidade (teclado, contraste, cor nunca sozinha).
- App: nota e botão "Gerar relatório" no cartão Qualidade da Visão geral; salvar em
  `%LOCALAPPDATA%\PbiQuality\reports\<arquivo>_<aaaa-MM-dd_HHmm>.html` e abrir no navegador; estados gerando/pronto/erro.

**Fora (e por quê):**
- **Antes/depois das medidas formatadas** no HTML: o formatador do app já faz isso com verificação de tokens; no HTML
  incharia o arquivo e espalharia DAX sem essa garantia. Fica uma linha: "N medidas mudariam com o formatador (Formatar DAX no app)".
- Desconto proporcional à população (7 de 7 medidas vs 7 de 300): exige a população por regra; fase futura.
- Gráficos além do anel e das barras, realce de sintaxe, logotipo, prévia do HTML dentro do app, personalização do relatório.
- Política de retenção da pasta `reports`: mantém tudo, como os backups (o usuário apaga quando quiser).

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Teto por gravidade: Error 10/achado até 40; Warning 3 até 20; Info 1 até 5 | Com teto único de 30, três regras Info cosméticas zeravam Modelo num modelo grande | analytics-engineer |
| Achado do modelo inteiro (ex.: data/hora automática) desconta o teto da gravidade de uma vez | Um achado único que custa caro valia só 3 pontos | analytics-engineer |
| Pesos DAX 30, Modelo 30, Uso 25, Documentação 15 | Os problemas mais caros em produção estão no Modelo | analytics-engineer |
| Categoria **não avaliada** (Uso sem layout ou com 0 visuais; DAX sem medidas/cálculos; Documentação sem objetos) sai da média e os pesos se redistribuem; o HTML avisa | Mostrar 100 (ou 0) onde nada foi avaliado engana | os três |
| Categoria **parcial** quando uma regra dela falhou | Regra que quebrou não pode contar como "sem problemas" | analytics-engineer, dev-senior |
| Qualquer achado Error limita a nota geral a 74 | Medida com erro ou visual quebrado é falha visível para quem consome | analytics-engineer |
| USO002 (medida não usada) passa de Warning para Info | Medida não ocupa memória e costuma servir a relatórios finos | analytics-engineer |
| "Por que esta nota": os grupos que mais tiraram pontos, com o desconto de cada um | É o item de maior valor: explica a nota e diz por onde começar | analytics-engineer |
| Ordem: Corrigir primeiro → Melhorias → Pontos bons (recolhidos) | O foco é o que corrigir | designer-ui |
| Pontos bons = texto "Ok" das regras avaliadas sem achado, só em categorias avaliadas | Nenhuma regra emite `Good`; "todas as medidas têm formato" sem medidas engana | analytics-engineer, dev-senior |
| Tabela "Todos os achados" entra, simples (busca + 3 filtros, linhas geradas no C#, JS só esconde/mostra) | Necessária em modelos grandes; legível sem JS e impressa | designer-ui, dev-senior |
| Vocabulário igual ao do app (Crítico/Atenção/Sugestão; Uso no relatório/DAX/Modelo/Documentação) | Consistência entre tela e arquivo | designer-ui |
| Linha fixa "o que esta nota não avalia" e aviso de que o arquivo contém nomes e DAX do modelo | Nota não é certificado; privacidade ao repassar | analytics-engineer |
| O relatório usa o mesmo `RuleRun` que a tela mostra (`RulesViewModel.LastRun`) e só pode ser gerado com as regras e a leitura do layout concluídas | Tela e arquivo nunca divergem | dev-senior |
| Novo serviço `QualityReportStore` (o `ReportService` atual lê o .pbix) | Evita conflito de nomes | dev-senior |

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | A nota segue a regra das Decisões; os exemplos A (modelo real sem layout ≈ 96 Excelente), B (modelo grande ≈ 63 Precisa de atenção) e C (limpo com 1 erro → 74) dão os valores exatos | testes de `ScoreCalculator` | passou |
| CA2 | Categoria não avaliada aparece como "não avaliada" (nunca 100), sai da média, e o cabeçalho avisa | testes + captura | passou |
| CA3 | "Por que esta nota" lista os grupos em ordem decrescente de pontos, e a soma de cada categoria bate com 100 − nota | teste do builder | passou |
| CA4 | HTML é um arquivo único: nenhuma referência externa (`http`, `src=`, `<link`, `@import`, `url(` remoto, `fetch`); CSP `default-src 'none'` presente | teste com regex na saída e nos assets | passou |
| CA5 | Nomes e DAX hostis (`<script>`, `&`, aspas, `</script>`) aparecem como texto; o JS nunca usa `innerHTML` | teste de escape + leitura do JS | passou |
| CA6 | Mesma nota no cartão da Visão geral e no HTML para o mesmo modelo | teste de ViewModel | passou |
| CA7 | Clique em "Gerar relatório": salva em `reports`, abre no navegador, janela continua respondendo; estados pronto / sem navegador / erro com textos em pt-BR | testes com serviços falsos + captura | passou |
| CA8 | Claro e escuro legíveis; impressão sem filtros, com seções expandidas e cabeçalho da tabela repetido; sem JS tudo visível | usuário/orquestrador no navegador | passou no CSS e no navegador embutido (claro); escuro e impressão com o usuário |
| CA9 | Teclado: pular para o detalhe, `<summary>`, busca, filtros e ordenação com foco visível | navegador | passou |
| CA10 | 5.000 achados geram o HTML em menos de 2 s e o filtro responde sem travar | teste de desempenho + navegador | passou |
| CA11 | Modelo real do usuário: relatório gerado pelo botão do Power BI abre sem rede e a nota faz sentido para ele | usuário no modelo real | pendente |

## Riscos

- "Não usado neste relatório" em modelo semântico compartilhado: o texto deixa claro o escopo; layout com 0 visuais = Uso não avaliada.
- Nota lida como certificado: linha "o que esta nota não avalia" e versão + "regras avaliadas X/Y" no cabeçalho.
- Tamanho do HTML em modelos enormes: objetos afetados dentro de `<details>`; teste de desempenho.
- Golden de HTML frágil: um só, pequeno e sem CSS/JS; o resto são testes de estrutura.
- Line endings: o gerador usa `\n` fixo (repositório é `eol=lf`).

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão) ou sessão (worktree próprio).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Commit |
|---|---|---|---|---|---|---|---|
| T0 | Contratos: tipos da nota e do relatório, assinatura do gerador (stub), interface do serviço | `Analysis/Scoring/QualityScore.cs`, `Analysis/Report/QualityReport.cs`, `Html/HtmlReportWriter.cs` (stub), `App/Services/IQualityReportStore.cs` | — | esteira | — | Integrada | f53a24d |
| T1 | Cálculo da nota e montagem do relatório; USO002 → Info | `Analysis/Scoring/ScoreCalculator.cs`, `Analysis/Report/QualityReportBuilder.cs`, `Analysis/Rules/DocUsageRules.cs` (só USO002), testes em `tests/.../Analysis/` | T0 | esteira | — | Integrada | f53a24d |
| T2 | Gerador HTML completo: seções, CSS/JS embutidos, CSP, escape, testes | `src/PbiQuality.Html/**`, `tests/.../Html/**`, `tests/.../Fixtures/html/**` | T0 | sessão | `fase-5-t2-gerador-do-rel`, branch `claude/gallant-napier-161b15` | Integrada | 48d2d3e, 85c13fe (merge) |
| T3 | Serviço de arquivo: salvar com nome único, abrir no navegador, abrir pasta | `App/Services/QualityReportStore.cs`, `tests/.../App/QualityReportStoreTests.cs` | T0 | esteira | — | Integrada | 626d4b0 |
| T4 | Integração na App: nota e botão no cartão Qualidade, ViewModel, estados | `App/ViewModels/QualityReportViewModel.cs`, `ModelViewModel.cs`, `RulesViewModel.cs`, `FormatViewModel.cs`, `MainViewModel.cs`, `App.xaml.cs`, `Views/Pages/OverviewPage.xaml`, testes da App | T1, T2, T3 | esteira | — | Integrada | `b563f38` |

Depois da T0, **T1, T2 e T3 correm ao mesmo tempo**: a T2 numa sessão paralela, e T1 e T3 em sequência na esteira.
A T4 começa com as três integradas. Skills (`quality-report-html`, `dax-quality-rules`), CHANGELOG e CLAUDE.md
são atualizados na integração da fase.

### Critérios de aceite por tarefa

- **T0**: build `-warnaserror` verde; só records, enum, interface e stub, sem lógica; nada novo no Core; Html não referencia Dax nem Tom.
- **T1**: descontos e tetos por gravidade; achado do modelo = teto; Improvement não desconta; pesos e redistribuição;
  parcial com falha de regra; trava 74 com Error; fronteiras 90/89, 75/74, 50/49; exemplos A, B e C exatos;
  builder ordena por gravidade e categoria, gera "Por que esta nota" e pontos bons só de categorias avaliadas;
  USO002 Info com o catálogo atualizado.
- **T2**: escape com fixture hostil; regex "nada externo" na saída e nos assets; CSP com hash do script;
  `meta charset` primeiro em `<head>`; seções com `id` fixo; aviso sem layout; categoria não avaliada; saída sem `\r`
  e determinística; golden pequeno estável; 5.000 achados em menos de 2 s; testes de JS: só `hidden`, nenhum `innerHTML`.
- **T3**: grava UTF-8 e cria a pasta; dois relatórios no mesmo minuto geram `_2`; nome sanitizado;
  `.tmp` não fica para trás; abrir sem navegador associado vira erro tratado, não exceção.
- **T4**: nota e categorias no cartão; botão desabilitado enquanto regras ou layout carregam ou enquanto gera;
  usa `LastRun` sem rodar as regras de novo; erros em pt-BR sem exceção escapando; texto de privacidade;
  aviso quando o modelo mudou desde a leitura; revisão do designer-ui.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | dev-senior | IMPORTANTE | Média em double arredondava empates x,5 para baixo (49,5 → 49, mudando a faixa) | corrigido (rodada 1): média em decimal |
| D2 | T1 | dev-senior | IMPORTANTE | Pontos bons decididos pelo texto do Ok ("medida", "relacionamento"); MOD009 já errava | corrigido (rodada 1): `RuleInfo.Subject` + teste de proteção do catálogo |
| D3 | T1 | dev-senior | MENOR | Motor deixava achados de uma regra que quebrava no meio | corrigido (rodada 1): materializa antes de juntar |
| D4 | T1 | qa-tester | IMPORTANTE | Achados de categoria não avaliada (Uso com 0 visuais) apareciam em "Corrigir primeiro" | corrigido (rodada 2): builder lista só categorias avaliadas |
| D5 | T1 | qa-tester | MENOR | Categoria com todas as regras falhando saía 100 (Parcial) | corrigido (rodada 2): não avaliada |
| D6 | T1 | qa-tester | MENOR | "Por que esta nota" somava mais de 100 numa categoria zerada | corrigido (rodada 2): descontos cortados no que a categoria tinha |
| D7 | T1 | qa-tester | MENOR | Trava de 74 olhava achados que não descontam | corrigido (rodada 2): trava pelos descontos |
| D8 | T1 | qa-tester | MENOR | Pontos bons sem objeto: DOC003 sem tabela com mais de 20 medidas, MOD008 sem inteligência de tempo | pendência (não é falso; exige "população" por regra, fase futura) |
| D9 | T3 | dev-senior | MENOR | `Open` com arquivo inexistente parecia "sem programa"; `fileName` nulo | corrigido antes do commit |
| D10 | T1 | qa-tester + revisor-pbi | MENOR | Comentário XML da média sobre o método errado; `Capped` continuava verdadeiro num desconto cortado; trava de 74 decidida depois do corte em 100 | corrigido (rodada 3): comentário no lugar, `Capped` só se o desconto ficou inteiro, trava pela gravidade antes do corte |
| D11 | T4 | designer-ui | IMPORTANTE | Cartão longo: "Gerar relatório" ficava abaixo da dobra | corrigido (rodada 1): cartão próprio "Relatório HTML" |
| D12 | T4 | designer-ui | MENOR | Nome para leitor de tela no StackPanel (ignorado); aviso de 74 sem ícone; legendas fixas longas; "Abrir de novo" sem navegador; textos em minúscula; sem "Calculando" e "Sem nota" | corrigido (rodada 1) |
| D13 | T4 | dev-senior | MENOR | Abrir relatório e Abrir pasta habilitados durante a geração; 74 escrito à mão | corrigido (rodada 1): CanExecute notificado; `ScoreRules.ErrorCap` |
| D14 | T4 | qa-tester | MENOR | Motivo "sem medidas" quando as regras de DAX falharam; mensagens de erro com texto técnico do .NET; erro no cálculo da nota derrubava as observações | corrigido (rodada 1) |
| D16 | T4 | revisor-pbi | MENOR | Falha no próprio cálculo da nota aparece como "nenhuma categoria pôde ser avaliada" | pendência (improvável; registrar na integração) |
| D15 | T4 | qa-tester | MENOR | Relatório lido durante a geração: o HTML sai com o uso anterior e o cartão muda depois | pendência aceita (janela curta; o HTML traz a hora da leitura) |
| D17 | Fase | qa-tester + designer-ui | IMPORTANTE | Com o modelo real, o cartão Qualidade (observações) ainda empurrava "Gerar relatório" para baixo da dobra | corrigido (integração): cartão "Relatório HTML" na coluna esquerda, abaixo da Composição |
| D18 | Fase | qa-tester + designer-ui | IMPORTANTE | Barras das categorias na cor de destaque do Windows (vermelha nesta máquina): 97 parecia ruim | corrigido (integração): cor pela faixa, como no HTML (`CategoryLine.Band`) |
| D19 | Fase | designer-ui | MENOR | Nota do mesmo tamanho dos contadores; "0 críticos" com ícone vermelho; dois "Abrir pasta" com destinos diferentes | corrigido (integração): nota em TitleLarge, críticos só quando há, "Abrir pasta do relatório" |
| D20 | Fase | designer-ui | IMPORTANTE | Barras do HTML sumiam na impressão (fundos não imprimem) | corrigido (integração): `print-color-adjust: exact` |
| D21 | Fase | qa-tester | MENOR | Teste do CA6 procurava só o número da nota em qualquer lugar do HTML | corrigido (integração): procura "Nota geral N de 100" |
| D22 | Fase | qa-tester | MENOR | Impressão com JS desligado deixa os `<details>` fechados; desempenho medido só no gerador, não no builder | pendência (raro; sem teste automático possível para o primeiro) |
| D23 | Fase | orquestrador | MENOR | "Crítico" nomeia a faixa da nota e a gravidade; ícone da faixa no cartão (sugestão do designer) | pendência (fase futura) |
| D24 | Fase | usuário | MENOR | Cabeçalho do HTML mostrava o caminho completo do layout (com o usuário do Windows) | corrigido (integração): só o nome do arquivo ou da pasta |

## Validação no modelo real

- 2026-12-16: modelo do usuário ("projeto", 6 tabelas, 6 medidas, layout lido) aberto no Desktop; versão de desenvolvimento só leitura: nota 96 Excelente (Uso 97, DAX 100, Modelo 98, Documentação 82), conferida à mão pelo QA. Capturas em `artifacts/qa/fase5-ajustes`.
- Pendente (⛳ usuário): gerar pelo botão do Power BI após reinstalar (CA11).
