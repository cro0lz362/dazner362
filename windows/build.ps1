# Compila DAZNer para Windows (Release) con dotnet build y copia el script compartido.
# Uso: .\windows\build.ps1         compila en modo Release
#      .\windows\build.ps1 -Open   compila y abre la aplicacion
param(
    [switch]$Open
)

$ErrorActionPreference = 'Stop'

Push-Location $PSScriptRoot
try {
    $sharedScript = Join-Path $PSScriptRoot '..\shared\fill-fullscreen.js'
    if (-not (Test-Path -LiteralPath $sharedScript)) {
        Write-Error "Falta ..\shared\fill-fullscreen.js: sin el la pantalla completa no se emula."
        exit 1
    }

    $iconPath = Join-Path $PSScriptRoot 'app.ico'
    if (-not (Test-Path -LiteralPath $iconPath)) {
        Write-Error "Falta windows\app.ico: genera el icono desde shared\assets\icon.png antes de compilar."
        exit 1
    }

    & dotnet build DAZNer.sln -c Release
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    $outDir = Join-Path $PSScriptRoot 'bin\Release\net10.0-windows'
    $destScript = Join-Path $outDir 'fill-fullscreen.js'
    if (-not (Test-Path -LiteralPath $destScript)) {
        Copy-Item -LiteralPath $sharedScript -Destination $destScript -Force
    }

    $exePath = Join-Path $outDir 'DAZNer.exe'
    if (-not (Test-Path -LiteralPath $exePath)) {
        Write-Error "No se encontro el ejecutable esperado en: $exePath"
        exit 1
    }

    Write-Host "Listo: $exePath"

    if ($Open) {
        Start-Process -FilePath $exePath
    }
}
finally {
    Pop-Location
}
