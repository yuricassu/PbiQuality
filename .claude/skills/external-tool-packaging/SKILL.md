---
name: external-tool-packaging
description: Como registrar o PbiQuality como ferramenta externa do Power BI Desktop (arquivo .pbitool.json, ícone, pasta de instalação), publicar o executável e versionar releases. Use ao mexer em tools/, no install.ps1, ao gerar uma versão ou quando o botão não aparece no Desktop.
---

# Empacotamento como ferramenta externa

## Registro

O Desktop lê, ao iniciar, todos os `*.pbitool.json` de:

```
%CommonProgramFiles(x86)%\Microsoft Shared\Power BI Desktop\External Tools
(normalmente C:\Program Files (x86)\Common Files\Microsoft Shared\Power BI Desktop\External Tools)
```

Vale para a versão instalada e para a da Microsoft Store. Gravar ali exige **administrador**.
Depois de instalar, **reinicie o Power BI Desktop**: a aba Ferramentas Externas só é lida na abertura.

```json
{
  "version": "1.0",
  "name": "PbiQuality",
  "description": "Avalia a qualidade do modelo e do relatório: estrutura, medidas e objetos não usados",
  "path": "C:\\Users\\<voce>\\AppData\\Local\\PbiQuality\\app\\PbiQuality.exe",
  "arguments": "\"%server%\" \"%database%\"",
  "iconData": "image/png;base64,<PNG 16x16 ou 32x32 em base64>"
}
```

- `path` precisa ser absoluto; o `install.ps1` preenche a partir do modelo `tools/PbiQuality.pbitool.json`.
- `iconData` vazio funciona, mas o botão fica sem ícone. Ícone do botão: `tools/icon.png`.
- `tools/make-icon.ps1` desenha os dois ícones, o do botão e o do programa (`src/PbiQuality.App/Assets/PbiQuality.ico`, de 16 a
  256 px). Não edite os arquivos à mão: mude o script e rode de novo.

## Publicar

```powershell
dotnet publish src/PbiQuality.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o artifacts/app
```

- `--self-contained` para não depender do .NET instalado na máquina de quem usa.
- Um único `PbiQuality.exe` (~184 MB); `IncludeNativeLibrariesForSelfExtract` é necessário por causa das bibliotecas nativas do TOM.
- O executável instalado fica em `%LOCALAPPDATA%\PbiQuality\app` (não precisa de admin); só o `.pbitool.json` vai para Program Files.

## Instalar / desinstalar

`tools/install.ps1` (pede elevação só para copiar o `.pbitool.json`):
1. Publica o .exe único (ou usa `artifacts/app` com `-SkipPublish`) e copia só o `PbiQuality.exe` para `%LOCALAPPDATA%\PbiQuality\app`. Se o PbiQuality instalado estiver aberto, para e pede para fechar (nunca fecha sozinho).
2. Gera o `.pbitool.json` com o caminho real e o ícone em base64.
3. Copia para a pasta External Tools (única etapa como administrador) e confere que o arquivo existe.

Rode no terminal do usuário, não num processo isolado: pastas criadas em `%LOCALAPPDATA%` por um app empacotado podem ficar visíveis só para ele, e o Power BI não acharia o .exe.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\install.ps1
```

`tools/install.ps1 -Uninstall` remove os dois.

## Versões

- Versão em `Directory.Build.props` (`<Version>`), SemVer.
- A cada release: atualizar a versão, `CHANGELOG.md` (com "Limitações conhecidas"), commit e tag `vX.Y.Z` (tag só com o OK do usuário; sem push).
- `IncludeSourceRevisionInInformationalVersion` desligado: exe, Configurações e HTML mostram só `X.Y.Z`.

## Quando o botão não aparece

1. O Desktop foi reiniciado?
2. O arquivo termina em `.pbitool.json` e é JSON válido (sem vírgula sobrando)?
3. O `path` existe?
4. Está na pasta `(x86)` certa?
