# Roteiro de melhorias (depois da 1.1.0)

Planejado em 19/12/2026 com analytics-engineer, designer-ui e dev-senior. **Situação: aprovado pelo usuário em 19/12/2026.**
As fases 16 a 18, o ícone na fase 10 e os metadados completos (fases 11 e 12) foram pedidos pelo usuário em 21/12/2026.

Cada fase ainda passa pelo seu próprio planejamento (skill `fluxo-de-fase`): aqui ficam a ordem, o conteúdo, a abordagem
e os riscos. Só a fase 8 já está dividida em tarefas ([fase-8.md](fase-8.md)), porque o detalhe das outras depende do que
as anteriores ensinarem.

## Visão geral

| Fase | Versão | Tema | Tamanho | Grava no modelo? |
|---|---|---|---|---|
| Antes | — | Cópia do código fora do computador | P | não |
| 8 | 1.2.0 | Lista confiável: ignorar achados, buscas e ajustes | M | não |
| 9 | 1.3.0 | Nota justa e evolução entre leituras | M | não |
| 10 | 1.4.0 | Limpar com segurança: vários relatórios e tamanhos | G | não |
| 11 | 1.5.0 | Metadados na nota e restaurar backup | G | sim, as mesmas 3 propriedades |
| 11 | 1.5.1 | Trocar formato e descrição que já existem; formato próprio | M | sim, as mesmas 3 propriedades |
| 12 | 1.6.0 | Corrigir colunas, descrever tabelas e colunas e organizar pastas | G | sim, **muda a regra 2** |
| 13 | 1.7.0 | Regras novas | M | não |
| 14 | 1.8.0 | Instalador pronto e uso sem janela | M | não |
| 15 | 2.0.0 | Power Query | G | não |
| 17 | 2.1.0 | Versões do relatório e comparação, parte local | G | não |
| 17 | 2.2.2 | Comparar pelo comando `pbiq` (era a 2.1.1; plano em [fase-17b.md](fase-17b.md)) | P | não |
| 16 | 2.2.0 | Excluir colunas não usadas | G | sim, **muda a regra 2** |
| 17 | 2.3.0 | Versões no GitHub (plano em [fase-17c.md](fase-17c.md), quadro aprovado; voltar a uma versão ficou fora) | G | não; **muda a regra 1** |
| 18 | 3.0.0 | Claude conectado ao relatório (MCP): medidas (plano em [fase-18.md](fase-18.md)); Power Query na 3.2.0 e páginas na 3.3.0 | G | sim, **muda as regras 1 e 2** |
| 19 | 3.1.0 | Claude automático, comparação no código e instalador direto (plano em [fase-19.md](fase-19.md)) | G | não; **muda a regra 1** |

Tamanho relativo entre as fases: P (pequena), M (média), G (grande).

### Por que esta ordem

- **Primeiro a confiança.** Um achado que o usuário já decidiu aceitar e continua aparecendo tira o valor de todos os outros.
- **Nota proporcional antes da comparação.** Mudar o cálculo depois invalidaria o histórico já guardado.
- **Vários relatórios junto dos tamanhos.** Mostrar megabytes ao lado de um "não usado" errado incentiva apagar o que outro
  relatório usa.
- **Medidas antes de colunas.** A fase 11 usa só o que já pode ser gravado; a 12 precisa de regra nova e mais cuidado.
- **Regras novas depois dos tamanhos.** "Coluna calculada que poderia ser medida" só faz sentido em tabela grande.
- **Power Query por último, entre as que só analisam.** É independente das outras e exige ler uma segunda linguagem.
- **Excluir só depois de saber o que é usado e de saber restaurar.** A 16 depende da lista da fase 10 e do backup da 11.
- **Versões locais antes de excluir** (decidido em 28/12/2026). A parte local da 17 não muda regra e dá uma versão guardada a quem vai excluir colunas.
- **Versões antes do Claude.** Com uma versão guardada, qualquer mudança feita com o Claude pode ser comparada e revertida.

