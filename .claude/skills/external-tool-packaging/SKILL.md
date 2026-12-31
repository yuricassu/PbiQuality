---
name: external-tool-packaging
description: Como registrar o PbiQuality como ferramenta externa do Power BI Desktop (arquivo .pbitool.json, ícone, pasta de instalação), publicar o executável e versionar releases. Use ao mexer em tools/, no instalador (src/PbiQuality.App/Installing), ao gerar uma versão ou quando o botão não aparece no Desktop.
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

- `path` precisa ser absoluto e por extenso: `%LOCALAPPDATA%` não funciona (provado em 28/12/2026: "executável não encontrado"). Quem escreve o
  arquivo é `Installing/ButtonFile.cs`.
- `iconData` vazio funciona, mas o botão fica sem ícone. Ícone do botão: `tools/icon.png`.
- `tools/make-icon.ps1` desenha os dois ícones, o do botão e o do programa (`src/PbiQuality.App/Assets/PbiQuality.ico`, de 16 a
  256 px). Não edite os arquivos à mão: mude o script e rode de novo.

## Publicar

`tools/package.ps1` gera `artifacts/pacote/PbiQuality-X.Y.Z`: `PbiQuality.exe` (um arquivo, self-contained, compactado, ~120 MB, com o `pbiq-mcp.exe` dentro),
`pbiq.exe` (o comando sem janela, ~40 MB), o `.sha256` de cada um e `LEIA-ME.txt`. `IncludeNativeLibrariesForSelfExtract` é necessário por causa das bibliotecas nativas do TOM.
Não há assinatura digital: o LEIA-ME e o README explicam o aviso do Windows e como conferir o SHA-256. Nunca ensine a contornar bloqueio.

## Instalar, atualizar e remover

O próprio `PbiQuality.exe` faz (`src/PbiQuality.App/Installing`); `tools/install.ps1` só gera o pacote e abre a janela.

| Arquivo | O que tem |
|---|---|
| `InstallState.cs` | por que o programa abriu (analisar, instalar, remover) e em que situação está o computador; só lógica |
| `ButtonFile.cs` | o `.pbitool.json` e os comandos de administrador que gravam e apagam esse arquivo |
| `ClaudeBridge.cs` | o `pbiq-mcp.exe`, que vem dentro do `PbiQuality.exe`, e a extensão `PbiQuality.mcpb`, que só aponta para ele |
| `Installer.cs` | a ordem dos passos e o que volta se um falhar |
| `WindowsSteps.cs` | tudo o que mexe no Windows (administrador, registro, processos); os testes usam um falso |
| `InstallScreens.cs` | os textos e botões de cada situação |

Regras que não podem se perder:
- **O `PbiQuality.exe` nunca roda como administrador**: ele extrai bibliotecas numa pasta que qualquer programa do usuário altera. Só o
  `powershell.exe` do System32 roda elevado, com o conteúdo dentro do comando (sem arquivo temporário) e só chamadas .NET (sem cmdlets).
- Ordem ao instalar: copiar para `.novo`, conferir o SHA-256, trocar guardando `.anterior`, entrada em "Aplicativos instalados" (HKCU), botão.
  Com o botão já registrado para este caminho, não pede administrador.
- Ao remover, o administrador vem primeiro: negado, nada mudou. Os dados só saem se o usuário marcar.
  Com eles saem as contas do GitHub que o PbiQuality usou (`IRemoteVersions.SignOutAsync`), antes da pasta `github`, e só se ele já foi conectado. Se não der, a tela
  avisa e a remoção continua. Pasta de dados nova entra em `Installer.DataFolders`.
- Nunca fechar a janela do usuário: pedir.
- **O Claude pode estar com o `pbiq-mcp.exe` aberto, em mais de uma cópia.** Ao atualizar, o antigo muda de nome (o Windows deixa) e some na instalação seguinte; a tela pede para
  reabrir o Claude. Ao remover, a ponte sai do lugar **antes** do pedido de administrador, para o Claude não a abrir enquanto isso; se ela está aberta ou o pedido é
  negado, volta, e nada mudou. O antigo leva a hora no nome (`pbiq-mcp.exe.<hora>.anterior`): as datas do arquivo não dizem qual é o último.
- No Windows, o padrão `pbiq-mcp.exe.*` também acha o próprio `pbiq-mcp.exe`: para achar só as sobras, use `pbiq-mcp.exe.*.anterior`.
- A extensão guarda o caminho do programa, não o programa: atualizar o PbiQuality não exige instalá-la de novo. O manifesto precisa de um `entry_point` que exista no zip.
- Se a parte do Claude falhar, o resto continua instalado, com aviso. Uma compilação do projeto não leva o `pbiq-mcp.exe` (`-p:BridgeExe`, só no `package.ps1`).
- O `pbiq-mcp.exe` não é cortado (`PublishTrimmed`): o corte simples compila e falha ao usar.
- O programa não apaga a si mesmo aberto: um `cmd` do Windows espera ele fechar e apaga a pasta `app`.
- Um botão que aponta para outra pasta pode ser de outra conta: avisar antes de trocar e nunca apagar ao remover.
- Compilação do projeto (com a `PbiQuality.dll` ao lado) não oferece instalar.
- **Instale pelo terminal do usuário** (`run_in_terminal`), não pelas ferramentas da sessão: o que o aplicativo do Claude abre grava parte de `%LOCALAPPDATA%` e do registro
  numa cópia particular. Na 2.3.0, "Aplicativos instalados" ficou na versão antiga até repetir pelo terminal. Pelo mesmo motivo, o que a versão de desenvolvimento guarda
  num teste não aparece no programa aberto pelo botão. Confira o resultado também pelo terminal.

Rode o instalador pelo terminal do usuário ou pelo Explorador, não num processo isolado: pastas criadas em `%LOCALAPPDATA%` e registros
gravados em HKCU por um app empacotado podem ficar visíveis só para ele.

## O comando `pbiq.exe`

- Fica em `src/PbiQuality.Cli`. É um programa de console separado porque um programa de janela chamado por um `.cmd` perde o texto quando a
  saída é guardada, e um `&` no caminho quebra a chamada (provado em 28/12/2026).
- Não se instala nem entra no PATH, e não depende do `PbiQuality.App`.
- Os códigos de saída (`ExitCodes`) e os nomes das opções são um contrato com os scripts dos usuários: não mude os que existem.
- Não troque a codificação do console: o PowerShell lê a saída guardada com a que já está lá, e os acentos quebrariam.
- `pbiq comparar` tem opções e ajuda próprias (`CompareOptions`) e só lê: usa uma chave de impressões temporária, nunca a deste computador. Os
  textos são os da janela (`DifferenceTexts`, em Analysis). Se uma opção de reprovar depende do que não foi comparado, devolve 2.

## Versões

- Versão em `Directory.Build.props` (`<Version>`), SemVer.
- A cada release: atualizar a versão, `CHANGELOG.md` (com "Limitações conhecidas"), commit e tag `vX.Y.Z` (tag só com o OK do usuário; sem push).
- `IncludeSourceRevisionInInformationalVersion` desligado: exe, Configurações e HTML mostram só `X.Y.Z`.

## Quando o botão não aparece

1. O Desktop foi reiniciado?
2. O arquivo termina em `.pbitool.json` e é JSON válido (sem vírgula sobrando)?
3. O `path` existe?
4. Está na pasta `(x86)` certa?
