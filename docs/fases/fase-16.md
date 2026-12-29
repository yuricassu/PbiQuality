# Fase 16: excluir colunas não usadas (2.2.0 e 2.2.1)

## Status

- **Etapa da fase:** 2.2.0 concluída em 28/12/2026 (regra 2 nova e quadro aprovados pelo usuário no mesmo dia)
- **Em andamento agora:** nada
- **Próximo passo:** 2.2.1 (colunas da consulta), só com quadro e regra 2 novos aprovados pelo usuário

## Objetivo

Escolher colunas não usadas e excluí-las pela ferramenta, com conferência antes, aprovação, backup e restauração.

## O que o experimento mostrou (28/12/2026)

Programa descartável sobre uma cópia de teste (PBIP, `artifacts/v21`), com o Power BI Desktop aberto. Nada do usuário foi tocado.

| O que foi feito | O que aconteceu |
|---|---|
| Excluir coluna com relacionamento, que ordena outra, em hierarquia ou em perspectiva | O Power BI recusa e nada muda |
| Excluir coluna usada em medida, em coluna calculada ou em filtro de RLS | **O Power BI aceita.** A medida e a coluna calculada passam a ter erro; o filtro de RLS fica apontando para uma coluna que não existe |
| Excluir coluna **que vem da consulta** e atualizar | **A coluna volta**, sem pasta e com outra identidade |
| Excluir coluna **calculada** e atualizar | Não volta |
| Excluir coluna da consulta e acrescentar no fim da consulta uma etapa `Table.RemoveColumns`; **salvar** e atualizar | Não volta, nem depois de fechar e reabrir |
| O mesmo, mas atualizar **sem salvar antes** | Erro "Formula text mismatch for evaluated query to model" (2 de 2 vezes); na primeira, a janela de atualização ficou presa e foi preciso encerrar o Power BI |
| Restaurar (tirar a etapa e recriar as colunas), salvar e atualizar | As colunas voltam com a mesma identidade e pasta; a calculada fica sem valores até atualizar |

**Consequências:** a proteção contra quebrar DAX e RLS tem de ser da ferramenta, não do Power BI. E, para a coluna da consulta, excluir só
do modelo não serve: é preciso mexer na consulta.

**Não testado:** `.pbix`, modelo com atualização incremental, DirectQuery, traduções e tabela com mais de uma partição.

## Escopo

**2.2.0, colunas calculadas:**
- Em Não usados, "Excluir colunas…": marcar, conferir, aprovar, excluir, desfazer; e restaurar dias depois.
- Toda a conferência, o backup e a restauração, que a 2.2.1 reaproveita.
- Coluna que vem da consulta aparece na mesma lista, sem caixa de marcar, com o motivo e o passo a passo para tirá-la no Power Query,
  com o trecho pronto para copiar (só nomes de colunas; a consulta não é mostrada).

**2.2.1, colunas da consulta:** a ferramenta acrescenta a etapa de remover colunas no fim da consulta. Tem quadro próprio e precisa de outra
mudança na regra 2 (gravar uma etapa na consulta). Começa por um teste em `.pbix`.

**Fora (e por quê):**
- Medidas não usadas: caso simples, mas costumam servir a relatórios fora da lista. Candidata à 2.2.2.
- Tabelas: levam consulta e relacionamentos junto.
- Coluna usada só por outra não usada: fica bloqueada até a outra sair; depois aparece livre.
- Colunas de tabela calculada e das tabelas que o Power BI mantém.
- `RequestRefresh`: a ferramenta nunca atualiza os dados por conta própria.

## Regra 2 nova (⛳ do usuário)

Acrescentar ao `CLAUDE.md`, na 2.2.0:

