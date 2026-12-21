# Fase 11: metadados na nota e restaurar backup (1.5.0)

## Status

- **Etapa da fase:** 1.5.0 concluída em 21/12/2026 (tag `v1.5.0`); 1.5.1 não iniciada
- **Em andamento agora:** nada
- **Próximo passo:** quadro de tarefas da 1.5.1 (⛳ aprovação do usuário): trocar o que já existe e formato próprio

## Objetivo

Mostrar o que falta descrever no modelo inteiro (tabelas, colunas e medidas), com a falta descontando da nota, e permitir voltar a
valores de um backup antigo, mesmo depois de fechar a ferramenta.

## Escopo

**Dentro:**
- Regras DOC005 (tabela sem descrição útil) e DOC006 (coluna sem descrição útil); a DOC001 (medida) passa a descontar.
- Cobertura na Visão geral e no HTML: "Com descrição: 7 de 8 medidas · 0 de 4 tabelas · 0 de 9 colunas".
- Lista para trabalhar fora da ferramenta: copiar e CSV, com a descrição atual.
- Restaurar um backup: escolher, comparar com o modelo, marcar as medidas, confirmar.

**Fica para a 1.5.1 (dividida com o OK do usuário):**
- Trocar formato ou descrição que já existem. Troca de formato em lote sim; de descrição, uma por vez.
- Formato próprio, com validador e exemplo.

**Fora (e por quê):**
- Escrever descrição de tabela e coluna pela ferramenta: é a fase 12, porque muda a regra 2.
- Apagar backups pela ferramenta: cada um tem cerca de 1 KB, e apagar é a única ação sem volta. Configurações abre a pasta.
- Restaurar DAX com fórmula diferente: a regra 2 só permite gravar DAX como formatação. A tela mostra o texto guardado para copiar.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Gravidade: medidas e tabelas em Atenção, colunas em Leve. No máximo 7 pontos da nota geral, ou 9 sem relatório lido (os pesos se redistribuem); o projeto de teste vai de 97 para cerca de 94 | Tabelas são poucas e aparecem primeiro para quem usa; colunas são muitas | roteiro, analytics-engineer; aprovado pelo usuário |
| Dividir: 1.5.0 com metadados e restaurar; 1.5.1 com trocar valores e formato próprio | Restaurar é a rede de proteção de trocar, então vem antes | dev-senior e analytics-engineer; aprovado pelo usuário |
| Tabelas que não contam: ocultas, sem coluna visível (mesmo com medidas), data automática, parâmetro de campo, tabela de opções digitada em DAX sem relacionamento (como a do parâmetro "e se") e tabela só de medidas | Não precisam de explicação; acusar seria ruído | analytics-engineer |
| Colunas que não contam: ocultas, de tabela que não conta, chave do lado "muitos" (a MOD010 já manda ocultar), internas de grupo de cálculo e partes de data na tabela de datas | "Ano = o ano" não ajuda ninguém | analytics-engineer |
| Repetir o nome conta como falta; em coluna e tabela calculadas, repetir o DAX também. Sem tamanho mínimo | Mesmo critério da DOC001 | analytics-engineer |
| Ignorado não conta como descrito na cobertura: aparece à parte | A cobertura diz o fato; a nota respeita o que foi ignorado | designer-ui, analytics-engineer |
| A versão do cálculo sobe para 3, com o aviso da fase 9 | Notas de cálculos diferentes não se comparam | dev-senior |
| O valor restaurado é o `Before` do backup. Marcada: ainda tem o valor que a ferramenta gravou. Desmarcada: mudou desde então | Não apagar trabalho mais novo sem querer | dev-senior |
| Backup de outro arquivo é recusado. Sem caminho, ou com arquivo de origem que não existe mais (renomeado ou movido), pede confirmação extra e diz quantas medidas batem | Quem renomeou o arquivo não pode ficar preso | dev-senior; renomeado: sessão principal |
| O backup passa a dizer o que o criou: gravação, Desfazer ou restauração | Backup de Desfazer guarda os valores ao contrário e confunde | dev-senior |
| Só aparecem os backups da pasta do PbiQuality, sem "procurar outro arquivo" | Backup de fora pode ser copiado para a pasta; evita mais um caminho de entrada | sessão principal |
| A comparação é por medida e propriedade, uma linha para cada | Uma medida pode ter o formato intacto e a descrição já alterada | sessão principal |
| Página própria, aberta por "Restaurar de um backup…" em Formato e descrição e em Formatar DAX; o resultado e o Desfazer ficam nessas páginas | É uma tarefa rara: não precisa de item no menu | designer-ui |
| Backup sem origem e sem nenhuma medida deste modelo não aparece: conta como de outro arquivo | Não há o que restaurar dele | dev-senior |
| Restaurar usa o `MeasureWriteFlow` que já existe, que agora recusa DAX com outra fórmula, venha de onde vier | Um só caminho de gravação: prévia, confirmação e backup novo | dev-senior |

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | DOC005 e DOC006 têm caso que dispara, que não dispara e um para cada exclusão da tabela de decisões | teste automático | PASSOU (qa-tester, 21/12/2026) |
| CA2 | A população de cada regra contém todo objeto que pode virar achado | teste automático | PASSOU (qa-tester, 21/12/2026) |
| CA3 | Cobertura, página Regras e HTML mostram os mesmos números, com ignorados à parte; nunca "0 de 0" | teste automático e captura | PASSOU (qa-tester, 21/12/2026) |
| CA4 | Nota exata num modelo de teste; as três regras juntas nunca tiram mais que o máximo da gravidade escolhida | teste automático | PASSOU (qa-tester, 21/12/2026) |
| CA5 | Na primeira leitura da 1.5.0, o cartão diz que o cálculo mudou e nenhuma descrição aparece em "Novos" ou resolvidos | teste automático e captura | PASSOU (qa-tester, 21/12/2026) |
| CA6 | Medida que o usuário já ignorou na DOC001 continua ignorada | teste automático | PASSOU (qa-tester, 21/12/2026) |
| CA7 | Com 300 colunas sem descrição, a lista abre sem travar, por tabela, e Copiar e CSV seguem a tela | teste e captura | PASSOU (qa-tester, 21/12/2026) |
| CA8 | Restaurar mostra atual × guardado; a que mudou vem desmarcada; a que não existe mais não pode ser marcada; DAX com fórmula diferente não é gravado | teste automático e captura | PASSOU (qa-tester, 21/12/2026) |
| CA9 | Backup de outro arquivo é recusado; sem caminho ou com origem renomeada pede confirmação extra | teste automático | PASSOU (qa-tester, 21/12/2026) |
| CA10 | Backup estragado, editado à mão ou com propriedade fora da lista é recusado com o motivo em português, sem gravar nada | teste automático | PASSOU (qa-tester, 21/12/2026) |
| CA11 | Restaurar cria um backup novo, pode ser desfeito, e o texto não diz "formatadas" nem "sem formato" quando não é o caso | teste automático | PASSOU (qa-tester, 21/12/2026) |
| CA12 | Backups de antes da 1.1.0 e da 1.2.0 abrem | teste com arquivos desses formatos | PASSOU (qa-tester, 21/12/2026) |
| CA13 | 960x640 e 1200x780, dois temas, só com teclado | capturas, qa-tester | PASSOU (qa-tester, 21/12/2026) |
| CA14 | Restaurar formato e descrição de verdade, fechar e abrir a ferramenta no meio | cópia de teste; ⛳ gravação confirmada pelo usuário | PASSOU (21/12/2026) |

