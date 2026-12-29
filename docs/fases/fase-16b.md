# Fase 16, segunda parte: excluir colunas que vêm do Power Query (2.2.1)

## Status

- **Etapa da fase:** Concluída em 29/12/2026; regra 2 nova e quadro aprovados pelo usuário em 29/12/2026
- **Em andamento agora:** nada. Instalada atualizando da 2.2.0 e validada pelo botão, com uma exclusão e um Desfazer num .pbix de teste
- **Próximo passo:** ouvir com o Narrador; ver um relatório grande e um dataflow quando houver

## Objetivo

Excluir pela ferramenta também as colunas não usadas que vêm da consulta, que são a maioria, sem que voltem na próxima atualização.

## Como funciona

A coluna sai do modelo e, na mesma gravação, a consulta da tabela ganha uma etapa no fim:

    #"Colunas Removidas (PbiQuality)" = Table.RemoveColumns(<etapa do in>, {"coluna"}, MissingField.Ignore)

Nada antes dela muda. A etapa aparece no editor do Power Query como qualquer outra.

## O que o experimento mostrou (29/12/2026, cópias de teste, dados inventados)

| O que foi feito | PBIP | `.pbix` |
|---|---|---|
| Excluir com a etapa, salvar, atualizar | não volta | não volta |
| Reabrir depois de salvar | etapa mantida | etapa mantida |
| Tirar a etapa e recriar a coluna, salvar, atualizar | volta, com a mesma identidade | volta, com a mesma identidade |
| Atualizar **no mesmo instante** da gravação, em arquivo recém-aberto | erro "Formula text mismatch" | o mesmo erro |
| Atualizar sem salvar, esperando de 3 a 10 s | certo (1 de 1) | certo (2 de 2) |
| Salvar no mesmo instante da gravação | não visto | o arquivo ficou **sem** a mudança (1 vez) |
| Dados da tabela entre gravar a etapa e atualizar | continuam lá | continuam lá |
| Texto da consulta depois de gravar e reabrir | mudam só as quebras de linha e os espaços do fim | igual |

- **Outra consulta usa a coluna removida:** a atualização de **todas** as tabelas falha, sem aviso antes.
- **Abrir o editor do Power Query antes de salvar** deixa a faixa "alterações pendentes". Depois de salvar, não.

- **Gravar com alterações não aplicadas no editor (`.pbix`, T0):** com o editor aberto ou com a faixa de pendências, vence a edição da pessoa
  quando ela aplica. A etapa da ferramenta some e a coluna volta. Nada da pessoa se perde.

**Não testado:** fluxo de dados. (Excel, CSV, pasta e SQL Server local: vistos depois, seção "Validação" no fim.)

## Regra 2 nova (⛳ do usuário)

Acrescentar ao `CLAUDE.md`, depois da exceção da 2.2.0, cuja última frase passa a dizer "e nenhuma consulta é alterada, fora a exceção seguinte":

> **Exceção para colunas da consulta (2.2.1):** nas mesmas condições, pode ser excluída uma coluna que vem do Power Query. Na mesma gravação, a
> ferramenta acrescenta no fim da consulta daquela tabela **uma etapa** `Table.RemoveColumns` só com os nomes dessas colunas; nada mais muda na
> consulta, e nenhuma outra consulta é alterada. Desfazer e Restaurar podem tirar **só** uma etapa que a própria ferramenta acrescentou e que
> ninguém mudou. A ferramenta nunca atualiza os dados.

