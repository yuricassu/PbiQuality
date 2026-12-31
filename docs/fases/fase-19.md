# Fase 19: Claude automático, código lado a lado e instalador direto (3.1.0)

## Status

- **Etapa da fase:** Planejamento. As quatro escolhas do usuário estão em "Decisões"; falta aprovar o quadro e os textos das regras
- **Em andamento agora:** nada
- **Próximo passo:** ouvir `analytics-engineer`, `designer-ui` e `dev-senior` sobre este rascunho, ajustar o quadro e pedir a aprovação (⛳)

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
- **Mesclar, reverter um trecho ou editar pelo código:** a tela só mostra.

## O que já foi conferido (31/12/2026)

| Pergunta | Resposta |
|---|---|
| Por que a página fica em branco? | Defeito do programa de entrada do git (Git Credential Manager 3.1.0), reproduzido com um servidor inventado: ele responde 200 com a página "Authentication Succeeded" e fecha a escuta logo em seguida. O navegador recebe `ERR_CONNECTION_RESET` antes do texto e mostra o branco. É uma corrida: com o `curl`, a mesma página chegou inteira |
| A entrada falha? | Não, pelo código dele. A resposta do GitHub já foi lida quando a conexão é cortada. Só a página se perde |
| Dá para trocar essa página ou esperar por ela? | Não achamos opção para isso no programa. Ler o código dele de novo na T1, se sair uma versão nova |
| Já dá para comparar duas versões guardadas? | Sim, desde a 2.1.0, mas a escolha fica no fim do detalhe da versão, abaixo de "Comparar com o relatório atual". O usuário não achou: é defeito de tela |
| De onde vem o código? | Da cópia dos arquivos (`ProjectArchive`), nas versões de projeto PBIP guardadas com cópia, e dos arquivos salvos, no relatório atual. Um `.pbix` não tem arquivos de texto, e uma versão sem cópia só tem o retrato |
| O executável já é um só? | Sim: o `PbiQuality.exe` traz a ponte e a extensão do Claude e se instala. Faltam um lugar para baixar e instalar sem perguntar |

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| O Claude é autorizado **uma vez neste computador**, depois de ler o que vai; daí em diante cada janela liga sozinha | Pedido do usuário; mantém uma decisão informada | usuário, em 31/12/2026 |
| O código mostra **tudo, com as senhas escondidas** | "Assim como mostra no GitHub" | usuário, em 31/12/2026 |
| Abrir o `.exe` baixado **já instala** | Pedido do usuário | usuário, em 31/12/2026 |
| A 3.0.0 fecha com a tag, e isto é a 3.1.0. O Claude no Power Query passa para a 3.2.0, e nas páginas para a 3.3.0 | Marca o que já funciona | usuário, em 31/12/2026 |
| Um item só no menu, **Claude**, sempre à vista, com a conexão e as propostas. "Propostas do Claude" deixa de ser um item à parte | Dois itens do Claude confundem, e o menu não tem altura para mais um em janela baixa | proposta; designer-ui confere |
| A autorização guarda **o que** foi autorizado: se a lista do que vai aumentar numa versão nova, a pergunta volta | Senão a pessoa teria autorizado uma coisa e estaria enviando outra | proposta |
| Dois botões diferentes: desligar nesta janela, e parar de ligar sozinho | Um relatório delicado não obriga a desfazer tudo | proposta |
| O rodapé mostra, em qualquer página, que o Claude pode ler este relatório | Ligado sem clique tem de ser visível | proposta |
| Ao terminar a entrada no GitHub, a janela volta para a frente com "Conectado como …", e o texto avisa antes que a página do navegador pode ficar em branco | O defeito não é nosso, mas a dúvida "deu certo?" é | proposta |
| Duas escolhas à vista, **Antes** e **Depois**, cada uma com as versões e o relatório atual. A mais antiga continua sendo "Antes" | Resolve o pedido 5 sem criar outra tela | proposta; designer-ui confere |
| A comparação ganha duas vistas, **Resumo** (a de hoje) e **Código** | Pedido do usuário | usuário |
| No código, vermelho e verde vêm sempre com `−` e `+` e o número da linha | Quem não distingue as cores, e o Narrador | regra já usada em `DaxLines` |
| Sem os arquivos dos dois lados, a vista Código mostra só o DAX, tirado do retrato, e diz por quê | Melhor que uma tela vazia para quem usa `.pbix` | proposta |

## Regras a aprovar (⛳)

**Regra 1, exceção para o Claude.** Sai "Vem desligada, vale só para a janela em que o usuário ligou, depois de ler o que vai, e acaba ao fechá-la." Entra:

> Vem desligada. O usuário autoriza uma vez neste computador, depois de ler o que vai; daí em diante cada janela liga sozinha, sempre com o aviso à vista e com um
> botão para desligar só ali ou de vez. Se a lista do que vai aumentar, a autorização é pedida de novo.

O resto da exceção não muda: o que nunca vai continua igual, e o Claude só lê e propõe.

**Arquitetura, "O texto das consultas do Power Query não sai da leitura", terceira exceção:**

> **Terceira exceção (3.1.0):** a comparação em código mostra, só na janela, os arquivos das duas versões de um projeto, com o texto das consultas. As senhas que a
> ferramenta reconhece aparecem como `••••`, e uma consulta que não pôde ser lida não é mostrada. Esse texto não vai para o HTML, o `pbiq`, o Claude nem um arquivo.

**Limite que fica:** só dá para esconder a senha que a ferramenta reconhece. Uma escrita de um jeito que ela não conhece aparece na tela de quem já tem o arquivo.

