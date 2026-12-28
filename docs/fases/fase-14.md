# Fase 14: instalador e uso sem janela (1.8.0 e 1.8.1)

## Status

- **Etapa da fase:** 1.8.0 concluída em 28/12/2026; 1.8.1 não iniciada
- **Em andamento agora:** nada
- **Próximo passo:** CA1 e a remoção real ⛳ (outro computador); depois, detalhar a 1.8.1 em `fase-14b.md`

## Objetivo

- **1.8.0, instalador:** quem recebe o `PbiQuality.exe` instala, atualiza e remove com dois cliques, sem o repositório nem o SDK do .NET.
- **1.8.1, comando:** gerar o relatório HTML de um projeto PBIP por um comando, sem janela e sem o Power BI Desktop aberto.

São duas versões porque não dependem uma da outra, e o comando precisa antes que o modo sem Desktop saiba dizer "não avaliado".

## Escopo da 1.8.0

**Dentro:**
- O próprio `PbiQuality.exe` se instala: aberto por dois cliques fora da pasta de instalação, oferece instalar, atualizar ou usar sem instalar.
- Remover por Configurações e pelos "Aplicativos instalados" do Windows, mantendo os dados.
- Arquivo menor, com o código de verificação (SHA-256) ao lado.

**Fora (e por quê):**
- Inno Setup, WiX ou MSI: dependência nova e não resolvem a falta de assinatura.
- Zip com script: o Windows bloqueia script baixado, e são dois arquivos para entender.
- Verificar atualizações: seria chamada de rede (regra 1).
- Escolher a pasta, atalho na área de trabalho e termos de uso.

## Provas já feitas (24/12/2026)

| Prova | Resultado |
|---|---|
| Arquivo compactado | 79 MB em vez de 186 MB; abre em 0,8 s em vez de 0,6 s e usa cerca de 95 MB a mais de memória (a quente, 4 vezes) |
| Programa de janela chamado no PowerShell | volta na hora, sem esperar e sem código de saída; em `.cmd`, com `\| Out-Host` ou `Start-Process -Wait`, funciona |
| Ler um PBIP sem o Power BI Desktop | funciona (`TmdlSerializer`), em menos de 0,5 s: nota 85 e 1548 achados, iguais aos da leitura com o Desktop no mesmo projeto |
| O que falta nessa leitura | tamanhos; erro das medidas (uma medida quebrada passa por certa); tipo das medidas (texto e verdadeiro/falso são acusados de "sem formato"); tipo das colunas de tabela calculada |
| Assinatura digital | o serviço da Microsoft (a partir de US$ 9,99 por mês) não atende empresas nem pessoas do Brasil; mesmo um arquivo assinado pode mostrar o aviso até ganhar reputação |
| Sem assinatura | o Windows mostra "O Windows protegeu o computador" e deixa continuar, a menos que a empresa proíba. O Controle Inteligente de Aplicativos bloqueia arquivo sem assinatura e sem reputação |

Fontes: [requisitos do Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart),
[reputação no SmartScreen](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).

### V0 (28/12/2026)

| Prova | Resultado |
|---|---|
| `%LOCALAPPDATA%` no caminho do botão | **não funciona**: o botão aparece, mas o Power BI diz que o executável não foi encontrado. Vale o caminho completo e a tela avisa quando o botão é de outra conta |
| Registro do botão dentro do comando elevado | funciona (5.816 caracteres com o ícone; o limite do Windows é 32.767), sem arquivo temporário |
| Entrada em "Aplicativos instalados" por usuário | criada, listada pelo Windows e retirada, sem administrador |
| Apagar o próprio programa | aberto, o arquivo não pode ser apagado, mas pode ser renomeado. Um `cmd` do Windows que espera o programa fechar apaga a pasta em cerca de 1 segundo |
| Marca de arquivo baixado | `File.Copy` leva a marca junto; copiar só o conteúdo não leva |

O botão, a entrada e os arquivos de teste foram retirados.

## Decisões