O texto da consulta continua sem sair do `Tom` e do `PowerQuery`: o backup guarda só nomes (tabela, etapa, colunas) e impressões.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| A ferramenta escreve a etapa; "copiar etapa" fica para as consultas bloqueadas | Só ela confere as outras consultas antes | analytics-engineer |
| Libera: importação, uma partição, `let` com o `in` apontando para uma etapa. Inclui Combinar arquivos, SQL nativo e Inserir dados | São os casos comuns; a etapa age sobre o resultado | analytics-engineer |
| Bloqueia: sem `let`; `in` com expressão; consulta ilegível; várias partições; atualização incremental; DirectQuery, Dual e Direct Lake | Raros ou não testados | todos |
| **Outra consulta usa esta: bloqueia sempre**, sem oferecer a etapa para copiar. Também se alguma consulta usa `#shared` ou `Expression.Evaluate` | Uso por posição daria dado errado em silêncio. A analytics-engineer preferia liberar quando o nome não aparece; fica para depois, com números de relatórios reais | dev-senior |
| Uma etapa por gravação e por consulta; Restaurar tira a etapa inteira, da mais nova para a mais antiga | Editar uma etapa que já existe é mais arriscado | dev-senior |
| `MissingField.Ignore` | Se a origem deixar de mandar a coluna, a etapa não quebra a atualização | dev-senior |
| Etapa mudada pela pessoa: não mexe e explica. Etapa apagada: recria só a coluna | A consulta é da pessoa | designer-ui |
| Conferência antes de gravar: tirar a etapa do texto novo tem de devolver o texto original. Se não devolver, não grava | Mesmo princípio do formatador de DAX | dev-senior |
| Comparar a consulta por impressão dos símbolos, sem espaços nem comentários | O Power BI troca as quebras de linha | experimento |
| Depois de gravar, a ferramenta relê a consulta e segura a tela alguns segundos antes de dizer "salve e depois atualize" | Salvar no mesmo instante perdeu a mudança | experimento, todos |
| PBIP com alterações de consulta não aplicadas (`unappliedChanges.json`): bloqueia. Em `.pbix` não dá para saber: a confirmação pede para fechar o editor | A Microsoft avisa que descarta a mudança externa | dev-senior |
| Mesma lista, em dois grupos: calculadas e do Power Query | A pessoa vê que a consulta também muda | designer-ui |
| Não prometer atualização mais rápida | Depende da origem; o ganho certo é memória | analytics-engineer |

## Fora

Medidas e tabelas; consultas sem `let`; mudar uma etapa existente; restaurar fora de ordem; pôr a etapa perto da fonte.

## Critérios de aceite

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Excluir, salvar, atualizar e reabrir, em PBIP e `.pbix`: a coluna não volta e nada fica com erro | cópias de teste | ok: também fechando e reabrindo o .pbip; no .pbix, reabrir foi visto na T0 |
| CA2 | Só mudam a coluna e o fim daquela consulta; tirar a etapa devolve o texto original | teste com muitas formas de consulta | ok |
| CA3 | Desfazer e Restaurar tiram só a etapa da ferramenta e trazem a coluna igual, com a mesma identidade | teste e cópias de teste | ok: .pbip salvo voltou igual, fora a ordem das colunas |
| CA4 | Etapa mudada à mão: nada é gravado, e a tela explica como fazer. Etapa apagada: recria só a coluna | teste | ok |
| CA5 | Outra consulta usa esta, direto ou por outra no meio: bloqueia e diz qual | teste e cópia de teste | ok |
| CA6 | Cada caso bloqueado tem o motivo; Combinar arquivos, SQL nativo e Inserir dados não são bloqueados | um teste por caso | ok |
| CA7 | Coluna renomeada no modelo: a etapa usa o nome da consulta, também na etapa para copiar | teste | ok |
| CA8 | Coluna e etapa entram juntas ou nenhuma entra | teste | ok |
| CA9 | Salvar e atualizar logo depois do "pronto", 5 vezes: a mudança não se perde e não há erro | cópia de teste | ok: 5 ciclos, 10 gravações, num .pbix |
| CA10 | PBIP com alterações não aplicadas: não exclui e diz por quê | teste | ok |
| CA11 | Nenhum texto de consulta em tela, HTML, registro ou backup | teste com senha inventada | ok |
| CA12 | Backup da 2.2.0 continua servindo; backup alterado é recusado | teste | ok |
| CA13 | 960x640 e teclado; o texto para o Narrador diz que a consulta muda | captura e designer-ui | ok por captura e designer-ui; falta ouvir com o Narrador |

## Riscos

1. **Alterações não aplicadas no editor num `.pbix`:** a ferramenta não consegue ver. Testado na T0: a edição da
   pessoa é mantida, e o pior é a coluna voltar. A confirmação pede para aplicar ou descartar antes.
2. **Muitas colunas bloqueadas** em modelos com consultas de preparação. A tela diz o motivo; liberar mais fica para depois.
3. **O Power BI pode mudar** o modo como aceita gravação na consulta. Só foi testada a versão instalada neste computador.

