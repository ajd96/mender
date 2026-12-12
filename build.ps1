# Runs the same checks as CI: strict build, tests and the Native AOT smoke test.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Invoke-Step([string] $Command) {
    Write-Host "> $Command"
    Invoke-Expression $Command
    if ($LASTEXITCODE -ne 0) { throw "Failed: $Command" }
}

Invoke-Step 'dotnet restore'
Invoke-Step 'dotnet build --no-restore -c Release -p:Hl7StrictBuild=true'
Invoke-Step 'dotnet test --no-build -c Release'
Invoke-Step 'dotnet publish samples/AotSmoke -c Release -o artifacts/aot'
Invoke-Step './artifacts/aot/AotSmoke.exe'
