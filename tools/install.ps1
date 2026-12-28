<#
.SYNOPSIS
  Gera o pacote a partir do código e abre o instalador do PbiQuality.
.DESCRIPTION
  Quem instala, atualiza e remove é o próprio PbiQuality.exe (src\PbiQuality.App\Installing). Este script só poupa os passos
  de quem desenvolve: gera o pacote com tools\package.ps1 e abre a janela de instalação.
.EXAMPLE
  .\tools\install.ps1
.EXAMPLE
  .\tools\install.ps1 -SkipPackage   # usa o pacote já gerado
.EXAMPLE
  .\tools\install.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [switch]$Uninstall,
    [switch]$SkipPackage
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

if ($Uninstall) {
    $installed = Join-Path $env:LOCALAPPDATA 'PbiQuality\app\PbiQuality.exe'
    if (-not (Test-Path -LiteralPath $installed)) { throw 'O PbiQuality não está instalado nesta conta.' }
    Start-Process -FilePath $installed -ArgumentList '--remover'
    return
}

if (-not $SkipPackage) { & (Join-Path $PSScriptRoot 'package.ps1') }
$version = ([xml](Get-Content -Raw -Encoding UTF8 (Join-Path $repo 'Directory.Build.props'))).Project.PropertyGroup.Version
$exe = Join-Path $repo "artifacts\pacote\PbiQuality-$version\PbiQuality.exe"
if (-not (Test-Path -LiteralPath $exe)) { throw "Pacote não encontrado: $exe. Rode sem -SkipPackage." }
Start-Process -FilePath $exe -ArgumentList '--instalar'
Write-Host 'Continue na janela do PbiQuality.'
