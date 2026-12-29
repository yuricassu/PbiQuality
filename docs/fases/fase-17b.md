# Fase 17b: comparar pelo comando (2.2.2)

## Status

- **Etapa da fase:** Concluída em 29/12/2026: instalada e vista pelo botão num projeto de teste
- **Em andamento agora:** nada
- **Próximo passo:** nenhum nesta fase; ver as pendências no fim (quadro aprovado pelo usuário em 29/12/2026)

No roteiro, esta entrega se chamava 2.1.1. Como a 2.2.1 já saiu, ela fica com a 2.2.2.

## Objetivo

Ver no terminal o que mudou entre dois projetos do Power BI (PBIP), começando pelo que pode mudar números ou quebrar visuais. Serve a quem
guarda o projeto no git ou em pastas e quer conferir antes de aceitar uma alteração ou publicar.

## Escopo

**Dentro:**
- `pbiq comparar <antes> <depois>`: cada lado é um arquivo `.pbip` ou a pasta do projeto. O primeiro é sempre "Antes".
- `--detalhes`: os valores e o DAX de antes e de depois.
- `--falhar-se-mudar-numeros` e `--falhar-se-quebrar-visuais`: devolvem 1, para um script parar.
- No README, a receita para comparar com uma versão do git (`git worktree`).

**Fora (e por quê):**
- `.pbix`: só o Power BI Desktop abre o modelo dele. Relatório ligado a um modelo publicado: o modelo não está nos arquivos.
- Versões guardadas pela janela: dependem deste computador; a página Versões já as compara.
- HTML da comparação, JSON, nota dos dois lados (basta rodar `pbiq` em cada um) e chamar o git pelo comando.
- Outros relatórios do mesmo modelo (`--relatorio`): próxima entrega, se fizer falta. O README diz que não são vistos.

## O que o V0 mostrou (29/12/2026)

Protótipo descartável sobre cópias dos projetos de teste, só leitura.

| Pergunta | Resposta |
|---|---|
| Mesmo projeto dos dois lados, `.pbip` com outro nome | 0 mudanças |
| Finais de linha CRLF e LF, inclusive em descrição, DAX e SQL de várias linhas | 0 mudanças: não é preciso normalizar |
| Colunas excluídas e restauradas pela 2.2.1, que voltam no fim da tabela | 0 mudanças |
| Um lado sem `lineageTag` | 0 mudanças; o par é feito pelo nome. Renomear, nos dois sem `lineageTag`, dá uma removida e uma nova |
| Um lado só com o modelo | compara o modelo e diz que as páginas não foram comparadas |
| Última versão do git contra a pasta de trabalho, com `git worktree` e `autocrlf` | só a medida alterada; o worktree saiu limpo |
| Tempo | menos de 1 s, também com 1.524 colunas |
| Caracteres no console (página 850) | `→` some; `›` também não existe nela. O comando precisa trocá-los |

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Grupos, tipos e textos são os da janela, numa classe só em `Analysis/Versions`, usada pelos dois | A mesma mudança não pode ter dois nomes; o comando não vê a janela | todos |
| Um teste trava os textos da janela antes da mudança e passa sem alteração depois | Prova que a janela não mudou | dev-senior |
| DAX, descrições e outros valores só com `--detalhes`; sem ela, nomes e o que mudou. A ajuda avisa que o DAX pode ter dados, como e-mails em regras de segurança | O texto costuma parar num registro compartilhado | dev-senior, analytics-engineer |
| O texto das consultas e os valores escolhidos em filtros nunca aparecem, nem com `--detalhes` | Regra da arquitetura: só o nome da etapa | todos |
| Uma chave temporária, só na memória e igual nos dois lados | Nada é gravado, nem a chave deste computador é lida | todos |
| `comparar` só vale como comando quando é a primeira palavra e vem outro argumento. `pbiq comparar` sozinho e `pbiq .\comparar` continuam sendo um projeto | Hoje dois caminhos já dão erro, então nada que funciona muda | dev-senior |
| Mostrar todas as mudanças, sem cortar a lista | Num registro, o que foi cortado não é lido. O designer-ui preferia 50 por grupo | analytics-engineer |
| "Quebrar visuais" olha os visuais que ainda pedem um campo removido, mesmo quando a mudança está em "pode mudar números" | Uma medida usada por outra medida e por um visual passaria como boa | analytics-engineer |
| Se a opção de falha depende do que não pôde ser comparado, o código é 2, nunca 0 ou 1. Sem essas opções, avisa e devolve 0 | Script que passa sem ter olhado é o pior caso. O dev-senior preferia 2 sempre; assim fica igual ao `pbiq` de hoje | analytics-engineer |
| Mesmo projeto nos dois lados: erro 64 | Quase sempre é engano, e "nada mudou" enganaria | designer-ui, dev-senior |
| Dizer sempre o que os arquivos não têm: erros das medidas e tipo do que é calculado. E avisar quando nenhuma tabela tem par | Hoje é pulado em silêncio | todos |
| `→` e `›` viram `->` e `>` nos textos da ferramenta, nunca dentro do DAX. Se o console não mostra um caractere do projeto, avisa | Medido no console 850 | designer-ui |
| Ordem dos nomes em pt-BR, qualquer que seja o Windows | A mesma comparação dá o mesmo texto em qualquer computador | dev-senior |

