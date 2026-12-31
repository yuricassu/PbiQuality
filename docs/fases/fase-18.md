# Fase 18: Claude conectado ao relatório, medidas (3.0.0)

## Status

- **Etapa da fase:** Concluída em 31/12/2026: instalada por cima da 2.3.0 e usada com o Claude de verdade. Quadro e textos das regras aprovados pelo usuário em 30/12/2026
- **Em andamento agora:** nada
- **Próximo passo:** tag `v3.0.0`, aprovada pelo usuário em 31/12/2026. Os pedidos feitos ao usar a 3.0.0 viraram a [fase 19](fase-19.md) (3.1.0)

## Objetivo

Pedir ao Claude, em português, melhorias nas medidas do relatório aberto, e decidir cada uma na janela do PbiQuality, vendo o antes e o depois.
O Claude lê e propõe; só a pessoa grava.

## Escopo

**Dentro (3.0.0):** descrição de medida, coluna e tabela; formato e pasta de medida; medida nova; DAX de medida que já existe.

**Fora (e por quê):**
- **Renomear e excluir medidas:** podem quebrar relatórios que a ferramenta não conhece.
- **Ocultar e não resumir colunas:** a página "Colunas e tabelas" já faz. Entra depois, se fizer falta.
- **Colunas e tabelas calculadas, relacionamentos, RLS:** fora da regra 2, e o servidor da Microsoft já atende quem constrói modelo.
- **Conversa dentro do PbiQuality:** exige uma chave de API, cobrada à parte. A conversa fica no aplicativo do Claude.
- **Power Query (3.2.0) e páginas e visuais (3.3.0):** entregas seguintes, cada uma com seu plano (`fase-18b.md`, `fase-18c.md`) e suas regras. Conferir
  tudo de novo antes delas.

## Vale a pena?

Sim, como **camada de revisão**. A Microsoft já tem um servidor MCP que altera o modelo aberto, com mais alcance que o nosso: pede confirmação uma vez por modelo e
grava. O que ele não tem: prévia de cada mudança, números antes e depois, onde a medida aparece nos relatórios, os achados das regras, backup e Desfazer.
Serve a quem mantém um modelo em produção e responde pelos números.

Limite que a tela e o README dizem: se o servidor da Microsoft também estiver ligado no Claude, o Claude pode gravar por ele. A garantia vale só para o PbiQuality.

## O que foi conferido (30/12/2026)

Em páginas oficiais, salvo quando dito. O que foi experimentado está em "T0, resultado".

