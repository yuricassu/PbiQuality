# PbiQuality

Ferramenta externa do Power BI Desktop que avalia a qualidade de um relatório:
objetos não usados, regras de DAX, boas práticas de modelo, formatação de medidas
e um relatório HTML com pontos bons, ruins e melhorias.

## Stack

- C# / .NET 10 (`global.json` fixa o SDK 10.0.x, a partir do 10.0.405). Windows x64.
- Interface: WPF (`net10.0-windows`) com WPF-UI (Fluent) e CommunityToolkit.Mvvm, só no projeto `PbiQuality.App`.
- Conexão com o modelo: TOM (`Microsoft.AnalysisServices.NetCore.retail.amd64`), só no projeto `PbiQuality.Tom`.
- Testes: xUnit em `tests/PbiQuality.Tests` (`net10.0-windows`; cobre também ViewModels e serviços da App, com serviços falsos).

## Comandos

```powershell
dotnet build
dotnet test
dotnet run --project src/PbiQuality.App                    # procura o Desktop aberto
dotnet run --project src/PbiQuality.App -- localhost:PORTA   # como o Power BI chama
dotnet run --project src/PbiQuality.Cli -- PASTA_DO_PROJETO    # o comando sem janela (só lê)
dotnet run --project src/PbiQuality.Cli -- comparar ANTES DEPOIS   # o que mudou entre dois projetos
.\tools\package.ps1                                         # pacote para distribuir (exe que se instala, SHA-256, LEIA-ME)
```

## Arquitetura (dependências só para baixo)

| Projeto | Responsabilidade | Pode depender de |
|---|---|---|
| `PbiQuality.Core` | Tipos de domínio: retrato do modelo, `Finding`, argumentos | nada |
| `PbiQuality.PowerQuery` | Ler o texto M das consultas e devolver só fatos (`QueryFacts`: tipo, etapas, origem, problemas), ou o texto dos arquivos de um projeto com as senhas escondidas | Core |
| `PbiQuality.Tom` | Encontrar o Desktop aberto (processos locais, `msmdsrv.port.txt`), conectar, gerar o retrato, aplicar alterações, procurar usos de uma coluna no modelo aberto | Core, PowerQuery, Dax, TOM, System.Management |
| `PbiQuality.ReportLayout` | Ler visuais de .pbix e PBIP | Core |
| `PbiQuality.Dax` | Tokenizador, referências e formatador de DAX | Core |
| `PbiQuality.Analysis` | Detecção de não usados, regras (em `Rules/`), nota | Core, Dax, ReportLayout |
| `PbiQuality.Html` | Relatório HTML | Core, Analysis |
| `PbiQuality.Files` | Arquivos sem tela: abrir relatórios, achar e ler um projeto PBIP, ler os arquivos de texto das versões, dados guardados por modelo (ignorados, lista de relatórios) | Core, ReportLayout |
| `PbiQuality.GitHub` | Enviar e trazer versões de um repositório do GitHub, com o git instalado | Core, Files |
| `PbiQuality.Mcp` | `pbiq-mcp.exe`, que o Claude inicia: só repassa cada pedido à janela, por um pipe local. Não abre modelo, programa nem arquivo | Core |
| `PbiQuality.Assist` | O que a janela responde ao Claude: o pipe, as respostas, os limites e a conferência das propostas. Não enxerga quem grava | Core, Dax, Analysis |
| `PbiQuality.Cli` | `pbiq.exe`, o comando sem janela: lê um projeto PBIP com o Power BI fechado, mostra a nota, grava só o HTML pedido e devolve um código de saída; `comparar` mostra o que mudou entre dois projetos, sem gravar nada | todos, menos App, GitHub, Mcp e Assist |
| `PbiQuality.App` | Executável aberto pelo Power BI: janela WPF (MVVM; serviços em `Services/`, telas em `Views/`, instalação em `Installing/`) | todos, menos Cli e Mcp |

