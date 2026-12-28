<#
.SYNOPSIS
  Gera o pacote do PbiQuality para distribuir: um .exe que se instala sozinho, o SHA-256 dele e um LEIA-ME.
.DESCRIPTION
  Publica o app como um único .exe compactado (self-contained, win-x64) em artifacts\pacote\PbiQuality-X.Y.Z.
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

if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
dotnet publish (Join-Path $repo 'src\PbiQuality.App') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $out | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou.' }

$exe = Join-Path $out 'PbiQuality.exe'
$extra = Get-ChildItem -LiteralPath $out | Where-Object Name -ne 'PbiQuality.exe'
if ($extra) { throw "O pacote deveria ter só o PbiQuality.exe, mas também tem: $($extra.Name -join ', ')" }
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$utf8 = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText("$exe.sha256", "$hash *PbiQuality.exe`n", $utf8)

$readme = @"
PbiQuality $version

Instalar: abra o PbiQuality.exe com dois cliques e escolha Instalar. Se preferir, escolha Usar sem instalar.
Atualizar: abra o PbiQuality.exe da versão nova. Seus dados continuam guardados.
Remover: Configurações do Windows > Aplicativos > Aplicativos instalados > PbiQuality.

Precisa do Power BI Desktop no Windows de 64 bits.

Se o Windows mostrar "O Windows protegeu o computador"
  O programa não tem assinatura digital, e o Windows avisa sobre programas assim. Antes de decidir, confira se o
  arquivo é o original. No PowerShell, na pasta do arquivo:

      Get-FileHash .\PbiQuality.exe

  O resultado precisa ser igual a este:

      $($hash.ToUpperInvariant())

  Compare também com o código que você recebeu de quem enviou o arquivo, por outro caminho. Se for diferente, não abra.
  Se for igual e você confia em quem enviou, o próprio aviso deixa continuar, em "Mais informações".
  Se a sua empresa bloqueia programas sem assinatura, fale com o suporte: não tente contornar o bloqueio.
"@
[IO.File]::WriteAllText((Join-Path $out 'LEIA-ME.txt'), $readme.Replace("`r`n", "`n").Replace("`n", "`r`n"), (New-Object Text.UTF8Encoding($true)))

Write-Host ("Pacote em {0} ({1:N0} MB)" -f $out, ((Get-Item -LiteralPath $exe).Length / 1MB))
Write-Host "SHA-256: $hash"
