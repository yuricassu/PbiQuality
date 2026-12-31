# PbiQuality

Ferramenta externa do Power BI Desktop que avalia a qualidade do modelo e do relatório aberto. Tudo roda na sua
máquina e funciona sem internet. Duas exceções vêm desligadas: guardar versões do relatório num repositório
seu no GitHub, só quando você pede, e deixar o Claude ler o relatório aberto, para propor melhorias nas medidas.

Versão atual: **3.0.0** (veja o [CHANGELOG](CHANGELOG.md), inclusive as limitações conhecidas).

## O que faz

- **Visão geral** do modelo: tabelas, colunas, medidas, relacionamentos, segurança (RLS) e a nota de qualidade
  de 0 a 100, por categoria (Uso no relatório, DAX, Modelo, Documentação). A nota considera o tamanho do modelo e mostra
  o que mudou desde a última leitura: quanto subiu ou caiu, o que foi resolvido e o que é novo. Mostra também quantas
  medidas, tabelas e colunas têm descrição, com a lista do que falta.
- **Não usados**: tabelas, colunas e medidas que nenhum visual, filtro ou indicador usa, no relatório aberto e nos
  outros que você adicionar (.pbix e PBIP), com o motivo, a cadeia "usado só por" e o tamanho na memória do Power BI
  Desktop; copiar a lista ou exportar CSV.
- **Excluir colunas** (em Não usados): exclui colunas sem uso, calculadas ou do Power Query. Antes, confere o modelo aberto e todos os relatórios da lista, diz o que
  não dá para ver, pede sua confirmação e guarda um backup; Desfazer e Restaurar trazem a coluna de volta. Nas que vêm do Power Query,
  põe também uma etapa no fim da consulta, para a coluna não voltar na atualização.
- **Power Query**: as consultas do modelo, com o tipo da origem, as etapas e o que cada uma usa. Avisa sobre senha ou chave
  escrita na consulta, arquivo deste computador, endereço web montado e consulta que ninguém usa. Senhas, servidores e
  caminhos nunca aparecem na tela nem no relatório.
- **Regras**: 35 regras de DAX, modelo, Power Query, documentação e uso, agrupadas em Crítico, Atenção, Leve (desconta pouco da
  nota) e Melhoria (não desconta), com por que importa, como corrigir e os objetos afetados. O que você decidiu aceitar pode ser ignorado, com o motivo (menos os críticos):
  sai da nota, continua à vista numa lista própria e pode voltar a ser avaliado. Fica guardado só neste computador.
- **Formatar DAX**: formatação local das medidas (estilo SQLBI), com prévia antes/depois. Só grava as medidas que
  você marcar, depois de confirmar, com backup das expressões originais e Desfazer da última gravação.
- **Ajustar medidas**: preenche o formato e a descrição das medidas que não têm, troca os que já existem e organiza as
  medidas em pastas. O formato e a pasta podem ir para várias de uma vez; a descrição é escrita uma por vez, com o DAX à
  vista. Também com prévia, confirmação, backup e Desfazer.
- **Descrever por planilha**: exporta medidas, colunas e tabelas para um CSV, que você preenche no Excel e traz de volta
  com prévia de cada texto. Fica em Regras, Ajustar medidas e Colunas e tabelas.
- **Colunas e tabelas**: oculta colunas, tira a soma automática que não faz sentido, troca o formato e escreve a descrição
  de tabelas e colunas, mostrando antes onde cada coluna aparece nos relatórios. Também com prévia, confirmação, backup e Desfazer.
- **Restaurar de um backup**: volta a valores guardados antes de uma gravação, mesmo depois de fechar a ferramenta. Compara
  cada valor com o atual e só grava o que você marcar e confirmar.
- **Versões**: guarda como o relatório está, com um comentário, e depois mostra o que mudou no modelo, nas consultas e nas
  páginas, começando pelo que pode mudar números ou quebrar visuais, com o DAX lado a lado. Se você quiser, guarda também uma
  cópia dos arquivos, que pode ser salva em outra pasta. Tudo fica neste computador, a não ser o que você enviar ao GitHub, e a ferramenta não apaga nada sozinha.
