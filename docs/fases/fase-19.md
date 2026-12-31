# Fase 19: Claude automático, comparação no código e instalador direto (3.1.0)

## Status

- **Etapa da fase:** Desenvolvimento. O usuário aprovou o quadro e os textos das regras em 31/12/2026
- **Em andamento agora:** T4 (pull request) e T7
- **Próximo passo:** T7: pacote e validação com o usuário

## Objetivo

Usar a ferramenta com menos passos: instalar abrindo um arquivo, ter o Claude ligado sem pedir a cada janela, e ver no código o que mudou entre duas versões
quaisquer, em vermelho e verde, como no GitHub.

## Os pedidos do usuário (31/12/2026, ao usar a 3.0.0)

1. O Claude numa página própria do menu, e não dentro de Configurações.
2. O Claude ligado sozinho, sem ativar à mão.
3. Instalar com um executável só: baixar, abrir e pronto.
4. Em Versões, trocar de conta do GitHub termina numa página em branco do navegador. Corrigir, também na primeira entrada.
5. Escolher quais versões comparar, e não só com a atual.
6. Trocar a comparação simplificada por uma no código, com vermelho e verde onde mudou.

## Escopo

**Dentro (3.1.0):** os seis pedidos.

**Fora (e por quê):**
- **Instalar a extensão dentro do aplicativo do Claude sozinho:** o Windows não associa o arquivo `.mcpb` a nenhum programa (visto em 31/12/2026, Claude 20.12914), e
  a outra saída seria mudar a configuração de outro programa. Continua sendo feito uma vez, à mão, com o passo a passo na página nova.
- **Tirar o aviso azul do Windows ("O Windows protegeu o seu computador"):** aparece porque o programa não é assinado, e um certificado é pago. O texto da página de
  download explica.
- **Código no HTML, no `pbiq` ou para o Claude:** a exceção é só da janela.
- **Mesclar, reverter um trecho, editar ou copiar pelo código:** a tela só mostra.
- **Código lado a lado, em duas colunas:** em 960 px sobrariam menos de 30 letras por lado. É uma coluna só, com `−` e `+`, como a vista normal do GitHub.
- **Abrir em linhas o JSON que vem dentro de um texto** (`report.json` antigo): a linha aparece como está, com o trecho em volta da mudança.

## O que já foi conferido (31/12/2026)

| Pergunta | Resposta |
|---|---|
| Por que a página fica em branco? | Defeito do programa de entrada do git (Git Credential Manager 3.1.0), reproduzido com um servidor inventado: ele responde 200 com a página "Authentication Succeeded" e fecha a escuta logo em seguida. O navegador recebe `ERR_CONNECTION_RESET` antes do texto e mostra o branco. É uma corrida: com o `curl`, a mesma página chegou inteira |
| A entrada falha? | Não, pelo código dele. A resposta do GitHub já foi lida quando a conexão é cortada. Só a página se perde |
| Dá para trocar essa página ou esperar por ela? | Não achamos opção para isso no programa. Ler o código dele de novo na T1, se sair uma versão nova |
| Já dá para comparar duas versões guardadas? | Sim, desde a 2.1.0, mas a escolha fica no fim do detalhe da versão, abaixo de "Comparar com o relatório atual". O usuário não achou: é defeito de tela |
| De onde vem o código? | Da cópia dos arquivos (`ProjectArchive`), nas versões de projeto PBIP guardadas com cópia, e dos arquivos salvos, no relatório atual. Um `.pbix` não tem arquivos de texto, e uma versão sem cópia só tem o retrato |
| O executável já é um só? | Sim: o `PbiQuality.exe` traz a ponte e a extensão do Claude e se instala. Faltam um lugar para baixar e instalar sem perguntar |
| Salvar sem mudar nada altera arquivos? | Quase nada (medido na T0 da fase 17): só `localSettings.json`, que não entra na comparação, e `activePageName`, ao trocar de página |
| O Claude vê as outras janelas? | Sim: quando ele pede a lista, todas as janelas ligadas respondem com o nome do relatório (`Relay.ListAsync`). Com tudo ligado sozinho, isso inclui os de outros clientes |
| Dá para saber onde a senha está no texto? | Hoje a ferramenta só diz em que etapa. O leitor não perde nenhum caractere, então a posição exata pode ser calculada |
| O que vem do GitHub tem os mesmos arquivos que a cópia local? | Não: lá vão só os de uma lista fechada (`PackageRules.IsAllowed`). Comparar sem o mesmo filtro mostraria "removidos" que não foram |

