# Publica la app (autocontenida, x64) y genera artifacts\AguaTanquesSetup-<versión>.exe con Inno Setup 6.
# La versión sale de AguaTanques.Desktop.csproj.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\AguaTanques.Desktop\AguaTanques.Desktop.csproj'
$publish = Join-Path $root 'artifacts\publish'

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'No se encuentra Inno Setup 6. Se instala con: winget install JRSoftware.InnoSetup' }

$version = ([xml](Get-Content -LiteralPath $project -Raw)).SelectSingleNode('//Version').InnerText
if (-not $version) { throw 'El proyecto no indica su Version.' }

Write-Host "1/2 Publicando Agua Tanques $version..."
if (Test-Path $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
& dotnet publish $project -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:DebugType=none -o $publish
if ($LASTEXITCODE -ne 0) { throw 'No se pudo publicar la app.' }
foreach ($file in 'AguaTanques.Desktop.exe', 'AguaTanques.Desktop.pri', 'Assets\AppIcon.ico', 'Assets\Logo.png') {
    if (-not (Test-Path (Join-Path $publish $file))) { throw "Falta $file en la publicación." }
}

Write-Host '2/2 Generando el instalador...'
& $iscc /Q "/DAppVersion=$version" "/DPublishDir=$publish" (Join-Path $root 'installer\AguaTanques.iss')
if ($LASTEXITCODE -ne 0) { throw 'No se pudo generar el instalador.' }
$installer = Join-Path $root "artifacts\AguaTanquesSetup-$version.exe"
Write-Host ("Instalador listo: {0} ({1:N0} MB)" -f $installer, ((Get-Item $installer).Length / 1MB))