- A análise trabalha sobre o **retrato** (`Core`), nunca sobre objetos TOM. Assim tudo é testável sem Power BI aberto.
- **O texto das consultas do Power Query não sai da leitura**: só o `Tom` e o `PowerQuery` o veem. O resto recebe `QueryFacts`, sem valor, servidor, caminho nem tamanho da senha, e que não é gravado no retrato salvo. Para comparar versões, vai também uma impressão (HMAC, com chave deste computador) de cada etapa.
  **Primeira exceção, aprovada pelo usuário em 28/12/2026:** a cópia dos arquivos de uma versão guardada (`Files/Versions/ProjectArchive`), feita só quando o usuário deixa marcada, com aviso quando há senha. É um zip que nenhuma tela, HTML ou comando mostra. A chave das impressões fica em outra pasta (`keys`) e nunca acompanha uma cópia ou exportação.
  **Segunda exceção (2.3.0), aprovada pelo usuário em 29/12/2026:** os arquivos do projeto enviados ao GitHub, depois da confirmação, contêm o texto das consultas. Nenhuma tela, HTML ou comando o mostra.
  **Terceira exceção (3.1.0), aprovada pelo usuário em 31/12/2026:** a comparação em código mostra, só na janela, os arquivos de texto das duas versões de um projeto que a ferramenta aceita enviar ao GitHub, com o texto das consultas. As senhas que ela reconhece aparecem como `••••`. Fontes de dados antigas, e consultas e arquivos que não puderam ser conferidos, são trocados por um aviso. A App só leva o texto do `Files` ao `PowerQuery` e mostra o que ele devolve. Esse texto não vai para o HTML, o `pbiq`, o Claude, a área de transferência nem um arquivo.
- **Só o `PbiQuality.GitHub` inicia o git**: caminho completo, ambiente e configuração limpos, só https. Ele grava só na pasta de trabalho dele (`%LOCALAPPDATA%\PbiQuality\github`), e é o git que abre o navegador para a entrada. O que vem do GitHub não é confiável: é conferido antes de qualquer leitura.
- O registro do Windows e o passo de administrador ficam só em `Installing/WindowsSteps.cs`. O `PbiQuality.exe` nunca pede para rodar como administrador, e a instalação recusa seguir se for aberta assim.
- Só `PbiQuality.Tom` referencia TOM (e os testes, para montar modelos em memória e testar o mapeamento). Só `PbiQuality.App` abre janelas ou o navegador, só ele, o `PbiQuality.Cli` e o `PbiQuality.Mcp` fazem E/S de console, e só a App, o `Cli`, o `PbiQuality.Files` e o `PbiQuality.GitHub` fazem E/S de arquivos, exceto a descoberta local do Desktop no `PbiQuality.Tom` (consulta de processos, leitura de `msmdsrv.port.txt` e do título da janela, sempre somente leitura).

## Regras invioláveis

1. **Nenhuma chamada de rede, com uma exceção (2.3.0, aprovada pelo usuário em 29/12/2026):** o `PbiQuality.GitHub` pode iniciar o git instalado, com o
   gerenciador de credenciais dele, para falar só com o GitHub (`https://github.com`), no repositório que o usuário indicou, e só quando ele clica em conectar,
   atualizar a lista, enviar ou trazer. Vem desligada, e nada roda sozinho. Enviar exige mostrar conta, repositório e o que vai, e confirmar. O envio é
   bloqueado se o repositório é público ou não se sabe, se há senha ou fonte de dados antiga, se uma consulta não pôde ser lida, e para `.pbix`. A entrada é
   feita no navegador, pelo git, e a ferramenta nunca lê nem guarda senha ou token, nunca usa `push --force` e nunca toca num repositório do usuário.
   DAX Formatter online, telemetria e CDN continuam proibidos. O HTML é autocontido.
   **Exceção para o Claude (3.0.0, aprovada pelo usuário em 30/12/2026):** a ferramenta continua sem falar com a internet, mas pode entregar ao aplicativo do
   Claude, por um pipe local, o que a tabela "O que o Claude recebe" (`docs/fases/fase-18.md`) permite; o aplicativo envia isso à Anthropic. Vem desligada.
   O usuário autoriza uma vez nesta conta do Windows, depois de ler o que vai e que vale para todos os relatórios que abrir; daí em diante cada janela liga sozinha,
   com o aviso em qualquer página. Dá para desligar só naquela janela, sempre naquele relatório, ou de vez, e desligar de vez vale na hora para todas as janelas. Se a
   lista do que vai aumentar, a autorização é pedida de novo. Remover a ferramenta apaga a autorização (3.1.0, aprovado pelo usuário em 31/12/2026). Nunca vão: dados
   das tabelas, números calculados, texto das consultas, senhas, filtros de segurança, valores de filtros e caminhos. O Claude só lê e propõe: nenhuma ferramenta
   oferecida a ele grava, aprova ou muda uma configuração.
