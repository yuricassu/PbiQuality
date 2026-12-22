# Fase 12: ajustar colunas e descrever o modelo inteiro (1.6.0)

A segunda metade (pastas das medidas, formato de coluna e descrições por planilha) é a 1.6.1, com registro próprio.

## Status

- **Etapa da fase:** Concluída em 22/12/2026 (regra 2 nova e quadro aprovados pelo usuário no mesmo dia)
- **Em andamento agora:** nada; a 1.6.0 está instalada e foi vista pelo botão do Power BI
- **Próximo passo:** tag `v1.6.0` ⛳; depois, planejar a 1.6.1

## Objetivo

Corrigir pela ferramenta o que ela já aponta em colunas e tabelas: ocultar chaves, tirar a soma automática que não faz sentido e
escrever as descrições que faltam, com a mesma prévia, confirmação, backup, Desfazer e Restaurar das medidas.

## Mudança da regra 2 (aprovada em 22/12/2026)

Antes: "Só são gravados `Measure.Expression` (formatação), `Measure.FormatString` e `Measure.Description`; nenhuma outra
propriedade ou objeto."

Agora: "Só são gravados `Measure.Expression` (formatação), `Measure.FormatString`, `Measure.Description`, `Column.IsHidden`,
`Column.SummarizeBy` (só para "Não resumir"; Desfazer e Restaurar devolvem o valor anterior), `Column.Description` e
`Table.Description`; nenhuma outra propriedade ou objeto."

- Prévia, confirmação e backup continuam obrigatórios. Nada é criado, renomeado nem excluído.
- `IsHidden` vai de visível para oculta; o contrário só por Desfazer e Restaurar.
- `Measure.DisplayFolder` e `Column.FormatString` ficam para a 1.6.1, com OK próprio.
- Muda junto: `CLAUDE.md`, `revisor-pbi` e a skill `pbi-tom-connection`.

## Escopo

**Dentro (1.6.0):**
- Página nova "Colunas e tabelas", no grupo Ações.
- Ocultar colunas, uma ou várias (MOD010 e MOD007).
- "Não resumir", uma ou várias (MOD004), se a V0 provar que o Power BI não desfaz.
- Descrição de tabela e de coluna, uma por vez (DOC005 e DOC006), com o contexto ao lado: tipo, DAX, relacionamentos e onde é usada.
- Atalhos nas regras MOD004, MOD007, MOD010, DOC005 e DOC006 para a página já filtrada.
- Desfazer e Restaurar para colunas e tabelas.

**1.6.1:**
- Pasta de exibição da medida (DOC003), com subpasta e renomear pasta.
- Formato de coluna, com o validador da 1.5.1.
- Descrições preenchidas numa planilha (CSV), com prévia.

**Fora:**
- Renomear objetos: quebra relatórios.
- Ocultar tabelas e medidas; categoria de dados; classificação; hierarquias: nenhuma regra pede.
- Mostrar colunas já ocultas: convida a desfazer a boa prática. Desfazer e Restaurar cobrem o engano.
- Escolher outro resumo (média, contagem): nenhuma regra pede.
- Rascunho automático de descrição: viraria texto copiado só para subir a nota. Redação com IA é da fase 18.
- MOD004 e MOD007 com "Desencorajar medidas implícitas" ligado: podem ser falso positivo, mas o retrato não lê essa opção. Vai para a fase 13.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Dividir em 1.6.0 e 1.6.1 | A 1.6.0 fecha as regras de coluna e tabela; pastas pedem outra tela | analytics-engineer, dev-senior |
| Página nova, "Colunas e tabelas" | Coluna e medida têm propriedades diferentes; "Ajustar colunas" esconderia a descrição de tabela | designer-ui |
| Na tela, ocultar vem antes de descrever | Coluna oculta não precisa de descrição na DOC006 | analytics-engineer |
| Ocultar em lote pelo atalho só com relatório lido. À mão, sempre pode, com aviso | Sem o relatório, não se sabe quem usa a coluna. Substitui o limite de 20 colunas, que seria arbitrário | sessão principal, a partir do analytics-engineer |
| No lote, coluna usada em visual vem desmarcada, com o motivo | Pode ser o único lugar daquele campo (nº do pedido) ou uma faixa numérica | analytics-engineer |
| Não deixa ocultar a última coluna visível de uma tabela sem medidas visíveis | A tabela sumiria do painel de campos | analytics-engineer |
| A prévia diz em quantos visuais a coluna aparece, não se eles a somam | A leitura dos relatórios não guarda a agregação | sessão principal |
| Um só enum fechado, com o objeto no nome (`ColumnIsHidden`), travado por teste | Par proibido não compila; as fases 16 e 18 terão de mudar a regra 2 às claras | dev-senior |
| Os nomes do enum vão direto para o backup, sem conversor nem número de formato | Os das medidas não mudam, e os novos já são recusados pela 1.5.1 | sessão principal, simplificando o dev-senior |
| No backup, colunas e tabelas têm nome próprio (`ColumnIsHidden`); medidas mantêm o de hoje | A 1.5.1 leria uma descrição de coluna como de medida com o mesmo nome. Assim recusa o arquivo inteiro | dev-senior (conferido no código) |
| As listas da página vêm dos próprios achados das regras | Os números batem sempre com a página Regras | sessão principal |
| T5, T6 e T7 desenvolvidas e testadas juntas | Mexem nos mesmos arquivos | sessão principal |
| Lista plana, com a linha da tabela antes das colunas dela | A linha da tabela também é selecionável, para descrever; cabeçalho de grupo não seria | sessão principal |
| A anotação `SummarizationSetBy` não é gravada sem outro OK | Está fora da regra 2 | dev-senior |

