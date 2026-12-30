# Fase 17c: versões no GitHub (2.3.0)

## Status

- **Etapa da fase:** Concluída em 30/12/2026: instalada e vista pelo botão num projeto de teste. Quadro aprovado pelo usuário em 29/12/2026
- **Em andamento agora:** nada
- **Próximo passo:** ⛳ tag `v2.3.0`. Depois, com o usuário: Narrador, remoção de verdade e outro computador

Os dois textos de "Regras aprovadas" foram aprovados pelo usuário em 29/12/2026 e estão no `CLAUDE.md`.

## Objetivo

Enviar uma versão guardada do relatório para um repositório do GitHub que não seja público, e trazê-la em outro computador para comparar ou abrir.

## Escopo

**Dentro (2.3.0):**
- Conectar um repositório que o usuário criou no site, e desconectar. Vem desligado.
- Enviar **uma** versão por vez, de projeto PBIP e com a cópia dos arquivos.
- Listar o que está no GitHub e trazer uma versão para este computador. Depois disso, comparar, salvar uma cópia e excluir funcionam como hoje.

**Fora (e por quê):**
- `.pbix`: leva os dados das tabelas, e o GitHub recusa arquivos acima de 100 MB.
- Voltar a uma versão por cima do projeto: "Salvar uma cópia desta versão…" já atende sem gravar no projeto. Assim a regra 2 não muda.
- Achados ignorados para a equipe: não usam rede e valem sozinhos. Entrega separada (2.3.1), porque gravam um arquivo na pasta do projeto.
- Envio automático ou em lote, branches, mesclar, criar repositório, apagar no GitHub, outros servidores, envio pelo `pbiq`, relatório ligado a modelo publicado.
- Projeto que já está num repositório git: a ferramenta não oferece o envio e indica o `pbiq comparar`. Senão nasceriam dois históricos.

## Vale a pena? (divergência registrada)

O analytics-engineer recomenda **trocar a ordem**: esta é a fase de maior risco (o que vaza não volta) para o menor público, a pessoa que usa dois
computadores e não usa git. Quem já usa git ou o Git do Fabric não precisa dela, e uma equipe seria mal atendida, porque não há como mesclar. A fase 18
não depende desta: a versão local já cobre o "guardar antes de mudar".

O plano segue o roteiro porque o GitHub foi pedido pelo usuário, com uma trava: **a T0 é barata e pode encerrar a fase**.

## O que já foi provado (29/12/2026)

Git 2.56.1, repositórios descartáveis na pasta temporária. Pela rede, só consultas anônimas a endereços públicos.

| Pergunta | Resposta |
|---|---|
| Dá para saber se um repositório é público? | Sim: `git ls-remote` sem credencial responde (código 0). Num endereço que não existe, pede usuário (128). Sem rede, outro texto (128). Privado de verdade: falta provar |
| Os bytes chegam iguais, sem pasta de trabalho? | Sim, com CRLF, acentos e caminho de 418 caracteres, mesmo com um `.gitattributes` que manda trocar os finais de linha |
| `git archive` serve para ler? | Não: obedece ao `export-ignore` do repositório e esconde arquivos. Usar `ls-tree` e `cat-file` |
| Dois computadores enviam juntos? | O segundo envio é recusado, e nada é sobrescrito |

### T0, resultado (29/12/2026): dá para seguir

Protótipo descartável, sem console como a janela do PbiQuality, com o ambiente e a configuração do git limpos, contra um repositório privado de teste
só com dados inventados.

| Pergunta | Resposta |
|---|---|
| 1. Entrada com a configuração limpa | Sim. O git abre o **navegador**, que pode concluir sozinho, em 9 a 11 s, com a conta que já estava nele. Interromper no meio não deixa processo nem conta |
| 2. Conta sem ler a chave de acesso | Sim: `git credential-manager github list` dá só os nomes (com a saída redirecionada, pela saída de erros). Fixada a conta, ler e enviar funcionam; com outra conta fixada, dá erro em 0,5 s. Com `credential.namespace`, a conta do PbiQuality fica separada da do git do usuário, e sair dela não mexe na outra |
| 3. Respostas que se distinguem | Tabela abaixo |
| 4. `fast-import` e `cat-file` | 2.003 arquivos em 0,5 s e, pelo GitHub, 87 de 87, idênticos byte a byte. O git recusa nomes que o Windows não aceita. Se falha, grava um `fast_import_crash_*` com nomes de arquivos: apagar |
| 5. Interromper o envio | Em 0,7 e 1,5 s, o GitHub ficou na versão antiga. Em 2,5 s, **a versão chegou mesmo com o envio interrompido**: sempre conferir antes de dizer. Um segundo envio ao mesmo tempo foi recusado, sem sobrescrever |
| 6. Só a lista permitida | "Nada mudou" em 5 projetos de teste. O que foi e voltou pelo GitHub abriu no Desktop, com as 3 páginas, e continuou igual. `diagramLayout.json` (posição das tabelas no diagrama) entra na lista |
| 7. Proxy de empresa | Não há um aqui para testar: fica como limite |