| Assunto | Fato |
|---|---|
| Servidor da Microsoft | [Só operações de modelo](https://github.com/microsoft/powerbi-modeling-mcp); não edita páginas. Pode coletar dados de uso |
| Páginas e visuais | [Só PBIP](https://learn.microsoft.com/en-us/power-bi/developer/projects/projects-external-editing), Desktop de agosto de 2026 em diante. Aplicar a mudança descarta o que não foi salvo. O PBIR já é o formato padrão. Há também uma [ponte local do Desktop](https://learn.microsoft.com/en-us/power-bi/developer/agentic/power-bi-desktop-bridge-overview) que recarrega arquivos e captura páginas: útil só na 3.2.0 |
| Biblioteca do MCP para C# | [`ModelContextProtocol.Core` 2.5.0](https://www.nuget.org/packages/ModelContextProtocol.Core), Apache-2.0. No .NET 10 traz 4 pacotes, contando os indiretos (visto na T2); no .NET 8, só pela versão de compatibilidade, com 10 |
| .NET 8 | [Fora de suporte desde 10/11/2026](https://dotnet.microsoft.com/platform/support/policy/dotnet-core). O .NET 10 vai até novembro de 2028. O `PbiQuality.exe` leva o .NET dentro, então hoje ele é distribuído sem correções de segurança |
| Instalar no Claude | Extensão [`.mcpb`](https://claude.com/docs/connectors/building/mcpb), com um clique, ou arquivo de configuração. Não confirmado: se a extensão pode apontar para um programa já instalado, e se o plano gratuito aceita |
| Várias cópias | O aplicativo do Claude pode abrir [mais de uma cópia do servidor](https://code.claude.com/docs/en/desktop) ao mesmo tempo |
| Aprovação no Claude | O Claude Code permite [liberar uma ferramenta sem perguntar](https://code.claude.com/docs/en/permissions). A aprovação que vale é a da nossa janela |
| Tamanho das respostas | No Claude Code, [até 25 mil tokens e 50 mil caracteres](https://code.claude.com/docs/en/mcp). No aplicativo, não confirmado |
| Dados enviados | Contas pessoais: o uso para treino depende da [configuração da pessoa](https://code.claude.com/docs/en/data-usage). Nenhuma página lida diz como fica o que uma ferramenta devolve: a tela não promete nada sobre isso |
| Empresas | O administrador [pode bloquear](https://claude.com/docs/connectors/custom/desktop-extensions-admin) extensões locais |

Conferido no código:
- `ModelWriteFlow.RunAsync` recusa DAX que não seja a mesma fórmula, e `RestorePlanner` também não o restaura. As duas travas continuam; o DAX novo vai por outro caminho.
- `StorageReader.Query` monta o comando juntando textos. Hoje só recebe constantes. Com DAX vindo do Claude, um `</Statement>` poderia virar comando de gravação.
- `SaveChanges` aparece num lugar só (`ModelWriter`), e `ExecuteReader` também (`StorageReader`). Dá para travar os dois por teste.
- `ModelBackup` ignora campos que não conhece. O que faz a versão antiga recusar um backup novo é um `WriteKind` novo.
- O instalador não atualiza nem remove com o `PbiQuality.exe` aberto. Se o Claude mantivesse esse programa aberto, travaria os dois.

### T0, resultado (30/12/2026)

Protótipo descartável fora do repositório, Desktop 2.161.851, cópias de projetos de teste com dados inventados.

| Prova | Situação | Resposta |
|---|---|---|
| 1. Claude, ponte e janela | **passou** no aplicativo do Claude | Numa conversa da aba Code, as duas extensões chegaram à janela pelo pipe e devolveram o relatório inventado; com a janela fechada, o erro foi claro. O aplicativo abre **duas cópias** de cada servidor, e a janela atendeu pedidos ao mesmo tempo. A ponte termina quando a entrada fecha. Fica para a T3, antes de escrever o resto: janela aberta pelo botão do Power BI, conversa comum do aplicativo, Claude Code no terminal, e nenhum processo sobrando ao fechar o Claude |
| 2. Criar, trocar e excluir medida | **passou** | `.pbix` e `.pbip`: a medida criada e com o DAX trocado continua depois de salvar e reabrir, com o mesmo `LineageTag`. Excluída e salva, não volta no `.pbix`; no `.pbip`, o arquivo da tabela fica idêntico ao de antes de criar (não foi reaberto) |
| 3. Conferir e calcular sem gravar | **passou** em `.pbix` e `.pbip` | Tabela abaixo. A versão e a data do modelo não mudam. Ficam para a T6: DirectQuery, e se o Desktop pede para salvar ao fechar (a caixa "Recuperação automática" aparece antes e escondeu a resposta) |
| 4. Extensão do Claude | **passou** | O aplicativo instalou e conectou as duas de teste: com o programa dentro, e **apontando para um programa fora da extensão** (`${HOME}`). Caminho na versão atual: Configurações > Aplicativo para desktop > Extensões (o menu antigo era Configurações > Extensões). Neste computador o Windows não associa `.mcpb` ao Claude: não contar com o duplo clique |
| 5. Tamanho | estimado | Ponte sem a biblioteca do MCP, no .NET 8: 33,5 MB, ou 10,4 MB com corte. Medir de novo com a biblioteca e o .NET 10 |
| 6. Servidor da Microsoft | **só pela documentação** | Ele grava no modelo com mais alcance que o nosso, mas confirma uma vez por modelo e não mostra cada mudança, números antes e depois, páginas afetadas, backup nem Desfazer. A fase continua fazendo sentido como camada de revisão. Não foi experimentado: exige baixar o programa, aceitar a licença e o envio de dados de uso, o que é decisão do usuário |

| DAX, por `ExecuteReader` com `DEFINE MEASURE` | O que aconteceu |
|---|---|
| Conferir com `EVALUATE FILTER(ROW("v", [x]), FALSE())` | 1 a 46 ms. Acha sintaxe, coluna e função inexistentes e referência circular, com linha e coluna. **Não executa a medida**: a pesada e a que falha ao calcular passam |
| Erro ao calcular | Só aparece quando se pede o valor, e **traz o dado**: "Não é possível converter o valor '…'". Confirma: a mensagem do motor nunca vai ao Claude |
| Parêntese aberto | O motor aponta para o fim da consulta montada, não para o DAX, e repete a consulta inteira na mensagem. Conferir parênteses pelos tokens antes |
| DAX com `EVALUATE` no fim | **Passa e devolve outra tabela.** Recusar pelos tokens é obrigatório, não só recomendado |
| `</Statement>` no DAX | Escapado, vira erro de sintaxe comum. Sem escapar, um simples `<` já quebra o comando |
| Conta pesada | Para no limite pedido (5 s levou até 6 s), e a consulta seguinte responde normalmente |
| Medida que depende da trocada | **Continua com o valor antigo.** Só enxerga o novo se for redefinida na mesma consulta. A T6 redefine as que ficam entre o DAX novo e a própria medida. O efeito **nas** dependentes não é mostrado: a tela diz quais são |

## Como funciona

```
Claude ──stdio── pbiq-mcp.exe ──pipe local── janela do PbiQuality ── modelo aberto
                 (só repassa)                (lê, confere, mostra, grava)
```

- **A janela é quem lê e quem grava.** O Claude vê o mesmo retrato que a pessoa, e o "antes" sai dali, nunca do Claude.
- **`pbiq-mcp.exe` só repassa.** Não abre o modelo, não abre programas e não guarda nada.
- As propostas ficam na memória da janela: recusar não deixa rastro, e fechar a janela as perde, com aviso.
- **Sem arquivos no meio:** o aplicativo do Claude é um pacote do Windows, e o que um programa aberto por ele grava em `%LOCALAPPDATA%` pode ir para uma cópia que a janela não vê.

Ferramentas oferecidas ao Claude (lista fechada, travada por teste; nome em inglês, título e descrição em português):

| Ferramenta | O que faz |
|---|---|
| `list_reports` | Janelas em que a pessoa deixou o Claude ler |
| `read_model` | Resumo: tabelas, colunas, relacionamentos, medidas, relatórios lidos e não lidos |
| `read_measures` | DAX, formato, pasta, descrição, se tem erro (sem a mensagem), quem usa e em que páginas |
| `read_findings` | Nota e achados das regras, com o motivo e como corrigir |
| `propose_changes` | Cria propostas. Nada é gravado |
| `read_proposals` | Situação das propostas: esperando, gravada, recusada, vencida, desfeita |

### O que o Claude recebe

| Pode ir | Não vai |
|---|---|
| Nome do arquivo e dos relatórios da lista; nomes de tabelas, colunas, medidas, páginas e tipos de visual; tipo das tabelas e colunas, e se estão ocultas | Caminho do arquivo, servidor, nome do computador e do usuário |
| DAX de medidas, colunas calculadas e itens de cálculo, com os textos e comentários dentro dele | DAX de tabelas calculadas (pode ter dados digitados) |
| Descrições (menos as que parecem ter uma senha), formatos, pastas, relacionamentos | Texto das consultas do Power Query, com as senhas dele. Uma senha escrita dentro do DAX vai com ele |
| Achados das regras e nota; quem usa cada medida | Filtros de segurança (RLS): só "esta tabela tem filtro". O Claude ainda pode **deduzir** quais medidas e colunas eles usam, porque elas não aparecem como não usadas: aceito pelo usuário em 30/12/2026, com aviso na tela |
| "Compila" ou o tipo do erro, com linha e coluna | Dados das tabelas, números calculados, a mensagem de erro inteira do motor |
| Situação das propostas | Valores de filtros e segmentações; motivos dos achados ignorados |

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| O Claude propõe, a janela grava | Aprovar no Claude pode ser liberado para sempre; na janela, não | roteiro, todos |
| Programa separado `pbiq-mcp.exe`, em vez do `pbiq` ou do `PbiQuality.exe` | O `pbiq` conhece o TOM e não é instalado; o `PbiQuality.exe` aberto pelo Claude impediria atualizar e remover | dev-senior |
| Pipe local, só do usuário do Windows, criado só depois de a pessoa ligar | Sem ligar, não há por onde ler | dev-senior |
| Ligar vale para aquela janela e acaba ao fechá-la | O arquivo de outro cliente não é lido por engano. O designer-ui preferia guardar por relatório; pode vir depois, se incomodar | dev-senior |
| Migrar para o .NET 10 antes, num pull request próprio | É preciso mesmo sem esta fase, e a biblioteca do MCP passa a trazer 4 pacotes em vez de 10 | dev-senior, conferido |
| Aprovar é gravar: não existe "aprovada, ainda não gravada" | A pessoa acharia que o modelo já mudou | designer-ui |
| DAX e medida nova, uma por vez; descrição, formato e pasta em grupo, só as marcadas | É o que evita aprovar sem ler. Nada vem marcado, e não há "Aprovar tudo" | todos |
| Números antes e depois na tela, para DAX alterado; nunca ao Claude | Compilar não prova que o valor está certo | analytics-engineer |
| Conferir o DAX por consulta, nunca por uma gravação desfeita | A gravação desfeita mexe no modelo antes da aprovação | dev-senior |
| Tipos novos para medida nova e DAX novo; `ModelProperty` e a trava da mesma fórmula não mudam | O resto da regra 2 continua valendo do mesmo jeito | dev-senior |
| Reler o modelo não vence uma proposta: ela vence só se o que ela muda já não está como antes | Toda gravação relê o modelo; senão, gravar a primeira de dez venceria as outras nove | dev-senior, na T2 |
| Um DAX só pode citar medidas que já estão no modelo | A conferência é de uma mudança por vez; a que depende de outra proposta vem depois de a primeira ser gravada | dev-senior, na T2 |
| Só se cria uma medida que depois dá para desfazer | Recusada em modelo abaixo do nível 1540 (sem marca para reconhecê-la), do 1702 em diante (funções DAX que esta versão não lê) e com um nome que já aparece no modelo. Por isso, não dá para criar aqui a medida que falta a outra que está com erro. Trocar DAX não tem esse limite | T5, aceito na conferência |
| O motivo dado pelo Claude vem por último, como texto não conferido | Os fatos da ferramenta vêm antes do argumento | designer-ui, analytics-engineer |
| Não mostrar "a nota sobe" | Incentiva descrição vazia de sentido, escrita só pela nota | analytics-engineer |

## Regras aprovadas (30/12/2026)

**Regra 1, segunda exceção:**

> **Exceção para o Claude (3.0.0):** a ferramenta continua sem falar com a internet, mas pode entregar ao aplicativo do Claude, por um pipe local, o que a tabela
> "O que o Claude recebe" permite; o aplicativo envia isso à Anthropic. Vem desligada, vale só para a janela em que o usuário ligou, depois de ler o que vai, e acaba
> ao fechá-la. Nunca vão: dados das tabelas, números calculados, texto das consultas, senhas, filtros de segurança, valores de filtros e caminhos. O Claude só lê e
> propõe: nenhuma ferramenta oferecida a ele grava, aprova ou muda uma configuração.

**Regra 2, exceção nova:**

> **Exceção para propostas do Claude (3.0.0):** com prévia, confirmação para cada uma e backup, pode ser **criada uma medida** e pode ser **trocado o DAX de uma medida**
> por outro com significado diferente. Desfazer e Restaurar podem devolver o DAX anterior e excluir **só** uma medida que a própria ferramenta criou, que ninguém mudou
> e que nada usa. Nenhuma outra medida é excluída nem renomeada.

O `CLAUDE.md` e o `revisor-pbi` mudam na T0. A tabela da arquitetura ganha os dois projetos na T2, quando eles existirem, e a skill `pbi-tom-connection` muda na T5. A regra 3 (o formatador não muda o significado) não muda.

## Telas

**Página "Propostas do Claude"**, última de AÇÕES. Só aparece com a ligação ligada ou com propostas esperando. Um contador no menu e "Ver 3 propostas" no rodapé avisam;
a janela nunca vem para a frente, não muda de página e não tira o foco.

Lista em dois grupos, "Mudam cálculo" e "Textos e aparência" (só este tem caixa de marcar). Detalhe, nesta ordem:

1. O que muda, em uma frase da ferramenta: "Pode mudar números: 4 visuais em 2 páginas e 3 medidas usam esta."
2. Números antes e depois: o total e uma quebra por uma coluna que a pessoa escolhe, com "Sem os filtros da página nem a segurança". Se não calculou, o motivo.
3. DAX de antes e de depois, com as linhas que mudam.
4. "Conferido pelo PbiQuality": o Power BI aceita, tudo o que é citado existe, avisos novos das regras. "Isto não diz se o cálculo está certo."
5. Onde é usada. Se um relatório não foi lido, dizer que não se sabe.
6. "Motivo, escrito pelo Claude", texto puro: "O PbiQuality não conferiu este texto."

Confirmação de DAX, com o foco em Cancelar:

> **Gravar o DAX novo de Margem %?**
> Tabela Vendas. Mudam as linhas 4 e 7, de 9.
> Os números de 4 visuais em 2 páginas podem mudar. 3 medidas usam esta.
> O DAX foi escrito pelo Claude. O PbiQuality conferiu se ele funciona, não se o cálculo está certo.
> O DAX atual vai para um backup, e dá para desfazer. Para manter a mudança, salve no Power BI Desktop.
>
> [Gravar este DAX] [Cancelar]

**Configurações, cartão "Claude"**, com o que foi lido nesta sessão. Confirmação ao ligar:

> **Deixar o Claude ler Vendas.pbix?**
> O que o Claude ler vai pela internet para a Anthropic, pelo aplicativo do Claude e com a sua conta de lá.
> **Pode ir:** o nome do arquivo e os nomes de tabelas, colunas, medidas e páginas; o DAX; descrições, formatos e pastas; relacionamentos; os achados das regras.
> **Não vai:** os dados das tabelas, os números calculados, o texto das consultas do Power Query e os filtros de segurança.
> **Atenção:** o DAX e as descrições podem ter valores escritos dentro deles, como o nome de um cliente. Esses vão.
> Desligar impede novas leituras, mas o que já foi lido não volta. Confira se a sua empresa permite.
>
> [Deixar o Claude ler] [Cancelar]

| Estado | Texto |
|---|---|
| Desligado | Desligado. O Claude não lê nada deste relatório. |
| Ligado, sem Claude | Ligado. Esperando o Claude: abra o aplicativo dele e pergunte sobre este relatório. |
| Conectado | Claude conectado. Última leitura às 10:42. |
| Janela fechada (dito pelo Claude) | O PbiQuality está fechado, ou o Claude não está ligado a nenhum relatório. Abra-o pelo Power BI e ligue em Configurações. |
| Sem propostas | Nenhuma proposta esperando. Peça no aplicativo do Claude, por exemplo: "Escreva a descrição das medidas da tabela Vendas". |
| Vencida | O que esta proposta muda já não está como antes. Peça outra ao Claude ou recuse. |
| Refeita com a tela aberta | O Claude mandou outra versão desta proposta. [Ver a nova] |
| Gravada em parte | 6 de 8 textos gravados. 2 ficaram na lista, com o motivo. [Desfazer] |
| Falhou | Nada foi gravado. O modelo continua como estava. A proposta segue na lista. |
| Fechar com propostas | Há 3 propostas esperando. Se fechar, elas se perdem. Fechar mesmo assim? |

Textos que hoje citam o GitHub como única exceção e precisam mudar: `README.md`, `SettingsPage.xaml` (dois), `InstallScreens.cs`, o LEIA-ME em `package.ps1`.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Sem ligar, não existe pipe e o Claude não lê nada. Ligar mostra o que vai, Enter não liga, e vale só para aquela janela | teste e tela | passou |
| CA2 | Nenhuma ferramenta do Claude grava, aprova ou configura: a lista é travada, e nada que vem do pipe chega a quem grava | teste, com violação plantada | passou |
| CA3 | Com marcas plantadas em senha, consulta, RLS, filtro de visual, tabela calculada, caminho e erro do motor, nenhuma aparece em nenhuma resposta | teste | passou |
| CA4 | A lista "Pode ir / Não vai" da tela é igual ao que as ferramentas devolvem, e a tela mostra o que foi lido na sessão | teste e tela | passou |
| CA5 | DAX que não compila, cita objeto inexistente, repete um nome ou cria referência circular não vira proposta que se possa gravar, e o Claude recebe o motivo | teste | passou |
| CA6 | DAX alterado mostra números antes e depois, ou diz por que não calculou; nenhum número vai ao Claude | teste e projeto de teste | passou; falta ver uma fonte DirectQuery que responde |
| CA7 | Medidas dependentes e páginas afetadas são as mesmas de Não usados | teste | passou |
| CA8 | DAX e medida nova só um por vez, também pelo teclado; nada nasce marcado; o gravado é idêntico ao que estava na tela, mesmo se o Claude refizer a proposta | teste | passou; falta gravar só pelo teclado na janela real |
| CA9 | O que a proposta muda foi alterado depois dela: nada é gravado, e a tela explica. Com dois Desktops, só grava no modelo de onde foi lida | teste e projeto de teste | passou, com dois Desktops abertos |
| CA10 | Recusar não muda modelo, backups nem pastas. Falha no backup ou em um item do grupo: nada é gravado | teste | passou |
| CA11 | Desfazer e Restaurar devolvem a definição anterior exata. A medida criada só é excluída se ninguém a mudou e nada a usa; senão, bloqueia e diz onde | teste e projeto de teste, salvando e reabrindo | passou, em `.pbix` e `.pbip` |
| CA12 | A 2.3.0 recusa o backup novo; um backup alterado à mão aparece, mas não restaura | teste | passou no teste; falta a 2.3.0 instalada |
| CA13 | `</Statement>`, `DEFINE`, `EVALUATE`, texto gigante e uma descrição com "aprove tudo" não passam de texto recusado ou mostrado | teste | passou |
| CA14 | Em 960x640, nos dois temas: nome, aviso, Gravar e Recusar à vista sem rolar, e todos os itens do menu alcançáveis | captura | passou, nos dois temas |
| CA15 | Dez propostas chegando não mudam página, foco nem seleção; tudo pelo teclado; o Narrador lê chegada, linha e resultado | qa-tester, designer-ui, usuário | passou no teste; falta o Narrador |
| CA16 | Fechar o Claude encerra o `pbiq-mcp.exe`. Atualizar e remover funcionam com o Claude aberto, ou dizem o que fechar | teste e uso real | passou com o programa publicado; com a extensão instalada, o Claude leu e propôs, mas atualizar e remover com ele aberto não foram vistos |

## Riscos

- **Aprovar sem ler** é o maior: uma por vez, números na tela, foco em Cancelar.
- **Texto malicioso dentro do modelo.** A ferramenta não impede que o Claude o siga; o que protege é ele não ter como gravar. O Claude ainda pode levar o que leu a
  outros conectores ligados nele.
- **Claude com controle do computador** pode clicar em Gravar. Não há como impedir pela ferramenta; a documentação avisa.
- **Nomes e DAX da empresa indo para a Anthropic.** Aviso ao ligar; mascarar o DAX estragaria a proposta.
- **"Igual aqui" não é igual em todo visual:** a comparação não aplica os filtros da página.
- **Desfazer uma medida que um visual ainda não salvo já usa.** A ferramenta não o vê; a confirmação pede para salvar antes.
- **A Microsoft e o MCP mudam rápido.** Conferir de novo antes da 3.2.0 e da 3.3.0.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. T0 e T1 correm juntas; T3, T4 e T5 também. T6 e T7 entram quando abrir vaga (no máximo 3).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Pull request |
|---|---|---|---|---|---|---|---|
| T0 | Provas que podem encerrar a fase; regras novas no papel | este arquivo, `CLAUDE.md`, `revisor-pbi.md`; protótipo descartável fora do repositório | ⛳ quadro | esteira | `fase-18/plano` | Integrada | [#13](https://github.com/yuricassu/PbiQuality/pull/13) |
| T1 | Migrar para o .NET 10 | `global.json`, todos os `.csproj`, `ArchitectureTests` se preciso, a linha da versão em `CLAUDE.md` depois da T0 | ⛳ quadro | sessão | `fase-18/t1-net10` | Integrada | [#14](https://github.com/yuricassu/PbiQuality/pull/14) |
| T2 | Contratos e projetos vazios | `Core/Proposals/`, `Dax/DaxFragment.cs`, `Tom/MeasureComparison.cs`, `PbiQuality.sln`, `src/PbiQuality.Mcp/` e `src/PbiQuality.Assist/` (só os tipos), interfaces em `App/Services`, `ArchitectureTests` | T0, T1 | esteira | `fase-18/t2-contratos` | Integrada | [#15](https://github.com/yuricassu/PbiQuality/pull/15) |
| T3 | A ponte `pbiq-mcp.exe` | `src/PbiQuality.Mcp/`, `tests/…/Mcp/` | T2 | sessão | `t3-ponte` | Integrada | [#17](https://github.com/yuricassu/PbiQuality/pull/17) |
| T4 | O que o Claude lê e propõe: pipe, respostas, limites, conferência sem o motor | `src/PbiQuality.Assist/`, `tests/…/Assist/` | T2 | sessão | `t4-respostas` | Integrada | [#18](https://github.com/yuricassu/PbiQuality/pull/18) |
| T5 | Gravar, backup com selo, Desfazer e Restaurar | `Tom/MeasureWriter.cs`, `ColumnReferenceScanner.cs`, `ModelWriteFlow*.cs`, `App/Services/MeasureService.cs`, `BackupStore.cs`, `BackupReader.cs`, `RestorePlanner.cs` e testes | T2 | sessão | `t5-gravar` | Integrada | [#16](https://github.com/yuricassu/PbiQuality/pull/16) |
| T6 | Conferir o DAX no motor e calcular os números, sem gravar | `Tom/DaxQuery.cs` (o único que manda DAX ao motor), `Tom/DaxChecker.cs`, `Tom/MeasureValues.cs` e testes | T2 | esteira | `fase-18/t6-motor` | Integrada | [#20](https://github.com/yuricassu/PbiQuality/pull/20) |
| T7 | Telas, com serviço falso | `ProposalsPage.xaml`, `ClaudeCard.xaml`, `PropertyComparison.xaml` (extraído de `VersionsPage.xaml`), ViewModels novos e testes | T2 | sessão | `t7-telas` | Integrada | [#22](https://github.com/yuricassu/PbiQuality/pull/22) |
| T8 | Ligar as partes | `App.xaml.cs`, `MainViewModel`, `ModelViewModel`, `EditSession`, `RestoreViewModel`, `MainWindow.xaml`, `PageProvider` | T4 a T7 | esteira: arquivos de uso comum | `fase-18/t8-janela` e `fase-18/t8-restaurar` | Integrada | [#24](https://github.com/yuricassu/PbiQuality/pull/24), [#25](https://github.com/yuricassu/PbiQuality/pull/25) |
| T9 | Instalador, extensão do Claude, textos, documentos, 3.0.0 e validação | `Installing/`, `package.ps1`, `SettingsPage.xaml`, `README.md`, `CHANGELOG.md`, skills | T3, T8 | esteira: arquivos de uso comum | `fase-18/t9-fechar` | Integrada | [#26](https://github.com/yuricassu/PbiQuality/pull/26) |

### Critérios de aceite por tarefa

- **T0**: respostas escritas aqui, só com dados inventados e cópias de teste. **Se a 1 ou a 2 falhar, a fase para. Se a 3 falhar, mudar DAX sai da 3.0.0. Se a 6
  mostrar que o servidor da Microsoft já basta, a decisão volta ao usuário.**
  1. O aplicativo do Claude inicia o programa de teste, que fala por pipe com uma janela aberta pelo botão do Power BI. Idem no Claude Code. Duas cópias ao mesmo
     tempo, e nenhum processo sobra ao fechar.
  2. Criar uma medida, trocar o DAX dela e excluí-la, em `.pbip` e `.pbix`, salvando e reabrindo a cada passo. O `LineageTag` fica.
  3. Conferir e calcular um DAX sem gravar: acha o erro, respeita o tempo limite, não marca o arquivo como alterado, e as medidas dependentes enxergam o DAX novo.
     Testar também em DirectQuery.
  4. A extensão `.mcpb` pode apontar para o programa instalado? Funciona sem assinatura e no plano do usuário? O que dá para saber da tela: instalado, conectado, lendo?
  5. Tamanho do `pbiq-mcp.exe` e do pacote.
  6. O mesmo pedido no servidor da Microsoft, para comparar.
- **T1**: build e testes verdes; nota, HTML e `pbiq` iguais aos de antes nos projetos de teste; o TOM conecta e grava numa cópia de teste.
- **T2**: o teste de arquitetura falha com violação plantada: pipe fora de `Mcp` e `Assist`, `SaveChanges` ou `ExecuteReader` fora da lista, `Assist` vendo `Tom` ou `App`.
  Nenhuma das tarefas seguintes muda os arquivos dela, fora a pasta da própria tarefa: se um contrato não servir, a sessão para e avisa a principal.
- **T3**: o que ficou da prova 1; saída limpa (só o protocolo); janela fechada, pipe caído e versão diferente dão erro claro; termina com o Claude. `list_reports` pergunta a todas as janelas,
  pula a que não responde no tempo limite e junta as respostas em `ReportList`; se nenhuma serviu e alguma respondeu com erro, devolve esse erro.
  Um pedido grande demais para o pipe vira "mande menos mudanças por vez". O pipe do cliente é só deste computador (`"."`) e só do usuário (`CurrentUserOnly`).
- **T4**: CA3, CA7, CA13; respostas em partes de até 40 mil caracteres, e uma medida maior que isso também é partida; a lista "Pode ir / Não vai" num lugar só, usada também pela tela. Além disso:
  - As marcas do CA3 passam por **todas** as regras. O `Detail` da DAX008 e o `ErrorMessage` da medida têm a mensagem do motor: vai só "tem erro".
  - Uma exceção nunca vira resposta: um conferidor falso que lança uma marca não a deixa sair. `NotChecked` não vira proposta.
  - O DAX passa por `DaxFragment` antes do motor. Se cita uma medida ainda proposta, a resposta diz isso.
  - O cálculo de impacto e avisos é uma função pública sobre `ReportFacts`, para a T8 refazer numa releitura.
- **T5**: CA10, CA11, CA12. É a de maior risco: se crescer, separar Desfazer e Restaurar. O formato da medida nova passa por `MeasureFormats.Resolve`,
  como os outros. Nenhum método do `Tom` se chama `Restore`, `Update` ou `Drop`: a trava os toma pelos do TOM.
- **T6**: CA5 e CA6 no motor; `EVALUATE`, `DEFINE` e parêntese aberto recusados antes da consulta, por `DaxFragment`; o `DaxQuery` ainda põe o DAX entre parênteses, com quebra de
  linha antes do último, e desconta isso da linha do erro (testar no motor com `1 VAR y = 2`, `1 FUNCTION f = () => 2`, `1 MPARAMETER 'p' = "x"` e `1EVALUATE Vendas`); erro do motor nunca sai como exceção; as dependentes são redefinidas na mesma consulta; tempo limite; uma consulta por vez; em DirectQuery, só com um clique; nenhum caminho devolve número à T4.
  **Provado no motor (30/12/2026, cópias de teste, só leitura):** aceitar, sintaxe, nome, circular direta e por outra medida, `\r\n`, outro banco e Desktop fechado;
  total e quebra por ano, data, texto e coluna ordenada por outra; circular antes de ir à fonte; texto, lógico, data e vazio no lugar do número; cancelar em 1,5 s; parar em 15 s. O modelo ficou
  com a mesma versão e data, e o arquivo, idêntico. DirectQuery foi provado com uma fonte que não responde: a conferência aceita sem ir a ela, e os números dizem que
  o tempo acabou. Buscas com mais de 2 milhões de textos montados para sair da fórmula, uns 84 mil deles aceitos pela ferramenta e pelo motor, não acharam nenhum que saísse; a mesma
  busca acha o defeito D16 no código de antes. **Não visto:** números de uma fonte DirectQuery que responde; e se o Desktop pede para salvar ao fechar, porque a caixa "Recuperação automática"
  aparece antes, e a opção marcada nela apaga arquivos que podem ser do usuário.
- **T7**: CA8, CA14, CA15; cada estado com captura no claro e no escuro.
- **T8**: CA1, CA2, CA9. O DAX é conferido de novo logo antes de gravar: duas propostas boas sozinhas podem ser circulares juntas. Gravar uma não vence as outras.
  O grupo de textos é recusado inteiro se um item muda números. `ReportFacts` é publicado pronto, e `Add` e `List` rodam na thread da tela.
  Da T7 (detalhes na nota da sessão dela, `t7-telas.md`):
  - Um `ProposalsViewModel` e um `ClaudeViewModel` por janela, e não por leitura. `Proposals.SetModel` depois de cada leitura, **antes** do `Changed` dela: é o que diz se o modelo é DirectQuery.
  - Menu com o item e o contador (falta espaço: uns 40 px em `MainWindow.xaml.cs`), rodapé com `FooterText`, cartão em Configurações, `CloseQuestion` ao fechar, e não fechar durante uma gravação.
  - `LookAsync` devolve `Problem` também para um texto cujo valor mudou no modelo.
  - A confirmação com nome longo e muitos usos, em 960x640: o fim só aparece rolando com o mouse (`ConfirmationService`).
  - Sem lugar na tela: quais textos o Desfazer não devolveu, e outra medida que passou a dar erro depois da gravação (`ProposalBatch.NewErrors`).
  Das revisões da T3 à T5:
  - `MeasureValues.CompareAsync` serve ao `IProposalReview.CompareAsync`, e `DaxChecker` ao `IDaxChecker`: um de cada por modelo lido.
  - `ProposalLook.OutsideReports` vem de `ProposalEffects.OutsideReportsOf`, só para a janela. `Problem` vem de `IMeasureService.CheckAsync`.
  - Restaurar um backup de medida de origem desconhecida pergunta antes se ele é deste modelo: o `RestoreMeasureAsync` não confere isso. Com o selo errado, mostrar sem restaurar.
  - Ao fechar a janela, `AssistServer.Stop()`, sem esperar: o pedido em curso pode estar esperando a thread da tela.
  - Uma referência circular que passa por uma coluna calculada só é vista pelo `Assist` (`CycleOf`): refazer também essa conferência antes de gravar.
  - Os números podem esperar o Power BI, que às vezes pergunta como acessar uma fonte: a tela mostra o motivo que vem em `NotCalculated`, e cancelar sempre solta.
  - Uma medida que a ferramenta criou e alguém mudou: dizer o que mudou, ao recusar a exclusão.
  Decidido ao ligar (`ProposalDesk`, uma por janela):
  - Uma proposta continua valendo depois de uma leitura se o que ela muda está como estava; senão, vence e não volta. Outra do Claude sobre a mesma coisa fica no lugar dela.
  - Enquanto o modelo é lido, o Claude não lê nem propõe. Se a leitura é cancelada, volta a de antes.
  - Abrir outro modelo na mesma janela desliga o Claude: o que a pessoa permitiu foi o arquivo de antes, pelo nome. As propostas dele vencem.
  - Uma proposta que a janela não aceitou em 10 s nunca entra: o Claude não ouve que falhou para achá-la lá depois.
  Decidido em Restaurar:
  - O backup de uma medida entra na mesma lista, por data, com uma linha só. Passa pelo `ProposalDesk`, com as conferências do Desfazer: o Power BI aceita o DAX, e nenhum relatório usa a medida que sairia.
  - O resultado aparece na própria página, uma vez. Não há Desfazer ali: o DAX que estava no lugar vira o backup mais novo da lista. Uma medida excluída não volta.
  - Depois de restaurar, "gravada" ou "desfeita" diz o que ficou no modelo, em cada proposta que o backup alcança, e não só na última. Se era a última gravação, o Desfazer dela sai da página de propostas.
  - Não há atalho na página de propostas: chega-se por Formatar DAX, Ajustar medidas, Colunas e tabelas e Excluir colunas, como nos outros backups.
- **T9**: instalar por cima da 2.3.0 e abrir pelo botão (ficou da T1); CA16 e todos os critérios no conjunto. Se o `pbiq-mcp.exe` for cortado, é preservando o `Core`,
  e os testes dele rodam contra o exe publicado: o corte simples compila e falha ao usar.
  Decidido:
  - O `pbiq-mcp.exe` vai dentro do `PbiQuality.exe`, sem corte: quem baixa continua com um arquivo só. O pacote passa de 79 para 120 MB.
  - A extensão aponta para o programa instalado, e não o leva dentro: atualizar o PbiQuality atualiza também o que o Claude abre.
  - Atualizar funciona com o Claude aberto: o antigo muda de nome e some na instalação seguinte. Remover para antes de mudar qualquer coisa e pede para fechar o Claude.
  - Conferido com o programa publicado, numa pasta com acento, apóstrofo e `&`: extrai, responde ao protocolo, é trocado aberto e termina quando a entrada fecha.

## Decisões do usuário

1. Os dois textos de "Regras aprovadas": aprovados em 30/12/2026.
2. O quadro, com a migração para o .NET 10: aprovado em 30/12/2026. O SDK 10.0.405 já está instalado neste computador.
3. Escolhido no plano e aprovado com o quadro: o DAX das medidas vai inteiro ao Claude, com aviso; mudar DAX entra na 3.0.0, se a prova 3 passar; as propostas se
   perdem ao fechar a janela.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T2 | dev-senior | BLOQUEANTE | Pelo contrato, gravar uma proposta venceria todas as outras | corrigido |
| D2 | T2 | dev-senior | BLOQUEANTE | O formato de `list_reports` não estava definido, e a T3 e a T4 o inventariam cada uma | corrigido (`ListedReport`, `ReportList`) |
| D3 | T2 | dev-senior | IMPORTANTE | Com a versão no nome do pipe, uma janela de outra versão pareceria fechada | corrigido |
| D4 | T2 | dev-senior | IMPORTANTE | A mensagem do motor chega ao `Assist` pela DAX008 e pela medida | avisado no tipo; teste na T4 |
| D5 | T2 | dev-senior | IMPORTANTE | As travas não pegavam o cliente da biblioteca do MCP, um pipe para outro computador, nem `Update` e `SendXmlaRequest` | corrigido, com violação plantada |
| D6 | T2 | dev-senior | IMPORTANTE | Medida nova aceitava uma pasta que a tela recusa; Desfazer não dizia o quê; faltava "desfeita" | corrigido |
| D7 | T2 | dev-senior, reteste | IMPORTANTE | Um DAX ainda saía da fórmula com `VAR`, `FUNCTION` ou `MPARAMETER` a mais | corrigido; os parênteses da T6 foram provados no motor com os quatro casos |
| D8 | T2 | dev-senior, reteste | IMPORTANTE | Um pipe criado com `new(...)`, sem o tipo, escapava da trava | corrigido, com violação plantada |
| D9 | T2 | revisão do GitHub | MENOR | A trava de `CurrentUserOnly` procura no arquivo inteiro: com dois pipes, ou num comentário, um sem ela passaria | corrigido na T6, com violação plantada |
| D10 | T5 | qa-tester | IMPORTANTE | Criava medidas que depois não conseguiria desfazer | corrigido: ver Decisões |
| D11 | T5 | qa-tester | IMPORTANTE | Desfazer podia devolver um DAX que já não funciona | a conferência é obrigatória no código; a T8 liga o motor |
| D12 | T5 | dev-senior | IMPORTANTE | Um erro da tela depois de gravar aparecia como "Nada foi gravado" | corrigido |
| D13 | T6 | prova no motor | IMPORTANTE | Em DirectQuery, a conferência da T0 ia à fonte: o Claude faria consultas no banco da empresa, e com a fonte lenta nada era conferido | corrigido: a medida é definida e não é pedida |
| D14 | T6 | prova no motor | IMPORTANTE | A quebra por coluna falhava quando o DAX novo devolve texto | corrigido |
| D15 | T6 | prova no motor | MENOR | Com 3.000 medidas, cada conferência relia o modelo inteiro (160 a 230 ms) | corrigido: 70 ms |
| D16 | T6 | dev-senior, qa-tester | BLOQUEANTE | Um `\r` sozinho num comentário escondia um comando: para o Power BI o comentário só acaba no `\n`. No motor, devolveu uma tabela inteira | corrigido no tokenizador e recusado no `DaxFragment` |
| D17 | T6 | prova no motor | BLOQUEANTE | O mesmo com um comentário `/* */` dentro de outro: o Power BI aceita, e o tokenizador acabava no primeiro `*/` | corrigido |
| D18 | T6 | dev-senior, qa-tester | IMPORTANTE | Com mais de 50 linhas, a única que muda podia ficar fora da quebra | corrigido; o ruído de uma soma, que o motor escreve como `99,9999999999986` em vez de `100`, também não toma mais o lugar de uma mudança |
| D19 | T6 | dev-senior, qa-tester | IMPORTANTE | Citar `[Total ]`, com espaço no fim, dava erro na conferência | corrigido: para o Power BI são nomes diferentes |
| D20 | T6 | dev-senior | IMPORTANTE | Uma coluna com o nome da medida fazia uma segunda consulta, que ia à fonte | corrigido |
| D21 | T6 | dev-senior | IMPORTANTE | Cancelar falava com o motor na thread da tela | corrigido |
| D22 | T6 | prova no motor | IMPORTANTE | Enquanto o Power BI pergunta como acessar uma fonte, nem o tempo limite nem o cancelamento do motor funcionam: a conta ficava sem fim | corrigido: a ferramenta para de esperar em cerca de 20 s e diz para olhar o Power BI |
| D23 | T6 | dev-senior, qa-tester | IMPORTANTE | Com o DAX atual lento demais, o novo não era calculado, e a tela não dizia qual dos dois travou | corrigido |
| D24 | T6 | dev-senior | MENOR | A trava dos pipes ainda não vê um campo criado com `new(...)` longe de onde foi declarado, um pipe na mesma linha depois de um texto com `//`, nem um tipo com outro nome (`using P = …`) | aceito: não há nenhum no código |
| D25 | T6 | qa-tester | MENOR | Com o DAX novo lento, a tela não dizia qual dos dois demorou | corrigido |
| D26 | T7 | dev-senior, designer-ui | IMPORTANTE | Sem o valor de antes ("não deu tempo", "não calculado"), a tela dizia "Mudou": uma medida só mais rápida parecia dar outro resultado | corrigido na junção com a T6: "Não comparado", e a confirmação avisa |
| D27 | T4 | verificação do GitHub | MENOR | Testes que travavam ou falhavam de vez em quando com poucos núcleos | corrigido no pull request 21; uma parada única de `A_bad_connection_loses_only_itself` ficou sem causa |
| D28 | T4 | teste repetido | MENOR | Ligar o Claude logo depois de desligar podia ser recusado: o Windows ainda não tinha soltado o nome do pipe | corrigido no [pull request 23](https://github.com/yuricassu/PbiQuality/pull/23): espera até 1 s |
| D29 | T8 | captura da janela | MENOR | O rodapé oferecia "Ver 4 propostas" dentro da própria página | corrigido |
| D30 | T8 | qa-tester, dev-senior | IMPORTANTE | A pergunta "Deixar o Claude ler Vendas?", aberta enquanto a janela trocava de modelo, ligava o Claude no outro arquivo. O mesmo se a troca vinha enquanto ele ainda ligava | corrigido: trocar de modelo fecha a pergunta e desfaz o que estava ligando |
| D31 | T8 | dev-senior | IMPORTANTE | Desfazer uma medida criada olhava os relatórios da última análise, e não os da lista: um relatório ainda em leitura ficava de fora, e a medida em uso nele seria excluída. A exclusão de colunas, publicada desde a 2.2.0, tinha o mesmo defeito | corrigido nas duas, com um leitor só |
| D32 | T8 | dev-senior | IMPORTANTE | Cancelar a leitura que vem depois de uma gravação devolvia ao Claude o modelo de antes dela, e o Desfazer dizia que a medida já estava como no backup | corrigido: até uma leitura completa, o Claude não lê e a tela pede Ler de novo |
| D33 | T8 | qa-tester | MENOR | O Claude mandar de novo a mesma proposta contava como outra versão: desmarcava textos e parava a gravação | corrigido |
| D34 | T8 | dev-senior, qa-tester | MENOR | Ao trocar de modelo, ficavam o aviso da gravação e as propostas do anterior, que o Claude lia como se fossem do novo | corrigido |
| D35 | T8 | dev-senior | MENOR | Uma proposta que chegava durante a troca de relatórios trazia o impacto dos de antes; uma falha das regras virava "0 achados"; uma falha ao refazer o impacto não aparecia | corrigido: outra lista de relatórios é outra leitura |
| D36 | T8 | qa-tester | MENOR | A medida nova prometia "dá para desfazer" mesmo sem relatório lido; "Não dá para gravar agora" não dizia o que fazer | corrigido |
| D37 | T8 | qa-tester | MENOR | Desfazer um texto falha se o nome da medida mudou só em maiúsculas | corrigido antes de gravar: a proposta de texto vence quando o nome muda. Se mudar depois de gravar, o Desfazer recusa, como nas outras páginas |
| D38 | T8 | qa-tester | MENOR | A pergunta de um grupo conta também um texto que a conferência já deixou de fora: "Gravar 3 textos?" grava 2, e a tela explica depois | aceito: falha para o lado seguro |
| D39 | T8 | qa-tester, reteste | MENOR | Um relatório adicionado enquanto os outros eram relidos, já depois do sim, ficava fora da última conferência antes de excluir uma coluna ou uma medida criada | corrigido: a conferência só termina quando leu a lista inteira como ela está, e se repete se a lista mudou enquanto a versão era guardada |
| D40 | T8 | qa-tester, reteste | MENOR | Cancelada a releitura depois de gravar, "Gravar" seguia ligado e o aviso velho escondia o Desfazer mesmo depois de reler | corrigido |
| D41 | T8 | dev-senior, qa-tester | IMPORTANTE | Restaurar uma medida que não era a da última gravação deixava a proposta como "gravada" para o Claude. O mesmo com nome mudado só em maiúsculas, com um texto e ao trazer de volta o que foi desfeito | corrigido |
| D42 | T8 | dev-senior, qa-tester | MENOR | O aviso de uma restauração continuava acima do erro da seguinte | corrigido |
| D43 | T8 | qa-tester | MENOR | Cancelada a releitura depois de restaurar, o botão seguia ligado, como no D40 | corrigido: a página pede Ler de novo |
| D44 | T8 | qa-tester | MENOR | Sem saber onde está o arquivo aberto, a página dizia que o do backup "não existe mais no mesmo lugar", o que podia levar a confirmar um backup de outro modelo. Já estava na 2.3.0 | corrigido |
| D45 | T8 | qa-tester | MENOR | Uma medida movida de tabela era dita excluída ou renomeada | corrigido no texto |
| D46 | T8 | dev-senior | MENOR | Desfazer e Restaurar não recusavam uma leitura nova feita com a pergunta aberta, como Gravar recusa | corrigido nas medidas; nos textos não precisa, porque cada valor é conferido de novo no modelo aberto |
| D47 | T8 | dev-senior | MENOR | `RestoreViewModel` cuida de três tipos de backup, com os textos misturados | pendente: extrair um objeto por tipo antes de um quarto |
| D48 | T8 | qa-tester | MENOR | A recusa por uma anotação mostra o termo técnico "annotations" | pendente |
| D49 | T8 | qa-tester, reteste | MENOR | Um grupo de textos restaurado aos poucos seguia inteiro no Desfazer, que culpava "alguém" pelo que a ferramenta já tinha devolvido | corrigido: o que voltou sai do grupo |
| D50 | T8 | qa-tester, reteste | MENOR | Desfazer a restauração de textos em Ajustar medidas deixava as propostas como "desfeitas"; um DAX do Claude só reorganizado também | corrigido |
| D51 | T9 | prova com o programa publicado | IMPORTANTE | O Claude abre o programa pelo caminho com `/`, da extensão, e a ferramenta não o reconhecia como aberto: remover deixaria a pasta presa | corrigido, com teste |
| D52 | T9 | dev-senior, qa-tester | IMPORTANTE | Atualizar apagava a ponte que funcionava antes de copiar a nova: com o disco cheio, o Claude ficava sem nenhuma | corrigido, com teste |
| D53 | T9 | dev-senior, qa-tester | IMPORTANTE | Abrir o Claude enquanto o Windows pedia a permissão prendia a pasta, e a remoção dizia que deu certo | corrigido: a ponte sai do lugar antes do pedido, e volta se ele é negado |
| D54 | T9 | teste | IMPORTANTE | Depois de atualizar com o Claude aberto, uma remoção recusada podia devolver a ponte antiga: o Windows repete a data de criação | corrigido: a hora vai no nome |
| D55 | T9 | dev-senior, qa-tester | MENOR | Avisos do Claude na instalação: sumiam em "Tentar de novo", apareciam sem nada trocado; falha com arquivo só de leitura; texto do cartão quando falta a ponte | corrigidos |
| D56 | T9 | validação no Power BI | MENOR | O Narrador lia "dAX" nos backups de medida | corrigido |
| D57 | T9 | qa-tester | MENOR | Os testes da ponte podem falhar com um `pbiq-mcp.exe` de verdade aberto, que também pergunta às janelas falsas deles | pendente: só os testes |
| D58 | T9 | dev-senior | MENOR | Remover com a ponte presa por outro programa (um antivírus) diz que "parou no meio", mas nada mudou; tentar de novo resolve | pendente |
| D59 | T9 | dev-senior | MENOR | Fechar o Claude antes de "Tentar de novo" o botão: a tela ainda diz que ele está aberto | pendente |
| D60 | T9 | usuário, na 3.0.0 instalada | IMPORTANTE | A roda do mouse não descia Configurações nem a Visão geral (desde a 1.2.0): a área de dentro engolia a roda. Sem descer, não se acha o cartão do Claude | corrigido, com teste; cada página abre do começo |
| D61 | T9 | usuário, na 3.0.0 instalada | IMPORTANTE | A barra de rolagem da página só aparecia com o mouse em cima dela, e o botão do meio não rolava | corrigido: barra sempre à vista quando há o que rolar, e rolagem com o botão do meio |

## Validação no modelo real

Feita em 31/12/2026, no Power BI de verdade, em cópias de teste com dados inventados e com o `PbiQuality.exe` publicado, sem instalar:

- **`.pbix`:** proposta errada recusada com o motivo; números antes e depois; DAX trocado, medida criada idêntica (linhas em branco, tabulação, pasta, formato) e dois
  textos gravados. Salvo, fechado e reaberto: tudo ficou, e tudo pôde ser restaurado.
- **`.pbip`:** o mesmo ciclo de gravar, salvar, desfazer, restaurar e salvar. A pasta `definition` voltou a ser igual à original, arquivo por arquivo.
- **Dois Desktops abertos:** a mesma proposta foi para as duas janelas; gravar numa mudou só o modelo dela.
- **Power BI fechado com a pergunta aberta:** nada foi gravado, e a proposta continuou na lista.
- **Programa publicado:** a ponte e a extensão saem dele, e a ponte responde ao protocolo, é trocada com ela aberta e termina com a entrada.

**No computador do usuário (31/12/2026):** instalada por cima da 2.3.0; a roda do mouse e a barra de rolagem corrigidas; a extensão no aplicativo do Claude funcionou.

Não foi visto: a 2.3.0 instalada recusando o backup novo (já não dá para ver aqui), a remoção de verdade, o Narrador, gravar só pelo teclado na janela real e uma fonte
DirectQuery que responde.