**Provas da T0 (31/12/2026)**, num protótipo fora do repositório, com um modelo inventado gravado pela biblioteca da Microsoft (TMDL e `model.bim`):

- **Posição:** o trecho cru do arquivo, com o recuo, vai direto ao leitor e volta igual, sem perder um caractere. Só a consulta quebrada de propósito não foi lida.
- **TMDL:** a consulta vem na mesma linha, em bloco ou entre cercas ```` ``` ````. O recuo do bloco muda (`source` tem dois a mais, `sourceExpression` tem um): vale o da primeira linha. Um
  texto dentro da consulta pode ter ```` ``` ```` sem ser o fim. Descrição (`///`) e anotação podem ter várias linhas.
- **`model.bim`:** uma consulta de uma linha é um texto; de várias, um vetor de textos, às vezes com `\r` no fim de cada um.
- **Tempo:** consulta de 5 MB, 0,6 s para ler e 0,1 s para procurar senhas; 2.000 arquivos, 0,15 s para achar os que mudaram e 0,7 s para ler tudo; 100 mil linhas com 2.000 mudadas, menos de 0,1 s.
- **Limites:** até 2.000 linhas diferentes por arquivo (15 MB de memória; com 5.000 são 95 MB): acima, um bloco só, com aviso. Arquivo de mais de 10 MB diz que mudou, sem mostrar. O CA10 fica como está.
- **Não provado:** arquivos gravados pelo próprio Desktop, que podem ter outro jeito; entram nos testes da T3a.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| O Claude é autorizado **uma vez neste computador**, depois de ler o que vai; daí em diante cada janela liga sozinha | Pedido do usuário; mantém uma decisão informada | usuário, em 31/12/2026 |
| O código mostra **tudo, com as senhas escondidas** | "Assim como mostra no GitHub" | usuário, em 31/12/2026 |
| Abrir o `.exe` baixado **já instala** | Pedido do usuário | usuário, em 31/12/2026 |
| A 3.0.0 fecha com a tag, e isto é a 3.1.0. O Claude no Power Query passa para a 3.2.0, e nas páginas para a 3.3.0 | Marca o que já funciona | usuário, em 31/12/2026 |

**Claude**

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| A pergunta diz o alcance: "Deixar o Claude ler os relatórios que você abrir?", para todos os relatórios desta conta do Windows, também os de outros clientes; com vários abertos, ele vê o nome de todos | A pergunta de hoje cita um arquivo só, e a autorização vale para todos | analytics-engineer e designer-ui |
| Outro relatório na mesma janela: a ligação cai, volta depois da leitura, e o aviso troca de nome. As leituras ficam separadas por relatório | Hoje, outro modelo desliga o Claude | os três |
| Três jeitos de desligar: **nesta janela** (vale até fechá-la, também depois de "Ler de novo"), **neste relatório** (guardado) e **parar de ligar sozinho** | Sem o segundo, o relatório de um cliente que não permite voltaria a ligar todo dia | analytics-engineer; ⛳ é um acréscimo ao pedido |
| Parar de ligar sozinho desliga na hora todas as janelas: cada uma confere a autorização antes de responder | Quem revoga espera que pare tudo | analytics-engineer; o designer-ui preferia avisar das já abertas |
| A lista do que vai tem um número. Ele sobe se algo entra ou se amplia em "vai", ou sai de "nunca vai"; corrigir um texto não conta. Um teste quebra quando a lista muda sem essa escolha | Senão a pessoa teria autorizado uma coisa e estaria enviando outra | dev-senior |
| Autorização ausente, estragada ou de uma versão mais nova conta como não autorizado. Remover a ferramenta sempre a apaga, mesmo guardando os dados | Reinstalar não pode religar sozinho | dev-senior |
| Um item só no menu, **Claude**, sempre à vista, no fim de Ações, com duas vistas: **Propostas** e **Conexão**. Abre em Propostas quando há alguma | A conexão não tira altura das propostas | designer-ui |
| Rodapé em qualquer página: "O Claude pode ler este relatório", que abre Conexão. "Retrato do modelo salvo." e "Abrir pasta" saem do rodapé | Ligado sem clique tem de ser visível, e não cabe tudo em 960 px. Configurações já abre a pasta dos retratos | designer-ui |