Dependências: 8 → 9 (identidade do arquivo, ignorados) · 8 → 10 e 11 (identidade; caminho no backup) · 9 → 13 (versão da nota) ·
10 → 13 (tamanhos) · 11 → 12 (gravação genérica; o que falta descrever) · 9 → 14 (sequência de leitura num serviço) · 10, 11 e 12 → 16 (vários relatórios,
restaurar, alteração genérica) · 15 → 17 (senhas nas consultas) · 9 → 11 (versão da nota) ·
12 → 18 (alteração genérica) · 15 → 18 (leitura das consultas) · 17 → 18 (versão guardada antes de cada mudança). A 15 pode ser adiantada.

## Antes da fase 8: cópia do código

O repositório só existe neste computador. Opções: pacote do git (`git bundle`) num disco externo, ou repositório privado
na internet. É enviar código para fora: **só com a escolha do usuário**, e nunca automático.

## Fase 8: lista confiável (1.2.0) (concluída em 21/12/2026)

Ver [fase-8.md](fase-8.md).

## Fase 9: nota justa e evolução (1.3.0)

**O que muda para quem usa:** a nota passa a considerar o tamanho do modelo, e a Visão geral mostra o que melhorou desde a
última leitura ("+3 desde 12/12 · 3 resolvidos, 1 novo").

**Como implementar**
1. **V0:** calcular as duas fórmulas em modelos reais, lado a lado, antes de escolher. `RuleRun.Populations` já tem a contagem.
   A DOC004 conta tabelas, mas aponta colunas e medidas: acertar a população dela primeiro.
2. `ScoreRules` ganha um número de versão do cálculo, mostrado no HTML e guardado em cada leitura.
3. Histórico à parte do retrato, por arquivo (até 50 leituras): data, versões, notas por categoria, regras avaliadas, se o
   relatório foi lido, achados (regra e objeto) e ignorados. Sem DAX no arquivo. Leitura igual à anterior não vira registro.
4. Gravar só depois da rodada final de regras (hoje a segunda rodada não é esperada, `ModelViewModel`). Extrair a sequência
   de leitura para um serviço, que a fase 14 reaproveita.
5. Comparar só regras avaliadas nas duas leituras. Tela: cartão Qualidade e um filtro "Novos" em Regras; sem página nova.

**Critérios principais:** a mesma proporção de problemas dá nota parecida em modelo pequeno e grande; "resolvido", "novo",
"ignorado" e "objeto removido" são coisas separadas; mudança de versão do cálculo é avisada na tela.
**Maior risco:** chamar de "resolvido" o que só não foi avaliado (relatório não lido, regra que falhou).
**Decisões do usuário:** aceitar que as notas conhecidas mudem; comparar com a última leitura ou com um marco escolhido.

## Fase 10: limpar com segurança (1.4.0)

**O que muda para quem usa:** "não usado" passa a valer para todos os relatórios que o usuário indicar, e a lista mostra o
que mais pesa.

**Como implementar**
1. **V0 dos tamanhos, só leitura:** a biblioteca atual tem `Server.ExecuteReader`, que deve aceitar a consulta de tamanhos
   (`DISCOVER_STORAGE_TABLE_COLUMNS` e `_SEGMENTS`) sem pacote novo. Falta provar num modelo aberto. Plano B: `SendXmlaRequest`.
2. `StorageReader` novo em `PbiQuality.Tom`, separado do retrato: se falhar, a leitura continua sem tamanhos.
3. Vários relatórios: unir os `ReportUsage` antes do `UsageAnalyzer`, com o nome do relatório em cada uso. A USO005 continua
   sendo avaliada por relatório. A lista de relatórios fica guardada por arquivo.
4. Não usados: "Trocar arquivo" vira "Relatórios lidos (3)", com adicionar e remover. Coluna de tamanho; o tipo desce para a
   linha da tabela para caber na janela mínima.
5. Validar com um PBIP ligado a um modelo separado (a leitura dele começa na fase 8).
6. **Ícone do programa**, na barra de tarefas, na janela e no executável. Hoje o projeto não define nenhum: só o botão do Power BI tem
   imagem (`tools/icon.png`, pequena). Criar um `.ico` com vários tamanhos a partir do mesmo desenho, legível no tema claro e no escuro.
7. Ajustes da fase 9: "Novos" cabe na primeira linha dos filtros na largura padrão; com ele ligado, o leitor de tela ouve
   "Objetos novos".