## Quadro de tarefas

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Commit |
|---|---|---|---|---|---|---|---|
| T0 | Regra 2 nova escrita; teste com alterações não aplicadas no editor (se falhar, ⛳ para) | `CLAUDE.md`, `revisor-pbi`, skill `pbi-tom-connection` | ⛳ regra 2 | esteira | — | Integrada | e8f5b99 |
| T1 | Pôr e tirar a etapa no texto da consulta, com as conferências | `PowerQuery/QueryStepEditor.cs` e testes | — | esteira | — | Integrada | e8f5b99 |
| T2 | Quais colunas da consulta podem sair, com os motivos; nome da consulta em vez do nome no modelo | `Analysis/Usage/RemovalCandidates.cs` e testes | — | esteira | — | Integrada | e8f5b99 |
| T3 | Tipos e backup com a etapa, no selo; backup antigo continua servindo | `Core/ColumnRemoval.cs`, `BackupStore`, `BackupReader` | T0 | esteira | — | Integrada | e8f5b99 |
| T4 | Gravar e desfazer coluna e etapa juntas; conferir de novo no modelo aberto | `Tom/ColumnWriter.cs`, `ColumnDefinition.cs`, `ColumnReferenceScanner.cs` | T1, T2, T3 | esteira | — | Integrada | e8f5b99 |
| T5 | Tela: grupos, confirmação, espera, Restaurar; pendências P1 a P4 da 2.2.0 | `DeleteColumnsPage`, `DeleteColumnsViewModel`, `RestoreViewModel`, `ModelWriteFlow.Columns.cs` | T4 | esteira | — | Integrada | e8f5b99 |
| T6 | Integração, documentos e versão 2.2.1 | `CHANGELOG`, `README`, skills, `docs/` | T5 | esteira | — | Integrada | e8f5b99 |

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T4 | teste ao vivo | Bloqueante | Excluir todas as colunas da consulta deixava a tabela vazia, e o Power BI desligaria a carga dela | corrigido: a última coluna fica bloqueada |
| D2 | T5 | designer-ui | Importante | O Narrador não ouvia o resultado nem o erro; a confirmação não dizia que coluna sai de que consulta e podia passar da tela; Desfazer mandava atualizar antes de salvar; marcar juntas sem aviso | corrigido |
| D3 | T4 | dev-senior | Importante | O detalhe técnico de uma recusa podia citar o texto da consulta | corrigido: só o tipo e o código do erro |
| D4 | T4 | dev-senior e qa-tester | Importante | Projeto que não pôde ser lido contava como sem alterações pendentes | corrigido: bloqueia. Com o caminho desconhecido (arquivo aberto pelo menu do Power BI) vale o aviso da confirmação, como num .pbix |
| D5 | T4 | dev-senior | Menor | Desfazer não conferia se a etapa saiu | corrigido |
| D6 | T1 | qa-tester | Menor | Coluna com o mesmo nome da etapa não podia sair | corrigido |

## Validação com Excel, CSV, pasta e SQL Server (29/12/2026, 2.2.1 instalada)

Numa cópia do projeto PBIP do usuário, com as mesmas consultas e visuais. Os dados são inventados: os arquivos originais
não existem mais. Foram acrescentadas colunas sem uso, uma tabela que combina os CSV de uma pasta e uma de um SQL Server local (LocalDB).

| Passo | Resultado |
|---|---|
| Excluir 5 colunas de 4 consultas (Excel e pasta, com `Source.Name`), salvar, atualizar | sem erro, não voltaram; visuais da primeira página iguais |
| Coluna da consulta CSV que `vendas` mescla | bloqueada, com o motivo |
| Desfazer, salvar, atualizar | texto das consultas idêntico ao original |
| Excluir 2 (Excel e pasta), salvar, fechar, reabrir, atualizar, Restaurar do backup | não voltaram antes da hora; texto idêntico depois |
| Excluir 2 do SQL Server, salvar, atualizar, reabrir, atualizar, Restaurar do backup | não voltaram antes da hora; texto idêntico e valores de volta nas 190 linhas |

- A coluna que volta fica no fim da tabela, como na decisão da fase.
- O Power BI recalcula sozinho a anotação `PBI_ResultType` das consultas: numa gravação ela apareceu como `Exception` em `valor`,
  que a ferramenta não tocou, com os dados certos, e voltou a `Table` na atualização seguinte.
- Não vistos: servidor SQL na rede, dataflow, relatório grande e Narrador.