**GitHub e versões**

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Antes de entrar, o texto avisa que a página do navegador pode ficar em branco. No fim, a janela pede para vir à frente, ou pisca na barra de tarefas, e diz a conta | O Windows costuma recusar uma janela que passa à frente do navegador: não dá para prometer | dev-senior |
| **Antes** e **Depois** acima da lista, já preenchidas com a versão legível mais nova e o relatório atual. A ordem escolhida é respeitada; se Depois é mais antiga, a tela diz e oferece **Inverter** | "O que perco se voltar?" é uma pergunta real | analytics-engineer; os outros dois preferiam trocar sozinho |
| As que não dão para comparar são ditas abaixo das escolhas: só no GitHub, ou não puderam ser lidas | Senão parecem ter sumido | designer-ui |

**Código**

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| A comparação ganha duas vistas, **Código**, que abre primeiro, e **Resumo** (a de hoje) | O pedido foi trocar a simplificada; o resumo continua útil para ver o que pode mudar números | usuário; a ordem é proposta |
| Vermelho e verde vêm sempre com `−` e `+` e o número da linha | Quem não distingue as cores, e o Narrador | regra já usada em `DaxLines` |
| Entram os arquivos que a ferramenta aceita enviar ao GitHub, com o mesmo filtro nos dois lados. Os outros aparecem só contados, com o motivo | Nos outros (`DAXQueries`, `TMDLScripts`, `.pbi`) ninguém procura senhas | dev-senior e analytics-engineer |
| A senha é escondida **antes** de o texto sair do `PowerQuery`, e cada trecho leva uma impressão temporária, só em memória. Se só a senha mudou, a linha aparece em `−` e `+` com "a senha desta linha mudou" | Escondida, ela pareceria igual | dev-senior |
| De uma fonte de dados antiga, tudo é escondido. Consulta que não pôde ser lida vira aviso; arquivo que não pôde ser separado em partes não é mostrado | Na dúvida, não mostra | dev-senior |
| Conferência final: o modelo já escondido é lido de novo, e se ainda houver uma senha reconhecida, nenhum arquivo dele aparece | Pega um erro nosso de posição | dev-senior |
| Arquivos em grupos (modelo e medidas, consultas, páginas e visuais, outros), com o nome da página no lugar do código dela. O que só mudou no fim das linhas ou na página ativa vai num grupo final, recolhido e contado | Nada é escondido sem dizer | analytics-engineer |
| Quando falta a cópia em **qualquer** dos dois lados, ou é `.pbix`, a vista mostra só o DAX, tirado do retrato, e diz por quê | Melhor que uma tela vazia | proposta |

**Instalar**

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Instala sozinho na primeira vez, ao atualizar e quando o programa instalado está estragado. Desde o começo a tela explica que o Windows vai pedir permissão em nome do **Windows PowerShell**, com tempo de ler | Só a tela que deixa de existir dizia isso | designer-ui e analytics-engineer |
| O botão do Power BI que é de outra conta do Windows não é tomado: o programa instala, e o fim pergunta "Usar o botão nesta conta" ou "Deixar como está" | Tomar o botão quebra o da outra conta | analytics-engineer; os outros dois perguntavam antes de instalar |
| Continuam com a tela de hoje, sem instalar: mesma versão, versão mais nova instalada, aberto como administrador e PbiQuality aberto | Já estão certos | os três |
| "Usar sem instalar" sai da primeira tela e fica só quando a instalação falha | Consequência de já instalar | ⛳ é um efeito do pedido |
| Dois instaladores abertos ao mesmo tempo: o segundo diz que já está instalando | Hoje não há trava, e um pode desfazer a cópia do outro | dev-senior |

