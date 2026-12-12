<#
.SYNOPSIS
    Creates and seeds the PakClearDB SQL Server LocalDB database.
#>
param(
    [string]$ServerInstance = "(localdb)\MSSQLLocalDB"
)

$ErrorActionPreference = "Stop"
$scriptPath = Join-Path $PSScriptRoot "PakClearDB.sql"

if (-not (Test-Path $scriptPath)) {
    Write-Error "Cannot find PakClearDB.sql at $scriptPath"
    exit 1
}

if (Get-Command sqllocaldb -ErrorAction SilentlyContinue) {
    Write-Host "Starting LocalDB instance..." -ForegroundColor Cyan
    sqllocaldb start MSSQLLocalDB | Out-Null
}

if (Get-Command sqlcmd -ErrorAction SilentlyContinue) {
    Write-Host "Running PakClearDB.sql on $ServerInstance ..." -ForegroundColor Cyan
    sqlcmd -S $ServerInstance -i $scriptPath
    Write-Host "PakClearDB setup complete." -ForegroundColor Green
}
elseif (Get-Command Invoke-Sqlcmd -ErrorAction SilentlyContinue) {
    Write-Host "Running PakClearDB.sql via Invoke-Sqlcmd on $ServerInstance ..." -ForegroundColor Cyan
    Invoke-Sqlcmd -ServerInstance $ServerInstance -InputFile $scriptPath -TrustServerCertificate
    Write-Host "PakClearDB setup complete." -ForegroundColor Green
}
else {
    Write-Warning "Neither sqlcmd nor Invoke-Sqlcmd was found in PATH. The PakClear app will use DatabaseConnection.EnsureCreatedAsync() or its built-in in-memory fallback."
}