> **Exceção para excluir (2.2.0):** pode ser excluída uma **coluna calculada** sem uso conhecido, marcada pelo usuário, depois da conferência
> contra o modelo aberto e todos os relatórios da lista, com confirmação e backup da definição completa. Restaurar e Desfazer podem recriar
> **só** uma coluna que a própria ferramenta excluiu. Nenhum outro objeto é criado nem excluído, e nenhuma consulta é alterada.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Dividir em 2.2.0 (calculadas) e 2.2.1 (da consulta) | São riscos diferentes; a segunda grava na consulta e depende de salvar antes de atualizar | experimento |
| Na dúvida, bloqueia. Referência que a ferramenta não reconhece bloqueia, com o motivo | O Power BI aceita excluir o que está em uso | analytics-engineer, dev-senior |
| Bloqueiam também perspectiva, tradução, OLS, agregação, "agrupar por", variações e atualização incremental | O app não as lê hoje; a analytics-engineer preferia só avisar em perspectiva e tradução, mas bloquear é mais simples e reversível | dev-senior, orquestrador |
| Nenhum relatório lido, ou um da lista ilegível: nada pode ser excluído | Sem os visuais não há conferência | todos |
| A conferência é refeita no modelo aberto, na mesma conexão, logo antes de gravar | O modelo pode ter mudado desde a leitura | dev-senior |
| Tipo próprio (`ColumnRemoval`), fora de `ModelChange` | `ModelChange` é "uma propriedade de texto"; misturar abriria a porta para outros objetos | dev-senior |
| O backup guarda a definição que o próprio TOM gera, sem datas nem estado | Não se esquece nenhuma propriedade; coluna não contém texto de consulta | dev-senior |
| Começa em Não usados, numa subpágina; nada vem marcado; "marcar todas" só com a busca ativa | É onde estão a lista de relatórios, o motivo e o tamanho | designer-ui |
| Aprovação: uma caixa "Entendi que só foi conferido o que está listado acima" e a confirmação, em que Enter cancela. Sem digitar nada | Mais forte que as outras gravações, sem irritar | designer-ui |
| Nunca dizer "seguro". Resultado: "Nenhum uso encontrado", "Confira antes" ou "Não pode ser excluída", com ícone e palavra | A ferramenta não vê relatórios publicados, fora da lista, Excel e outros modelos | todos |
| Oferecer guardar uma versão antes (página Versões), marcada, sem a cópia dos arquivos. O backup da definição é sempre obrigatório | A cópia dos arquivos só é feita quando a pessoa a marca (exceção aprovada em 28/12/2026) | analytics-engineer, ajustado |
| Depois de excluir, ler de novo e mostrar erros novos, com Desfazer na hora | O Power BI aceita a exclusão e só depois marca o erro | todos |
| Mostrar o que as colunas ocupavam, não o modelo antes e depois | No teste, o modelo foi de 7,1 para 1,1 MB com uma coluna de menos de 0,1 MB: o Power BI libera memória por conta própria | validação |
| O backup da exclusão tem um selo desta conta do Windows; sem ele, nada é recriado | Um arquivo alterado criaria uma coluna que a ferramenta nunca excluiu | qa-tester, dev-senior |
| Modelo com nível de compatibilidade 1702 ou maior: nada é excluído | Pode ter funções DAX próprias, que esta versão da biblioteca não lê | orquestrador |
| Recriar não faz backup novo | Nada é substituído, e o backup de origem continua lá | orquestrador |

## Critérios de aceite da 2.2.0

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Cada tipo de uso bloqueia, com o motivo: visual, filtro, indicador, medida (e formato dinâmico, linhas de detalhe, KPI), coluna e tabela calculada, item de cálculo, RLS, OLS, relacionamento ativo ou não, ordenação, hierarquia, perspectiva, tradução, agregação, "agrupar por", variação, atualização incremental, chave, parâmetro de campo | um teste por tipo | passou |
| CA2 | Uma referência plantada num lugar que a ferramenta não conhece bloqueia | teste | passou |
| CA3 | Sem relatório lido, ou com um ilegível, nada pode ser excluído e a tela diz por quê | teste e captura | passou |
| CA4 | Nada vem marcado; a aprovação mostra as colunas, os tamanhos, o que foi conferido e o que não dá para ver | captura | passou |
| CA5 | Sem backup gravado não exclui; falha no meio não exclui nenhuma | teste | passou |
| CA6 | Modelo mudou depois da leitura e a coluna passou a ter uso: não exclui e diz o motivo | teste e cópia de teste | passou |
| CA7 | A única diferença no modelo depois de excluir é a coluna marcada | teste que compara o modelo inteiro | passou |
| CA8 | Excluir e restaurar devolve a coluna igual, propriedade por propriedade, com a mesma identidade | teste e cópia de teste | passou |
| CA9 | Nome já ocupado ou tabela que sumiu: não restaura e explica, sem substituir nada | teste | passou |
| CA10 | Excluir, salvar, reabrir e atualizar: a coluna não volta, em PBIP e em `.pbix` | cópias de teste | PBIP passou; `.pbix` não visto |
| CA11 | Medida que passa a ter erro aparece na hora, com Restaurar | teste | passou |
| CA12 | Coluna da consulta não pode ser marcada; o passo a passo e o trecho para copiar aparecem | captura | passou |
| CA13 | A tela funciona só com o teclado, em 960x640, e o Narrador lê nome, resultado e motivo de cada linha | qa-tester, designer-ui | 960x640 passou; teclado completo e Narrador ouvido, não vistos |

## Riscos

