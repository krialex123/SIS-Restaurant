[CmdletBinding()]
param([switch]$Abrir)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$id = [guid]::NewGuid().ToString('N')
$ruta = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) "SIS-Restaurant\demo\$id\pos-demo.db"
$proyecto = Join-Path $repo 'herramientas\DemoSqlite\DemoSqlite.csproj'
dotnet run --project $proyecto -c Release -- $id
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $ruta -PathType Leaf)) {
    throw 'No se pudo preparar la demo. No se iniciara el POS.'
}
Write-Host "Base creada en $ruta"
Write-Host "Para reutilizarla en otra consola de PowerShell:"
Write-Host ('$env:RUTA_DB = "' + $ruta + '"')
Write-Host '$env:SIS_SYNC_PEDIDOS = "0"'
Write-Host 'dotnet run --project src/presentacion -c Release'
if ($Abrir) {
    $anterior = $env:RUTA_DB
    $sync = $env:SIS_SYNC_PEDIDOS
    try {
        $env:RUTA_DB = $ruta
        $env:SIS_SYNC_PEDIDOS = '0'
        dotnet run --project (Join-Path $repo 'src\presentacion') -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Error al iniciar el POS.' }
    } finally {
        $env:RUTA_DB = $anterior
        $env:SIS_SYNC_PEDIDOS = $sync
    }
}