**Fora desta fase:** excluir. Aqui a ferramenta só mostra; a exclusão é a fase 16.

**Critérios principais:** a lista de relatórios lidos fica sempre à vista; relatório ilegível é avisado e não conta como "sem
uso"; os tamanhos conferem com uma ferramenta de referência.
**Maior risco:** relatório esquecido na lista. O texto continua "não usado nestes relatórios", nunca "pode apagar".
**Decisões do usuário:** quais relatórios entram; aceitar um pacote novo, só se o V0 mostrar que é preciso.

## Fase 11: metadados na nota e corrigir mais nas medidas (1.5.0 e 1.5.1)

Dividida com o OK do usuário: itens 1, 2, 5 e 6 na 1.5.0; itens 3 e 4 na 1.5.1. O detalhe está em `fase-11.md`.

**O que muda para quem usa:** ver tudo o que está sem descrição no modelo (tabelas, colunas e medidas), com a falta descontando da
nota; e restaurar valores de um backup antigo, trocar formato ou descrição que já existem e usar um
formato próprio. A regra 2 não muda: são as mesmas três propriedades.

**Como implementar**
1. **Restaurar primeiro.** Ler o backup e montar as alterações com antes = valor atual e depois = valor guardado, pelo
   `MeasureWriteFlow` que já existe (prévia, confirmação, backup novo). Medida alterada desde então vem desmarcada, com aviso.
2. Backup de outro arquivo é recusado quando o caminho não bate (a fase 8 passa a guardar o caminho). Backups antigos, sem
   caminho, pedem confirmação extra.
3. Trocar o que existe: opção em Formato e descrição, com o valor atual à vista e confirmação própria.
4. Formato personalizado: **V0 curto** para ver o que o Desktop aceita; validador e exemplo na tela; inválido não grava.
5. **Mapa dos metadados.** Até a 1.4.0 só existia a DOC001, para medidas, como Melhoria, e ela não descontava. O retrato já lia a
   descrição de tabelas e colunas, mas nenhuma regra olhava para elas.
   - Duas regras novas: tabela sem descrição e coluna sem descrição, com o mesmo critério da DOC001 (repetir o nome não vale).
   - Não contam: objetos ocultos, tabelas de data automáticas e colunas internas de parâmetro de campo.
   - Visão geral e HTML mostram a cobertura: "Com descrição: 7 de 8 medidas, 0 de 6 tabelas, 0 de 11 colunas". A lista completa abre em
     Regras e pode ser copiada.
6. **Descontar da nota.** A DOC001 e as duas novas passam a descontar em Documentação; a versão do cálculo sobe, e o cartão avisa que
   as notas não se comparam. Ignorar com motivo continua valendo. Contas para o projeto de teste, hoje com 97:

   | Gravidade das três regras | Máximo que tiram da nota geral | Projeto de teste |
   |---|---|---|
   | Leve | 2 pontos | cerca de 95 |
   | Medidas e tabelas em Atenção, colunas em Leve (sugerida) | 7 pontos | cerca de 93 |
   | Atenção | 9 pontos | cerca de 90 |

**Maior risco:** restaurar no modelo errado; e descrições vazias de sentido, escritas só para subir a nota.
**Decisões do usuário:** a gravidade da falta de descrição (tabela acima); permitir a troca em lote; por quanto tempo guardar backups.

## Fase 12: corrigir colunas, descrever tabelas e colunas e organizar pastas (1.6.0)

**O que muda para quem usa:** corrigir MOD004, MOD010 e DOC003 pela ferramenta, dar formato a colunas e escrever a descrição de tabelas
e colunas, para deixar o modelo inteiro com metadados.

**Como implementar**
1. ⛳ **Aprovar a nova regra 2, propriedade por propriedade:** `Column.IsHidden`, `Column.SummarizeBy`, `Column.FormatString`,
   `Column.Description`, `Table.Description` e `Measure.DisplayFolder`. Sem esse OK a fase não começa. Muda junto: CLAUDE.md, `revisor-pbi` e a skill de gravação.
2. **V0 numa cópia:** gravar, salvar, reabrir e atualizar os dados. O Desktop pode desfazer a soma automática se a anotação
   `SummarizationSetBy` não acompanhar; se exigir gravar a anotação, isso também vai para a aprovação.
