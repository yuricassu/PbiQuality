# Fase 8: lista confiável (1.2.0)

## Status

- **Etapa da fase:** Concluída em 21/12/2026 (1.2.0, tag `v1.2.0`)
- **Em andamento agora:** nada
- **Próximo passo:** fase 9, quando o usuário pedir. Quadro aprovado pelo usuário em 19/12/2026. Próximas fases em [roteiro.md](roteiro.md).

## Objetivo

Tudo o que a ferramenta aponta merece atenção: o usuário dispensa, com motivo, o que decidiu aceitar, e os enganos
conhecidos deixam de aparecer. Nada é gravado no modelo nesta fase.

## Escopo

**Dentro:**
- Ignorar um ou vários achados na página Regras, com motivo; ver e desfazer.
- Duas notas lado a lado quando houver ignorados: "99 (96 sem ignorar)", no app e no HTML.
- Relatório PBIP com medidas próprias (`reportExtensions.json`): elas não viram "campo que não existe" (USO005).
- Busca sem diferença de acentos em todas as páginas.
- Ordenar Não usados por tabela, nome, tipo ou situação.
- DAX005 só vira ponto bom se houver referência a coluna ou medida.
- Backups passam a guardar o caminho do arquivo (a fase 11 precisa disso para restaurar).
- Conferência com um leitor de tela de verdade (Narrador do Windows).

**Fora (e por quê):**
- Ignorar a regra inteira: esconderia problemas futuros. Ctrl+A ignora todos os objetos atuais de uma vez.
- Prazo de validade para o ignorado: só se fizer falta.
- Ignorados ao lado do projeto, para a equipe: hoje há um usuário só; rever na fase 14.
- Comparação entre leituras e nota proporcional: fase 9.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Crítico (DAX008, USO005) **não** pode ser ignorado | DAX008 é erro informado pelo motor; na USO005 corrigimos a causa do engano. Assim o limite de 74 nunca some por um clique. O dev-senior e o designer-ui permitiriam | analytics-engineer; confirmado pelo usuário |
| Motivo obrigatório, num campo de texto com sugestões ("É intencional", "Usado em outro relatório"); sem diálogo, abre no lugar | Evita nota maquiada; a ação é reversível, então não precisa de confirmação | designer-ui + analytics-engineer |
| As duas notas aparecem sempre que houver ignorados | Ignorar tudo daria 100 sem explicação | os três |
| Ignorado continua no `RuleRun`, em lista própria; o filtro fica entre `RuleEngine.Run` e a tela | App, nota e HTML partem do mesmo resultado; regra com tudo ignorado não pode virar ponto bom (`SplitOk`) | dev-senior + analytics-engineer |
| Objeto reconhecido pelo `LineageTag` e, sem ele, pelo nome | Renomear não perde a decisão. O retrato passa a guardar o `LineageTag` | analytics-engineer |
| Nas regras de DAX, guardar a assinatura dos tokens: se o DAX mudar, o achado volta, com o motivo antigo à vista | A decisão valia para aquele DAX; só formatar não conta como mudança | analytics-engineer |
| Guardar por caminho do arquivo em `%LOCALAPPDATA%\PbiQuality\ignored` | O `DatabaseId` muda a cada abertura do Desktop | dev-senior |
| Sem caminho conhecido, vale só na sessão, com aviso; arquivo movido ou renomeado oferece copiar a lista | Casar só pelo nome poderia misturar arquivos | dev-senior + analytics-engineer |
| Não usados continua mostrando o objeto ignorado, com "Ignorado: motivo" na situação e contagem separada | A página é o inventário completo; sumir com o objeto esconderia a informação | designer-ui |
| Ignorado em DOC002 ou DOC001 sai dos pendentes de Formato e descrição | Os números têm de bater com Regras (decisão da fase 7) | analytics-engineer |
| Ordenação por uma caixa "Ordenar por", sem coluna nova | Na janela mínima não cabe mais uma coluna (D32 da fase 7) | designer-ui |

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Sem motivo, o botão Ignorar fica desabilitado; Esc cancela | teste automático + captura | ok |
| CA2 | Ignorar uma medida da DOC002 a tira de Regras, do desconto e dos pendentes de formato; "Voltar a avaliar" restaura tudo | teste automático + captura | ok |
| CA3 | Havendo ignorados, app e HTML mostram as mesmas duas notas e a mesma quantidade; o HTML lista os motivos | teste automático + captura | ok |
| CA4 | Regra com todos os achados ignorados nunca aparece como ponto bom | teste automático | ok |
| CA5 | DAX008 e USO005 não oferecem Ignorar | teste automático | ok |
| CA6 | Ignorados sobrevivem a fechar e reabrir o Desktop e a renomear um objeto com `LineageTag` | teste automático + cópia real | ok: testes e cópia real reaberta no Desktop pelo botão (21/12/2026) |
| CA7 | Mudar o DAX traz o achado de volta com o motivo antigo; só formatar, não | teste automático | ok |
| CA8 | Um objeto novo com o mesmo problema aparece, mesmo depois de ignorar todos os atuais | teste automático | ok |
| CA9 | Arquivo de ignorados ilegível: aviso, nada fica ignorado e o arquivo não é sobrescrito. Duas janelas não perdem dados uma da outra | teste automático | ok |
| CA10 | "media" acha "média", e o contrário, em todas as buscas | teste automático | ok |
| CA11 | Não usados ordena por tabela nos dois sentidos, também pelo teclado e na janela mínima; copiar e CSV seguem a ordem | teste automático + captura | ok |
| CA12 | DAX005: modelo só com constantes ou `COUNTROWS ( Vendas )` dá "não se aplica"; com `SUM ( Vendas[Valor] )`, ponto bom | teste automático | ok |
| CA13 | Medida definida só no relatório não gera USO005; um campo que não existe de verdade continua gerando | teste automático | ok |
| CA14 | O Narrador lê nome, motivo e avisos da parte nova e das listas | usuário com o Narrador ligado | ok: textos e avisos conferidos pela automação da interface e ouvidos pelo usuário com o Narrador (21/12/2026) |

