# Fase 15: Power Query (2.0.0)

## Status

- **Etapa da fase:** Concluída em 28/12/2026 (quadro aprovado pelo usuário em 28/12/2026, com a recomendação)
- **Em andamento agora:** nada
- **Próximo passo:** ⛳ tag `v2.0.0`
- **Commits:** T0 a T2 juntas (leitura), T3 e T4 juntas (regras, nota e HTML), T5 (página), T6 (documentos e versão)

## Objetivo

Mostrar de onde vêm os dados do modelo e avisar quando uma consulta só funciona no computador de quem a fez, não atualiza depois de publicada ou
traz uma senha escrita no texto.

## Escopo

**Dentro:**
- Ler as consultas do Power Query: tabelas, consultas sem carga, parâmetros, funções e a consulta da atualização incremental.
- Um leitor próprio da linguagem M, num projeto novo.
- Cinco regras novas (PQ001 a PQ005).
- Página "Power Query" no grupo Modelo.
- As mesmas regras no `pbiq.exe`.
- Corrigir uma falha que já existe: a mensagem de arquivo com defeito repete a linha do arquivo, que pode ter uma senha.

**Fora (e por quê):**
- Alterar consultas: a correção é feita no Editor do Power Query. Mudar isso é assunto da fase 18.
- Mostrar o texto da consulta, o servidor ou o caminho: o Power BI já mostra, e aqui só criaria risco. A tela diz a consulta e a etapa.
- Qualquer afirmação sobre desempenho ou "query folding": não dá para saber só pelo texto.
- Caminho de rede como problema: com gateway, é uma solução certa.
- Fonte repetida em várias consultas e dados digitados na consulta: discutíveis, com muito alarme falso.
- Fontes de dados antigas (`DataSources`): podem ter senha na conexão e não são lidas.
- Diagrama de dependências, exportar a lista, colorir o texto M.

## Provas (28/12/2026)

| Pergunta | Resposta |
|---|---|
| Dá para ler todas as consultas? | Sim, inclusive parâmetros, funções e consultas sem carga, com o grupo de cada uma |
| O modelo aberto e os arquivos do projeto dão o mesmo resultado? | Sim: as 8 consultas do projeto de teste, com os mesmos achados |
| O leitor de M perde alguma coisa? | Não: nos 3 projetos de teste, o texto volta idêntico depois de separado |
| Tempo | 7 a 9 ms para 8 consultas |
| O protótipo acha o que interessa? | Achou caminho de disco, chave no endereço, token no cabeçalho e senha no texto de conexão. Errou em dois casos: acusou `senha = @p` dentro de um SQL e não viu um parâmetro chamado `SenhaApi` com valor fixo |
| Consulta pode vir vazia? | Sim: uma linha `ref expression` no `model.tmdl` faz a biblioteca devolver texto vazio. O Power BI não grava essa linha, mas a consulta vazia precisa virar "não pôde ser lida" |
| A ferramenta de hoje já pode mostrar uma senha? | **Sim, na 1.8.1:** com um erro na linha da consulta, o `pbiq` mostrou a linha inteira, com a senha inventada |
| Endereço montado impede a atualização publicada? | Na maioria dos casos, sim. Exceções na documentação da Microsoft: `RelativePath` e `Query` do `Web.Contents`, e consultas com parâmetros |
| Consulta sem carga e sem uso é atualizada? | Sem afirmação oficial. O texto da regra não fala de tempo |

Projeto de teste: `artifacts/v18` (fora do git), só com senhas inventadas. **Não provado:** projetos com muitas consultas, DirectQuery ou modelo
composto, e atualização incremental.

## Regras

