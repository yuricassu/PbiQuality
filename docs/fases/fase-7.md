# Fase 7: Formato e descrição das medidas (1.1.0)

## Status

- **Etapa da fase:** Concluída em 19/12/2026 (commit `68e7cf4`, tag `v1.1.0`, instalada e conferida pelo usuário)
- **Em andamento agora:** nada
- **Próximo passo:** nenhum; as melhorias seguintes estão em [roteiro.md](roteiro.md).

## Objetivo

Corrigir dentro do PbiQuality os achados DOC002 (medidas sem formato) e DOC001 (medidas sem descrição), várias medidas
de uma vez, com a mesma segurança do Formatar DAX: prévia, confirmação, backup e Desfazer.

## Escopo

**Dentro:**
- Página nova **Formato e descrição**, no grupo Ações: lista de medidas e painel de edição ao lado.
- Formato escolhido numa lista fechada, para uma ou várias medidas selecionadas.
- Descrição digitada pelo usuário, com o DAX da medida à vista.
- Gravação, backup e Desfazer por propriedade.
- Botões em DOC002 e DOC001 (página Regras) que abrem a página nova já filtrada.
- Releitura sem perder o que foi digitado nem o relatório escolhido à mão em Não usados (hoje a releitura perde o
  relatório: `MainViewModel` chama `_reports.Locate` de novo).

**Fora (e por quê):**
- Descrição gerada automaticamente: repetiria a DAX e só apagaria o achado.
- Trocar formato ou descrição que já existem: a fase completa o que falta, não sobrescreve.
- Formato personalizado: exige validador e simulador.
- Formato dinâmico, formato de colunas, pastas, renomear: não são a dor atual.
- Restaurar a partir de um arquivo de backup antigo: o arquivo continua legível, sem tela para isso.
- Regras novas: outro risco (falso positivo) e outra validação; fase própria.
- Antes/depois da DAX no HTML: quem recebe o relatório quer o estado do modelo.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Regra inviolável 2 passa a dizer: "Só são gravados `Measure.Expression` (formatação), `Measure.FormatString` e `Measure.Description`; nenhuma outra propriedade ou objeto." Prévia, confirmação e backup continuam obrigatórios | Sem isso a fase não pode gravar | os três; aprovado pelo usuário |
| Uma página só para formato e descrição | Uma medida, um lugar, uma gravação | designer-ui (dev-senior aceita: T4 e T5 ficam em sequência) |
| Edição no painel, seleção múltipla na lista; descrição não tem lote | Teclado e leitura melhores; o DAX fica visível | designer-ui |
| Nada vem preenchido. Com evidência forte, o painel mostra "Sugestão", com o motivo e um botão Usar | Unidade errada engana o leitor; concilia designer-ui (sem sugestão) com analytics-engineer (só a forte) | orquestrador |
| Evidência forte: formato herdado da coluna agregada ou da medida referenciada, e contagens (`#,0`). O `0` que o Power BI põe sozinho em coluna inteira não vale como escolha em soma e média. Nunca moeda pela cultura, nem porcentagem só por `DIVIDE` | Ticket médio também é `DIVIDE`; modelo pt-BR não prova reais | analytics-engineer + dev-senior |
| Pendentes de formato = mesmo critério da DOC002 (predicado compartilhado). `Variant` e medida com erro aparecem com aviso e sem sugestão | Os números batem com a página Regras | designer-ui + dev-senior |
| Moedas na lista: R$, US$ e € | Custo baixo; R$ primeiro em modelo pt-BR | analytics-engineer |
| Descrição igual ao nome ou à DAX é recusada na tela; DOC001 (agora "sem descrição útil") também a aponta, e é a única descrição existente que a página deixa substituir, com o texto atual no "antes" | Evita sumir com o achado sem documentar | analytics-engineer |
| `MeasureChange` ganha `Property` (padrão `Expression`); contrato e gravador mudam no mesmo commit | Com o gravador antigo, um formato poderia ir parar na expressão | dev-senior |
| Última gravação guardada por propriedade | Gravar descrições não pode apagar o Desfazer do formato ou do DAX | analytics-engineer + dev-senior |
| Extrair só o fluxo confirmar → backup → gravar; sem ViewModel base | Menor risco para o Formatar DAX já validado | dev-senior |

### Lista de formatos