## Riscos

- Nota maquiada: coberto pelas duas notas, pelo motivo obrigatório e pelo Crítico fora.
- `SplitOk` elogiar o que foi ignorado: CA4.
- Identidade do arquivo: aberto por dentro do Desktop, o caminho é desconhecido; depois de "Salvar como", pode estar velho.
  Se o nome não bater com o título da janela, tratar como desconhecido.
- `reportExtensions.json` sem amostra real: o formato vem da documentação; a validação com um arquivo real fica na fase 10.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão) ou sessão (worktree próprio).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Commit |
|---|---|---|---|---|---|---|---|
| T0 | Tipos e filtro dos ignorados, `LineageTag` no retrato, duas notas | Core `Ignoring.cs`, `ModelSnapshot.cs`; Tom `TomSnapshotMapper.cs`; Analysis `IgnoreFilter.cs`, `RuleEngine.cs`, `Report/*` | — | esteira | — | Integrada | `e0340a6` |
| T1 | Busca sem acento | App `TextSearch.cs`, `Items.cs`, `RulesViewModel.cs`, `UsageViewModel.cs`, `FormatViewModel.cs`, `MeasureDetailsViewModel.cs` | — | esteira | — | Integrada | `e0340a6` |
| T2 | DAX005 e população | Analysis `DaxRules.cs`, `RulePopulation.cs`; skill de regras | — | esteira | — | Integrada | `e0340a6` |
| T3 | Campos do relatório fino | ReportLayout `ReportReader.cs`, `ReportUsage.cs`; Analysis `UsageAnalyzer.cs`; skill de layout | — | esteira | — | Integrada | `e0340a6` |
| T4 | Guardar os ignorados; caminho no backup | App `Services/IgnoreStore.cs`, `JsonFiles.cs`, `BackupStore.cs`, `MeasureWriteFlow.cs`, `ModelIdentity.cs`, `EditSession.cs` | T0 | esteira | — | Integrada | `e0340a6` |
| T5 | Ignorar na página Regras | App `RulesViewModel.cs`, `RulesPage.xaml`, `ModelViewModel.cs`, `MainViewModel.cs`, `App.xaml.cs` | T0, T1, T4 | esteira | — | Integrada | `e0340a6` |
| T6 | Avisos na Visão geral e no HTML | App `QualityReportViewModel.cs`, `OverviewPage.xaml`; Html `HtmlReportWriter.cs`, `report.css`; skill do HTML | T0, T5 | esteira | — | Integrada | `e0340a6` |
| T7 | Ordenação e ignorados em Não usados; pendentes de Formato e descrição | App `UsageViewModel.cs`, `UnusedPage.xaml`, `MeasureDetailsViewModel.cs` | T1, T5 | esteira | — | Integrada | `e0340a6` |
| T8 | Narrador, textos, versão 1.2.0 | `CHANGELOG.md`, `README.md`, `CLAUDE.md`, versão; ajustes pontuais | todas | esteira | — | Integrada | `e0340a6`, `f9bd8b8`, `40927bd` |

Juntas, sem tocar os mesmos arquivos: **T0 + T1 + T2**, com T3 logo que uma vagar; depois T4; depois T5; por fim T6 e T7.
Nenhuma tarefa é grande e isolada o bastante para valer uma sessão paralela.

### Critérios de aceite por tarefa