2. **Nada é gravado no modelo sem**: prévia do antes/depois, confirmação explícita do usuário e backup dos valores originais em arquivo. Só são gravados `Measure.Expression` (formatação), `Measure.FormatString`, `Measure.Description`, `Measure.DisplayFolder`, `Column.IsHidden` (só para ocultar), `Column.SummarizeBy` (só para "Não resumir"), `Column.FormatString`, `Column.Description` e `Table.Description`; Desfazer e Restaurar devolvem os valores anteriores. Nenhuma outra propriedade ou objeto, e nada é criado, renomeado nem excluído. A pasta é só um texto na medida: usar uma pasta nova ou trocar o nome de uma muda esse texto em cada medida, e o nome das medidas não muda.
   **Exceção para excluir (2.2.0, aprovada pelo usuário em 28/12/2026):** pode ser excluída uma **coluna calculada** sem uso conhecido, marcada pelo usuário, depois da conferência contra o modelo aberto e todos os relatórios da lista, com confirmação e backup da definição completa. Restaurar e Desfazer podem recriar **só** uma coluna que a própria ferramenta excluiu. Nenhum outro objeto é criado nem excluído, e nenhuma consulta é alterada, fora as exceções seguintes.
   **Exceção para colunas da consulta (2.2.1, aprovada pelo usuário em 29/12/2026):** nas mesmas condições, pode ser excluída uma coluna que vem do Power Query. Na mesma gravação, a ferramenta acrescenta no fim da consulta daquela tabela **uma etapa** `Table.RemoveColumns` só com os nomes dessas colunas; nada mais muda na consulta, e nenhuma outra consulta é alterada. Desfazer e Restaurar podem tirar **só** uma etapa que a própria ferramenta acrescentou e que ninguém mudou. A ferramenta nunca atualiza os dados. O backup guarda só nomes (tabela, etapa, colunas) e impressões, nunca o texto da consulta.
   **Exceção para propostas do Claude (3.0.0, aprovada pelo usuário em 30/12/2026):** com prévia, confirmação para cada uma e backup, pode ser **criada uma
   medida** e pode ser **trocado o DAX de uma medida** por outro com significado diferente. Desfazer e Restaurar podem devolver o DAX anterior e excluir **só** uma
   medida que a própria ferramenta criou, que ninguém mudou e que nada usa. Nenhuma outra medida é excluída nem renomeada.
3. **O formatador não muda o significado**: os tokens antes e depois são iguais (ignorando espaços e comentários) e formatar duas vezes dá o mesmo resultado. Se a verificação falhar, a medida fica como estava.
4. **Toda regra nova tem teste** com caso que dispara e caso que não dispara, e está documentada na skill `dax-quality-rules`.
5. Textos para o usuário em português do Brasil; código, identificadores e commits em inglês.
6. Nada entra na `main` sem pull request com as duas verificações do GitHub verdes: **Build and test** e **Claude review** com veredito **APROVADO**.
   Pulada, cancelada ou sem veredito não é verde. Única exceção: a revisão terminou **sem veredito** por falha de fora (limite da assinatura, GitHub fora
   do ar), mesmo rodando de novo. Aí vale o agente `revisor-pbi` aqui, com o veredito copiado no pull request. Nunca para trocar um **BLOQUEADO**.

## GitHub

Repositório público: `yuricassu/PbiQuality`. O usuário autorizou em 29/12/2026: ao concluir uma etapa, enviar sem pedir de novo.

1. Uma tarefa = uma branch (`fase-18/t1-nome-curto`, saindo da `main` atualizada) = um pull request, com o texto do modelo preenchido.
2. O GitHub compila, testa e o Claude revisa cada envio (`.github/workflows`). A revisão usa a lista de `.claude/agents/revisor-pbi.md`.
3. BLOQUEANTE e IMPORTANTE são sempre corrigidos na mesma branch. Um apontamento errado é respondido no pull request, com o motivo.
4. Com tudo verde, o pull request é juntado (squash) sem outro OK do usuário, menos nos casos dos itens 5 e 6: a sessão principal liga o merge automático ao
   abri-lo, o GitHub junta, e a sessão apaga a branch e avisa o usuário. Nunca juntar por fora das verificações, nem `push --force` na `main`.
   A `main` é protegida no GitHub: só entra pull request com as duas verificações verdes, sem exceção para ninguém. Afrouxar a proteção é do usuário (⛳),
   inclusive para a exceção da regra 6 e para juntar um fork.
5. ⛳ Continuam com o OK do usuário: criar tag (depois, ela é enviada), instalar, gravar no modelo dele, publicar uma release, mudar as regras
   invioláveis ou os arquivos de `.github/workflows`.