| Opção | Format string | Exemplo em pt-BR |
|---|---|---|
| Número inteiro | `#,0` | 1.235 |
| Inteiro sem separador (ano, código) | `0` | 2026 |
| Número com 2 casas | `#,0.00` | 1.234,50 |
| Moeda R$ (US$ e € no mesmo padrão) | `"R$"\ #,0.00;-"R$"\ #,0.00;"R$"\ #,0.00` | R$ 1.234,50 |
| Moeda R$ sem centavos | `"R$"\ #,0;-"R$"\ #,0;"R$"\ #,0` | R$ 1.235 |
| Porcentagem, 2 casas / sem casas | `0.00%;-0.00%;0.00%` / `0%;-0%;0%` | 12,50% / 13% |
| Data / data e hora (só medidas de data) | `Short Date` / `General Date` | 18/12/2026 |

Na string, `,` é sempre milhar e `.` é sempre decimal. O separador exibido segue a cultura de quem vê.
As strings são confirmadas no Desktop logo depois da T0.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | No modelo real, a página lista as 6 medidas sem formato, sem nada preenchido, e "Moeda R$" vai para as 6 com uma confirmação | usuário no modelo real | PASSOU na cópia (19/12): 7 medidas (as 6 e uma de data), nada preenchido; "Moeda R$" em lote foi para 3 com uma confirmação (as outras 3 tinham recebido formato antes, no mesmo teste; o lote com as 6 não foi repetido) |
| CA2 | Cada opção grava exatamente a string da lista | teste automático | PASSOU |
| CA3 | Antes de gravar aparecem o antes, o depois e um exemplo rotulado "Exemplo"; Cancelar não grava nem cria backup | teste automático + captura | PASSOU |
| CA4 | O backup é salvo antes e traz propriedade, valor original e novo; se falhar, nada é gravado; backup da 1.0.1 continua legível | teste automático | PASSOU |
| CA5 | Só a propriedade pedida muda no modelo (comparação do modelo inteiro antes e depois, para as 3 propriedades) | teste automático | PASSOU |
| CA6 | No Desktop, os visuais mostram o formato, o DAX fica idêntico e o formato sobrevive a salvar, fechar e reabrir | usuário no modelo real | PASSOU na cópia (19/12): €, R$ sem centavos, % sem casas e data; DAX idêntico; mantidos ao reabrir |
| CA7 | Depois de gravar e reler, DOC002 some e a nota é recalculada; DOC001 some sem mudar a nota | teste automático + modelo real | PASSOU: DOC002 sumiu (nota 96 → 99); DOC001 sumiu (nota 99) |
| CA8 | Desfazer formatos devolve as medidas a "sem formato", mesmo com descrições gravadas depois, e as descrições ficam | teste automático + modelo real | PASSOU na cópia: formatos desfeitos, descrições mantidas |
| CA9 | Medida alterada no Desktop depois da leitura, ou que ganhou formato dinâmico, é pulada e informada | teste automático | PASSOU |
| CA10 | Formato dinâmico, texto, verdadeiro/falso, oculta ou já formatada nunca aparece como pendente de formato | teste automático, um por caso | PASSOU |
| CA11 | Toda sugestão mostra o motivo; `DIVIDE` sozinho não sugere porcentagem; moeda nunca vem da cultura | teste automático | PASSOU |
| CA12 | Descrição começa vazia, a dica nunca é gravada, texto igual ao nome ou à DAX é recusado, acentos e quebras de linha voltam iguais | teste automático | PASSOU |
| CA13 | "Definir formatos" (DOC002) e "Escrever descrições" (DOC001) abrem a página filtrada | teste automático + captura | PASSOU |
| CA14 | Rascunhos e relatório escolhido à mão sobrevivem à releitura; fechar a janela com rascunho pede confirmação | teste automático | PASSOU; fechar com rascunho conferido na tela |
| CA15 | Formatar DAX segue igual (gravar, backup, Desfazer), com os testes atuais sem asserções alteradas na extração | teste automático + modelo real | PASSOU; gravar e Desfazer conferidos na cópia |

## Riscos

- **`PBI_FormatHint`** (descartado na V0): o Desktop mantém a anotação `isGeneralNumber` na medida, mas mostra e salva o
  formato gravado. Não é preciso gravar a anotação; a regra 2 fica como está.
- **Unidade automática** (visto na V0): com "Número inteiro", o cartão passou de "1,57 Mil" para "1.574". A confirmação deve
  avisar que a forma dos números nos visuais pode mudar.
