# Roteiro de melhorias (depois da 1.1.0)

Planejado em 19/12/2026 com analytics-engineer, designer-ui e dev-senior. **Situação: aprovado pelo usuário em 19/12/2026.**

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
| 11 | 1.5.0 | Corrigir mais nas medidas | M | sim, as mesmas 3 propriedades |
| 12 | 1.6.0 | Corrigir colunas e organizar pastas | G | sim, **muda a regra 2** |
| 13 | 1.7.0 | Regras novas | M | não |
| 14 | 1.8.0 | Instalador pronto e uso sem janela | M | não |
| 15 | 2.0.0 | Power Query | G | não |

Tamanho relativo entre as fases: P (pequena), M (média), G (grande).

### Por que esta ordem

- **Primeiro a confiança.** Um achado que o usuário já decidiu aceitar e continua aparecendo tira o valor de todos os outros.
- **Nota proporcional antes da comparação.** Mudar o cálculo depois invalidaria o histórico já guardado.
- **Vários relatórios junto dos tamanhos.** Mostrar megabytes ao lado de um "não usado" errado incentiva apagar o que outro
  relatório usa.
- **Medidas antes de colunas.** A fase 11 usa só o que já pode ser gravado; a 12 precisa de regra nova e mais cuidado.
- **Regras novas depois dos tamanhos.** "Coluna calculada que poderia ser medida" só faz sentido em tabela grande.
- **Power Query por último.** É independente das outras e exige ler uma segunda linguagem.

Dependências: 8 → 9 (identidade do arquivo, ignorados) · 8 → 10 e 11 (identidade; caminho no backup) · 9 → 13 (versão da nota) ·
10 → 13 (tamanhos) · 11 → 12 (gravação genérica) · 9 → 14 (sequência de leitura num serviço). A 15 pode ser adiantada.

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

**Critérios principais:** a lista de relatórios lidos fica sempre à vista; relatório ilegível é avisado e não conta como "sem
uso"; os tamanhos conferem com uma ferramenta de referência.
**Maior risco:** relatório esquecido na lista. O texto continua "não usado nestes relatórios", nunca "pode apagar".
**Decisões do usuário:** quais relatórios entram; aceitar um pacote novo, só se o V0 mostrar que é preciso.

## Fase 11: corrigir mais nas medidas (1.5.0)

**O que muda para quem usa:** restaurar valores de um backup antigo, trocar formato ou descrição que já existem e usar um
formato próprio. A regra 2 não muda: são as mesmas três propriedades.

**Como implementar**
1. **Restaurar primeiro.** Ler o backup e montar as alterações com antes = valor atual e depois = valor guardado, pelo
   `MeasureWriteFlow` que já existe (prévia, confirmação, backup novo). Medida alterada desde então vem desmarcada, com aviso.
2. Backup de outro arquivo é recusado quando o caminho não bate (a fase 8 passa a guardar o caminho). Backups antigos, sem
   caminho, pedem confirmação extra.
3. Trocar o que existe: opção em Formato e descrição, com o valor atual à vista e confirmação própria.
4. Formato personalizado: **V0 curto** para ver o que o Desktop aceita; validador e exemplo na tela; inválido não grava.

**Maior risco:** restaurar no modelo errado.
**Decisões do usuário:** permitir a troca em lote; por quanto tempo guardar backups.

## Fase 12: corrigir colunas e organizar pastas (1.6.0)

**O que muda para quem usa:** corrigir MOD004, MOD010 e DOC003 pela ferramenta, e dar formato a colunas.

**Como implementar**
1. ⛳ **Aprovar a nova regra 2, propriedade por propriedade:** `Column.IsHidden`, `Column.SummarizeBy`, `Column.FormatString` e
   `Measure.DisplayFolder`. Sem esse OK a fase não começa. Muda junto: CLAUDE.md, `revisor-pbi` e a skill de gravação.