1. **Relatório que a ferramenta não conhece** (publicado, fora da lista, Excel). A tela diz o que não foi conferido; fechar sem salvar desfaz tudo.
2. **Uso que a ferramenta não lê.** A varredura do modelo aberto bloqueia o que não reconhece.
3. **Pouco para excluir na 2.2.0:** a maioria das colunas não usadas vem da consulta. A 2.2.1 é a parte de maior ganho e deve vir em seguida.

## Quadro de tarefas da 2.2.0

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Commit |
|---|---|---|---|---|---|---|---|
| T0 | Regra 2 nova escrita; tipos; formato do backup; conferir `.pbix` de teste | `CLAUDE.md`, `revisor-pbi`, skill `pbi-tom-connection`, `Core/ColumnRemoval.cs`, `BackupStore`, `BackupReader` | ⛳ regra 2 | esteira | — | Concluída | `9b9e7f4`, `91a13dd` |
| T1 | Candidatas e motivos de bloqueio; fatos novos no retrato | `Analysis/Usage/RemovalCandidates.cs` | T0 | esteira | — | Concluída | `9b9e7f4` |
| T2 | Varredura do modelo aberto, excluir, recriar e conferir erros | `Tom/ColumnReferenceScanner.cs`, `ColumnWriter.cs`, `ColumnDefinition.cs` | T0, T1 | esteira | — | Concluída | `9b9e7f4` |
| T3 | Fluxo: confirmar, backup, versão, excluir, reler, desfazer, restaurar | `App/Services/ModelWriteFlow.Columns.cs`, `ColumnService.cs`, `RestoreViewModel`, `ConfirmationService` | T1, T2 | esteira | — | Concluída | `91a13dd` |
| T4 | Tela "Excluir colunas" e grupo "Exclusões" em Restaurar | `UnusedPage`, `DeleteColumnsPage`, `DeleteColumnsViewModel`, `RestorePage` | T3 | esteira | — | Concluída | `91a13dd` |
| T5 | Integração, documentos e versão 2.2.0 | `CHANGELOG`, `README`, skills, `docs/` | T4 | esteira | — | Concluída | `91a13dd` |

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T3 | qa-tester, dev-senior | IMPORTANTE | Backup alterado à mão criava uma coluna nunca excluída | Corrigido: selo |
| D2 | T2 | dev-senior | IMPORTANTE | Recriar não conferia erros novos | Corrigido |
| D3 | T4 | designer-ui | IMPORTANTE | Em 960x640, conferida, sobrava uma linha da lista; escudo no botão Conferir | Corrigido |
| D4 | T1 | validação | IMPORTANTE | A etapa sugerida para o Power Query tinha colunas de hierarquia e usadas por medidas | Corrigido |
| D5 | T3 | validação | IMPORTANTE | "Passou de 7,1 MB para 1,1 MB" atribuía à coluna o que não era dela | Corrigido |
| D6 | T2 | dev-senior, qa-tester | MENOR | Ordenação entre colunas que voltam juntas; nomes com aspas, espaços e acento decomposto; custo da varredura | Corrigido |
| D7 | T4 | dev-senior | MENOR | Conferência descartada sem dizer nada | Corrigido |
| P1 | T4 | designer-ui | MENOR | Preencher a etapa do Power Query com o nome real da última etapa | Para a 2.2.1 |
| P2 | — | designer-ui | MENOR | "sem dados carregados" quebra em duas linhas em Não usados a 960 px | Pendente |
| P3 | T3 | qa-tester | MENOR | A falha do backup mostra a mensagem técnica do Windows, como nas outras gravações | Pendente |
| P4 | T2 | qa-tester | MENOR | Um texto entre aspas igual ao nome da coluna conta como uso, e o motivo não diz que é só um texto. Bloquear é de propósito | Pendente: o motivo |

## Validação no modelo real

Na cópia de teste `artifacts/v21` (PBIP), com a versão de desenvolvimento, em 28/12/2026:
- excluir tirou só a coluna; Desfazer a trouxe com a mesma identidade;
- excluir, fechar a ferramenta, reabrir, restaurar e atualizar: a coluna voltou a ter valores;
- excluir, salvar, fechar o Power BI, reabrir e atualizar: a coluna não voltou e nenhuma medida ficou com erro; depois, Restaurar a trouxe de volta.

Com a 2.2.0 instalada (atualizada da 2.1.0), aberta pelo botão do Power BI na mesma cópia: a tela abriu, a coluna livre foi conferida e o botão
Excluir só libera depois de "Entendi que só isso foi conferido". Nada foi excluído nesse teste.

**Não visto:** `.pbix`, atualização incremental, DirectQuery e a tela com o Narrador.