| Decisão | Por quê | Quem sugeriu |
|---|---|---|
| ⛳ Instalar por usuário, na pasta de hoje (`%LOCALAPPDATA%\PbiQuality\app`) | A permissão de administrador é pedida só na primeira vez (o registro do botão); atualizar não pede. O analytics-engineer preferia para a máquina, por causa de computador compartilhado: ver o risco abaixo | dev-senior |
| ⛳ Não comprar certificado agora | O serviço mais barato não atende o Brasil e o aviso pode aparecer mesmo assinado; o SHA-256 permite conferir o arquivo | orquestrador |
| ⛳ A 1.8.1 lê o PBIP da pasta, em vez de exigir o Desktop aberto | Com o Desktop aberto, a janela já faz isso com um clique; da pasta, serve para vários projetos e para a fase 17 | analytics-engineer |
| O `PbiQuality.exe` nunca roda como administrador | Ele extrai bibliotecas numa pasta que qualquer programa do usuário altera. Só o PowerShell do Windows roda elevado, com o conteúdo do registro dentro do comando, sem arquivo temporário | dev-senior |
| A tela diz que o pedido do Windows aparece em nome do "Windows PowerShell" | O designer queria o nome PbiQuality no aviso; a segurança venceu, e o texto precisa bater com o que aparece | orquestrador |
| Trocar o arquivo só no fim, guardando o anterior | "Nada mudou" só pode ser dito se for verdade | designer-ui, dev-senior |
| Remover mantém os dados; uma caixa só, desmarcada, apaga tudo, com as contagens | Cinco caixas pesam a tela; os backups são o que mais importa e o texto os cita | designer-ui, simplificado |
| ⛳ A cópia instalada não leva a marca de "arquivo baixado da internet" | Quem instala já disse ao Windows que quer abrir este arquivo; com a marca, o Windows poderia perguntar de novo a cada clique no botão. O original baixado continua marcado. Todo instalador faz assim, mas o usuário precisa saber | orquestrador, levantado pelo dev-senior |
| Versão mais nova instalada: não instala por cima | A versão antiga recusa listas gravadas pela nova | designer-ui |

## Critérios de aceite da 1.8.0

| Id | Critério | Como verificar | Resultado |
|---|---|---|---|
| CA1 | Num computador sem o SDK e sem o repositório, o arquivo instala, o botão aparece depois de reabrir o Power BI e abre já ligado ao modelo | outro computador ou conta ⛳ | **pendente**: precisa de outro computador ⛳ |
| CA2 | Atualizar da 1.7.0 mantém ignorados, histórico, backups, relatórios e listas: os mesmos arquivos antes e depois | teste e instalação real | passou: na atualização real nenhum arquivo de dados mudou |
| CA3 | Atualizar com o botão já registrado não pede administrador | instalação real | passou na atualização real, em 4 segundos |
| CA4 | Permissão negada: o programa fica instalado, a tela diz que falta o botão e oferece tentar de novo | teste e captura | passou (teste e captura) |
| CA5 | Falha antes da troca deixa a versão anterior funcionando; repetir termina a instalação | teste com falha em cada passo | passou (testes com falha em cada passo, sobras e somente leitura) |
| CA6 | Com o PbiQuality instalado aberto, pede para fechar e nunca fecha sozinho | teste e captura | passou (teste e captura) |
| CA7 | O comando elevado grava só o arquivo do botão e não usa nada de uma pasta temporária | teste do texto do comando | passou |
| CA8 | Remover tira o programa, o botão e a entrada do Windows; os dados ficam, a menos que a caixa seja marcada | teste e remoção real ⛳ | passou em pastas temporárias; remoção real **pendente** ⛳ |
| CA9 | Cada estado da tela (primeira vez, atualizar, mesma versão, sem o botão, mais nova instalada, instalando, pronto, negada, aberto, erro) tem título, texto e botões próprios | teste do ViewModel e capturas | passou |
| CA10 | A tela cabe em 960x640, funciona só com o teclado e é lida pelo Narrador | captura e teste | passou, menos o Narrador, não ouvido nesta tela |
| CA11 | O botão do Power BI continua abrindo a janela ligada ao modelo, sem passar pela tela de instalar | botão | passou pelo botão |
| CA12 | O pacote sai com um comando, com até 100 MB e o SHA-256 ao lado; o README ensina a conferir e explica o aviso do Windows | pacote gerado | passou: 79 MB |

## Riscos

- **Bloqueio do Windows ou do antivírus** por falta de assinatura: não tem solução nesta fase; o README explica.
- **Computador compartilhado:** o botão é um só por computador e aponta para a pasta de um usuário. Para outra conta, ele aparece e não abre;
  se a segunda conta instalar, toma o botão da primeira. A V0 provou que o Power BI não
  aceita `%LOCALAPPDATA%` no registro, então a tela avisa antes de trocar o botão de outra conta e isso vira uma limitação conhecida.
- **Remover o programa por ele mesmo:** o Windows não deixa apagar um arquivo aberto (V0).

## Quadro de tarefas da 1.8.0

Etapas: Pendente → Desenvolvimento → Testes → Ajustes (rodada X/3) → Integrada. Modo: esteira (nesta sessão).

| Id | Tarefa | Arquivos / área | Depende de | Modo | Etapa | Commit |
|---|---|---|---|---|---|---|
| V0 | Provas: `%LOCALAPPDATA%` no registro do botão ⛳, registro dentro do comando elevado, entrada em "Aplicativos instalados", apagar o próprio programa, marca de arquivo baixado | fora do repositório | — | esteira | Concluída | — |
| T0 | Decidir o estado da instalação (versões, botão, programa aberto) e as opções `--instalar` e `--remover`, só lógica | `App/Installing/InstallState.cs` | V0 | esteira | Integrada | `c5dfb71` |
| T1 | Copiar, conferir, trocar, registrar e desfazer; remover | `App/Installing/Installer.cs`, `ButtonFile.cs`, `WindowsSteps.cs` | T0 | esteira | Integrada | `c5dfb71` |
| T2 | Tela de instalar e atualizar | `App.xaml.cs`, `ViewModels/InstallViewModel.cs`, `Views/InstallWindow.xaml` | T0 | esteira | Integrada | `c5dfb71` |
| T3 | Remover, em Configurações e pelo Windows; textos antigos de Configurações | `SettingsPage.xaml`, `Views/InstallWindow.xaml` | T1, T2 | esteira | Integrada | `c5dfb71` |
| T4 | Pacote com SHA-256, `install.ps1` reaproveitando o instalador, limite de tempo nas esperas dos testes, versão, README, CHANGELOG e skill | `tools/`, `tests/`, documentos | todas | esteira | Integrada | `c5dfb71` |

