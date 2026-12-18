# PbiQuality

Ferramenta externa do Power BI Desktop que avalia a qualidade do modelo e do relatório aberto. Tudo roda na sua
máquina: nada é enviado para a internet.

Versão atual: **1.0.1** (veja o [CHANGELOG](CHANGELOG.md), inclusive as limitações conhecidas).

## O que faz

- **Visão geral** do modelo: tabelas, colunas, medidas, relacionamentos, segurança (RLS) e a nota de qualidade
  de 0 a 100, por categoria (Uso no relatório, DAX, Modelo, Documentação).
- **Não usados**: tabelas, colunas e medidas que nenhum visual, filtro ou indicador do relatório usa (.pbix e PBIP),
  com o motivo e a cadeia "usado só por"; copiar a lista ou exportar CSV.
- **Regras**: 25 regras de DAX, modelo, documentação e uso, agrupadas em Crítico, Atenção, Leve (desconta pouco da
  nota) e Melhoria (não desconta), com por que importa, como corrigir e os objetos afetados.
- **Formatar DAX**: formatação local das medidas (estilo SQLBI), com prévia antes/depois. Só grava as medidas que
  você marcar, depois de confirmar, com backup das expressões originais e Desfazer da última gravação.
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
4. Se formatar medidas, salve o arquivo no Power BI Desktop depois.

A ferramenta só lê o modelo, exceto na página Formatar DAX, e só depois da sua confirmação.

## Desenvolver

```powershell
dotnet build
dotnet test
dotnet run --project src/PbiQuality.App                    # procura o Power BI Desktop aberto
dotnet run --project src/PbiQuality.App -- localhost:PORTA   # como o Power BI chama
```

Arquitetura, regras do projeto e fases estão no [`CLAUDE.md`](CLAUDE.md).