## Regras aprovadas (31/12/2026)

**Regra 1, exceção para o Claude.** Sai "Vem desligada, vale só para a janela em que o usuário ligou, depois de ler o que vai, e acaba ao fechá-la." Entra:

> Vem desligada. O usuário autoriza uma vez nesta conta do Windows, depois de ler o que vai e que vale para todos os relatórios que abrir; daí em diante cada janela
> liga sozinha, com o aviso em qualquer página. Dá para desligar só naquela janela, sempre naquele relatório, ou de vez, e desligar de vez vale na hora para todas as
> janelas. Se a lista do que vai aumentar, a autorização é pedida de novo. Remover a ferramenta apaga a autorização.

O resto da exceção não muda: o que nunca vai continua igual, e o Claude só lê e propõe.

**Arquitetura, "O texto das consultas do Power Query não sai da leitura", terceira exceção:**

> **Terceira exceção (3.1.0):** a comparação em código mostra, só na janela, os arquivos de texto das duas versões de um projeto que a ferramenta aceita enviar ao
> GitHub, com o texto das consultas. As senhas que ela reconhece aparecem como `••••`. Fontes de dados antigas, e consultas e arquivos que não puderam ser conferidos,
> são trocados por um aviso. A App só leva o texto do `Files` ao `PowerQuery` e mostra o que ele devolve. Esse texto não vai para o HTML, o `pbiq`, o Claude, a área
> de transferência nem um arquivo.

**Mudam junto, na T0:** na tabela da arquitetura, `PowerQuery` passa a devolver também "o texto dos arquivos com as senhas escondidas", e `Files`, a "ler os arquivos de
texto das versões" (nenhuma dependência nova); em `revisor-pbi.md`, "Ligar não é guardado: acaba ao fechar" e as linhas do texto das consultas.

**Limite que fica:** só dá para esconder a senha que a ferramenta reconhece. Uma dentro de um SQL, ou montada com `&`, aparece na tela de quem já tem o arquivo.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Sem autorização nesta conta do Windows, não existe pipe e o Claude não lê nada. A autorização mostra as duas listas e diz que vale para todos os relatórios que a pessoa abrir. Enter não autoriza | teste e tela | pendente |
| CA2 | Autorizado, cada relatório lido liga sozinho, menos onde foi desligado. O aviso aparece no rodapé de todas as páginas, também em 960x640. Outro relatório na mesma janela troca o aviso | teste e projeto de teste | pendente |
| CA3 | Desligar na janela vale até fechá-la, também depois de "Ler de novo" e de trocar de relatório, e não muda as outras. Desligar no relatório vale sempre para aquele arquivo. Parar de ligar sozinho vale em todas as janelas antes da próxima resposta. Lista maior pede autorização de novo, com os itens novos marcados. Autorização ilegível conta como não autorizado. Remover a ferramenta a apaga | teste | pendente |
| CA4 | "Claude" é um item do menu, com Propostas e Conexão; Configurações não tem mais o cartão. Em 960x640 todos os itens são alcançáveis, e em 1200x780 os títulos dos grupos continuam à vista, nos dois temas | captura | pendente |
| CA5 | Ao terminar a entrada no GitHub, na primeira vez e ao trocar de conta, a janela pede para vir à frente (ou pisca) e a página já mostra a conta. Cancelar e falhar também dizem o que houve. O texto antes avisa da página em branco | teste e uso real | pendente |
| CA6 | Antes e Depois ficam acima da lista, já preenchidas, e comparam quaisquer duas versões legíveis, ou uma com o relatório atual, na ordem escolhida. A mesma dos dois lados não é aceita, e a tela diz por quê. As que não dão para comparar aparecem com o motivo | teste e tela | pendente |
| CA7 | O código mostra os arquivos novos, alterados e removidos, numa coluna, com `−` e `+`, número da linha e cor; o que não mudou fica recolhido. Todo arquivo deixado de fora ou recolhido é contado e dito. Resumo e Código falam das mesmas duas versões; se o relatório foi salvo no meio, a tela pede para comparar de novo. O Narrador diz número, tipo e texto da linha, e F8 vai à próxima mudança | teste e captura | pendente |
| CA8 | Uma senha plantada em consulta, valor e opções de parâmetro, comentário, nome de etapa, descrição, anotação, atualização incremental e fonte antiga, em TMDL e em `model.bim`, também com duas no mesmo texto, não aparece na vista Código. Só a senha mudou: a linha diz isso. Consulta que não pôde ser lida vira aviso | teste com marcas plantadas | pendente |
| CA9 | O texto das consultas não aparece no HTML, no `pbiq`, no que o Claude recebe, na área de transferência, num erro nem em arquivo novo, também temporário | teste com marcas plantadas | pendente |
| CA10 | Um projeto grande (2.000 arquivos, um de 5 MB) abre a vista Código sem a janela parar mais de 0,2 s, com os primeiros arquivos em até 5 s, e cancelar responde em até 1 s. Acima do limite, o arquivo diz que mudou e que é grande demais. A T0 confere os números | teste e projeto de teste | pendente |
| CA11 | Abrir o `.exe` baixado instala sem clique na ferramenta, na primeira vez ou ao atualizar, com o andamento e o fim na tela, e diz antes que o Windows vai pedir permissão em nome do Windows PowerShell. Mesma versão, mais nova instalada, administrador e PbiQuality aberto mostram a tela de hoje. Uma versão mais nova nunca é trocada, e o botão de outra conta não é tomado sem um clique. Sem a permissão, o programa fica instalado e abre. Dois ao mesmo tempo não estragam a instalação. O programa instalado, e o aberto pelo Power BI, abre a análise | teste e uso real | pendente |
| CA12 | A página de download tem um arquivo para instalar, com o nome claro, e diz o que o Windows vai perguntar | leitura | pendente |