### Critérios de aceite por tarefa

- **V0**: cada prova com o resultado escrito aqui; nada fica registrado no computador depois dela.
- **T0**: cada combinação de versões e situações dá um estado, com teste.
- **T1**: falha simulada em cada passo (CA5); o comando elevado é conferido por teste (CA7); nenhuma pasta de dados é tocada.
- **T2**: CA4, CA6, CA9, CA10 e CA11.
- **T3**: CA8; os textos de Configurações dizem o que a ferramenta grava hoje ("Backups das gravações").
- **T4**: CA12; nenhum teste espera para sempre.

## Rascunho da 1.8.1 (comando), a detalhar depois da 1.8.0

1. **"Não avaliado" sem o Desktop:** o retrato diz de onde veio; medida com erro, tamanhos e formato de medida sem tipo conhecido ficam "não avaliados",
   nunca "sem problema". O HTML diz "Lido dos arquivos do projeto, sem o Power BI Desktop".
2. **Leitura do projeto** em `PbiQuality.Tom`. Muda uma linha da arquitetura (o Tom lê a pasta do projeto, só leitura), não uma regra inviolável.
3. **Um caminho só** para a janela e o comando, com teste de que o HTML sai igual.
4. **O comando:** nota numa linha, HTML no lugar pedido, código de saída, falhar com nota abaixo de N ou com crítico. Usa os ignorados guardados e
   não grava no histórico, no modelo nem na pasta do projeto. Programa de console separado ou lançador: decidir com prova.
5. **`.pbix`:** o comando explica que só o Power BI Desktop abre.
6. **A decidir com o usuário:** ignorados guardados junto do projeto, para a equipe; nomes das opções em português ou inglês.

## Defeitos e ajustes

| Id | Tarefa | Origem | Gravidade | Descrição | Situação |
|---|---|---|---|---|---|
| D1 | T1 | qa-tester | Importante | Programa somente leitura: a primeira atualização deixava uma sobra que fazia as seguintes falharem | Corrigido, com teste |
| D2 | T2 | dev-senior, qa-tester | Importante | Um erro inesperado deixava a janela ocupada e sem fechar | Corrigido, com teste |
| D3 | T3 | orquestrador | Importante | O comando que limpa ao sair não apagava a entrada do Windows (o `cmd` lia o resto da linha como parte do primeiro `if`) | Corrigido, com teste do comando real |
| D4 | T1 | dev-senior | Menor | A entrada do Windows saía antes do programa: numa falha, não dava para remover de novo | Corrigido, com teste |
| D5 | T1 | dev-senior | Menor | Nome de usuário com `!` podia ser lido como variável no comando de saída | Corrigido, com teste |
| D6 | T3 | qa-tester | Menor | Com o botão de outra conta, a remoção dizia que ia tirar o botão e pedir administrador | Corrigido, com teste |
| D7 | T0 | dev-senior, qa-tester | Menor | Versão com sufixo ("2.0.0-beta") contava como mais antiga | Corrigido, com teste |
| D8 | T1 | qa-tester | Menor | Pasta de dados apagada em parte aparecia como "não apagada" | Texto corrigido |
| D9 | T3 | orquestrador | Menor | Abrir a remoção por Configurações trocava o tema escolhido pelo do Windows | Corrigido |
| D10 | T2 | designer-ui | Menor | Aviso de outra conta abaixo dos passos, título igual durante a instalação, setas em vez de vistos, "Usar sem atualizar" | Corrigido |
| D11 | T1 | qa-tester | Menor | Pasta do programa somente leitura fica para trás ao remover pelo arquivo baixado (a tela avisa) | Aceito, no CHANGELOG |
| D12 | T0 | qa-tester | Menor | "1.8.0-beta" conta como igual à 1.8.0 | Aceito: não há versões de teste |

## Validação real

28/12/2026, com o OK do usuário: atualização da 1.7.0 para a 1.8.0 pela tela. Sem pedido de administrador; o SHA-256 do programa instalado é o do pacote
(`207417e0…9883b`); o botão do Power BI não mudou; a 1.8.0 aparece em "Aplicativos instalados". O botão abriu a 1.8.0 já ligada ao projeto de teste.
A remoção por Configurações abriu com o foco em Cancelar e foi cancelada. Nada foi gravado em modelo.