## O que se sabe antes da V0

- A página da Microsoft (atualizada em 12/03/2026) diz que as gravações por ferramentas externas têm suporte total e avisa que, em
  casos raros, mudar os metadados por fora pode causar inconsistência:
  <https://learn.microsoft.com/pt-br/power-bi/transform-model/desktop-external-tools>
- Nos projetos de teste, todas as colunas têm `SummarizationSetBy = Automatic`: foi o Power BI que escolheu o resumo. Não achamos
  documentação que diga se ele desfaz a troca ao salvar, reabrir ou atualizar.

## Resultado da V0 (22/12/2026): aprovada

Projeto PBIP só de teste (`artifacts/v12`), Power BI Desktop, modelo lido por fora depois de cada passo. Gravado: ocultar 2 colunas,
"Não resumir" em 6, descrição de 3 colunas e de 2 tabelas; com coluna de dados, coluna calculada, coluna de tabela calculada, com e
sem a anotação `SummarizationSetBy`.

| Passo | Resultado |
|---|---|
| Gravar | os 4 tipos de valor mudaram; anotações iguais |
| Atualizar esquema e dados (conferido pela hora das partições) | nada voltou |
| Salvar | os valores estão no arquivo |
| Fechar, reabrir e atualizar de novo | nada voltou |
| Visuais que já usavam as colunas (tabela com soma, dois cartões de soma) | iguais |
| Painel do Power BI em `ano` | "Não resumir" e a descrição na dica; as colunas ocultas saíram da lista |

A anotação não precisa ser gravada. Não testado: arquivo .pbix e DirectQuery.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Só mudam as propriedades aprovadas, nos objetos escolhidos | teste que compara o modelo inteiro antes e depois; leitura por fora na cópia | passou (testes e cópia) |
| CA2 | Um visual que usa uma coluna continua igual depois de ela ser oculta | Power BI, na cópia | passou (V0 e pela ferramenta, na cópia) |
| CA3 | "Não resumir" continua depois de salvar, reabrir e atualizar os dados, e os visuais que já usam a coluna não mudam | V0 e Power BI, na cópia | passou (V0 e pela ferramenta, na cópia) |
| CA4 | Antes de ocultar, a tela diz em que relatórios e páginas a coluna aparece, ou que nenhum relatório foi lido | teste e captura | passou |
| CA5 | O atalho não marca em lote sem relatório lido, e deixa desmarcada a coluna usada em visual | teste | passou |
| CA6 | Não oculta a última coluna visível de uma tabela sem medidas visíveis, nem somando várias escolhas do mesmo lote | teste | passou |
| CA7 | Grupo de cálculo, parâmetro de campo e tabela de data automática não podem ser alterados, e a tela diz por quê | teste e captura | passou |
| CA8 | Descrição que só repete o nome (ou tabela e nome) não é gravada, e a tela diz por quê | teste | passou |
| CA9 | Corrigir MOD004, MOD007, MOD010, DOC005 e DOC006 tira o achado na releitura e conta como resolvido | teste e captura | passou |
| CA10 | Desfazer e Restaurar devolvem cada valor exatamente | teste e cópia | passou (testes e cópia) |
| CA11 | Backups da 1.0 à 1.5.1 continuam abrindo; a 1.5.1 recusa um backup com colunas, sem restaurar parte dele | teste | passou |
| CA12 | Formato e descrição continua como na 1.5.1 | testes atuais e qa-tester | passou |
| CA13 | 3.000 colunas: filtrar, selecionar tudo e marcar para ocultar em até 0,5 s | teste com tempo | passou |
| CA14 | 960x640 e 1200x780, claro e escuro, só com o teclado e com nomes para o Narrador | captura e automação | passou; Narrador não testado ao vivo |