- **T0**: CA4, CA5, CA7 e CA8 no nível dos tipos; nota sem ignorados igual à de hoje; retratos antigos continuam sendo lidos.
- **T1**: CA10; tempo da busca medido num modelo com 1.000 medidas.
- **T2**: CA12; a nota não muda em nenhum modelo de teste.
- **T3**: CA13; arquivo ausente ou inválido não impede a leitura do relatório.
- **T4**: CA6 e CA9; gravação completa ou nenhuma, e arquivo ilegível guardado à parte antes de gravar outro; backups antigos continuam legíveis.
- **T5**: CA1, CA2 (parte de Regras) e CA5 na tela; desfazer logo depois de ignorar; tudo pelo teclado.
- **T6**: CA3; textos iguais no app e no HTML.
- **T7**: CA11 e CA2 (parte de Formato e descrição); contagens de Regras e das duas páginas batem.
- **T8**: CA14; todos os critérios da fase no conjunto.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T0 | dev-senior e qa-tester | IMPORTANTE | Ignorar milhares de achados era lento (21 s com 3.000 medidas): ids e DAX do modelo remontados a cada achado | corrigido (rodada 1): montados uma vez por chamada |
| D2 | T0 | dev-senior e qa-tester | IMPORTANTE | Achado sobre vários objetos (MOD008, DOC003) escondia medidas novas depois de ignorado | corrigido (rodada 1): guarda os objetos aceitos; um a mais traz o achado de volta |
| D3 | T0 | dev-senior e qa-tester | IMPORTANTE | Ignorar de novo um achado que voltou podia não funcionar; segunda nota sem nada ignorado na lista; regras só com ignorados fora da contagem do relatório | corrigido (rodada 1) |
| D4 | T1 | qa-tester | MENOR | Um acento sozinho na busca achava tudo | corrigido (rodada 1) |
| D5 | T0 | qa-tester | MENOR | Renomear uma coluna citada muda o DAX e traz de volta os ignorados das regras de DAX; item de cálculo é reconhecido só pelo nome | aceito: coerente com o CA7; a tela diz que o DAX mudou |
| D6 | T1 | qa-tester | MENOR | "no" não acha "Nº" (º e ª não são acentos) | aceito: igual à busca do HTML |
| D7 | T4 | qa-tester | IMPORTANTE | Ler a lista enquanto outra janela gravava podia perder uma gravação; nome longo, caminho equivalente e lista danificada tratados errado | corrigido (rodada 1): trava também na leitura, nome curto, caminho normalizado |
| D8 | T4 | dev-senior | IMPORTANTE | "Salvar como" perdia os rascunhos; arquivo renomeado na mesma pasta não era oferecido; lista de versão mais nova era posta de lado | corrigido (rodada 1) |
| D9 | T5 | dev-senior | IMPORTANTE | "Ler de novo" não percebia "Salvar como" | corrigido (rodada 1): identifica o arquivo de novo pela porta |
| D10 | T5 | dev-senior | IMPORTANTE | O motivo digitado e a seleção se perdiam quando a leitura do relatório terminava | corrigido (rodada 1) |
| D11 | T5 | designer-ui e dev-senior | IMPORTANTE | Foco perdido depois de ignorar, desfazer ou voltar a avaliar; aviso e erro fora da vista | corrigido (rodada 1): foco no Desfazer ou na próxima linha, erro ao lado do botão |
| D12 | T7 | dev-senior | IMPORTANTE | A linha da medida em Formato e descrição continuava com o texto antigo depois de ignorar | corrigido (rodada 1) |
| D13 | T5 | dev-senior e qa-tester | MENOR | Lista danificada posta de lado ao só abrir o arquivo; Esc não cancelava a partir dos botões; seleção não reaparecia ao voltar à página | corrigido (rodada 1) |
| D14 | T5 | qa-tester | MENOR | Em relatório sem visuais, Regras conta também os ignorados de uso; a nota e o HTML, só os das categorias avaliadas | aceito: a categoria não tem nota nesse caso |
| D15 | T5 | qa-tester | MENOR | Renomear uma medida citada na MOD008 traz o achado de volta | aceito: a tela diz "objetos novos ou renomeados" |
| D16 | T8 | teste da versão instalada | IMPORTANTE | Os botões que abrem os grupos de Regras e de Segurança e o do menu lateral não tinham nome para o leitor de tela | corrigido: `ToggleName` dá nome ao botão interno; conferido na tela em Regras e no menu, e por teste no cartão (Segurança usa o mesmo) |
| D17 | T8 | usuário | pedido | Botão em Configurações para ligar e desligar o Narrador do Windows | feito: liga pelo `Narrator.exe` e desliga pelo atalho do Windows (Ctrl+Win+Enter), porque não há outra forma oficial; ligado e desligado de verdade em 21/12/2026 |

## Validação no modelo real

Em 21/12/2026, com a 1.2.0 instalada e uma cópia de um projeto PBIP real, aberta pelo botão do Desktop: ignorar com motivo,
fechar e reabrir os dois programas (o achado continuou ignorado), voltar a avaliar pelo teclado e Esc no painel do motivo.
Nada foi gravado no modelo.