| Id | Regra | Gravidade | Dispara | Não dispara |
|---|---|---|---|---|
| PQ001 | Senha ou chave escrita na consulta | Atenção | valor fixo em `pwd=`/`password=`/`senha=` de um texto de conexão, em `Authorization`, em `api_key`/`token`/`secret` de um campo ou endereço, ou em parâmetro com nome de senha; também em comentário | `@p`, `?`, `:p`; valor vazio; valor que vem de outro parâmetro; `****`, `<senha>`, `xxx`; `pageToken` e parecidos; comparação (`<> "token="`) |
| PQ002 | Endereço web montado na consulta | Atenção | primeiro argumento de `Web.Contents` montado com valor que não é texto fixo nem parâmetro | texto fixo; só textos fixos e parâmetros; parte variável em `RelativePath` ou `Query` |
| PQ003 | Arquivo numa pasta deste computador | Atenção | caminho com letra de unidade dentro de uma função de origem (`File.Contents`, `Folder.Files`…) | caminho em filtro, substituição ou comentário; caminho de rede |
| PQ004 | Parâmetro com pasta deste computador | Leve | parâmetro com caminho local, usado por uma função de origem. Um achado no parâmetro, não em cada consulta | parâmetro que nenhuma origem usa |
| PQ005 | Consulta sem carga que ninguém usa | Melhoria (não desconta) | consulta sem carga que nenhuma outra cita | função; parâmetro; consulta citada, como as de "Combinar arquivos" |

A PQ001 manda também **trocar a senha no sistema de origem**: apagar do texto não basta, porque ela continua nas cópias do arquivo e no histórico do git.
A ajuda diz que a ferramenta procura as formas mais comuns, e que não achar nada não garante que não haja senha.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| O texto M não sai do `PbiQuality.Tom`: ele chama o leitor na hora e devolve só fatos (etapas, tipo de origem, consultas usadas, tipo do achado) | O que não existe fora dali não vaza. Dispensa o tipo protegido que o dev-senior propôs para levar o texto até o leitor | dev-senior, orquestrador |
| Os fatos não têm valor, servidor, caminho nem o tamanho da senha. Ficam em `ModelSnapshot.Queries` só na memória (`[JsonIgnore]`): nada disso vai para o retrato guardado | O retrato é gravado em JSON | dev-senior |
| Projeto novo `PbiQuality.PowerQuery`, que só depende do Core. Os fatos ficam no Core | A análise não precisa conhecer a linguagem M | orquestrador |
| Nada em comum com o leitor de DAX | As linguagens são diferentes: maiúsculas, `#"nome"`, `#(lf)`, nomes com ponto | dev-senior |
| Leitor sem árvore completa: separação do texto, etapas do `let` de fora e chamadas de origem | Basta para as cinco regras | dev-senior |
| O leitor nunca lança erro: a consulta fica "não pôde ser lida", não é elogiada e deixa a categoria Modelo parcial | Na dúvida, não dizer que está tudo bem | dev-senior |
| Senha é Atenção, não Crítico | É detecção por texto. Um Crítico limita a nota a 74 e não pode ser ignorado: um alarme falso travaria a nota | analytics-engineer |
| Caminho local vira duas regras | Cada regra tem uma só gravidade, e no parâmetro o problema é menor | orquestrador |
| Sem texto M, caminho ou servidor na tela | O designer-ui propôs o texto com a senha trocada, mas uma senha não reconhecida apareceria | analytics-engineer, dev-senior |
| Ignorar guarda a regra, a consulta, a etapa e o tipo do achado, nunca um resumo (hash) do texto | Uma senha curta pode ser descoberta pelo hash. Trocar só o valor da senha não reabre o achado ignorado | dev-senior |
| As mensagens de arquivo com defeito dizem o arquivo e a linha, sem o texto dela | Falha provada | orquestrador |

## Página "Power Query"

- **Menu:** último item do grupo Modelo.
- **Lista:** consultas pelos grupos do próprio Power Query, com tipo, origem ("Excel", "SQL Server", "Web"…) e avisos. Busca por nome, etapa e origem;
  filtros "Com aviso", "Tabelas", "Sem carga", "Parâmetros" e "Funções".
- **Detalhe:** avisos com a etapa e "Ver a regra"; tipo de origem; nomes das etapas; "Usa" e "Usada por", com links.
- **Regras:** "Ver em Power Query" abre a consulta. A tela avisa que a correção é feita no Editor do Power Query.
- **HTML:** os achados, pelo nome da consulta, e a contagem por tipo de origem.