## Riscos

- **O Power BI desfazer o "Não resumir".** A V0 vem primeiro. Se desfizer, ⛳ o usuário escolhe: tirar da 1.6.0 ou aprovar também a anotação.
- **Ocultar o que alguém usa** num relatório que a ferramenta não leu. Aviso claro, lote restrito e Restaurar.
- **Regressão em Formato e descrição** ao separar o código comum. A T3 não muda comportamento e mantém os testes de hoje.

## Quadro de tarefas

| Id | Tarefa | Arquivos / área | Depende de | Modo | Etapa | Commit |
|---|---|---|---|---|---|---|
| G0 | ⛳ Regra 2 nova | `CLAUDE.md`, `revisor-pbi`, skill `pbi-tom-connection` | OK do usuário | esteira | Integrada | 3973196 |
| V0 | Prova na cópia: gravar cada propriedade, salvar, reabrir e atualizar os dados | nenhum do projeto; resultado neste arquivo | G0 | esteira | Integrada | 3973196 |
| T0 | Alteração genérica no lugar de `MeasureChange` | `Core/Changes.cs` e a troca nos usos | G0 | esteira | Integrada | 3973196 |
| T1 | Backup com colunas e tabelas; leitura dos antigos | `BackupStore`, `BackupReader`, testes | T0 | esteira | Integrada | 3973196 |
| T2 | Gravação genérica, com proteções | `PbiQuality.Tom/ModelWriter.cs`, testes | T0 | esteira | Integrada | 3973196 |
| T3 | Separar o código comum de Formato e descrição, sem mudar comportamento | `MeasureDetailsViewModel*`, `EditSession`, `DetailsConfirmation`, `WriteNotice` | T0 | esteira | Integrada | 63e0a8f |
| T4 | Desfazer e Restaurar para colunas e tabelas | `MeasureWriteFlow`, `RestorePlanner`, `RestoreViewModel`, `RestorePage` | T1, T2, T3 | esteira | Integrada | 3973196 |
| T5 | Página "Colunas e tabelas": ocultar e não resumir | ViewModel, página e menu novos | V0, T4 | esteira | Integrada | cecb96c |
| T6 | Descrição de tabela e de coluna na página | os mesmos da T5; `Analysis` (texto que não serve) | T5 | esteira | Integrada | cecb96c |
| T7 | Atalhos nas regras; versão 1.6.0 e documentos | `RulesViewModel`, `RulesPage`, `CHANGELOG`, `README`, skills | T5, T6 | esteira | Integrada | cecb96c |

A V0 corre junto com a T0. T1, T2 e T3 não tocam os mesmos arquivos: uma é testada enquanto a outra é feita.

### Critérios de aceite por tarefa

- **V0**: para cada uma das 4 propriedades, o valor lido por fora e o visto no Power BI depois de gravar, salvar, reabrir e atualizar.
  Feita num projeto PBIP novo em `artifacts/v12` (fora do git), com dados gerados na própria consulta: a planilha da cópia atual não
  está mais no caminho gravado, e sem ela não dá para atualizar os dados.