## Opções e códigos

| Opção | Sem ela |
|---|---|
| `pbiq comparar <antes> <depois>` | |
| `--detalhes` | só nomes e o que mudou |
| `--falhar-se-mudar-numeros` | não reprova |
| `--falhar-se-quebrar-visuais` | não reprova |
| `--ajuda` | |

| Código | Significado |
|---|---|
| 0 | Comparou, com ou sem mudanças, e passou no que foi pedido |
| 1 | Reprovou num limite pedido |
| 2 | Não leu um dos projetos, ou não pôde comparar o que a opção de falha verifica |
| 64 | Opção errada, falta um lado ou é o mesmo projeto |
| 70 | Erro inesperado |

Exemplo, com dados inventados:

```
PbiQuality 2.2.2, comparação lida dos arquivos dos projetos
Antes:  C:\git\main\Vendas.pbip
Depois: C:\git\ajuste\Vendas.pbip

NÃO COMPARADO
  Erros das medidas e tipo de dados das colunas calculadas: só o Power BI Desktop mostra.

4 mudanças: 1 pode mudar números, 1 pode quebrar visuais

PODE MUDAR NÚMEROS (1)
  Medida alterada: Receita, em Vendas
    Expressão

PODE QUEBRAR VISUAIS (1)
  Coluna removida: Canal, em Vendas
    Visuais que ainda pedem este campo: Resumo > Por canal (Cartão).

ESTRUTURA (1)
  Página nova: Metas

NOMES, TEXTOS E APARÊNCIA (1)
  Medida renomeada: Margem %, em Vendas
    Antes se chamava Margem

Veja os valores de antes e depois com --detalhes.
```

