<#
.SYNOPSIS
  Instala (ou remove) o PbiQuality como ferramenta externa do Power BI Desktop.
.DESCRIPTION
  1. Publica o app como um único .exe (self-contained, win-x64) em artifacts\app, a menos que -SkipPublish.
  2. Copia o .exe para %LOCALAPPDATA%\PbiQuality\app (não precisa de administrador).
  3. Gera o .pbitool.json com o caminho real e o ícone e copia para a pasta External Tools
     (só esta etapa pede administrador).
  Feche e abra de novo o Power BI Desktop depois.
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
$installedExe = Join-Path $appDir 'PbiQuality.exe'
$commonX86 = ${env:CommonProgramFiles(x86)}
if (-not $commonX86) { $commonX86 = 'C:\Program Files (x86)\Common Files' }
$extDir = Join-Path $commonX86 'Microsoft Shared\Power BI Desktop\External Tools'
$toolFile = Join-Path $extDir 'PbiQuality.pbitool.json'

# Caminho entre aspas simples para o script elevado (apóstrofo vira '').
function ConvertTo-Quoted([string]$path) { "'" + $path.Replace("'", "''") + "'" }

function Invoke-Elevated([string]$script) {
    $script = '$ErrorActionPreference = ''Stop''; ' + $script
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script))
    try {
        $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-EncodedCommand', $encoded
    }
    catch {
        # 1223 = the user cancelled the Windows elevation prompt.
        $code = $_.Exception.InnerException.NativeErrorCode
        if ($code -eq 1223) { throw 'A permissão de administrador foi negada. Nada foi copiado para a pasta External Tools.' }
        throw "Não foi possível pedir permissão de administrador: $($_.Exception.Message)"
    }
    if ($p.ExitCode -ne 0) { throw "A etapa como administrador falhou (código $($p.ExitCode))." }
}

# O .exe em uso não pode ser substituído. Não fechamos o app sozinhos (ele pode estar no meio de uma
# operação): pedimos ao usuário para fechar.
function Assert-InstalledAppClosed {
    $running = Get-Process PbiQuality -ErrorAction SilentlyContinue | Where-Object { $_.Path -and ($_.Path -ieq $installedExe) }
    if ($running) { throw 'O PbiQuality instalado está aberto. Feche a janela dele e rode o instalador de novo.' }
}

if ($Uninstall) {
    # Check first, so an open app never leaves a half-removed install (button gone, exe still there).
    Assert-InstalledAppClosed
    if (Test-Path $toolFile) {
        Invoke-Elevated "Remove-Item -LiteralPath $(ConvertTo-Quoted $toolFile) -Force"
    }
    if (Test-Path $appDir) { Remove-Item -LiteralPath $appDir -Recurse -Force }
    Write-Host 'PbiQuality removido. Feche e abra de novo o Power BI Desktop.'
    return
}

$published = Join-Path $repo 'artifacts\app'
if (-not $SkipPublish) {
    if (Test-Path $published) { Remove-Item -LiteralPath $published -Recurse -Force }
    dotnet publish (Join-Path $repo 'src\PbiQuality.App') -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o $published
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou.' }
}
$exe = Join-Path $published 'PbiQuality.exe'
if (-not (Test-Path $exe)) { throw "Executável não encontrado em $published. Rode sem -SkipPublish." }

Assert-InstalledAppClosed
New-Item -ItemType Directory -Force $appDir | Out-Null
Get-ChildItem -LiteralPath $appDir | Remove-Item -Recurse -Force
Copy-Item -LiteralPath $exe -Destination $installedExe

$iconPath = Join-Path $PSScriptRoot 'icon.png'
$icon = if (Test-Path $iconPath) { 'image/png;base64,' + [Convert]::ToBase64String([IO.File]::ReadAllBytes($iconPath)) } else { '' }

# Monta o JSON a partir do modelo, escapando o caminho para JSON.
$template = Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot 'PbiQuality.pbitool.json')
$json = $template.Replace('{{PATH}}', $installedExe.Replace('\', '\\')).Replace('{{ICON}}', $icon)
$null = $json | ConvertFrom-Json  # valida

$tmp = Join-Path $env:TEMP 'PbiQuality.pbitool.json'
[IO.File]::WriteAllText($tmp, $json, (New-Object Text.UTF8Encoding($false)))

Write-Host 'Pedindo permissão de administrador para registrar o botão no Power BI…'
Invoke-Elevated "New-Item -ItemType Directory -Force $(ConvertTo-Quoted $extDir) | Out-Null; Copy-Item -LiteralPath $(ConvertTo-Quoted $tmp) -Destination $(ConvertTo-Quoted $toolFile) -Force"
Remove-Item -LiteralPath $tmp -Force

if (-not (Test-Path $toolFile)) { throw "O registro não foi criado em $toolFile." }

Write-Host "PbiQuality instalado em $appDir."
Write-Host "Registro: $toolFile"
if (Get-Process PBIDesktop -ErrorAction SilentlyContinue) {
    Write-Host 'O Power BI Desktop está aberto: feche e abra de novo para o botão aparecer em Ferramentas externas.'
}
else {
    Write-Host 'Abra o Power BI Desktop e procure o botão na guia Ferramentas externas.'
}