| Situação | Sem conta | Com a conta |
|---|---|---|
| Público | código 0 | código 0 |
| Privado | 128, "could not read Username" | código 0; vazio não traz nenhuma linha |
| Inexistente, ou sem acesso | 128, "could not read Username" | 128, "Repository not found" |
| Sem rede | 128, "Could not resolve host" | igual |
| Proxy fora do ar | 128, "Failed to connect" | igual |

"Não é público" só quando as duas respostas são as da linha Privado. Qualquer outra bloqueia. `GIT_CONFIG_*` e um `git.exe` plantados não mudaram
nada, e `http://` é recusado.

**O que isso muda no plano:**
- A tela mostra a conta logo depois da entrada, com "Trocar de conta", porque o navegador escolhe sozinho. Como oferecer outra conta fica para a T2.
- Desconectar, e remover o programa apagando os dados, também tiram do Windows a credencial do PbiQuality.

Conferido no código:
- `ReportService.ModelOf` e `ReportFolder` aceitam qualquer caminho escrito no projeto, inclusive `\\servidor\pasta`. Um projeto trazido do GitHub
  poderia levar a ferramenta a ler fora dele.
- `ProjectArchive.IsLeftOut` diz o que fica **de fora**. Outros arquivos da pasta do modelo, como `TMDLScripts` e `DAXQueries`, vão na cópia sem que ninguém procure senhas neles.
- Fontes de dados antigas (`DataSources`) podem ter senha na conexão e não passam pela PQ001.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| Usar o `git.exe` instalado (Git for Windows) e a janela de entrada dele | Com uma biblioteca ou a API, a ferramenta teria a chave de acesso na mão | sessão, confirmado pelo dev-senior |
| Projeto novo `PbiQuality.GitHub`, o único que inicia o git. O `pbiq` não o usa | Um lugar só para revisar | dev-senior |
| Git pelo caminho completo, com ambiente e configuração limpos e só `https://github.com` | Um `git.exe` plantado, uma variável `GIT_*` ou um `insteadOf` desviaria o envio | dev-senior |
| Repositório de trabalho próprio, sem arquivos soltos, em `%LOCALAPPDATA%\PbiQuality\github`. Nunca o do usuário | Não mexe no git de ninguém; sem hooks nem filtros | todos |
| Os arquivos vão como texto comum, não como zip nem com as impressões | O GitHub mostra as diferenças, e a chave deste computador não sai daqui | sessão, dev-senior |
| Uma pasta por relatório, um commit por versão, sem tags. Aceita só repositório vazio, só com README/LICENSE/.gitignore, ou com o marcador `pbiquality.json` | Impede usar por engano um repositório que é de outra coisa | dev-senior. O analytics-engineer preferia um repositório por relatório |
| Autor do commit: `<conta>@users.noreply.github.com` | O e-mail da pessoa não vai para o histórico | dev-senior |
| Público **bloqueia**, e "não consegui conferir" também. Conferido de novo antes de cada envio | Um repositório pode virar público depois | todos |
| A tela diz "não é público, conferido agora", nunca "privado" | A conferência não distingue um repositório interno, que a empresa inteira vê | designer-ui, ajustado |
| Senha escrita, fonte de dados antiga ou consulta que não pôde ser lida bloqueiam, mesmo com a PQ001 ignorada | O que foi enviado não volta. O analytics-engineer liberaria a consulta ilegível com uma confirmação por consulta; fica para depois, se fizer falta | designer-ui, dev-senior |
| A procura é refeita nos mesmos bytes que serão enviados | A versão pode ser antiga e ter sido guardada com outra regra | analytics-engineer, dev-senior |
| Lista do que **pode** ir: `.pbip`, `.platform`, `definition.pbir`, `definition.pbism`, `definition/**`, `model.bim`, `diagramLayout.json`, `report.json`, `StaticResources/**` | O desconhecido fica de fora | analytics-engineer, dev-senior |
| O que vem do GitHub não é confiável: caminhos, tamanhos e referências são conferidos antes de qualquer leitura | Quem tem acesso ao repositório pode ter mudado os arquivos | dev-senior |
| Tudo na página Versões. Em Configurações, só ligar, ver a conta e desconectar | Sem página nova | designer-ui |
| Confirmação num cartão da página, não num diálogo; o foco começa em Cancelar | A lista de arquivos precisa rolar pelo teclado | designer-ui |
| Cancelado no fim do envio: conferir no GitHub antes de dizer se foi | O resultado é incerto | designer-ui, dev-senior |

## Telas

Lista única por data. A terceira linha de cada versão diz o estado em texto; o ícone só reforça: "Nota 88 · com cópia", "Nota 86 · enviada", "Só no GitHub · Ana Lima".

Confirmação do envio:

> **Enviar esta versão para o GitHub?**
> **Versão:** 29/12/2026 10:15, Antes de refazer margem
> **Repositório:** ana/vendas (não é público, conferido agora)
> **Conta:** ana-lima
> **Arquivos:** 88, 252 KB [lista]
>
> Vão o modelo, o texto das consultas, as páginas e o seu comentário. Os dados carregados não vão, mas estes vão:
> 2 tabelas digitadas em "Inserir dados", os valores escolhidos em filtros e 3 regras de segurança (podem ter e-mails).
> ⚠ 3 consultas mostram servidor ou pasta.
> Procuramos nas consultas as formas mais comuns de senha. Não achar não garante que não haja.
> Quem tem acesso ao repositório vê tudo isto, e o PbiQuality não apaga o que já foi enviado. Confira se a sua empresa permite.
>
> [Enviar para ana/vendas] [Cancelar]

| Estado | Texto |
|---|---|
| Sem Git | Falta o Git for Windows. Instale-o e clique em Verificar de novo. O resto da página funciona sem ele. |
| Não conectado | Envie versões para um repositório seu. Nada sai sem a sua confirmação. |
| Esperando a entrada | Continue no navegador, na página de entrada do GitHub. |
| Entrou | Conectado como ana-lima. [Trocar de conta] |
| Sem internet | Não foi possível falar com o GitHub. A versão continua neste computador. |
| Público | Este repositório é público. Nada foi enviado. Torne-o privado no GitHub ou use outro. |
| Não conferido | Não foi possível saber se o repositório é público. Nada foi enviado. |
| Sem permissão | A conta ana-lima não pode enviar para ana/vendas, ou ele não existe. Peça acesso ou troque a conta. |
| Alguém enviou antes | Outra pessoa enviou uma versão antes. Nada foi enviado. Atualize a lista e envie de novo; a dela continua lá. |
| Senha | 2 consultas têm senha ou chave escrita. Nada foi enviado. Tire-as no Power Query, salve e guarde outra versão. |
| Consulta não lida | Não conseguimos ler 1 consulta para procurar senhas. Nada foi enviado. |
| Versão sem cópia | Esta versão foi guardada sem os arquivos e não pode ser enviada. Guarde outra com a cópia. |
| `.pbix` | Só projetos (.pbip) podem ser enviados: o .pbix leva os dados das tabelas. |
| Projeto já no git | Este projeto já está num repositório git. Use o seu git para enviar e o `pbiq comparar` para comparar. |
| Resultado incerto | Não sabemos se o envio terminou. Atualize a lista para conferir. |

Textos que hoje prometem que nada sai do computador e precisam mudar: `README.md`, `SettingsPage.xaml`, `InstallScreens.cs`, `VersionsPage.xaml` e
`HtmlReportWriter.cs` (muda também os HTML de referência dos testes).

## Regras aprovadas (29/12/2026)

**Regra 1, texto novo** (ajustado com a T0: quem fala com o GitHub é o git e o gerenciador de credenciais dele, e a entrada é pelo navegador):

> **Nenhuma chamada de rede, com uma exceção (2.3.0):** o `PbiQuality.GitHub` pode iniciar o git instalado, com o gerenciador de credenciais dele, para falar só com o GitHub (`https://github.com`),
> no repositório que o usuário indicou, e só quando ele clica em conectar, atualizar a lista, enviar ou trazer. Vem desligada, e nada roda sozinho.
> Enviar exige mostrar conta, repositório e o que vai, e confirmar. O envio é bloqueado se o repositório é público ou não se sabe, se há senha ou fonte de
> dados antiga, se uma consulta não pôde ser lida, e para `.pbix`. A entrada é feita no navegador, pelo git, e a ferramenta nunca lê nem guarda senha ou token, nunca usa `push --force` e nunca toca
> num repositório do usuário. DAX Formatter online, telemetria e CDN continuam proibidos. O HTML é autocontido.

**Arquitetura, "o texto das consultas não sai da leitura", segunda exceção:**

> Os arquivos do projeto enviados ao GitHub, depois da confirmação, contêm o texto das consultas. Nenhuma tela, HTML ou comando o mostra.