## Riscos

- **A nota cai ao atualizar.** O cartão diz por quê e onde escrever: medidas pela ferramenta; tabelas e colunas no Power BI Desktop, até a 1.6.0.
- **Descrição vazia de sentido, só para subir a nota.** Repetir o nome não vale, e a tela não comemora 100%.
- **Restaurar no modelo errado.** Caminho, contagem do que bate e confirmação extra.

## Teste antecipado do formato próprio (V0, 21/12/2026)

Feito num modelo de teste, só na memória, com 31 textos. **O motor grava qualquer texto sem recusar**: o erro só aparece no visual.

| Texto | Como fica 1234567,891 |
|---|---|
| `#,0.00` | 1.234.567,89 |
| `#,0.0,," Mi"` | 1.234.567,9 Mi: com casas decimais, o `FORMAT` não dividiu por milhão; falta ver o visual |
| `#,0," mil"` | 1.235 mil |
| `#.##0,00` (jeito brasileiro) | 1234567,89100 |
| `abc` | ab15/02/5280 21:23:02 |

- Por isso o validador é obrigatório, e o jeito brasileiro precisa de aviso próprio.
- O exemplo pode vir do próprio motor, por uma consulta `FORMAT` só de leitura, em vez de uma imitação em .NET.
- Falta ver, antes da 1.5.1: a aparência num cartão e numa tabela (o visual pode diferir do `FORMAT`) e se o painel do Desktop
  acompanha a troca numa medida com a anotação `PBI_FormatHint`, que a regra 2 não deixa gravar.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Etapa | Commit |
|---|---|---|---|---|---|---|
| T1 | Regras de descrição e nota (M) | `DescriptionText.cs`, `DocUsageRules.cs`, `RulePopulation.cs`, `QualityScore.cs`, skill `dax-quality-rules` | — | esteira | Integrada | `52330b2` |
| T2 | Cobertura e lista (M) | novo `Overview/MetadataCoverage.cs`; Visão geral, Regras (Copiar e CSV), `Html`, skill `quality-report-html` | T1 | esteira | Integrada | `0039f34` |
| T3 | Ler o backup e comparar (G) | novos `BackupReader.cs` e `RestorePlanner.cs`; `BackupStore.cs`, `MeasureWriteFlow.cs`, `WriteNotice.cs`, `DaxFormatter.cs` | — | esteira | Integrada | `78fd3c1` |
| T4 | Tela de restaurar (M) | novos `RestorePage.xaml` e `RestoreViewModel.cs`; entradas em Formato e descrição e em Formatar DAX; Configurações | T3 | esteira | Integrada | `53c5378` |
| T5 | Versão 1.5.0 e textos (P) | `Directory.Build.props`, `CHANGELOG.md`, `README.md`, `CLAUDE.md`, skills | T1 a T4 | esteira | Integrada | `9ab2985` |