6. Pull request que muda `.github/workflows` é revisado pela versão mudada: o veredito não basta, o usuário vê o diff antes do merge, e o
   merge automático fica desligado. De um fork, a revisão
   automática falha de propósito: ler o código aqui, sem rodá-lo, e só juntar com o OK do usuário.
7. A chave da revisão é o segredo `CLAUDE_CODE_OAUTH_TOKEN` do repositório, criado pelo usuário com `claude setup-token`. Nunca em arquivo nem na conversa.
8. Antes de cada envio, conferir que não vai segredo, dado de relatório nem caminho pessoal: o que sobe fica público, mesmo se apagado depois.

## Agentes do projeto (`.claude/agents`)

Todos só leem. Quem edita é a sessão principal, que também é o **orquestrador** (skill `fluxo-de-fase`), ou uma sessão
paralela, só nos arquivos da sua tarefa e no seu worktree; agentes não conseguem chamar outros agentes.

| Agente | Quando usar |
|---|---|
| `analytics-engineer` | Ao planejar uma fase/tela: o que o usuário de Power BI precisa, o que adicionar ou cortar, riscos de falso positivo |
| `designer-ui` | Antes de implementar uma tela (proposta) e depois (revisão do XAML e de capturas) |
| `dev-senior` | Ao planejar a estrutura e depois de implementar: design, MVVM, async, testes |
| `qa-tester` | Na etapa de testes e nos retestes: comportamento contra os critérios de aceite, casos de borda, capturas (`tools\capture.ps1`); nunca grava no modelo |
| `revisor-pbi` | A lista dele é a da revisão no GitHub (regra 6). Rodar aqui quando ela não puder rodar, ou antes de gravar num modelo real |

Cada fase começa numa **sessão nova**, com agentes novos: o que ela precisa está no registro da fase, não na conversa anterior.

Fluxo de uma fase (detalhes na skill `fluxo-de-fase`; registro e quadro de tarefas em `docs/fases/fase-N.md`):

1. **Planejamento da fase**: analytics-engineer + designer-ui + dev-senior → critérios de aceite e **quadro de tarefas**
   (arquivos de cada uma, dependências, modo). ⛳ usuário aprova o quadro.
2. **Ciclo de cada tarefa**, até 3 em andamento ao mesmo tempo: desenvolvimento → testes (qa-tester + dev-senior +
   designer-ui) → ajustes (no máximo 3 rodadas; depois, ⛳ perguntar ao usuário) → pull request com tudo verde → merge.
   - **Sessão paralela**: toda tarefa grande, independente e com arquivos só dela, em worktree e branch próprios; o pull request dela segue as mesmas verificações.
   - **Esteira**: as outras; esta sessão desenvolve a próxima tarefa enquanto os agentes testam a anterior.
   - Duas tarefas só correm juntas se não tocam os mesmos arquivos e uma não depende da outra.
3. **Integração da fase**: qa-tester com todos os critérios → validação no modelo real (⛳ gravações confirmadas pelo
   usuário) → pull request → merge → reinstalar (⛳ permissão de administrador é do usuário).

## Skills do projeto (`.claude/skills`)

- `pbi-tom-connection`: conexão, retrato do modelo e gravação segura.
- `pbi-report-layout`: formatos de layout (.pbix legado, PBIR, PBIP) e referências de campo.
- `dax-quality-rules`: catálogo de regras e como implementar uma nova.
- `dax-formatting`: estilo de formatação e garantias do formatador.
- `quality-report-html`: estrutura do relatório e cálculo da nota.
- `external-tool-packaging`: `.pbitool.json`, instalação e versões.
- `fluxo-de-fase`: roteiro do orquestrador (tarefas em paralelo, etapas, agentes, portões e registro da fase).

## Fases