2. **V0 numa cópia:** gravar, salvar, reabrir e atualizar os dados. O Desktop pode desfazer a soma automática se a anotação
   `SummarizationSetBy` não acompanhar; se exigir gravar a anotação, isso também vai para a aprovação.
3. Trocar `MeasureChange` por uma alteração genérica, com lista fechada de objeto e propriedade; continuar lendo os backups antigos.
4. Página nova "Ajustar colunas", no grupo Ações; a pasta da medida entra em Formato e descrição. A prévia lista os visuais
   que usam a coluna.

**Maior risco:** esconder uma coluna que alguém usa para montar relatórios.
**Decisões do usuário:** a regra 2 nova.

## Fase 13: regras novas (1.7.0)

Todas começam como **Melhoria** (não descontam). Limites propostos, a calibrar no modelo real:

| Regra | Dispara | Não dispara |
|---|---|---|
| Medidas com o mesmo DAX | mesmos tokens, sem contar espaços e comentários; um achado por grupo | medida que só repete outra, constante, `BLANK()`, formatos diferentes, coluna sem tabela |
| Medida longa | mais de 60 linhas depois do nosso formatador | textos longos (SVG, HTML); `SWITCH` de seleção com ramos curtos |
| Coluna calculada que poderia ser medida | conta da própria linha, usada só dentro de `SUM`, em tabela com 100 mil linhas ou mais | usada em visual, filtro, relacionamento, hierarquia, ordenação, RLS ou outra coluna; com `RELATED`, `LOOKUPVALUE`, `CALCULATE`, `EARLIER` |
| Visuais demais na página | mais de 15 visuais com campos | texto, imagem, forma, botão, visual oculto, página oculta ou de dica |

**Como implementar:** passo a passo da skill `dax-quality-rules` (população, três testes por regra, documentação). "Visuais
demais" exige que o `ReportReader` guarde a contagem por página.
**Maior risco:** o limite parecer uma verdade; o texto precisa dizer que é referência.
**Decisões do usuário:** os limites, depois de revisar os achados no modelo real um a um.

## Fase 14: instalador e uso sem janela (1.8.0)

1. O executável já roda sem o .NET instalado: empacotar com o `install.ps1` num arquivo que não precise compilar. **V0:**
   instalar numa máquina sem SDK.
2. Linha de comando que gera o HTML pelo mesmo serviço da janela (a extrair nesta fase), com código de erro. Nunca grava no
   modelo. O Power BI Desktop continua precisando estar aberto com o arquivo.

**Maior risco:** o Windows bloquear o executável sem assinatura digital.
**Decisões do usuário:** comprar ou não um certificado; instalar para uma pessoa ou para a máquina.

## Fase 15: Power Query (2.0.0)

1. **V0:** extrair e separar em tokens as consultas de modelos reais. Exige um leitor próprio da linguagem M, num projeto novo.
2. Regras iniciais: caminho local fixo e senha escrita no texto. Página "Power Query" no grupo Modelo.
3. Consultas podem conter servidores, caminhos e senhas: não vão para o retrato nem para o HTML.

**Maior risco:** afirmar algo sobre desempenho ("query folding") só pelo texto; a ferramenta não vai afirmar.
**Decisões do usuário:** se Power Query entra na nota.

## Onde foi parar cada item da lista

| Item | Fase |
|---|---|
| Ignorar um achado; busca sem acento; ordenar por tabela; DAX005; leitor de tela real; campos de relatório fino (USO005) | 8 |
| Nota proporcional; comparar com a leitura anterior | 9 |
| Vários relatórios; tamanho das colunas e tabelas; validação do PBIP com modelo separado | 10 |
| Restaurar backup; trocar o que já existe; formato personalizado | 11 |
| Colunas-chave; pastas; formato de colunas | 12 |
| Regras novas | 13 |
| Instalador; uso sem janela | 14 |
| Power Query | 15 |
| Cópia do código | antes da 8 |