- **Versões no GitHub** (vem desligado): envia uma versão guardada de um projeto .pbip para um repositório seu, que não pode ser público, e a traz em
  outro computador para comparar ou abrir. Veja [Enviar versões ao GitHub](#enviar-versões-ao-github).
- **Claude** (vem desligado): o aplicativo do Claude lê o modelo aberto e propõe medidas novas, outro DAX, descrições, formatos e pastas. Cada proposta aparece na
  janela com o antes e o depois, quem usa a medida e, no DAX, os números dos dois lados. Só você grava. Veja [Usar com o Claude](#usar-com-o-claude).
- **Relatório HTML**: um arquivo único, que abre sem internet, com a nota e o porquê, o que corrigir primeiro,
  melhorias, pontos bons e a tabela de todos os achados com busca e filtros. Funciona no tema claro, no escuro e
  impresso.

## Instalar

Precisa do Power BI Desktop no Windows de 64 bits. Não precisa do .NET nem deste repositório.

1. Abra o `PbiQuality.exe` com dois cliques e escolha **Instalar** (ou **Usar sem instalar**).
2. Na primeira vez, o Windows pede a permissão de administrador em nome do **Windows PowerShell**, só para pôr o botão no Power BI.
3. Feche e abra o Power BI Desktop e use **Ferramentas externas → PbiQuality**.

Para **atualizar**, abra o `PbiQuality.exe` da versão nova: não pede administrador e mantém seus dados. Para **remover**, use
**Configurações** no PbiQuality ou **Aplicativos instalados** no Windows; você escolhe se os seus dados ficam guardados.

A instalação vale para a sua conta do Windows. O botão do Power BI é um só por computador: num computador compartilhado, ele funciona
na conta que instalou por último.

### O Windows avisa sobre o arquivo?

O programa não tem assinatura digital, e por isso o Windows pode mostrar "O Windows protegeu o computador". Antes de decidir, confira se
o arquivo é o original: o código abaixo precisa ser igual ao do `PbiQuality.exe.sha256` e ao que você recebeu de quem enviou o arquivo.

```powershell
Get-FileHash .\PbiQuality.exe
```

Se for diferente, não abra. Se for igual e você confia em quem enviou, o próprio aviso deixa continuar, em **Mais informações**. Se a sua empresa bloqueia programas sem assinatura, fale com o suporte.

## Usar

1. Abra o relatório (.pbix ou .pbip) no Power BI Desktop.
2. Clique em **Ferramentas externas → PbiQuality**. A janela abre já conectada ao modelo.
3. Navegue pelas páginas; em **Visão geral**, use **Gerar relatório** para criar o HTML.
4. Se gravar alguma alteração, salve o arquivo no Power BI Desktop depois.

A ferramenta só lê o modelo, exceto nas páginas Formatar DAX, Ajustar medidas, Colunas e tabelas, Excluir colunas, Descrever por
planilha, Propostas do Claude e Restaurar de um backup, e só depois da sua confirmação. Ela grava apenas a expressão, o formato, a descrição e a
pasta de medidas; se a coluna fica oculta, o "Não resumir" e o formato dela; e a descrição de colunas e tabelas. A única coisa que ela
exclui é uma coluna sem uso, e só recria a que ela mesma excluiu. Se a coluna vem do Power Query, a consulta ganha uma etapa no fim, que
Desfazer e Restaurar tiram; nada mais muda na consulta. De uma proposta do
Claude, também cria uma medida ou troca o DAX de uma; Desfazer e Restaurar devolvem o DAX anterior e só excluem uma medida que a ferramenta criou.

### Cuidado com a cópia dos arquivos de uma versão

A cópia leva tudo o que está nos arquivos: num `.pbix`, os dados das tabelas; em qualquer formato, senhas escritas nas consultas. Por isso
a caixa vem desmarcada nesses casos, com o motivo. As cópias ficam em `%LOCALAPPDATA%\PbiQuality\versions` até você excluir a versão.
Sem a cópia, a ferramenta guarda só o que precisa para comparar: nomes, DAX e uma marca das consultas, sem o texto delas.

### Enviar versões ao GitHub

Precisa do [Git for Windows](https://git-scm.com/download/win) 2.45 ou mais novo, de uma conta do GitHub e de um repositório que não seja público. Ele precisa
estar vazio, ter só README, LICENSE ou .gitignore, ou já ser usado pelo PbiQuality. Só funciona com projetos (.pbip).

1. Em **Versões**, use **Usar com o GitHub…**, ou em **Configurações**, **Conectar ao GitHub…**. A entrada é pelo navegador: o PbiQuality não vê nem guarda a sua senha.
2. Guarde uma versão com a cópia dos arquivos e use **Enviar para o GitHub…**. Antes de enviar, você vê a conta, o repositório e o que vai, e confirma.
3. No outro computador, conecte o mesmo repositório, use **Atualizar lista** e **Trazer para este computador**.

O que saber antes de enviar:

- Vão o modelo, o texto das consultas, as páginas, os valores escolhidos em filtros, as tabelas digitadas em "Inserir dados" e as regras de segurança. Os dados
  carregados não vão. Quem tem acesso ao repositório vê tudo isso: confira se a sua empresa permite.
- O PbiQuality não apaga o que já foi enviado. Para apagar, use o site do GitHub.
- O envio é bloqueado se o repositório é público, ou se não dá para saber; se há senha ou chave escrita numa consulta; se o modelo tem uma fonte de dados antiga; e
  se uma consulta não pôde ser lida. A procura por senhas cobre as formas mais comuns, e só nas consultas e nas descrições delas: não achar não garante que não haja.
- Se o projeto já está num repositório git, a ferramenta não oferece o envio: use o seu git e o `pbiq comparar`.
- Nada roda sozinho: a internet só é usada quando você clica em conectar, atualizar a lista, enviar ou trazer. O `pbiq.exe` nunca a usa.
- Remover o PbiQuality com "Apagar também os meus dados" tira também a conta dele do Windows. Se você mantiver os dados, a conta fica. A do seu próprio git nunca muda.

## Usar com o Claude

Precisa do PbiQuality instalado e do aplicativo do Claude para Windows, com a sua conta.

1. Uma vez só: em **Configurações > Claude**, use **Mostrar a extensão**. No aplicativo do Claude, vá em **Configurações > Aplicativo para desktop > Extensões >
   Configurações avançadas > Instalar extensão** e escolha o arquivo `PbiQuality.mcpb`. Os nomes podem mudar um pouco com a versão do Claude.
2. Com o relatório aberto no PbiQuality, use **Ligar…** em **Configurações > Claude**, leia o que vai e escolha **Deixar o Claude ler**.
3. No Claude, peça o que quiser: "descreva as medidas sem descrição do relatório aberto no PbiQuality", por exemplo.
4. As propostas chegam na página **Propostas do Claude**. Confira e grave as que quiser: DAX e medida nova, uma por vez; textos, só os marcados.

No Claude Code, em vez da extensão:

```powershell
claude mcp add --scope user pbiquality -- "$env:LOCALAPPDATA\PbiQuality\app\pbiq-mcp.exe"
```

O que saber antes de ligar:

- **O que o Claude lê vai pela internet para a Anthropic**, pelo aplicativo dele e com a sua conta. Confira se a sua empresa permite.
- Vão nomes, o DAX das medidas e colunas calculadas, descrições, achados e em que páginas cada medida é usada. O DAX e as descrições podem ter valores escritos dentro, como o nome
  de um cliente: esses vão.
- Não vão os dados das tabelas, números calculados, o texto das consultas, as regras de segurança, os valores dos filtros nem os caminhos. O Claude ainda pode deduzir quais
  medidas e colunas as regras de segurança usam.
- Vale só para a janela em que você ligou, e acaba ao fechá-la. As propostas que você não gravou também se perdem.
- O Claude pode errar. Os números de antes e depois ajudam a conferir, mas são só uma amostra: veja também as páginas do relatório.
- Ao atualizar o PbiQuality, não é preciso instalar a extensão de novo: só fechar e abrir o Claude. Para remover o PbiQuality, feche o Claude antes, e tire a extensão também lá.

## Usar sem abrir o Power BI (pbiq.exe)

Para projetos do Power BI (.pbip), o `pbiq.exe`, que vem no mesmo pacote, mostra a nota e gera o relatório com o Power BI Desktop fechado.
Serve para conferir antes de publicar ou num script. Só lê: nada muda no projeto nem nos dados guardados da ferramenta.

```powershell
.\pbiq.exe C:\projetos\Vendas
.\pbiq.exe C:\projetos\Vendas\Vendas.pbip --html C:\saida\vendas.html --falhar-abaixo-de 70
```

| Opção | O que faz |
|---|---|
| `--html <arquivo>` | Grava o relatório HTML. Só substitui um arquivo que já seja um relatório do PbiQuality |
| `--relatorio <caminho>` | Lê também outro relatório (.pbix ou projeto) do mesmo modelo. Pode repetir |
| `--falhar-abaixo-de <0 a 100>` | Reprova se a nota ficar abaixo do número |
| `--falhar-com-critico` | Reprova se houver problema crítico. Erros nas medidas não são vistos sem o Power BI Desktop |
| `--sem-ignorados` | Conta também os achados ignorados neste computador |
| `--ajuda`, `--versao` | Também `--help` e `--version` |

| Código de saída | Significado |
|---|---|
| 0 | Leu o projeto e passou no que foi pedido (pode haver avisos na tela) |
| 1 | Reprovou num limite pedido |
| 2 | Não leu o projeto ou um relatório, ou uma regra falhou: nunca conta como aprovado |
| 3 | Avaliou, mas não conseguiu gravar o HTML |
| 64 | Opção errada |
| 70 | Erro inesperado |

No PowerShell, o código fica em `$LASTEXITCODE`. O HTML tem nomes e DAX do modelo: se ele ficar na pasta do projeto, pode ir junto para o Git.

**Escolha o limite pela nota do próprio comando, não pela da janela.** Sem o Power BI Desktop, os arquivos não dizem se uma medida tem erro, o
tipo das medidas e de algumas colunas calculadas, nem o tamanho das tabelas. O comando não adivinha: mostra o que ficou "não avaliado", e a
nota pode sair mais alta que a da janela. Os achados ignorados e a lista de relatórios da janela são de cada computador: num servidor, eles
não existem, e a nota pode ser outra.

### Comparar dois projetos

Mostra o que mudou de um projeto para o outro, começando pelo que pode mudar números ou quebrar visuais. O primeiro é sempre o "Antes".

```powershell
.\pbiq.exe comparar C:\antes\Vendas C:\projetos\Vendas
.\pbiq.exe comparar C:\antes\Vendas C:\projetos\Vendas --falhar-se-mudar-numeros --falhar-se-quebrar-visuais
```

| Opção | O que faz |
|---|---|
| `--detalhes` | Mostra também os valores e o DAX de antes e de depois |
| `--falhar-se-mudar-numeros` | Reprova (código 1) se algo puder mudar números |
| `--falhar-se-quebrar-visuais` | Reprova (código 1) se um visual passou a pedir um campo que não existe |

Com uma opção de reprovar, o código é 2 quando parte do que ela verifica não pôde ser comparada: nunca conta como aprovado. Se faltar um
lado, ou se os dois forem o mesmo projeto, o código é 64.

A saída é assim, aqui encurtada:

```text
2 mudanças: 1 pode mudar números, 1 pode quebrar visuais

PODE MUDAR NÚMEROS (1)
  Medida alterada: Receita, em Vendas
    Expressão

PODE QUEBRAR VISUAIS (1)
  Coluna removida: Canal, em Vendas
    Visuais que ainda pedem este campo: Resumo > Por canal (Cartão).
```

**Contra a última versão guardada no git.** Salve no Power BI Desktop e rode na pasta do repositório, com o projeto numa pasta `Vendas`:

```powershell
git worktree add --detach ..\antes HEAD
& C:\ferramentas\pbiq.exe comparar ..\antes\Vendas .\Vendas
git worktree remove ..\antes
```

Troque `C:\ferramentas` pela pasta em que você guardou o `pbiq.exe`. O primeiro comando cria, ao lado do repositório, uma cópia do último
commit; o terceiro apaga essa cópia. A sua pasta de trabalho não muda. No lugar de `HEAD`, use o nome de uma branch, de uma tag ou o código de um commit.

O que saber antes de confiar no resultado:

- "Pode mudar números" é um aviso, não uma prova. E números também mudam pelo que os arquivos não dizem: dados atualizados, erros nas medidas
  e o tipo de dados das colunas calculadas.
- Trocar o campo de um visual, um indicador ou as interações entre visuais aparece na lista, mas não reprova em `--falhar-se-mudar-numeros`.
- Renomear uma consulta do Power Query conta como "Pode mudar números" em quem a usa, mesmo com tudo atualizado: as etapas são comparadas sem mostrar o texto.
- Um visual que já pedia um campo inexistente no Antes não é repetido.
- Um projeto com funções DAX criadas pelo usuário ainda não é lido: o código é 2.
- Só o relatório de cada projeto é visto. Outro relatório que usa o mesmo modelo pode quebrar sem aparecer aqui.
- Não compara `.pbix`, relatório ligado a um modelo publicado nem uma versão guardada pela janela (para essa, use a página Versões).
- O texto das consultas e os valores dos filtros nunca aparecem: só o nome da etapa ou do campo. O DAX aparece com `--detalhes` e pode ter
  dados, como e-mails em regras de segurança. Cuidado ao guardar essa saída num registro que outras pessoas leem.

### Limites

Um `.pbix` não serve como projeto, porque só o Power BI Desktop abre o modelo de dentro dele. Salve como projeto (.pbip) ou use a janela.

## Desenvolver

[![Build and test](https://github.com/yuricassu/PbiQuality/actions/workflows/ci.yml/badge.svg)](https://github.com/yuricassu/PbiQuality/actions/workflows/ci.yml)

```powershell
dotnet build
dotnet test
dotnet run --project src/PbiQuality.App                    # procura o Power BI Desktop aberto
dotnet run --project src/PbiQuality.App -- localhost:PORTA   # como o Power BI chama
dotnet run --project src/PbiQuality.Cli -- PASTA_DO_PROJETO  # o comando sem janela
.\tools\package.ps1                                        # gera o pacote em artifacts\pacote (precisa do .NET 10 SDK)
.\tools\install.ps1                                        # gera o pacote e abre o instalador
```

Arquitetura, regras do projeto e fases estão no [`CLAUDE.md`](CLAUDE.md).