Com `--detalhes`, o valor de antes inteiro e, abaixo, o de depois; nunca lado a lado.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | O mesmo projeto em outra pasta, com outro nome ou com CRLF e LF trocados dá "Nada mudou" e código 0 | teste e cópias de teste | ok |
| CA2 | As mesmas mudanças, grupos e textos da página Versões para os mesmos arquivos; os textos da janela não mudaram | teste | ok |
| CA3 | Trocar os lados troca "nova" por "removida" | teste | ok |
| CA4 | Medida só formatada ou renomeada não reprova em `--falhar-se-mudar-numeros` | teste | ok |
| CA5 | Cada opção de falha: um caso que reprova (1), um que passa (0) e um que não pôde verificar (2). Inclui a medida usada por outra medida e por um visual | teste | ok |
| CA6 | Lado que não existe, `.pbix`, modelo publicado, arquivo TMDL com erro, só o modelo num lado ou nos dois, projetos sem nada em comum: mensagem própria, que diz se o problema é no Antes ou no Depois | teste | ok |
| CA7 | Um texto marcado numa consulta e um valor de filtro não aparecem, nem com `--detalhes`; o DAX só aparece com ela | teste | ok |
| CA8 | Nada é gravado nos projetos nem em `%LOCALAPPDATA%\PbiQuality`, inclusive a pasta das chaves | teste e comparação dos arquivos | ok (208 arquivos sem alteração) |
| CA9 | `pbiq <projeto>` dá a mesma saída e os mesmos códigos de antes; uma pasta chamada `comparar` ainda pode ser avaliada e comparada | teste | ok |
| CA10 | Falta um lado, sobra um caminho, o mesmo projeto duas vezes ou uma opção da avaliação (`--html`): 64, com o motivo | teste | ok |
| CA11 | No PowerShell 5.1, na tela e com a saída guardada numa variável, acentos e sinais aparecem certos | captura e teste | ok com a saída guardada, nas páginas 850, 1252 e 65001, e na tela do Windows PowerShell |
| CA12 | A receita do git no README funciona como está escrita, inclusive a limpeza | repositório temporário | ok |
| CA13 | 1.500 colunas em menos de 5 s, com o `pbiq.exe` do pacote | medida | ok: 2,5 s com o `pbiq.exe` do pacote (1.523 colunas) |

## Riscos

- **Os textos da janela mudarem sem querer** ao ir para a classe comum: o teste da T0 vem antes.
- **"Pode mudar números" não é prova:** dados atualizados também mudam números. O README diz.
- **Projeto sendo salvo pelo Desktop na mesma hora** pode ser lido pela metade. O README pede para salvar antes.
- **DAX em registros compartilhados:** só com `--detalhes`, com aviso na ajuda.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Tudo nesta sessão (esteira): cada tarefa é pequena.

| Id | Tarefa | Arquivos / área | Depende de | Modo | Etapa | Commit |
|---|---|---|---|---|---|---|
| T0 | Travar com testes os textos da comparação da janela | `tests/…/App` | — | esteira | Integrada | sim |
| T1 | Textos da comparação numa classe comum; a janela passa a usá-la | `Analysis/Versions/DifferenceTexts.cs`, `DifferenceItem`, `VersionComparisonViewModel`, `Display` | T0 | esteira | Integrada | sim |
| T2 | Ler um projeto para comparar, com chave temporária | `ReportLayout/VersionContent`, `Cli/ProjectReader.cs`, `VersionReader` | — | esteira | Integrada | sim |
| T3 | O comando: opções, saída, códigos e ajuda | `Cli/CompareOptions.cs`, `Cli/CompareCommand.cs`, `Command.cs`, `CommandOptions.cs`, `tests/…/Cli` | T1, T2 | esteira | Integrada | sim |
| T4 | Documentos, receita do git, versão 2.2.2, pacote e validação | `README`, `CHANGELOG`, `CLAUDE.md`, `tools/package.ps1` (LEIA-ME), `Directory.Build.props` | T3 | esteira | Integrada | sim |

### Critérios de aceite por tarefa