Mudam junto a tabela da arquitetura (projeto novo; o `pbiq` não o usa) e a parte "Sem rede" do `revisor-pbi`: só um lugar inicia o git, com caminho
completo, ambiente limpo e só https; são bloqueantes `--force`, `git archive`, checkout, pedir a credencial, e enviar sem conferir visibilidade e senhas.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Sem conectar, nenhum git é iniciado. Conectado, só depois de um clique, e só `github.com` | teste e tela | passou na T6: nenhum processo git até o clique. O clique em conectar já o inicia, para listar as contas; o tráfego de rede não foi observado |
| CA2 | Repositório público, ou que não pôde ser conferido, bloqueia; também se virou público depois de conectado | teste e repositório de teste | passou em teste (público, não conferido e que virou público antes ou depois da confirmação); o repositório privado foi conferido no GitHub real |
| CA3 | Senha em consulta, parâmetro, comentário ou fonte antiga bloqueia, mesmo ignorada; consulta não lida e `.pbix` também | teste | passou: teste para cada caso |
| CA4 | Só vai o que está na lista permitida, e os bytes no GitHub são os mostrados | teste | passou: teste, e no GitHub real os 43 arquivos têm os mesmos bytes do projeto |
| CA5 | Nenhuma chave de acesso, impressão ou caminho deste computador aparece no repositório, em arquivo, tela ou mensagem de erro | teste com texto marcado | passou: teste com a pasta, o usuário e a chave marcados; o texto do envio real só tem nota, comentário, data e versão |
| CA6 | Projeto dentro de um git: envio não oferecido e a pasta `.git` igual, byte a byte | teste | passou: teste |
| CA7 | Enviar num computador, trazer em outro e comparar: "Nada mudou", com as consultas; a cópia abre no Desktop | teste com duas pastas de dados e projeto de teste | passou no GitHub real em 30/12/2026: trazida para o mesmo projeto e para uma cópia dele em outra pasta, "Nada mudou" nas duas, com as consultas; a cópia abriu no Desktop. Outro computador, com outra chave das impressões, só em teste |
| CA8 | Dois envios ao mesmo tempo: nada é sobrescrito e os dois ficam | teste | passou: teste com repositório local |
| CA9 | Cancelar ou perder a rede não deixa versão pela metade nem processo aberto, e a tela diz se foi enviada | teste | passou: teste, também com git encerrado no meio |
| CA10 | Repositório adulterado (caminho para fora, link, nome reservado, tamanho absurdo, referência a `\\servidor`) é recusado sem acessar nada fora dele | teste | passou: teste |
| CA11 | Em 960x640: estados distintos sem cor nem ícone; conta, repositório, quantidade e botões da confirmação à vista sem rolar | captura | passou nas capturas da T4, depois do D11; Configurações vista em 960x640 na T6 |
| CA12 | Tudo pelo teclado; Enter ao abrir a confirmação não envia; o foco volta ao botão de origem | qa-tester, designer-ui | passou em parte: na tela, a confirmação abre com o foco em Cancelar e o foco volta à versão ou ao botão de origem; falta ouvir com o Narrador |
| CA13 | Remover o programa com "Apagar também os meus dados" leva a pasta `github` e a credencial do PbiQuality no Windows; a do git do usuário fica | teste | passou em teste, com serviços falsos e pastas temporárias. Ao desconectar de verdade, a conta do PbiQuality saiu e a do git ficou; falta remover o programa de verdade |

## Riscos

- **Enviar dados ou senhas da empresa:** bloqueios, lista permitida e confirmação. A procura de senhas não garante, e a tela diz.
- **Mudar a promessa de "nada sai do computador":** quem nunca ligar o GitHub não pode notar diferença nenhuma (CA1).
- **Entrar com a conta errada:** o navegador pode concluir sozinho; a conta aparece antes de cada envio.
- **Trazer arquivos de outra pessoa:** CA10, e a cópia só sai para uma pasta vazia, como hoje.

## Quadro de tarefas

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. T2, T3 e T4 correm juntas: não tocam os mesmos arquivos.

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Pull request |
|---|---|---|---|---|---|---|---|
| T0 | Prova com um repositório de teste e ⛳ regras novas | este arquivo, `CLAUDE.md`, `revisor-pbi.md` | — | esteira | `fase-17c/plano` | Integrada | #4 |
| T1 | Contratos e projeto novo | `PbiQuality.sln`, `src/PbiQuality.GitHub/` (tipos públicos), `App/Services/IVersionSharing.cs`, teste de arquitetura | T0 | esteira | `fase-17c/t1-contratos` | Integrada | #5 |
| T2 | Motor do git: achar, rodar, conferir, listar, enviar, trazer | `src/PbiQuality.GitHub/`, `tests/…/GitHub/` | T1 | sessão | t2-git / `claude/fase-17c-t2-git-307535` | Integrada | #8 |
| T3 | Pacote seguro: lista permitida, caminhos, origem e vínculo com o repositório | `src/PbiQuality.Files/`, `tests/…/Files/` | T1 | sessão | t3-pacote / `claude/fase-17c-t3-pacote-ba307b` | Integrada | #6 |
| T4 | Tela, com serviço falso | `VersionsPage.xaml`, `VersionsViewModel.cs`, `VersionRow.cs`, ViewModel novo do GitHub e testes deles | T1 | sessão | t4-tela / `claude/fase-17c-t4-tela-46511a` | Integrada | #7 |
| T5 | Ligar as partes: enviar e trazer, com a procura de senhas | `App/Services/VersionSharing.cs`, `VersionReader.cs`, `Core` e `Tom` (fonte de dados antiga) | T2, T3 | esteira | `fase-17c/t5-ligar` | Integrada | #9 |
| T6 | Configurações, remoção, textos, documentos, versão 2.3.0 e validação | `MainViewModel`, `SettingsPage.xaml`, `Installing/`, `HtmlReportWriter.cs`, documentos | T4, T5 | esteira | `fase-17c/t6-fechar` | Integrada | #10 |