3. Trocar `MeasureChange` por uma alteração genérica, com lista fechada de objeto e propriedade; continuar lendo os backups antigos.
4. Página nova "Ajustar colunas", no grupo Ações; a pasta da medida entra em Formato e descrição. A prévia lista os visuais
   que usam a coluna.

**Maior risco:** esconder uma coluna que alguém usa para montar relatórios.
**Decisões do usuário:** a regra 2 nova.

## Fase 13: regras novas (1.7.0)

Todas começam como **Melhoria** (não descontam); as de descrição, da fase 11, são a exceção pedida pelo usuário. Limites propostos, a calibrar no modelo real:

| Regra | Dispara | Não dispara |
|---|---|---|
| Medidas com o mesmo DAX | mesmos tokens, sem contar espaços e comentários; um achado por grupo | medida que só repete outra, constante, `BLANK()`, formatos diferentes, coluna sem tabela |
| Coluna calculada que poderia ser medida | conta da própria linha, usada só dentro de `SUM`, em tabela com 1 milhão de linhas ou mais | usada em visual, filtro, relacionamento, hierarquia, ordenação, RLS ou outra coluna; com `RELATED`, `LOOKUPVALUE`, `CALCULATE`, `EARLIER` |
| Visuais demais na página | mais de 15 visuais com campos | texto, imagem, forma, botão, visual oculto, página oculta ou de dica |

Saíram no planejamento e na prova (motivos em `fase-13.md`): "medida longa", que é questão de estilo, e "coluna visível de valor sem formato",
porque o Power BI já mostra a coluna decimal com separador e duas casas.

Fica para quando a ferramenta ler a quantidade de valores distintos (pede uma consulta nova ao motor): a MOD005 apontar data com hora.

Também nesta fase, vindo da fase 12: MOD004 e MOD007 não disparam com "Desencorajar medidas implícitas" ligado (o retrato precisa ler essa
opção), e o tipo técnico do visual ("tableEx", "card") vira o nome do Power BI em português em todas as telas que mostram onde um campo aparece.

**Como implementar:** passo a passo da skill `dax-quality-rules` (população, três testes por regra, documentação). "Visuais
demais" exige que o `ReportReader` guarde a contagem por página.
**Maior risco:** o limite parecer uma verdade; o texto precisa dizer que é referência.
**Decisões do usuário:** os limites, depois de revisar os achados no modelo real um a um.

## Fase 14: instalador e uso sem janela (1.8.0 e 1.8.1)

Plano em `fase-14.md`.

1. **1.8.0:** o próprio executável se instala, atualiza e remove, sem compilar nada.
2. **1.8.1:** comando que gera o HTML de um projeto PBIP, com código de saída, sem o Power BI Desktop aberto (provado em 24/12/2026). Nunca grava no
   modelo. Um `.pbix` continua precisando do Desktop.

**Maior risco:** o Windows bloquear o executável sem assinatura digital.
**Decisões do usuário:** comprar ou não um certificado; instalar para uma pessoa ou para a máquina.

## Fase 15: Power Query (2.0.0) (concluída em 28/12/2026)

1. **V0:** extrair e separar em tokens as consultas de modelos reais. Exige um leitor próprio da linguagem M, num projeto novo.
2. Regras iniciais: caminho local fixo e senha escrita no texto. Página "Power Query" no grupo Modelo.
3. Consultas podem conter servidores, caminhos e senhas: não vão para o retrato nem para o HTML.

**Maior risco:** afirmar algo sobre desempenho ("query folding") só pelo texto; a ferramenta não vai afirmar.
**Decisões do usuário:** se Power Query entra na nota.

## Fase 16: excluir colunas não usadas (2.2.0; colunas da consulta na 2.2.1, registro em [fase-16b.md](fase-16b.md))

**O que muda para quem usa:** em Não usados, escolher colunas e excluí-las pela ferramenta, com verificação antes, aprovação, backup e
Restaurar.

**Como implementar**
1. ⛳ **Aprovar a nova regra 2:** excluir `Column` e recriar o que foi excluído. Sem esse OK a fase não começa. Muda junto: CLAUDE.md,
   `revisor-pbi` e a skill de gravação.