## Decisões do usuário (28/12/2026)

1. **Power Query na nota.** Decidido: conta dentro da categoria Modelo.
   - **Recomendado: conta dentro da categoria Modelo.** Só muda a nota de quem tem algum desses problemas; os pesos continuam iguais, e cada achado
     pode ser ignorado com motivo. Opinião do analytics-engineer.
   - **Alternativa: aparece, mas fora da nota na 2.0.0.** Mais cautelosa, para medir alarmes falsos em modelos reais antes. Opinião do dev-senior.
   - Na opção recomendada, o cálculo passa para a versão 5: na primeira leitura, o histórico avisa que a nota não é comparável com a anterior.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Nenhum valor de senha, servidor ou caminho sai da leitura: retrato, HTML, histórico, ignorados, planilha, área de transferência, mensagens de erro e saída do `pbiq` | teste com um texto marcado em cada posição, procurado em todas as saídas | passou |
| CA2 | Arquivo com defeito numa linha com senha: a mensagem diz arquivo e linha, sem o texto, na tela, no detalhe técnico e no `pbiq` | teste, TMDL e `model.bim` | passou |
| CA3 | O texto M volta idêntico depois de separado, nos projetos de teste e nos casos difíceis | teste | passou, sobre casos montados e aleatórios |
| CA4 | Cada regra tem teste que dispara, que não dispara e os que poderiam enganar (tabela das regras) | teste | passou |
| CA5 | O Power BI aberto e os arquivos do projeto dão os mesmos achados | projeto de teste, janela e `pbiq` | passou |
| CA6 | Consulta vazia ou com texto que não fecha aparece como "não pôde ser lida", nunca como ponto bom | teste e tela | passou |
| CA7 | Modelo sem achados de Power Query fica com a mesma nota; o histórico não chama de "resolvido" o que não foi comparado | teste | passou |
| CA8 | Achado pode ser ignorado e volta quando muda a etapa ou a origem | teste | passou |
| CA9 | A página mostra as consultas, os filtros, "Usa / Usada por" e leva à regra e de volta; todos os estados têm texto | capturas | passou |
| CA10 | Tela funciona por teclado, e o Narrador lê nome, tipo, origem e avisos | teste e tela | passou por teclado e na árvore de acessibilidade; Narrador não ouvido |
| CA11 | 200 consultas geradas: leitura em menos de 1 s, e a página abre sem travar | medir | passou |
| CA12 | Nenhum texto da ferramenta fala de desempenho das consultas | busca nos textos | passou |

## Riscos

- **Vazar uma senha:** é o mais grave. O texto não sai do projeto que o lê, e o teste do CA1 roda em todas as tarefas.
- **Alarme falso na regra de senha:** só formas de alta confiança disparam, e o achado pode ser ignorado com motivo.
- **Senha não reconhecida:** o texto da regra não promete achar todas.
- **Ler as etapas errado sem perceber:** o texto voltar igual não prova as etapas. Há testes para `let` dentro de `let`, `each`, `meta` e nomes com espaço.
- **Regras feitas com projetos de teste:** falta ver um modelo real com muitas consultas. Se o usuário tiver um, a leitura entra na validação.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Etapa | Commit |
|---|---|---|---|---|---|---|
| V0 | Provas da leitura das consultas | fora do repositório | — | esteira | Concluída | — |
| T0 | Mensagens de arquivo com defeito sem o texto da linha | `Tom/ProjectModelReader.cs`, `Cli` | — | esteira | Integrada | |
| T1 | Contrato dos fatos e leitor de M | `Core/Model/QueryFacts.cs`, `src/PbiQuality.PowerQuery` | — | esteira, junto com a T0 | Integrada | |
| T2 | Ler as consultas do modelo aberto e do projeto; teste do texto marcado | `Tom`, `App/Services/ModelService.cs`, `Cli/Command.cs`, `Analysis/Rules/RuleEngine.cs` | T0, T1 | esteira | Integrada | |
| T3 | Regras PQ001 a PQ005, ignorar e histórico | `Analysis/Rules`, `Analysis/History`, skill `dax-quality-rules` | T2 | esteira | Integrada | |
| T4 | Nota, HTML e saída do `pbiq` | `Analysis/Scoring`, `Analysis/Report`, `Html`, `Cli` | T3, decisão 1 | esteira | Integrada | |
| T5 | Página "Power Query" e ligação com Regras | `App/Views`, `App/ViewModels` | T3 | esteira, junto com a T4 | Integrada | |
| T6 | Documentos, arquitetura no `CLAUDE.md` e versão 2.0.0 | `README.md`, `CHANGELOG.md`, `CLAUDE.md`, skills | T4, T5 | esteira | Integrada | |

