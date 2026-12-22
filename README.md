# PbiQuality

Ferramenta externa do Power BI Desktop que avalia a qualidade do modelo e do relatório aberto. Tudo roda na sua
máquina: nada é enviado para a internet.

Versão atual: **1.6.1** (veja o [CHANGELOG](CHANGELOG.md), inclusive as limitações conhecidas).

## O que faz

- **Visão geral** do modelo: tabelas, colunas, medidas, relacionamentos, segurança (RLS) e a nota de qualidade
  de 0 a 100, por categoria (Uso no relatório, DAX, Modelo, Documentação). A nota considera o tamanho do modelo e mostra
  o que mudou desde a última leitura: quanto subiu ou caiu, o que foi resolvido e o que é novo. Mostra também quantas
  medidas, tabelas e colunas têm descrição, com a lista do que falta.
- **Não usados**: tabelas, colunas e medidas que nenhum visual, filtro ou indicador usa, no relatório aberto e nos
  outros que você adicionar (.pbix e PBIP), com o motivo, a cadeia "usado só por" e o tamanho na memória do Power BI
  Desktop; copiar a lista ou exportar CSV.
- **Regras**: 27 regras de DAX, modelo, documentação e uso, agrupadas em Crítico, Atenção, Leve (desconta pouco da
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
- **Relatório HTML**: um arquivo único, que abre sem internet, com a nota e o porquê, o que corrigir primeiro,
  melhorias, pontos bons e a tabela de todos os achados com busca e filtros. Funciona no tema claro, no escuro e
  impresso.

## Instalar

Precisa do Power BI Desktop no Windows x64 e do .NET 8 SDK para publicar.

```powershell
.\tools\install.ps1
```

O instalador pede permissão de administrador, publica o executável e registra o botão. Reinicie o Power BI Desktop
e use **Ferramentas externas → PbiQuality**. Para remover:

```powershell
.\tools\install.ps1 -Uninstall
```

## Usar

1. Abra o relatório (.pbix ou .pbip) no Power BI Desktop.
2. Clique em **Ferramentas externas → PbiQuality**. A janela abre já conectada ao modelo.
3. Navegue pelas páginas; em **Visão geral**, use **Gerar relatório** para criar o HTML.
4. Se gravar alguma alteração, salve o arquivo no Power BI Desktop depois.

A ferramenta só lê o modelo, exceto nas páginas Formatar DAX, Ajustar medidas, Colunas e tabelas, Descrever por
planilha e Restaurar de um backup, e só depois da sua confirmação. Ela grava apenas a expressão, o formato, a descrição e a
pasta de medidas; se a coluna fica oculta, o "Não resumir" e o formato dela; e a descrição de colunas e tabelas.

## Desenvolver

```powershell
dotnet build
dotnet test
dotnet run --project src/PbiQuality.App                    # procura o Power BI Desktop aberto
dotnet run --project src/PbiQuality.App -- localhost:PORTA   # como o Power BI chama
```

Arquitetura, regras do projeto e fases estão no [`CLAUDE.md`](CLAUDE.md).