2. **V0 numa cópia:** excluir, salvar, reabrir e atualizar os dados, com coluna de consulta, coluna calculada e PBIP. Pergunta principal:
   a coluna que vem do Power Query volta na atualização? Se voltar, a ferramenta explica como tirá-la da consulta e não promete o
   que não consegue. A Microsoft aceita gravação por ferramentas externas, mas avisa que pode haver inconsistências.
3. **Verificação "nada vai quebrar", antes de deixar confirmar.** Bloqueia se a coluna aparece em: visual, filtro ou indicador de
   qualquer relatório da lista (fase 10); DAX de medida, coluna, tabela, item de cálculo ou RLS; relacionamento, hierarquia,
   ordenação, parâmetro de campo ou atualização incremental. Também bloqueia se algum relatório da lista não pôde ser lido.
   Parte do `UsageAnalyzer` e acrescenta o que ele não aponta hoje: atualização incremental e coluna que só faz parte de uma
   hierarquia, sem uso no relatório.
4. **Aprovação:** a prévia lista cada coluna, o tamanho, o que foi verificado e o que a ferramenta não consegue ver (relatórios
   publicados ou fora da lista). O usuário marca as colunas e confirma. Nada vem marcado.
5. **Backup** com a definição completa da coluna e do que depende dela, mais uma cópia dos arquivos do projeto. Sem backup, não exclui.
6. **Conferência depois:** ler o modelo de novo; se alguma medida passou a ter erro, oferecer Restaurar na hora.
7. **Restaurar** recria a coluna e as propriedades. Os dados só voltam depois de atualizar no Power BI, e a tela diz isso.

**Critérios principais:** nenhuma coluna com uso conhecido pode ser excluída; excluir e restaurar deixa o modelo igual, comparado
propriedade por propriedade; falha no meio não deixa exclusão pela metade.
**Maior risco:** um relatório que a ferramenta não conhece. A tela nunca afirma "seguro": diz o que foi verificado.
**Decisões do usuário:** a regra 2 nova; se medidas e tabelas não usadas entram junto (as medidas são o caso mais simples).

## Fase 17: versões do relatório e comparação (local concluída na 2.1.0, em 28/12/2026, registro em [fase-17.md](fase-17.md); GitHub na 2.3.0)

**O que muda para quem usa:** guardar versões do relatório com um comentário, no computador ou no GitHub, e comparar duas versões vendo o
que mudou no modelo e nas páginas.

**Como implementar**
1. ⛳ **Aprovar a nova regra 1.** Hoje a ferramenta não faz nenhuma chamada de rede. A exceção seria só o GitHub, desligada de fábrica, só
   quando o usuário conecta e clica em enviar ou baixar. Sem conexão, tudo local continua funcionando.
   Sem esse OK, só a parte local é feita.
2. **V0:** usar o Git instalado ou uma biblioteca própria; e como entrar no GitHub sem a ferramenta ver nem guardar senha ou token.
3. **Local primeiro.** Guardar versão, listar, comparar. No PBIP, os arquivos já são texto. No `.pbix`, guardar a cópia do arquivo e o
   que a ferramenta lê dele (modelo e páginas), porque o arquivo em si não dá para comparar.
4. **Comparar pelo significado, não por linha de arquivo:** medidas, colunas, relacionamentos, RLS, consultas, páginas e visuais novos,
   alterados e removidos, com o DAX lado a lado. A mesma tela serve para versões locais e do GitHub.
5. **GitHub depois**, com repositório privado sugerido e o nome da conta e do repositório à vista antes de enviar.
6. **O que não vai:** dados do modelo (`cache.abf`) e configurações locais. Um `.pbix` contém os dados: enviá-lo exige aviso próprio.
   Senhas e caminhos achados nas consultas (fase 15) são avisados antes do envio.
7. **Achados ignorados para a equipe:** um arquivo no projeto, que o `pbiq.exe` também lê (decidido na 1.8.1: por ora, só os deste computador).

**Critérios principais:** nada sai do computador sem clique e confirmação; duas versões iguais dão "nenhuma diferença"; renomear aparece
como renomeado, não como removido e novo, quando há identificador.
**Maior risco:** enviar dados ou senhas da empresa para um repositório público.
**Decisões do usuário:** a regra 1 nova; se também dá para voltar a uma versão anterior (grava no projeto e muda a regra 2); por quanto tempo guardar versões locais.