- **O formato muda o que o leitor vê** nos visuais. A confirmação diz isso: "Os números não mudam; muda como aparecem nos visuais."
- **Porcentagem multiplica por 100**: aviso na opção, destacado quando a DAX já faz `* 100`.
- **Regressão no Formatar DAX** ao extrair o fluxo: tarefa própria, sem função nova.
- Itens de grupo de cálculo que usam `SELECTEDMEASUREFORMATSTRING()` podem mudar de aparência: aviso na confirmação.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão) ou sessão (worktree próprio).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Commit |
|---|---|---|---|---|---|---|---|
| T0 | Contrato e gravador por propriedade; backup compatível; regra 2 | `Core/Changes.cs`, `Tom/ModelWriter.cs`, `BackupStore.cs`, `ModelWriterTests`, `BackupStoreTests` (novo), `CLAUDE.md`, skill `pbi-tom-connection` | ⛳ regra 2 | esteira | — | Integrada | `20c056d` |
| V0 | ⛳ Gravar um formato numa cópia do arquivo e conferir no Desktop (salvar, fechar, reabrir) | acionador temporário, fora do commit | T0 | usuário | — | Concluída (18/12/2026) | |
| T1 | Catálogo de formatos e sugestão com motivo; critérios da DOC002 e DOC001 | `Analysis/Suggestions/*` (novo), `Rules/DocUsageRules.cs`, skill `dax-quality-rules`, testes | — | esteira | — | Integrada | `f7d35a2` |
| T2 | Extrair o fluxo confirmar → backup → gravar e o Desfazer, sem mudar comportamento | `Services/MeasureWriteFlow.cs` (novo), `FormatViewModel.cs`, testes | T0 | esteira | — | Integrada | `258be99` |
| T3 | Última gravação por propriedade, rascunhos e relatório preservados na releitura | `EditSession.cs` (novo), `MainViewModel.cs`, `UsageViewModel.cs`, `MainWindow.xaml.cs`, testes | T2 | esteira | — | Integrada | `d5c4f67` |
| T4 | Página Formato e descrição: lista, filtros, formato em lote, gravar e Desfazer; item de menu | `MeasureDetailsViewModel.cs` e página (novos), `MainWindow.xaml`, `PageProvider.cs`, testes | T1, T3, V0 | esteira | — | Integrada | `daea6c5` |
| T5 | Descrição na mesma página | arquivos da T4 | T4 | esteira | — | Integrada | `78b65d0` |
| T6 | Botões em Regras, textos "não altera o modelo", versão 1.1.0 e documentação | `RulesPage.xaml`, `RulesViewModel.cs`, `UnusedPage.xaml`, `Directory.Build.props`, README, CHANGELOG | T5 | esteira | — | Integrada | `e07cfed` |

Em paralelo: T1 anda junto com T0, T2 e T3. Corte possível se a fase crescer: T5 vai para uma versão seguinte.

### Critérios de aceite por tarefa