### O que as sessões paralelas precisam saber

- Os contratos da T1 são lei: `IRemoteVersions` (T2), `IVersionSharing` (T4 usa um falso, T5 implementa). Se um deles não servir, parar e avisar a sessão
  principal, sem mudá-lo.
- **T2** confere, antes de ler, o que o git diz: arquivo comum (100644 ou 100755), quantidade e tamanho. **T3** confere caminhos e referências.
- **T3** entrega para a T5, sem mudar `IVersionStore` (o falso dos testes da T4 o implementa):
  - `IVersionPackages`, implementada por `VersionStore`: `PackAsync` (zip da versão, só a lista permitida), `SavePackageAsync` (guarda o que veio como uma
    versão, com a cópia) e `NoteRemoteAsync` (grava `Remote` numa versão que já existe).
  - `ProjectPackage`: `FromRemote` (confere tudo, até `byPath` e `artifacts[].report.path`), `ReadModel` e `ReadReport`, sem passar pelo disco.
  - `ProjectFiles.IsInsideGit` e `IRemoteLinkStore` (`Load`, `Save`, `Remove`, `IsAccountUsed`), com `RemoteLink(Repository, Account, Report)`.
- **T4** recebe o serviço por `IVersionSharing? Sharing { get; init; }` em `VersionServices`, porque `App.xaml.cs` é da T6. Sem ele, a página fica como hoje.
  O exemplo do campo é "dono/nome": "github.com" na App reprova o teste de arquitetura.
- **T5** também mexe em `Core` e `Tom`: o retrato não diz se há fonte de dados antiga. Grava `Remote` mesmo quando o envio foi cancelado tarde demais.

### O que a T2 entregou (para a T5 e a T6)

- **Uso:** `new GitVersions()`, com a pasta `%LOCALAPPDATA%\PbiQuality\github`. Criar o objeto não inicia o git nem grava nada.
- **T5, cancelar o envio:** `OperationCanceledException` só quando com certeza não chegou. Se tudo saiu e o GitHub não confirmou em cerca de 6 s, vem
  `OutcomeUnknown`; num relatório pequeno, é o mais comum.
- **T5, reenviar é seguro:** a mesma versão, com o mesmo `CreatedAt`, não vai duas vezes. O `DateTime` do manifesto vira `DateTimeOffset` com o fuso de quem
  guardou, não com o de quem lê.
- **T5, nome do relatório:** guardar o `Report` que `SendAsync` devolve, porque maiúsculas não contam e vale o nome que já está lá. Um nome que não serve
  para pasta dá `ArgumentException`; a regra da tela (60 letras) cabe na da T2.
- **T5, limites:** 256 MB por versão na T2 e 250 MB na T3; vale o menor. A lista vem inteira ou falha com `Refused`, acima de 20 mil commits.
- **T5, fila:** uma operação por vez em cada repositório, e a espera não mostra progresso. "Cancelar" fica disponível.
- **T5, contas:** com várias contas conectadas, o git não diz qual o navegador usou. Vem `SignInFailed` com "Escolha-a na lista".
- **T6, remoção:** `SignOutAsync` para cada conta antes de apagar a pasta.
- **T6, fechar a janela:** durante um envio, isso não encerra o git; é preciso cancelar antes de sair.
- **Visto no GitHub de verdade em 29/12/2026, sem conta:** repositório público, privado e inexistente respondem como na T0.
- **Visto no GitHub de verdade em 30/12/2026, com conta** (repositório de teste, dados inventados), pelo código da T2:

  | O que foi feito | Resultado |
  |---|---|
  | Entrar pelo navegador | Terminou sozinho em 2 s, com a conta que já estava aberta nele |
  | Desistir da entrada depois de 0,9 s | Nenhum programa nem conta sobrou, nem 15 s depois |
  | Enviar e trazer em outra pasta de trabalho | Arquivos, comentário, nota e data iguais |
  | Enviar a mesma versão de novo | Não repete: devolve a que já está lá |
  | Dois envios ao mesmo tempo | As duas versões ficaram |
  | Cancelar com o andamento em 30% e em 45% | "Cancelado"; a versão não chegou |
  | Cancelar com o andamento em 89% | `OutcomeUnknown` em 14 s; a versão não chegou |
  | Rede cortada no meio (por um proxy local) | `OutcomeUnknown`; a versão não chegou |
  | Público, inexistente e outra conta | `Public`, `NoAccess` e `SignInFailed` |
  | Sair da conta | A do PbiQuality saiu; a do git do usuário ficou |

  O envio também passou por um proxy simples, sem senha. O repositório ainda tinha o marcador de rascunho da T0 e foi recusado com `NotOurs`; o arquivo foi
  trocado pelo formato final, então o primeiro envio a um repositório vazio de verdade ainda não foi visto.