### Critérios de aceite por tarefa

- **T0**: CA2.
- **T1**: CA3; nenhum tipo público do leitor devolve texto da consulta; os casos difíceis têm teste.
- **T2**: CA1 (retrato, erros e `pbiq`), CA5 e CA6; o retrato guardado não muda de formato.
- **T3**: CA4, CA7 (histórico) e CA8.
- **T4**: CA1 (HTML), CA7 (nota); o HTML de referência só muda no que foi planejado.
- **T5**: CA9, CA10 e CA11.
- **T6**: CA12; a regra "o texto das consultas não sai da leitura" entra na arquitetura do `CLAUDE.md`.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | qa-tester | Importante | Senha ODBC entre chaves (`Pwd={...}`) passava sem aviso | Corrigido, com teste |
| D2 | T1 | dev-senior | Importante | Código comentado com `"pwd=" & Senha` ou `api_key=ChaveApi` era acusado | Corrigido, com teste |
| D3 | T1 | qa-tester | Menor | Token só com números acusado; Basic com `Text.ToBinary` e chaves longas no endereço passavam | Corrigido, com teste |
| D4 | T1 | dev-senior | Menor | Etapas citadas muitas vezes eram seguidas de novo; etapa com nome de servidor ou IP aparecia | Corrigido, com teste |
| D5 | T0 | qa-tester | Menor | Erro de conteúdo do `model.bim` não dizia o arquivo | Corrigido |
| D6 | T5 | captura | Importante | A página crescia com a lista e o título saía da tela | Corrigido (altura da área visível) |
| D7 | T5 | dev-senior | Importante | "Ver em Power Query" voltava para a primeira consulta da regra, e não para a que estava aberta | Corrigido, com teste e conferido na tela |
| D8 | T5 | captura | Importante | Linhas iguais de duas consultas: leitores de tela não achavam o botão "Ver a regra" nem os links (o WPF guarda o que eles veem por item igual) | Corrigido, com teste e conferido na árvore de acessibilidade |
| D9 | T3 | dev-senior | Menor | A decisão de ignorar dependia do texto da tela; parâmetro antigo fora da contagem; consulta que deixou de ser lida não avisava que a nota não é comparável | Corrigido, com teste |
| D10 | T5 | designer-ui | Menor | Filtros, textos dos avisos, origem de função e parâmetro, nome com a pasta e contorno do foco | Corrigido |
| — | T1 | qa-tester | Menor | Aceito: `chave` sozinho, `senha:` em comentário, texto `senha=x` em filtro ou substituição, `OData.Feed` montado, endereço vindo de argumento de função | Limitação no CHANGELOG |

## Validação real

28/12/2026, com o OK do usuário: atualização da 1.8.1 para a 2.0.0 pela tela, sem pedido de administrador. O SHA-256 do programa instalado é o do
pacote (`528f6586…a4ad77ea`) e a 2.0.0 aparece em "Aplicativos instalados". O botão abriu a 2.0.0 já ligada ao projeto de teste: nota 88, 8 consultas,
6 com aviso, os mesmos achados do `pbiq.exe`. Nada foi gravado no modelo.

**Falta ver:** um relatório real com muitas consultas, DirectQuery ou atualização incremental; a página com o Narrador; um computador sem o SDK do .NET.
A regra PQ002 (endereço web montado) só foi vista nos testes automáticos.