- **T0**: CA4, CA5 e CA9 no nível do gravador; vazio, null e só espaços são equivalentes em formato e descrição.
- **V0**: CA6 para uma medida; strings da lista conferidas.
- **T1**: CA2, CA10 e CA11; DOC001 aponta descrição igual ao nome ou à DAX.
- **T2**: CA15; duas telas nunca gravam ao mesmo tempo.
- **T3**: CA14; CA8 no nível do ViewModel.
- **T4**: CA1, CA3, CA7 e CA8 para formato.
- **T5**: CA12, e CA7 e CA8 para descrição.
- **T6**: CA13; versão 1.1.0 no exe, em Configurações e no HTML.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T0 | dev-senior | MENOR | Propriedade desconhecida deixava a primeira mudança em memória; faltavam asserções de formato vazio e de espaços no formato | corrigido (rodada 1) |
| D2 | T2, T3 | dev-senior | a tratar | Desfazer precisa ler a propriedade de cada mudança e partir do valor relido, não de `Reverse()` | corrigido na T2 (`MeasureWriteFlow.UndoChanges`) |
| D3 | T4 | dev-senior | a tratar | Medida pulada por formato dinâmico precisa de texto próprio | corrigido na T4 |
| D4 | T1 | dev-senior + qa-tester | IMPORTANTE | Soma e média de coluna com o formato padrão `0` sugeriam "Inteiro sem separador", escondendo milhar e decimais | corrigido (rodada 1) |
| D5 | T1 | qa-tester | IMPORTANTE | Medida com descrição repetida aparecia como "sem descrição", sem o motivo na página Medidas e fora do filtro | corrigido (rodada 1): "sem descrição útil", motivo visível, filtro com o critério da DOC001 |
| D6 | T1 | dev-senior + qa-tester | MENOR | Aviso de `* 100` falhava em `/ 100 *`, `100.00` e `/ 0.01`; texto com emoji cortado lançava exceção; faltava teste de verdadeiro/falso | corrigido (rodada 1) |
| D7 | T4 | dev-senior | a tratar | Seleção com medidas de número e de data juntas: definir a lista de formatos; usar `context.Measures`, não `Model.Tables` | corrigido na T4: um campo para números e outro para datas |
| D8 | T3 | dev-senior | a tratar | A página Formatar DAX aceita qualquer lote do mesmo modelo: filtrar a última gravação por propriedade | corrigido na T3 (`EditSession`) |
| D9 | T3 | qa-tester + dev-senior | IMPORTANTE | Reabrir o arquivo no Desktop muda o `DatabaseId` e deixava rascunhos e relatório escolhido órfãos | corrigido (rodada 1): a chave é o caminho do arquivo |
| D10 | T3 | dev-senior + qa-tester | IMPORTANTE | Rascunho de medida renomeada ou apagada sumia sem aviso | `EditSession.LostDrafts` (rodada 1); aviso na página e contagem na pergunta ao fechar: T4 |
| D11 | T3 | dev-senior | IMPORTANTE | Cancelar a troca de modelo voltava à tela antiga com o nome do outro arquivo | corrigido (rodada 1) |
| D12 | T3 | qa-tester + dev-senior | MENOR | Relatório escolhido que não lê ficava preso; mensagem errada para arquivo apagado; "Ler de novo" que falha perdia o Desfazer | corrigido (rodada 1) |
| D13 | T3 | qa-tester | MENOR | Gravação em que tudo foi pulado substitui o Desfazer anterior | mantido, como na 1.0; a página diz que nada foi gravado e onde estão os valores (T4) |
| D14 | T4 | qa-tester | a tratar | Rascunho de medida que já não é pendente precisa aparecer na lista | corrigido na T4: filtro "Não serão gravadas", com o motivo |
| D15 | T3 | qa-tester | MENOR | Arquivo aberto por Arquivo > Abrir pode não ter caminho conhecido: reabrir não recupera rascunhos nem relatório | aceito; conferir no Desktop na integração da fase |
| D16 | T4 | designer-ui + qa-tester | IMPORTANTE | Na janela mínima, avisos tiravam a lista da tela; cartão alto, nomes cortados, DAX cortado e duas rolagens juntas | corrigido (rodada 1), também na altura da Formatar DAX |
| D17 | T4 | designer-ui | IMPORTANTE | Texto e ícone do filtro marcado com pouco contraste (já existia na Formatar DAX) | corrigido nas duas páginas (rodada 1) |
| D18 | T4 | dev-senior | IMPORTANTE | Falha ao procurar as medidas deixava a página carregando e derrubava a tela inteira depois de gravar | corrigido (rodada 1) na página nova; a `FormatViewModel.LoadAsync` foi corrigida na T6 |
| D19 | T4 | dev-senior + qa-tester | IMPORTANTE | Filtrar com muitas medidas selecionadas recalculava a página uma vez por medida | corrigido (rodada 1) |
| D20 | T4 | dev-senior + qa-tester | MENOR | Setas no campo fechado trocavam todas as escolhas; "Selecionar todas" não atendia o leitor de tela; confirmação de datas falava de números; aviso de escolhas sem medida cortado em 5 | corrigido (rodada 1) |
| D21 | T4 | qa-tester | MENOR | A busca diferencia acentos ("media" não acha "média"), em todas as páginas; o selo de Formatar DAX diz "1 medidas" ao leitor de tela | busca: pendente; selo: corrigido na T6 |
| D22 | T4 | qa-tester | MENOR | Esquerda, direita, Home e End ainda trocam o formato com o campo fechado | corrigido na T5 |
| D23 | T4 | qa-tester + designer-ui | MENOR | Na janela mínima, "Formato e descrição" só aparece rolando o menu | corrigido na T5 |
| D24 | T5 | qa-tester + dev-senior | IMPORTANTE | Com só uma parte bloqueada, a linha dizia "Não será gravada" para uma medida que seria gravada; uma descrição mantida aparecia como "será substituída" | corrigido (rodada 1) |
| D25 | T5 | dev-senior | IMPORTANTE | Descartar o último rascunho bloqueado deixava uma lista vazia e contraditória | corrigido (rodada 1) |
| D26 | T5 | designer-ui + QA + dev-senior | IMPORTANTE | Aviso de recusa cortado na janela mínima e mudo para o leitor de tela; recusa escondida pelo formato escolhido; Enter na lista não levava à descrição; avisos da gravação empurravam a lista | corrigido (rodada 1) |
| D27 | T5 | os três | MENOR | Backup aberto não era o mais recente; anúncio errado ao descartar; caracteres de controle colados; filtro "A gravar" desatualizado; rascunho sem medida não podia ser copiado; textos | corrigido (rodada 1) |
| D28 | T5 | sessão | MENOR | Rodapé cortava "Ler de novo" na janela mínima depois de gravar | corrigido |
| D29 | T5 | qa-tester | MENOR | Rascunhos sem medida além do 20º não apareciam; leitor de tela podia repetir avisos a cada tecla | corrigido (rodada 2) |
| D30 | T5 | qa-tester | MENOR | O filtro "Não serão gravadas" também conta medidas gravadas em parte (a linha e o painel explicam) | aceito |
| D31 | T6 | sessão | IMPORTANTE | Na janela mínima, o detalhe de Regras (e o de Não usados, mesma estrutura) saía cortado à direita; já existia antes da fase | corrigido na T6 |
| D32 | T6 | designer, dev-senior e qa-tester | IMPORTANTE | Com o detalhe corrigido (D31), a lista de Não usados ficava estreita demais na janela mínima e a busca saía cortada (em Regras também) | corrigido (rodada 1): botões, aviso e filtros na largura toda, tabela embaixo do nome; conferido em captura |
| D33 | T6 | designer e dev-senior | IMPORTANTE | Configurações ainda dizia "Só lê o modelo" | corrigido (rodada 1) |
| D34 | T6 | dev-senior | MENOR | Página que falhou ao carregar ficava em branco quando outra página gravava e a gravação falhava | corrigido (rodada 1) |
| D35 | T6 | designer e qa-tester | MENOR | "Como corrigir" ignorava o botão logo abaixo; CHANGELOG sem "Limitações conhecidas" | corrigido (rodada 1): "Ou faça por aqui:" e nota junto do botão |
| D36 | T6 | qa-tester (reteste) | MENOR | Em Não usados: a mensagem de cópia cobria a contagem na janela mínima; o ícone "Oculto" ficou longe do nome; "Limitações conhecidas" imprecisa | corrigido (rodada 2) |
| D37 | T6 | revisor-pbi e qa-tester | MENOR | Não usados não ordena mais por tabela pelo cabeçalho | aceito: a lista já abre agrupada por tipo e tabela, e a busca acha pela tabela |
| D38 | Integração | sessão | IMPORTANTE | Leitor de tela: linhas das listas e tabelas (Tabelas, Medidas, Não usados, Formatar DAX, Regras, Visão geral) e os títulos do menu são anunciados com o nome interno da classe; já existia antes da fase | corrigido na integração; um teste cobre todos os tipos de linha |

## Validação no modelo real

- **V0, 18/12/2026, numa cópia do projeto PBIP** (feita por Claude a pedido do usuário; original intacto): 6 formatos da lista
  e 1 descrição gravados, 0 pulados. Visuais mostraram `R$`, `%` e inteiro na hora. Depois de salvar, fechar e reabrir, as
  6 strings e a descrição (acentos e quebra de linha) voltaram idênticas; o DAX não mudou. Não testados: € , R$ sem
  centavos, porcentagem sem casas, datas.

- **Integração, 19/12/2026, 1.1.0 (commit `e07cfed`) numa cópia nova do projeto PBIP** (feita por Claude a pedido do usuário; original
  intacto, conferido por SHA-256): 7 formatos e 7 descrições gravados pela tela, com as confirmações do app. Cancelar não
  gravou nem criou backup. Formatos visíveis nos cartões na hora. No TMDL salvo só mudaram `formatString` e descrições (e o
  `lineageTag` que o Desktop cria na medida nova). Reabrir manteve tudo. Desfazer de formatos, de descrição e do DAX
  conferidos. Não testado aqui: medida alterada no Desktop depois da leitura (CA9, só automático), leitor de tela real.