- **Falta ver:** o primeiro envio a um repositório vazio e proxy de empresa.
- **Limites:** git 2.45 ou mais novo, e só o 2.56.1 foi usado; o download para em 1 GiB; um repositório alheio com um `pbiquality.json` inválido só é
  recusado depois de baixado, e a cópia fica na pasta de trabalho.

### O que a T3 entregou (para a T5 e a T6)

- **Lista mais estreita que a do plano:** em `definition/**`, só `.tmdl` no modelo e `.json` no relatório; em `StaticResources/**`, só temas (`.json`), imagens
  e `.pbiviz`. Limites: 20 mil arquivos, 100 MB por arquivo, 250 MB no total e 30 níveis de pasta.
- **Recusados na ida e na volta:** projeto sem `definition.pbism` ou `definition.pbir`, dois projetos juntos, e o mesmo modelo ou relatório em dois formatos.
- **Fica de fora:** `CustomVisuals/`, `mobileState.json` e `semanticModelDiagramLayout.json`. Um relatório com visual particular pode voltar sem ele:
  a T5 avisa na confirmação.
- **T5, senhas:** procurar no resultado de `ReadModel`; no relatório, em `package.Files`, porque `ReadReport` pula os `.json` que não conhece.
- **T5, guardar o que veio:** preencher `Manifest.Copy.HasSecret`; sem `Copy`, a versão fica como "não conferida". `ReadReport` não tem a data (`SavedAt`).
- **T5, anotar o envio:** `NoteRemoteAsync` falha se a versão foi excluída, está danificada ou é de um PbiQuality mais novo. O envio que deu certo não pode
  parecer falho por isso.
- **T5, desconectar:** `RemoveAsync` antes de `IsAccountUsedAsync`, que responde "sim" na dúvida.
- **T6, remoção:** incluir `remote-links` e `github` em `DataFolders` (`Installer.cs`); sem isso, o CA13 falha.
- **Não conferido:** projeto real com imagem, tema e visual particular; disco cheio ao guardar o que veio; `IsInsideGit` em unidade de rede ou `subst`.

### O que a T4 entregou (para a T5 e a T6)

- **T5, envio não confirmado:** a tela só o guarda na memória. `PrepareAsync` ou `SendAsync` confere se a versão já está no GitHub; senão, ela pode ir duas vezes.
- **T5, `ListAsync`:** devolve a lista completa ou falha. Uma versão enviada que não está na lista volta a poder ser enviada, então uma lista cortada
  liberaria reenvios. Por isso o envio aceita uma versão que já tem um `Remote` antigo.
- **T5, `SendAsync`:** só `SendBlockedException` e `RemoteException` diferente de `OutcomeUnknown` significam "nada foi enviado"; o cancelamento comum também
  aparece assim. Na dúvida, `OutcomeUnknown`; se chegou, devolver a versão, mesmo cancelado.
- **T5, contas e vínculo:** `LinkAsync` não tem cancelamento, então não usa a rede. `SignOutUnusedAsync` só tira contas que nenhum arquivo usa.
- **T5, textos:** a mensagem vem da exceção, com a próxima ação: `.pbix` (salvar como projeto), projeto já no git (usar o próprio git e `pbiq comparar`) e fonte
  de dados antiga.
- **T5, pasta do relatório:** até 60 letras, sem começar por "." ou "-", sem terminar em "." e sem nome reservado. Conferir com as regras da T2 e da T3.
- **T6, ligação:** `VersionServices.Sharing` em `App.xaml.cs`. Fechar a janela no meio da conexão deixa a conta até o próximo "Desistir".
- **Não conferido:** Narrador, alto contraste, texto ampliado e outras escalas; apagar e recriar o repositório e enviar de novo.

### O que a T5 entregou (para a T6)

- **Ligação:** `new VersionSharing(new GitVersions(), store, store, new RemoteLinkStore(), new VersionKeyStore())` em `VersionServices.Sharing`.
- **Senhas:** são procuradas nos bytes que vão, e não no que a versão dizia ao ser guardada. PQ001 (`Revision` 2) passou a olhar também a lista de valores e o
  valor padrão de um parâmetro, a descrição, os atributos e a detecção de alterações da atualização incremental, e as tabelas cujas partições são todas da política.
  Isso muda também a página Regras, a nota e o `pbiq`: escrever no CHANGELOG da 2.3.0.
- **Fonte de dados antiga:** `ModelSnapshot.OldDataSources`, só em memória. Bloqueia o envio e avisa ao guardar com a cópia.
- **Mesma versão:** pelo número anotado (`Remote.Id`); sem ele, pela data em que foi guardada. Trazer em duas janelas guarda uma só.
- **Visuais particulares:** não vão, e a confirmação avisa.
- **Limites:** a senha é procurada só nas consultas e na descrição delas (não em DAX, anotações, descrição de outras tabelas nem no relatório); uma conta em que outra
  janela acabou de entrar, ainda sem relatório ligado, pode sair quando esta conecta ou desconecta; se a anotação do envio falha (disco cheio), a versão aparece
  também como "Só no GitHub" até a próxima atualização; o nome de um arquivo danificado dentro da cópia pode deixá-lo fora do envio sem aviso.
