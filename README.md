# PbiQuality

Ferramenta externa do Power BI Desktop que avalia a qualidade de um relatório:

- tabelas, colunas e medidas não usadas (no modelo e nos visuais);
- revisão das medidas DAX por regras de boas práticas;
- formatação local das medidas (nada sai da sua máquina), com prévia antes de aplicar;
- relatório HTML com nota, pontos bons, pontos ruins e melhorias.

> Status: fase 1 (leitura do modelo, com interface gráfica). Veja as fases no `CLAUDE.md`.

## Requisitos para desenvolver

- Windows x64, Power BI Desktop
- .NET 8 SDK, git

## Comandos

```powershell
dotnet build
dotnet test
dotnet run --project src/PbiQuality.App   # abre a janela e procura o Power BI Desktop aberto
.\tools\install.ps1          # publica e registra no Power BI Desktop (pede administrador)
.\tools\install.ps1 -Uninstall
```

Depois de instalar, reinicie o Power BI Desktop e use a aba **Ferramentas Externas**.