T1 e T3 andam juntas; depois T2 e T4. Na 1.5.1: trocar o que existe (G) e formato próprio (M), que tocam os mesmos arquivos e não
podem correr juntas.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | qa-tester | MENOR | O quadro dizia "no máximo 7 pontos", mas sem relatório lido são 9 | corrigido no texto |
| D2 | T1 | dev-senior | MENOR | Dimensão digitada em DAX (`DATATABLE`) e relacionada ficava fora da conta | corrigido (rodada 1) |
| D3 | T3 | qa-tester | MENOR | Medida cujo nome só mudou de maiúscula para minúscula aparecia como "não existe mais" | corrigido (rodada 1) |
| D4 | T3 | qa-tester | MENOR | Backup editado com dois valores para a mesma medida era aceito, com o primeiro | corrigido (rodada 1): recusado, como sem data |
| D5 | T3 | dev-senior | MENOR | Desfazer uma restauração dizia "como antes da gravação" | corrigido (rodada 1) |
| D6 | T3 | dev-senior | MENOR | Descrição de backup editado à mão com caractere de controle faz o Desktop recusar o lote, sem dizer qual | aceito: nada é gravado, e limpar mudaria um valor que veio do modelo |
| D7 | T2 | qa-tester, dev-senior | MENOR | Com um relatório que não abre, o CSV dizia "Não" para coluna que talvez esteja nele | corrigido (rodada 1): fica em branco |
| D8 | T2 | designer-ui | MENOR | O cartão repetia as descrições que faltam logo abaixo da cobertura | corrigido (rodada 1): só a cobertura; Regras mostra todas |
| D9 | T2 | designer-ui | MENOR | Aviso de cálculo novo ocupava 5 linhas; "comparadas com hoje às 19:05" | corrigido (rodada 1) |
| D10 | T4 | dev-senior, qa-tester | IMPORTANTE | Erro inesperado ao ler a pasta aparecia como "nenhum backup" | corrigido (rodada 1): mostra o erro e "Procurar de novo" |
| D11 | T4 | qa-tester, dev-senior | MENOR | Duas leituras da pasta ao mesmo tempo: a mais antiga podia vencer | corrigido (rodada 1): não começa outra enquanto uma roda |
| D12 | T4 | qa-tester | MENOR | Restaurar DAX e formato juntos leva só a Formato e descrição | aceito: a ferramenta não cria backup misto, só um editado à mão |
| D13 | T4 | dev-senior | MENOR | Comentário repetido no DAX não contava como perda; backup de 1.000 medidas demorava a abrir | corrigido (rodada 1) |
| D14 | T4 | designer-ui | MENOR | Valor vazio parecia texto; tabela sem rótulo; confirmação repetida; texto cortado sem dica | corrigido (rodada 1) |
| D15 | T5 | revisor-pbi | IMPORTANTE | O CHANGELOG dizia que backup de arquivo salvo com outro nome pede confirmação; ele não aparece enquanto o arquivo antigo existir | corrigido no texto (limitações) |

## Validação na cópia de teste (CA14)

Feita em 21/12/2026 na cópia do projeto PBIP, com as quatro gravações autorizadas pelo usuário ("Pode gravar"). Depois de cada
uma, o modelo foi lido por fora da ferramenta: só mudou o valor escolhido.

| Passo | Resultado |
|---|---|
| Restaurar o formato de [soma_venda], de um backup deste arquivo | "(sem formato)" → "Número com 2 casas"; a janela foi para Formato e descrição, com Desfazer |
| Fechar e abrir a ferramenta | O backup novo aparece na lista, com "Feito antes de restaurar outro backup" |
| Restaurar só 1 de 7 descrições, de um backup sem origem | O botão só ligou depois de confirmar que o backup é deste modelo; a descrição de [media_argentina] ficou vazia |
| Desfazer a descrição | Voltou ao texto de antes |
| Voltar o formato pelo backup criado no primeiro passo | "(sem formato)" de novo |

No fim, os formatos, as descrições e o DAX das 8 medidas ficaram iguais aos do começo, e a pasta tem quatro backups novos (três de
restauração e um de Desfazer). O arquivo não foi salvo no Power BI Desktop.

Instalada em 21/12/2026. O programa instalado abriu na cópia de teste com a nota 94, a cobertura e a lista de backups. O usuário
recebeu o roteiro de conferência pelo botão do Power BI e deu o OK para a tag `v1.5.0`.