## Riscos

- **Enviar o que não devia, sem perceber.** Ligado sozinho, o relatório de um cliente pode ser lido porque o Claude perguntou de outro. O alcance dito na pergunta, o
  aviso à vista, o que foi lido e o desligar por relatório são a defesa. A lista do que nunca vai não muda.
- **Dois arquivos com o mesmo nome.** Se o Desktop começou com um arquivo e depois abriu pelo menu outro de mesmo nome, em outra pasta, a ferramenta não sabe a diferença e toma o
  segundo pelo primeiro. Se só o segundo estava desligado sempre, o Claude liga nele. O aviso do rodapé continua à vista.
- **Remover e instalar em seguida.** Ao remover pelo programa instalado, a pasta dele é apagada ao fechar a janela, já sem a trava: instalar de novo no segundo seguinte pode perder a cópia (já era
  assim). E se outra conta registrar o botão entre a leitura e a permissão, ele é trocado sem perguntar.
- **Senha na tela.** Ver "Limite que fica". Na dúvida, o trecho é trocado por um aviso.
- **Instalar sem querer.** Um duplo clique passa a instalar. Só pede administrador quando precisa, nunca troca uma versão mais nova e pode ser removido por Configurações.
- **Trazer a janela para a frente.** O Windows pode só piscar o botão na barra de tarefas. O texto precisa bastar.
- **Formatos que só vimos por documento.** `model.bim` com a consulta em várias linhas e os jeitos de o Desktop escrever um bloco em TMDL: a T0 confere em arquivos de teste.

## Limites das senhas (T3a)

A procura cobre as formas conhecidas; não achar não garante que não haja. Continuam à vista na comparação em código:

- `#table({"Password"}, {{"…"}})`, com as colunas separadas dos valores; `Password=` numa linha de descrição e o valor na seguinte; senha que começa com `&`, ou com espaço num endereço.
- `[Senha] = "…"` em DAX, que é valor de dado; `VAR SenhaBanco = "…"` e outros nomes compostos em DAX.
- Em SQL, uma conexão num comentário no meio do comando e `exec p @pwd='…'`.
- Uma senha curta, de palavra comum ou igual ao nome de uma tabela, quando repetida longe de onde é reconhecida.

