<#
.SYNOPSIS
  Gera o pacote do PbiQuality para distribuir: o .exe que se instala sozinho, o comando pbiq.exe, o SHA-256 de cada um e um LEIA-ME.
.DESCRIPTION
  Publica cada programa como um único .exe compactado (self-contained, win-x64) em artifacts\pacote\PbiQuality-X.Y.Z.
  Não instala nada e não precisa de administrador.
.EXAMPLE
  .\tools\package.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content -Raw -Encoding UTF8 (Join-Path $repo 'Directory.Build.props'))).Project.PropertyGroup.Version
if (-not $version) { throw 'Versão não encontrada em Directory.Build.props.' }
$out = Join-Path $repo "artifacts\pacote\PbiQuality-$version"

$parts = Join-Path $repo "artifacts\pacote\partes"
foreach ($folder in $out, $parts) { if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force } }

function Publish-Program([string]$project, [string]$folder, [string[]]$more = @()) {
    dotnet publish (Join-Path $repo "src\$project") -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none -o $folder @more | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou em $project." }
}

# O programa que o Claude abre vai dentro do PbiQuality.exe, que o instala: quem baixa continua com um arquivo só.
Publish-Program 'PbiQuality.Mcp' $parts
$bridge = Join-Path $parts 'pbiq-mcp.exe'
Publish-Program 'PbiQuality.App' $out "-p:BridgeExe=$bridge"
Publish-Program 'PbiQuality.Cli' $out
Remove-Item -LiteralPath $parts -Recurse -Force

$programs = 'PbiQuality.exe', 'pbiq.exe'
$found = @(Get-ChildItem -LiteralPath $out | Select-Object -ExpandProperty Name)
if (Compare-Object $programs $found) { throw "O pacote deveria ter só $($programs -join ' e '), mas tem: $($found -join ', ')" }
$utf8 = New-Object Text.UTF8Encoding($false)
$hashes = @{}
foreach ($program in $programs) {
    $hashes[$program] = (Get-FileHash -LiteralPath (Join-Path $out $program) -Algorithm SHA256).Hash
    [IO.File]::WriteAllText((Join-Path $out "$program.sha256"), "$($hashes[$program].ToLowerInvariant()) *$program`n", $utf8)
}

$readme = @"
PbiQuality $version

Instalar: abra o PbiQuality.exe com dois cliques e escolha Instalar. Se preferir, escolha Usar sem instalar.
Atualizar: abra o PbiQuality.exe da versão nova. Seus dados continuam guardados.
Remover: Configurações do Windows > Aplicativos > Aplicativos instalados > PbiQuality.

Precisa do Power BI Desktop no Windows de 64 bits. Funciona sem internet. Duas partes a usam, e vêm desligadas:
  - guardar versões no GitHub, que precisa também do Git for Windows;
  - deixar o Claude ler o relatório aberto, para propor melhorias nas medidas. Precisa do aplicativo do Claude.
    O que ele lê vai para a Anthropic; a janela mostra antes o que vai. Só você grava. Para ligar, abra Configurações > Claude.

O pbiq.exe é opcional: é um comando, para quem usa projetos do Power BI (.pbip). Com o Power BI Desktop fechado, ele mostra a
nota, gera o relatório e compara dois projetos. Só lê. Não se instala: guarde onde quiser e rode no PowerShell. As opções aparecem com:

      .\pbiq.exe --ajuda
      .\pbiq.exe comparar --ajuda

Se o Windows mostrar "O Windows protegeu o computador"
  O programa não tem assinatura digital, e o Windows avisa sobre programas assim. Antes de decidir, confira se o
  arquivo é o original. No PowerShell, na pasta do arquivo:

      Get-FileHash .\PbiQuality.exe, .\pbiq.exe

  O resultado de cada um precisa ser igual a este:

      PbiQuality.exe  $($hashes['PbiQuality.exe'])
      pbiq.exe        $($hashes['pbiq.exe'])

  Compare também com os códigos que você recebeu de quem enviou o arquivo, por outro caminho. Se for diferente, não abra.
  Se for igual e você confia em quem enviou, o próprio aviso deixa continuar, em "Mais informações".
  Se a sua empresa bloqueia programas sem assinatura, fale com o suporte: não tente contornar o bloqueio.
"@
[IO.File]::WriteAllText((Join-Path $out 'LEIA-ME.txt'), $readme.Replace("`r`n", "`n").Replace("`n", "`r`n"), (New-Object Text.UTF8Encoding($true)))

Write-Host "Pacote em $out"
foreach ($program in $programs) {
    Write-Host ("{0} ({1:N0} MB) SHA-256: {2}" -f $program, ((Get-Item -LiteralPath (Join-Path $out $program)).Length / 1MB), $hashes[$program].ToLowerInvariant())
}