0. Base (repositório, skills, agente, esqueleto) ← concluída
1. Conexão TOM e retrato do modelo; botão aparecendo no Desktop ← concluída (botão validado em Ferramentas externas)
2. Leitura de visuais e detecção de não usados ← código pronto, validado com um .pbix legado real
3. Regras de DAX e de modelo ← concluída (25 regras em duas levas, página Regras), validada com o modelo real
4. Formatador com prévia e aplicação confirmada ← concluída (gravar e Desfazer validados com o modelo real)
5. Relatório HTML com nota ← concluída (nota no app e relatório HTML), validada com o modelo real pelo botão
6. Acabamento para a 1.0.0 (população por regra, Leve/Melhoria, faixa "Insuficiente", PBIP, cartão Qualidade) ← concluída, validada com o modelo real (.pbix) e com um projeto PBIP (PBIR) real
7. Formato e descrição das medidas, para a 1.1.0 ← concluída, validada numa cópia de um projeto PBIP real (registro em `docs/fases/fase-7.md`)
8. Lista confiável, para a 1.2.0 (ignorar achados com motivo, busca sem acento, ordenação, Narrador) ← concluída, validada com um projeto PBIP real e com o Narrador (registro em `docs/fases/fase-8.md`)
9. Nota justa e evolução, para a 1.3.0 (nota proporcional ao tamanho, histórico das leituras, "Novos" e resolvidos) ← concluída, validada numa cópia de um projeto PBIP real (registro em `docs/fases/fase-9.md`)
10. Limpar com segurança, para a 1.4.0 (vários relatórios, tamanho das tabelas e colunas, ícone) ← concluída, validada num modelo de teste de 158 MB com dois relatórios e pelo botão (registro em `docs/fases/fase-10.md`)
11. Metadados na nota e restaurar backup, para a 1.5.0; trocar valores que já existem e formato próprio, para a 1.5.1 ← 1.5.0 concluída, validada numa cópia de um projeto PBIP real; 1.5.1 concluída, validada numa cópia de um projeto PBIP de teste (registros em `docs/fases/fase-11.md` e `docs/fases/fase-11b.md`)
12. Colunas e tabelas (ocultar, não resumir, descrever), para a 1.6.0 ← concluída, validada numa cópia de um projeto PBIP de teste (registro em `docs/fases/fase-12.md`);
    planilha de descrições, pastas das medidas e formato de coluna, para a 1.6.1 ← concluída, validada numa cópia de um projeto PBIP de teste e pelo botão; regra 2 nova aprovada pelo usuário em 22/12/2026 (registro em `docs/fases/fase-12b.md`)
13. Regras novas, para a 1.7.0 (páginas cheias, medidas repetidas, coluna calculada que pode virar medida) ← concluída, vista num .pbix real pequeno e pelo botão; limites ainda não conferidos num relatório grande (registro em `docs/fases/fase-13.md`)
14. Instalador, para a 1.8.0 ← concluída, validada atualizando da 1.7.0 e pelo botão; falta instalar num computador sem o SDK e remover de verdade (registro em `docs/fases/fase-14.md`)
    comando sem janela, para a 1.8.1 ← concluída, comparada com a janela no projeto de teste; falta rodar num computador sem o SDK (registro em `docs/fases/fase-14b.md`)
15. Power Query, para a 2.0.0 ← concluída, validada num projeto de teste com senhas inventadas e pelo botão; falta ver num relatório real com muitas consultas e ouvir com o Narrador (registro em `docs/fases/fase-15.md`)
17. Versões do relatório e comparação, parte local, para a 2.1.0 ← concluída, validada num projeto de teste e pelo botão; falta ver um .pbix pela tela e ouvir com o Narrador (registro em `docs/fases/fase-17.md`); comparar pelo comando `pbiq`, para a 2.2.2 ← concluída, comparada em projetos de teste e vista pelo botão; falta ver um cálculo feito no visual num relatório real (registro em `docs/fases/fase-17b.md`)
    versões no GitHub, para a 2.3.0 ← concluída, validada com um projeto de teste num repositório privado de verdade e pelo botão; regra 1 nova aprovada pelo usuário em 29/12/2026; falta remover de verdade, usar em outro computador e ouvir com o Narrador (registro em `docs/fases/fase-17c.md`)
16. Excluir colunas calculadas não usadas, para a 2.2.0 ← concluída, validada numa cópia de um projeto PBIP de teste e pelo botão; falta ver um .pbix e ouvir com o Narrador (registro em `docs/fases/fase-16.md`); colunas da consulta, para a 2.2.1 ← concluída, validada em cópias de teste (.pbip e .pbix) e pelo botão; vista também com Excel, CSV, pasta e SQL Server local, com dados de teste; falta ouvir com o Narrador (registro em `docs/fases/fase-16b.md`)
18. Claude conectado ao relatório, medidas, para a 3.0.0 ← concluída, validada em cópias de teste (.pbix e .pbip) e com a extensão instalada no Claude; regras 1 e 2 novas aprovadas pelo usuário em 30/12/2026; falta remover de verdade, uma fonte DirectQuery que responde e ouvir com o Narrador (registro em `docs/fases/fase-18.md`). Power Query e páginas vêm depois da fase 19, cada um com seu plano