A PQ001 e o bloqueio do envio aceitam como marcador, e não acusam: `@Admin2024`, `@senha2024`, `:Senha123`, `$minhasenhaforte` e `$(abc)`. Acusam à toa `{{senha}}`, `{SenhaBanco}`,
`minha senha` e parâmetros como `NextPageToken`. A PQ001 está na revisão 3: não é comparada com leituras anteriores quando há senha hoje. Escondido a mais: `Senha: 001` num
título, `annotation SenhasAtendidas`, e o arquivo TMDL inteiro quando há uma palavra desconhecida logo depois de uma consulta.

## Quadro de tarefas

| Id | Tarefa | Arquivos / área | Depende de | Modo | Tam. | Sessão / branch | Etapa | Pull request |
|---|---|---|---|---|---|---|---|---|
| T0 | Regras novas no papel, e provas: esconder senhas em TMDL e `model.bim`, tempo e limites num projeto grande | este arquivo, `CLAUDE.md`, `revisor-pbi.md`; protótipo fora do repositório | ⛳ quadro | esteira; sem merge automático, ⛳ o usuário vê o diff | P | `fase-19/t0-regras` | Integrada em 31/12/2026 | [31](https://github.com/yuricassu/PbiQuality/pull/31) |
| T1 | Fim da entrada no GitHub | `ConnectViewModel`, `VersionServices`, `App.xaml.cs`, classe nova em `Views` | ⛳ quadro | esteira: pequena | P | `fase-19/t1-entrada-github` | Integrada em 31/12/2026 | [32](https://github.com/yuricassu/PbiQuality/pull/32) |
| T2 | Escolher as duas versões | `VersionsViewModel`, `VersionPickerViewModel` novo, `VersionsPage.xaml` | T1 | esteira: mesma página da T4 | M | `fase-19/t2-escolher-versoes` | Integrada em 31/12/2026 | [33](https://github.com/yuricassu/PbiQuality/pull/33) |
| T3a | Esconder as senhas | `PowerQuery/`, `ArchitectureTests` | T0 | sessão | G | t3a-senhas | Integração | neste |
| T3b | Ler os arquivos dos dois lados e comparar linhas | `Analysis/Versions/LineDiff` novo, `Files/Versions/` | ⛳ quadro | esteira: o cartão da sessão não foi aberto | M | `fase-19/t3b-linhas` | Integrada em 31/12/2026 | [36](https://github.com/yuricassu/PbiQuality/pull/36) |
| T4 | Vista Código | `CodeReader` e `CodeViewModel` novos, `VersionComparisonViewModel`, `VersionsPage.xaml` | T2, T3a, T3b | esteira: junta as três | G | `fase-19/t4-vista-codigo` | Integração | neste |
| T5 | Página Claude, autorização guardada, desligar por relatório e ligar sozinho | `ClaudeViewModel`, `ClaudeLink`, `ClaudeCard`, `Assist`, `Files` (classe nova), `WindowAnswer`, `MainViewModel`, `MainWindow`, `SettingsPage`, `ProposalsPage`, `App.xaml.cs` | T0, T1 | esteira: arquivos de uso comum | G | `fase-19/t5-pagina-claude` | Integrada em 31/12/2026 | [34](https://github.com/yuricassu/PbiQuality/pull/34) |
| T6 | Instalar ao abrir, trava, e apagar a autorização ao remover | `Installing/`, `InstallViewModel`, `InstallWindow` | ⛳ quadro | sessão | M | t6-instalar | Integração | [35](https://github.com/yuricassu/PbiQuality/pull/35) |
| T7 | Textos, documentos, pacote, página de download, 3.1.0 e validação | `README.md`, `CHANGELOG.md`, `package.ps1`, skills | todas | esteira | M | | Pendente | |

**Ordem, no máximo três ao mesmo tempo:** T0, T1 e T6; depois T2, T3a e T3b; depois T5 e T4. A T5 e a T6 combinam só os nomes das pastas em `%LOCALAPPDATA%\PbiQuality`:
`claude` (a autorização, sempre apagada ao remover) e `claude-blocked` (os relatórios em que o Claude não liga, apagados só com "Apagar também os meus dados").

⛳ Ainda do usuário: o diff da T0; instalar; gravar no modelo dele; publicar a página de download (release) no GitHub; a tag `v3.1.0`.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | dev-senior | IMPORTANTE | Com uma pergunta aberta sobre a janela, o fim da entrada tirava o teclado dela | Corrigido: a pergunta é que vem à frente |
| D2 | T1 | designer-ui, qa-tester | IMPORTANTE | O aviso da página em branco só aparecia com o navegador já por cima | Corrigido: está no cartão, antes do clique |
| D3 | T1 | designer-ui | IMPORTANTE | Na volta, o Narrador podia não dizer a conta | Corrigido no botão que recebe o foco; falta ouvir |
| D4 | T1 | dev-senior, qa-tester | MENOR | A janela era chamada com outra página à vista, ou depois de abrir outro arquivo | Corrigido: abre Versões, ou não chama |
| D5 | T1 | qa-tester | MENOR | Com várias contas, "Entrada não concluída" dizia que a conta entrou (anterior à T1) | Corrigido: "Confira a conta" |
| D6 | T2 | dev-senior, qa-tester | IMPORTANTE | Excluir uma de duas versões deixava Antes em branco e a comparação travada, sem dizer por quê | Corrigido: volta à versão mais nova e ao relatório atual |
| D7 | T2 | designer-ui, qa-tester | IMPORTANTE | Sem nenhuma versão legível, sumia o motivo | Corrigido |
| D8 | T2 | designer-ui | IMPORTANTE | Dois botões principais à vista, e a linha das escolhas fora do alinhamento em janela larga | Corrigido |
| D9 | T2 | dev-senior | MENOR | O resultado não dizia que a ordem estava invertida; falhar ou cancelar deixava o teclado sem lugar | Corrigido |
| D10 | T2 | qa-tester | MENOR | Duas versões do mesmo minuto e comentário: os segundos aparecem nas escolhas, mas não na lista nem na pergunta de excluir | Pendente: raro, e só a linha selecionada é excluída |
| D11 | T5 | qa-tester | IMPORTANTE | Ao escolher outro modelo, ou sem o Power BI aberto, o Claude continuava lendo o relatório de antes, sem aviso (já era assim na 3.0.0) | Corrigido: sem relatório na tela, desliga |
| D12 | T5 | qa-tester, dev-senior | IMPORTANTE | Sem o nome do arquivo, ligava mesmo havendo relatórios desligados sempre; e "Ler de novo" dava a outro arquivo o nome do anterior | Corrigido: sem o nome, basta haver um desligado para não ligar |
| D13 | T5 | dev-senior, qa-tester | IMPORTANTE | Depois de "Salvar como", a conferência antes de cada resposta era do arquivo de quando ligou | Corrigido: confere o de agora |
| D14 | T5 | dev-senior | IMPORTANTE | A cópia de um relatório desligado só pelo nome ligava sozinha | Corrigido |
| D15 | T5 | designer-ui | IMPORTANTE | "Desligar sempre", depois de desligar na janela, não mudava o texto; os três jeitos de desligar se confundiam; o estado não era o principal da tela; as vistas podiam ficar sem nome no Narrador | Corrigido: explicação ao lado de cada botão e estado no topo |
| D16 | T5 | todos | MENOR | Erro antigo junto com "Ligado", "Desligado neste relatório" sem ninguém desligar, foco perdido e leituras fora de lugar | Corrigido |
| D17 | T6 | dev-senior, qa-tester | IMPORTANTE | Com o botão do Power BI de outra conta do Windows, Enter o tomava | Corrigido, também quando o botão não pode ser lido |
| D18 | T6 | dev-senior, qa-tester | MENOR | Versão mais nova posta de lado por uma queda de energia era trocada; textos de falha diziam o que não era; a segunda janela não via a primeira durante a permissão | Corrigido |
| D19 | 2.3.0 e 3.0.0 | sessão da fase 18, na T3a | IMPORTANTE | Uma senha que começa com `@`, `$`, `:`, `?`, `<` ou `[` era tomada por marcador: a PQ001 não acusava e o envio ao GitHub não era bloqueado | Corrigido |
| D20 | T3b | dev-senior | IMPORTANTE | O código do relatório atual era lido de novo, e podia ser de outro momento que o do resumo | Corrigido: parte dos mesmos arquivos, e avisa se algo foi salvo |
| D21 | T3b | qa-tester, dev-senior | MENOR | Cópia alterada com nomes repetidos; modelo fora de `.SemanticModel` parecia removido; arquivo novo durante a leitura não era visto | Corrigido |
| D22 | T3a | qa-tester | IMPORTANTE | Três rodadas de ataque com 201 entradas: senhas em blocos TMDL, JSON dentro de texto, nomes compostos, SQL e comentários ainda apareciam | Corrigido; o que resta está em "Limites das senhas" |
| D23 | T3a | qa-tester | IMPORTANTE | A PQ001 acusava a chave de acesso de nota fiscal e marcadores comuns (`$(senha)`, `:1`, `<<senha>>`); a máscara escondia nomes de colunas do esquema linguístico | Corrigido |
| D24 | T3a | qa-tester | MENOR | Um texto feito para isso deixava a PQ001 lenta (18 s com 400 mil letras); a senha de um `OPENROWSET` não era procurada | Corrigido, com teste de tempo |
| D30 | T4 | qa-tester, dev-senior, designer-ui | IMPORTANTE | F8 não respondia logo depois de comparar, porque o foco fica em Voltar | Corrigido: vale na página toda |
| D31 | T4 | qa-tester, dev-senior | IMPORTANTE | "A senha desta linha mudou" sumia se outra linha entrasse acima, e aparecia quando só o servidor de uma fonte antiga mudava | Corrigido |
| D32 | T4 | dev-senior, designer-ui | IMPORTANTE | Só com mudanças sem efeito, a tela ficava vazia e o total de linhas as contava | Corrigido |
| D33 | T4 | dev-senior | IMPORTANTE | Andar entre as mudanças de um arquivo enorme era lento; fechar durante "Comparar de novo" reabria a comparação; sem a cópia, o DAX de tabela, coluna e função de segurança novas ou removidas não aparecia | Corrigido |
| D34 | T4 | designer-ui | IMPORTANTE | Em 960x640 a lista mostrava um arquivo e meio, e a dobra tinha a cor do que saiu | Corrigido |
| D35 | T4 | qa-tester | MENOR | Nome com aspas ou acento escapado, visuais iguais na lista, linha em que só mudaram os espaços, abrir 50 mil linhas de uma vez | Corrigido: abre de 1.000 em 1.000 |
| D36 | T4 | qa-tester, 2ª rodada | IMPORTANTE | Senha e recuo mudando juntos diziam "só mudaram os espaços"; numa fonte antiga, o aviso ainda falava em senha | Corrigido |

## Limites da vista Código (T4)

- Um arquivo que mudou de nome aparece como removido e novo.
- O CA10 conta a partir da abertura da vista (3,5 a 4,3 s com 2.047 arquivos, parada de até 0,11 s). Antes dela vem a comparação do resumo, que já existia: cerca de 10 s no teste, com paradas de até 0,26 s.
- Só a vista Código esconde senhas. No Resumo, no `pbiq comparar` e no HTML, um nome de tabela, página ou visual com senha aparece, e o DAX com senha num comentário vai ao Claude. Já era assim.

## Validação no modelo real

**Página Claude (T5), com o usuário, em cópias de teste:** Autorizar… e Enter cancela; autorizar com dois relatórios abertos e ver o aviso no rodapé das duas janelas; "Desligar sempre neste
relatório", fechar e abrir de novo por duplo clique e pelo menu do Desktop; "Parar de ligar sozinho" numa janela e perguntar ao Claude sobre a outra; fechar o Desktop com o Claude ligado e
perguntar de novo; repetir com o Narrador.

**Entrada no GitHub (T1), com o usuário:** primeira entrada e trocar de conta (a mesma e outra); com a janela minimizada, antes normal e antes maximizada; piscar para ao abrir a janela; fechar o
navegador e cancelar; tentar fechar o PbiQuality no meio e deixar a pergunta aberta; ouvir com o Narrador.

**Escolher versões (T2), com o usuário:** janela no tamanho mínimo e em 125%; lista aberta com um comentário longo; Voltar devolve o teclado ao Comparar; a roda do mouse não troca a escolha;
ouvir o Inverter com o Narrador.