- **T0**: a lista de propriedades é travada por teste; objeto e propriedade trocados são recusados; nenhum comportamento muda.
- **T1**: CA11.
- **T2**: CA1 e CA7, com uma só gravação no modelo: tudo ou nada.
- **T3**: CA12.
- **T4**: CA10, inclusive com coluna que não existe mais.
- **T5**: CA4, CA5, CA6, CA13 e CA14.
- **T6**: CA8 e CA14.
- **T7**: CA9.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | dev-senior | Importante | Um campo desconhecido numa alteração do backup era ignorado; uma versão futura poderia ser lida como troca comum | Corrigido: o arquivo é recusado inteiro |
| D2 | T1 | sessão principal | Menor | Os testes internos `IsOffered` e `IsValid` iam para o arquivo de backup | Corrigido, com teste dos campos gravados |
| D3 | T1 | dev-senior | Menor | Backup editado à mão podia pedir para mostrar uma coluna | Corrigido: só backup de Desfazer ou Restaurar traz a volta |
| D4 | T2 | dev-senior | Menor | A proteção olhava todas as colunas da tabela a cada alteração | Corrigido: uma vez por tabela |
| D5 | T3 | dev-senior | Importante | Rascunhos, avisos e textos ainda supõem medida | Corrigido na T3, com testes |
| D6 | T5 | dev-senior e qa-tester | Importante | Restaurar coluna ou tabela leva a "Formato e descrição", sem o aviso nem o Desfazer | Corrigido na T5, com testes; a página também diz em que outra página está o resto do backup |
| D7 | T4 | qa-tester | Menor | Numa tabela protegida, o motivo dizia que ela "é de uma tabela" | Corrigido, com teste |
| D8 | T5 | sessão principal e qa-tester | Importante | Em 960x640 o item "Colunas e tabelas" ficava fora do menu, e a lista mostrava uma linha | Corrigido: menu só de ícones, sem títulos de grupo, e cabeçalho mais baixo |
| D9 | T5 | qa-tester | Menor | "Não resumir" gravava por cima de um resumo mudado no Power BI depois da escolha | Corrigido, com teste: a escolha sai, com aviso |
| D10 | T5 | dev-senior | Menor | Se mostrar as regras falhasse, a página ficava carregando; e uma escolha sem efeito contava como não gravada sem aparecer | Corrigido, com testes |
| D11 | T5 | designer-ui | Menor | Linha da tabela igual à da coluna; "·" lido pelo Narrador; contagem do chip diferente da do botão | Corrigido, com teste do nome lido |
| D12 | T6 | qa-tester | Menor | "Tabela vendas" e "coluna tabela" (invertidos) são aceitos como descrição | Aceito: a verificação cobre a repetição comum |
| D13 | T5 | dev-senior | Menor | XAML e seleção repetidos entre as duas páginas de ajuste | Fica para depois da 1.6.0 |
| D14 | T5 | qa-tester | Menor | Se a janela já abrisse estreita, o menu ficava aberto | Corrigido; não visto numa tela pequena |
| D15 | T4 | sessão principal | Menor | A tela de restaurar dizia que só voltavam formato, descrição e DAX, e o resumo do backup repetia o "e" | Corrigido, com teste do resumo |
| D16 | T4 | sessão principal | Menor | Sem nenhum backup, a tela de restaurar diz que eles são criados ao gravar "formato, descrição ou DAX formatado": falta citar ocultar e não resumir | Fica para a 1.6.1; achado depois da instalação |

## Validação na cópia de teste (22/12/2026): aprovada

Projeto `artifacts/v12`, com o OK do usuário ("Pode gravar"), pela versão de desenvolvimento. Modelo lido por fora depois de cada passo.

| Passo | Resultado |
|---|---|
| Gravar 5 alterações: ocultar `vendas[id_produto]`, "Não resumir" em `vendas[ano]` e `produto[id]`, descrever `vendas[dobro]` e `produto` | só esses 5 valores mudaram; contadores da página caíram de 2, 3 e 9 para 1, 1 e 7 |
| Visuais que usam as colunas | iguais |
| Salvar e comparar os arquivos do modelo com os originais | só as 5 alterações, mais uma marca do próprio Power BI |
| Fechar, reabrir e atualizar os dados | nada voltou; visuais iguais |
| Restaurar os 5 valores do backup | idêntico ao original; abriu "Colunas e tabelas", com os avisos |
| Desfazer, um botão por vez | cada um mudou só o seu tipo; no fim, idêntico ao gravado |

Depois da instalação, pelo botão do Power BI (só leitura): abriu a 1.6.0 no modelo certo; vistas as páginas Regras, "Colunas e tabelas"
(também em 960x640) e "Restaurar de um backup".

O projeto voltou ao original no fim. Não testado: arquivo .pbix, DirectQuery e o Narrador ao vivo.