## Fase 18: Claude conectado ao relatório (3.0.0)

Plano da primeira entrega em [fase-18.md](fase-18.md), de 30/12/2026, com os fatos conferidos de novo. Onde os dois diferem, vale o plano.

**O que muda para quem usa:** pedir ao Claude, em português, melhorias no relatório aberto: medidas novas, organização em pastas, Power
Query, gráficos, botões e layout. Tudo passa pela prévia e aprovação da ferramenta.

**Limites conhecidos** (documentação da Microsoft e da SQLBI, conferida em 21/12/2026)
- O modelo aberto pode ser alterado ao vivo. **Páginas e visuais, não:** só pelos arquivos de um projeto PBIP no formato PBIR.
- O Desktop de agosto de 2026 em diante aplica mudanças nesses arquivos sem reiniciar, num recurso em prévia que precisa ser ligado. O que
  não foi salvo se perde ao aplicar. Não vale para `.pbix`, e alguns arquivos ficam de fora (`report.json`, entre outros).
- A Microsoft já tem um servidor MCP para o modelo, que não edita visuais.
- São recursos novos e que mudam rápido: conferir tudo de novo no V0.

**Como implementar**
1. ⛳ **Aprovar as novas regras 1 e 2.** Sem esse OK a fase não começa. Nomes, DAX e o que mais o Claude ler são enviados à Anthropic pelo aplicativo do Claude. A
   ferramenta precisa dizer o que vai, e os dados das tabelas ficam de fora, salvo autorização à parte.
2. **V0:** o PbiQuality como servidor MCP local, ao qual o Claude se conecta; e comparar fazer a parte do modelo com aproveitar o
   servidor da Microsoft. Um segundo V0 cria um visual num PBIP de teste e o aplica no Desktop.
3. **O Claude propõe, a ferramenta grava.** As ferramentas do MCP leem o modelo, os achados das regras e o layout, e só criam
   **propostas**. Elas aparecem numa página nova, com antes e depois, e só o usuário aprova, na janela do PbiQuality.
4. **Antes de gravar:** backup, versão guardada (fase 17) e verificação: o DAX compila, as regras não pioram, nenhum visual quebra.
5. **Em três entregas, cada uma com sua versão:** (a) medidas, descrições (de medidas, colunas e tabelas), formatos e pastas; (b) Power Query; (c) páginas e visuais,
   só em PBIP.

**Critérios principais:** nenhuma ferramenta do MCP grava sem aprovação na janela; recusar não deixa rastro; toda mudança pode ser
desfeita ou comparada; textos dentro do modelo nunca valem como ordem para o Claude.
**Maior risco:** aprovar em lote sem ler; e um visual mal escrito impedir o relatório de abrir. Por isso a versão guardada vem antes.
**Decisões do usuário:** as regras novas; quais dados o Claude pode ver; se a conversa fica no aplicativo do Claude ou dentro da
ferramenta (dentro exige uma chave de API, cobrada à parte).

## Onde foi parar cada item da lista

| Item | Fase |
|---|---|
| Ignorar um achado; busca sem acento; ordenar por tabela; DAX005; leitor de tela real; campos de relatório fino (USO005) | 8 |
| Nota proporcional; comparar com a leitura anterior | 9 |
| Vários relatórios; tamanho das colunas e tabelas; validação do PBIP com modelo separado | 10 |
| Restaurar backup; trocar o que já existe; formato personalizado | 11 |
| Colunas-chave; pastas; formato de colunas | 12 |
| Tabelas, colunas e medidas sem descrição, descontando da nota | 11 |
| Escrever a descrição de tabelas e colunas | 12 |
| Regras novas | 13 |
| Instalador; uso sem janela | 14 |
| Power Query | 15 |
| Ícone na barra de tarefas; ajustes do filtro "Novos" | 10 |
| Excluir colunas não usadas, com verificação, backup e restaurar | 16 |
| Versões e comparação, local e no GitHub | 17 |
| Claude por MCP: medidas, organização, Power Query e visuais | 18 |
| Cópia do código | antes da 8 |