- **T0**: cobre todos os tipos de objeto e de mudança, os quatro grupos, singular e plural e mais de dez lugares de uso.
- **T1**: os testes da T0 passam sem nenhuma alteração (CA2).
- **T2**: CA1 e CA8; os dois lados usam a mesma chave.
- **T3**: CA3 a CA7, CA9 a CA11.
- **T4**: CA12, CA13 e todos os critérios no conjunto.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T3 | dev-senior | BLOQUEANTE | `--falhar-se-quebrar-visuais` passava com: medida do relatório removida, visual novo ou alterado que pede campo inexistente, nível de hierarquia removido, cor por regra e data automática desligada | Corrigido no comparador (vale para a janela), com teste para cada caso. A data automática dá 2, porque a leitura do relatório não guarda se o visual mostra a data ou o ano dela |
| D2 | T3 | dev-senior | BLOQUEANTE | `--falhar-se-mudar-numeros` passava com: coluna de origem trocada, dados que não vêm do Power Query, precedência, opções de relacionamento, cálculo no visual e soma trocada por média | Corrigido. Trocar o campo do visual continua em Estrutura: é visível e está dito na ajuda. Cálculo no visual: feito pelo formato documentado, ainda não visto num arquivo real |
| D3 | T3 | qa-tester | IMPORTANTE | Consulta ou parâmetro removido que outra consulta ainda usa passava como estrutura | Corrigido: "Ainda usada em: consulta …", em "Pode mudar números" |
| D4 | T4 | designer-ui | BLOQUEANTE | A receita do git supunha o `pbiq.exe` dentro do repositório | Corrigido e testado |
| D5 | T3 | designer-ui, qa-tester | IMPORTANTE a MENOR | Textos: motivo da reprovação, "tipo do que é calculado", "esta janela", caminho digitado no erro, lado do relatório danificado, alinhamento da ajuda | Corrigido |
| D6 | T2 | dev-senior | IMPORTANTE | Testes de CRLF com textos de várias linhas e de que a pasta das chaves não muda | Feito |
| D7 | T2 | qa-tester | MENOR | Página sem `page.json` aparecia como removida, sem aviso | Corrigido na comparação. O `pbiq <projeto>` lê como antes |
| D8 | T3 | esta sessão | conhecida | Projeto com funções DAX do usuário não é lido (a biblioteca TOM 19.84.1 não as conhece): dá 2, com uma mensagem que diz isso. Na avaliação também não lê | Pendente: depende de uma versão nova da biblioteca |
| D9 | T1 | esta sessão | MENOR | Na página Versões, o que uma versão guardada não tem (consultas usadas, coluna de origem, níveis, cálculos no visual) fica sem comparar | Aceito: guardar mais muda o formato das versões |
| D10 | T3 | dev-senior (rodada 2) | IMPORTANTE | Ainda passavam: tabela removida ou consulta renomeada que outra consulta cita pelo nome antigo; medida do relatório que perdeu o que usa; soma trocada por média junto com outro campo novo | Corrigido, com testes |
| D11 | T1, T2 | dev-senior (rodada 2) | IMPORTANTE | Possíveis alarmes falsos: espaços na consulta da atualização incremental, campos guardados no visual fora da formatação, nível já inexistente numa versão guardada, medida guardada como coluna no visual | Corrigido. Testes: o modelo aberto e os arquivos dele não têm diferença; uma versão guardada e o arquivo igual a ela também não |
| D12 | T2 | dev-senior (rodada 2) | MENOR | Trocar o servidor de uma fonte de dados antiga, mantendo o nome, passava | Corrigido: entra só na impressão, sem usuário nem senha |
| D13 | T3 | qa-tester (rodada 1) | MENOR | Consulta renomeada com quem a usa atualizado conta como "Pode mudar números" | Aceito: as etapas são comparadas por impressões, que não dizem o que mudou. Erra para o lado seguro |
| D14 | T1 | dev-senior (rodada 3) | IMPORTANTE | Coluna trocada por medida de mesmo nome passava em `--falhar-se-quebrar-visuais`, e uma medida do modelo recriada no relatório escondia a fórmula que quebrou | Corrigido, com testes |

## Validação com a 2.2.2 instalada (29/12/2026)

| Passo | Resultado |
|---|---|
| Atualizar da 2.2.1 | sem pedir administrador; o programa instalado é igual ao do pacote (SHA-256) |
| Abrir pelo botão do Power BI num projeto PBIP de teste | versão 2.2.2, modelo lido, nota 88 como antes |
| Página Versões: guardar e comparar com o relatório atual, sem mudar nada | não acusa mudança sem salvar; "Nada mudou entre as duas versões" |
| `pbiq comparar --detalhes` do pacote, na tela do Windows PowerShell | acentos certos |

## Pendências

- Cálculo feito no visual: visto só em arquivos montados para os testes.
- Funções DAX criadas pelo usuário (D8): esperam uma versão da biblioteca da Microsoft que as leia.
