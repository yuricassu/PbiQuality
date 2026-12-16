---
name: external-tool-packaging
description: Como registrar o PbiQuality como ferramenta externa do Power BI Desktop (arquivo .pbitool.json, ícone, pasta de instalação), publicar o executável e versionar releases. Use ao mexer em tools/, no install.ps1, ao gerar uma versão ou quando o botão não aparece no Desktop.
---

# Empacotamento como ferramenta externa

## Registro

O Desktop lê, ao iniciar, todos os `*.pbitool.json` de:

```
C:\Program Files (x86)\Common Files\Microsoft Shared\Power BI Desktop\External Tools
```

Vale para a versão instalada e para a da Microsoft Store. Gravar ali exige **administrador**.
Depois de instalar, **reinicie o Power BI Desktop**: a aba Ferramentas Externas só é lida na abertura.

```json
{
  "version": "1.0",
  "name": "PbiQuality",
  "description": "Avalia a qualidade do relatório e gera um relatório HTML",
  "path": "C:\\Users\\<voce>\\AppData\\Local\\PbiQuality\\app\\PbiQuality.exe",
  "arguments": "\"%server%\" \"%database%\"",
  "iconData": "image/png;base64,<PNG 16x16 ou 32x32 em base64>"
}
```

- `path` precisa ser absoluto; o `install.ps1` preenche a partir do modelo `tools/PbiQuality.pbitool.json`.
- `iconData` vazio funciona, mas o botão fica sem ícone. Ícone fonte: `tools/icon.png`.

## Publicar

```powershell
dotnet publish src/PbiQuality.App -c Release -r win-x64 --self-contained true -o artifacts/app
```

- `--self-contained` para não depender do .NET instalado na máquina de quem usa.
- O executável instalado fica em `%LOCALAPPDATA%\PbiQuality\app` (não precisa de admin); só o `.pbitool.json` vai para Program Files.

## Instalar / desinstalar

`tools/install.ps1` (pede elevação só para copiar o `.pbitool.json`):
1. Publica (ou usa `artifacts/app` já publicado) e copia para `%LOCALAPPDATA%\PbiQuality\app`.
2. Gera o `.pbitool.json` com o caminho real e o ícone em base64.
3. Copia para a pasta External Tools.

`tools/install.ps1 -Uninstall` remove os dois.

## Versões

- Versão em `Directory.Build.props` (`<Version>`), SemVer.
- A cada release: atualizar a versão, `CHANGELOG.md`, commit e tag `vX.Y.Z`.

## Quando o botão não aparece

1. O Desktop foi reiniciado?
2. O arquivo termina em `.pbitool.json` e é JSON válido (sem vírgula sobrando)?
3. O `path` existe?
4. Está na pasta `(x86)` certa?
