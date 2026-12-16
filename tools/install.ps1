<#
.SYNOPSIS
  Instala (ou remove) o PbiQuality como ferramenta externa do Power BI Desktop.
.DESCRIPTION
  1. Publica o app (self-contained, win-x64) em artifacts\app, a menos que -SkipPublish.
  2. Copia para %LOCALAPPDATA%\PbiQuality\app.
  3. Gera o .pbitool.json com o caminho real e o ícone, e copia para a pasta External Tools (pede administrador).
  Reinicie o Power BI Desktop depois.
.EXAMPLE
  .\tools\install.ps1
.EXAMPLE
  .\tools\install.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [switch]$Uninstall,
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$appDir = Join-Path $env:LOCALAPPDATA 'PbiQuality\app'
$extDir = 'C:\Program Files (x86)\Common Files\Microsoft Shared\Power BI Desktop\External Tools'
$toolFile = Join-Path $extDir 'PbiQuality.pbitool.json'

# Caminho entre aspas simples para o script elevado (apóstrofo vira '').
function ConvertTo-Quoted([string]$path) { "'" + $path.Replace("'", "''") + "'" }

function Invoke-Elevated([string]$script) {
    $script = '$ErrorActionPreference = ''Stop''; ' + $script
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script))
    $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList '-NoProfile', '-EncodedCommand', $encoded
    if ($p.ExitCode -ne 0) { throw "A etapa como administrador falhou (código $($p.ExitCode))." }
}

if ($Uninstall) {
    if (Test-Path $toolFile) {
        Invoke-Elevated "Remove-Item -LiteralPath $(ConvertTo-Quoted $toolFile) -Force"
    }
    if (Test-Path $appDir) { Remove-Item -LiteralPath $appDir -Recurse -Force }
    Write-Host 'PbiQuality removido. Reinicie o Power BI Desktop.'
    return
}

$published = Join-Path $repo 'artifacts\app'
if (-not $SkipPublish) {
    if (Test-Path $published) { Remove-Item -LiteralPath $published -Recurse -Force }
    dotnet publish (Join-Path $repo 'src\PbiQuality.App') -c Release -r win-x64 --self-contained true -o $published
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou.' }
}
$exe = Join-Path $published 'PbiQuality.exe'
if (-not (Test-Path $exe)) { throw "Executável não encontrado em $published. Rode sem -SkipPublish." }

if (Test-Path $appDir) { Remove-Item -LiteralPath $appDir -Recurse -Force }
New-Item -ItemType Directory -Force $appDir | Out-Null
Copy-Item -Path (Join-Path $published '*') -Destination $appDir -Recurse

$iconPath = Join-Path $PSScriptRoot 'icon.png'
$icon = if (Test-Path $iconPath) { 'image/png;base64,' + [Convert]::ToBase64String([IO.File]::ReadAllBytes($iconPath)) } else { '' }

# Monta o JSON a partir do modelo, escapando o caminho para JSON.
$template = Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot 'PbiQuality.pbitool.json')
$exeInstalled = (Join-Path $appDir 'PbiQuality.exe').Replace('\', '\\')
$json = $template.Replace('{{PATH}}', $exeInstalled).Replace('{{ICON}}', $icon)
$null = $json | ConvertFrom-Json  # valida

$tmp = Join-Path $env:TEMP 'PbiQuality.pbitool.json'
[IO.File]::WriteAllText($tmp, $json, (New-Object Text.UTF8Encoding($false)))

Invoke-Elevated "New-Item -ItemType Directory -Force $(ConvertTo-Quoted $extDir) | Out-Null; Copy-Item -LiteralPath $(ConvertTo-Quoted $tmp) -Destination $(ConvertTo-Quoted $toolFile) -Force"
Remove-Item -LiteralPath $tmp -Force

Write-Host "PbiQuality instalado em $appDir."
Write-Host 'Reinicie o Power BI Desktop e procure o botão na aba Ferramentas Externas.'