- **Limites raros:** `senha: valor` num comentário não é achado; um parâmetro com "senha" no nome bloqueia mesmo com uma lista de textos comuns (renomear
  resolve); num repositório adulterado, duas versões com a mesma data podem ser tomadas pela mesma ao enviar para outro repositório.
- **CHANGELOG:** na primeira leitura com a 2.3.0, tabelas só com partições da política entram também nas outras regras do Power Query e podem trazer avisos
  "Novos"; versões guardadas na 2.2.2 e na 2.3.0 com o mesmo conteúdo podem ter notas diferentes.

### Critérios de aceite por tarefa

- **T0**: as respostas abaixo escritas aqui. Se a 1 ou a 3 falhar, a fase para.
  1. A janela de entrada abre com a configuração limpa; cancelar devolve um erro, sem travar.
  2. Dá para saber e fixar a conta sem ler a chave de acesso.
  3. Público, privado, inexistente, vazio e sem rede se distinguem pela resposta.
  4. `git fast-import` grava e `cat-file` lê os mesmos bytes, num processo só.
  5. Interromper no meio do envio deixa um estado que dá para conferir.
  6. O projeto trazido, só com a lista permitida, abre no Desktop e dá "Nada mudou".
  7. Proxy de empresa: provado, ou escrito como limite.
- **T1**: build verde; o `pbiq` não referencia o projeto novo; o teste de arquitetura falha com uma violação plantada.
- **T2**: CA8, CA9; variável `GIT_*` e `git.exe` plantados não têm efeito. Testes com repositório local, sem rede.
- **T3**: CA10; `TMDLScripts`, `DAXQueries`, `.pbi` e `.abf` de fora.
- **T4**: CA11, CA12; cada estado da tabela com captura no claro e no escuro.
- **T5**: CA2 a CA7. Depois de um envio de resultado incerto, atualizar a lista não mostra a mesma versão duas vezes.
- **T6**: CA1, CA13 e todos os critérios no conjunto.

## Decisões do usuário