## Critérios de aceite da fase

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Sem autorização neste computador, não existe pipe e o Claude não lê nada. A autorização mostra as duas listas, e Enter não autoriza | teste e tela | pendente |
| CA2 | Autorizado, uma janela nova liga sozinha depois de ler o modelo, e o aviso aparece em qualquer página | teste e projeto de teste | pendente |
| CA3 | Desligar só ali não muda as outras janelas nem a próxima; parar de ligar sozinho vale para as próximas. Lista maior pede autorização de novo. Arquivo da autorização estragado ou ilegível conta como não autorizado | teste | pendente |
| CA4 | "Claude" é um item do menu, com a conexão e as propostas; Configurações não tem mais o cartão. Em 960x640 todos os itens do menu são alcançáveis, nos dois temas | captura | pendente |
| CA5 | Ao terminar a entrada no GitHub, na primeira vez e ao trocar de conta, a janela volta à frente e diz a conta; cancelar e falhar também dizem o que houve | teste e uso real | pendente |
| CA6 | Dá para comparar quaisquer duas versões legíveis, ou uma delas com o relatório atual, sem abrir o detalhe de nenhuma. A mesma dos dois lados não é aceita | teste e tela | pendente |
| CA7 | O código mostra os arquivos novos, alterados e removidos, com `−` e `+`, número da linha e cor; o que não mudou fica recolhido. O resumo e o código falam das mesmas duas versões | teste e captura | pendente |
| CA8 | Uma senha plantada em consulta, parâmetro, comentário e fonte antiga não aparece na vista Código; uma consulta que não pôde ser lida é trocada por um aviso | teste com marcas plantadas | pendente |
| CA9 | O texto das consultas não aparece no HTML, no `pbiq`, no que o Claude recebe nem em arquivo novo | teste com marcas plantadas | pendente |
| CA10 | Um projeto grande (2.000 arquivos, um de 5 MB) abre a vista Código sem travar a janela, e dá para cancelar | teste e projeto de teste | pendente |
| CA11 | Abrir o `.exe` baixado instala sem outro clique na ferramenta, por cima ou do zero, com o andamento e o fim na tela. Aberto pelo Power BI ou já instalado, abre a análise. Uma versão mais nova instalada não é trocada sem perguntar | teste e uso real | pendente |
| CA12 | A página de download tem um arquivo para instalar, com o nome claro, e diz o que o Windows vai perguntar | leitura | pendente |

## Riscos

- **Enviar o que não devia, sem perceber.** Ligado sozinho, um relatório de cliente pode ser lido porque o Claude perguntou dele. Aviso à vista, lista do que foi lido e
  o botão de desligar são a defesa. A lista do que nunca vai não muda.
- **Senha na tela.** Ver "Limite que fica". Na dúvida, o trecho é trocado por um aviso.
- **Instalar sem querer.** Um duplo clique passa a instalar. Só pede administrador quando precisa, nunca troca uma versão mais nova e pode ser removido por Configurações.
- **Trazer a janela para a frente.** O Windows pode só piscar o botão na barra de tarefas. O texto precisa bastar.
- **Diferença ruidosa.** O Power BI pode regravar arquivos sem mudança real. A T0 mede.

## Quadro de tarefas (rascunho)

| Id | Tarefa | Arquivos / área | Depende de | Modo | Sessão / branch | Etapa | Pull request |
|---|---|---|---|---|---|---|---|
| T0 | Regras novas no papel e provas: esconder senhas em TMDL e `model.bim`, ruído de salvar sem mudar, tempo num projeto grande | este arquivo, `CLAUDE.md`, `revisor-pbi.md`; protótipo fora do repositório | ⛳ quadro | esteira; ⛳ o usuário vê o diff | | Pendente | |
| T1 | Fim da entrada no GitHub | `ConnectViewModel`, janela | ⛳ quadro | esteira: pequena | | Pendente | |
| T2 | Escolher as duas versões | `VersionsViewModel`, `VersionsPage.xaml` | T1 | esteira: mesma página da T1 e da T4 | | Pendente | |
| T3 | Motor do código: ler os arquivos dos dois lados, esconder senhas, comparar linhas | tipos e classes novos em `Analysis/Versions`, `Files/Versions` e `PowerQuery`, com testes | T0 | sessão | | Pendente | |
| T4 | Vista Código | `VersionComparisonViewModel`, controle novo, `VersionsPage.xaml` | T2, T3 | esteira | | Pendente | |
| T5 | Página Claude, autorização guardada e ligar sozinho | `ClaudeViewModel`, `ClaudeLink`, `ClaudeCard`, `ProposalsPage`, `SettingsPage`, `MainWindow`, `MainViewModel` | T0 | esteira: arquivos de uso comum | | Pendente | |
| T6 | Instalar ao abrir | `Installing/`, `InstallViewModel`, `App.xaml.cs` | ⛳ quadro | sessão | | Pendente | |
| T7 | Textos, documentos, pacote, página de download, 3.1.0 e validação | `README.md`, `CHANGELOG.md`, `package.ps1`, skills | todas | esteira | | Pendente | |

T1, T3, T5 e T6 não tocam os mesmos arquivos, fora `App.xaml.cs`, que fica com a T6 até ela entrar. No máximo três ao mesmo tempo.

⛳ Ainda do usuário: o quadro e as regras; instalar; publicar a página de download (release) no GitHub; a tag `v3.1.0`.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|

## Validação no modelo real