1. Seguir com esta fase, ou fazer antes os achados ignorados para a equipe: seguir, em 29/12/2026.
2. Os dois textos de regra: aprovados em 29/12/2026.
3. Para a T0: um repositório privado de teste, criado em 29/12/2026 a pedido do usuário. Fica até a validação da fase.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | dev-senior | BLOQUEANTE | Os contratos não deixavam trocar de conta, nem saber quais entraram | Corrigido: `AccountsAsync`, `SignInAsync` e `SignOutUnusedAsync` |
| D2 | T1 | dev-senior | BLOQUEANTE | Não estava escrito o que a T3 entrega para a T5 | Corrigido: seção acima |
| D3 | T1 | dev-senior | IMPORTANTE | Envio de resultado incerto mostraria a mesma versão duas vezes; cancelar no fim era ambíguo | Corrigido no contrato |
| D4 | T1 | dev-senior | IMPORTANTE | O teste de arquitetura deixava passar pacote novo, leitura da chave, `--force` dentro de um texto, git por outro programa e outros endereços | Corrigido, com um caso para cada |
| D5 | T5 | dev-senior | IMPORTANTE | O retrato do modelo não diz se há fonte de dados antiga | `Core` e `Tom` entram na área da T5 |
| D6 | T3 | revisão da T3 | BLOQUEANTE | Um `.pbip` ou `.pbix` escondido em `StaticResources` passava sem conferência, e "Salvar uma cópia" podia indicá-lo para abrir | Corrigido, com teste |
| D7 | T3 | revisão da T3 | IMPORTANTE | `ReadReport` deixava escapar erros em inglês com JSON estranho | Corrigido, com teste |
| D8 | T3 | revisão da T3 | MENOR | Dois testes de `IsInsideGit` falham se a pasta temporária estiver num repositório git | Aceito: não é o caso no GitHub nem no uso normal |
| D9 | T4 | dev-senior | IMPORTANTE | Um envio de resultado incerto podia aparecer como "enviada", e uma conta podia sobrar no Windows | Corrigido, com teste |
| D10 | T4 | qa-tester | IMPORTANTE | Uma versão apagada do repositório não podia ser enviada de novo | Corrigido, com teste |
| D11 | T4 | designer-ui | IMPORTANTE | A quantidade de arquivos parecia um número decimal, e o aviso "não apaga o que já foi enviado" ficava cortado | Corrigido, visto nas capturas |
| D12 | T2 | sessão T2 | IMPORTANTE | A lista de versões é cortada em 5.000 commits sem avisar, e a tela conta com a lista inteira | Corrigido: vem inteira ou falha |
| D13 | T2 | revisão da T2 | IMPORTANTE | Arquivos plantados na pasta de trabalho desviavam o envio | Corrigido, com teste para cada caminho |
| D14 | T2 | revisão da T2 | IMPORTANTE | A resposta "não chegou" podia ser falsa | Corrigido: na dúvida, `OutcomeUnknown` |
| D15 | T2 | revisão da T2 | IMPORTANTE | Conectar baixava o repositório inteiro antes de recusá-lo | Corrigido: olha os nomes antes |
| D16 | T2 | revisão da T2 | IMPORTANTE | Duas janelas se atrapalhavam, "Vendas" e "vendas" se substituíam e um repositório de trabalho estragado não se refazia | Corrigido, com teste |
| D17 | T5 | dev-senior | BLOQUEANTE | A consulta de uma tabela com todas as partições criadas pela atualização incremental não era lida: a senha iria | Corrigido, com teste |
| D18 | T5 | qa-tester | IMPORTANTE | Senha na lista de valores ou no valor padrão de um parâmetro era enviada | Corrigido, com teste |
| D19 | T5 | dev-senior, qa-tester | IMPORTANTE | Senha na descrição ou nos atributos de uma consulta era enviada | Corrigido, com teste |
| D20 | T5 | dev-senior, qa-tester | MENOR | Duas janelas guardavam a mesma versão duas vezes, e outra versão com a mesma data era tomada pela que já estava aqui | Corrigido, com teste |
| D21 | T5 | dev-senior | MENOR | Fonte de dados antiga não era avisada ao guardar | Corrigido, com teste |
| D22 | T5 | qa-tester | MENOR | Mensagens que não diziam o que fazer | Corrigido |
| D23 | T5 | dev-senior | MENOR | "SIG=Sistema" numa descrição era tomado por senha, e "Ana/Vendas" por outro repositório | Corrigido, com teste |
| D24 | T5 | qa-tester | MENOR | Senha num endereço ou num cabeçalho dentro de um comentário passava | Corrigido, com teste |
| D25 | T6 | dev-senior | IMPORTANTE | Configurações dizia "Desligado" e deixava conectar antes de ler a ligação, ou depois de trocar de arquivo | Corrigido; o ViewModel tem teste, a página não |
| D26 | T6 | dev-senior, designer-ui | IMPORTANTE | Com algo aberto em Versões, o botão de Configurações não fazia nada, sem aviso | Corrigido, com teste |
| D27 | T6 | designer-ui | IMPORTANTE | Com a ligação ilegível, o botão apagava o motivo | Corrigido, com teste |
| D28 | T6 | dev-senior | MENOR | Na remoção, uma conta que não saía segurava as outras, e um erro imprevisto parava tudo | Corrigido, com teste |
| D29 | T6 | qa-tester | MENOR | O foco se perdia no caso do D26, e a mensagem de ligação danificada não dizia o que fazer | Corrigido, com teste do pedido de foco |
| D30 | T6 | qa-tester | MENOR | Quem só abriu o cartão de conectar vê "conta e ligações do GitHub" na remoção, mesmo sem ter entrado | Aceito: o texto diz "se você entrou" |

## Validação no modelo real

30/12/2026, versão de desenvolvimento, projeto de teste (43 arquivos, 54,9 MB, com uma imagem de 57 MB) e o repositório privado de teste, tudo pela tela:

| Passo | Resultado |
|---|---|
| Entrar | O navegador já tinha a entrada e autorizou sozinho; a tela avisou para conferir a conta |
| Conferir o repositório e conectar com uma pasta nova | "Não é público", e a pergunta de qual relatório é, com as pastas que já havia |
| Guardar e enviar | Confirmação com conta, repositório, 43 arquivos e avisos, foco em Cancelar; 15 s |
| Conferir no GitHub | 43 arquivos iguais, byte a byte; `cache.abf`, configurações locais e o desenho do diagrama ficaram de fora |
| Excluir a daqui e trazer de volta | 5 s; comparada com o relatório atual, "Nada mudou" |
| Salvar uma cópia e abrir no Desktop | 43 arquivos iguais; abriu com as 2 páginas, o fundo, as tabelas e as medidas, sem dados |
| Conectar a cópia à mesma pasta, trazer e comparar | "Nada mudou" |
| Desconectar a cópia, depois o original | A conta ficou enquanto outro relatório a usava, e saiu no fim; a do git do usuário ficou e funciona |

Nenhum defeito novo.

Instalada em 30/12/2026, atualizando da 2.2.2, sem pedir administrador: o programa é o do pacote (`04c84796…6e355e68`), o Windows mostra a 2.3.0 e os dados
ficaram. Pelo botão, no projeto de teste: nota 82, Versões e Configurações, sem iniciar o git.

Não conferido: remoção de verdade; Narrador e alto contraste; outro computador de verdade; proxy de empresa; a tela com um repositório público ou totalmente vazio.

